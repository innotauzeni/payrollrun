using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Microsoft.IdentityModel.Tokens;
using Payroll.Api.Security;
using Payroll.Application;
using Payroll.Application.Abstractions;
using Payroll.Application.Security;
using Payroll.Infrastructure;
using Payroll.Infrastructure.Auth;
using Payroll.Infrastructure.Persistence;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration).Enrich.FromLogContext());

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICallerScope, HttpCallerScope>();
builder.Services.AddScoped<ICompanyContext, HttpCompanyContext>();

// National ids and account numbers are encrypted with this key ring. Keep it, and back it up with the database.
var keys = builder.Configuration["DataProtection:KeysPath"];
if (string.IsNullOrWhiteSpace(keys)) keys = Path.Combine(builder.Environment.ContentRootPath, "keys");
var protection = builder.Services.AddDataProtection().SetApplicationName("payroll").PersistKeysToFileSystem(new DirectoryInfo(keys));
if (OperatingSystem.IsWindows() && builder.Configuration.GetValue<bool>("DataProtection:UseDpapi"))
    protection.ProtectKeysWithDpapi(protectToLocalMachine: true);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.Events = new JwtBearerEvents
    {
        // company, permissions and active state come from the database, so removing access takes effect at once
        OnTokenValidated = async ctx =>
        {
            var auth = ctx.HttpContext.RequestServices.GetRequiredService<IAuthService>();
            var userId = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var stamp = ctx.Principal?.FindFirstValue(ClaimNames.SecurityStamp);
            Guid? working = Guid.TryParse(ctx.HttpContext.Request.Headers[WorkingCompanyGateMiddleware.Header], out var chosen) ? chosen : null;
            var access = userId == null || stamp == null ? null : await auth.AccessAsync(userId, stamp, working, ctx.HttpContext.RequestAborted);
            if (access == null || ctx.Principal?.Identity is not ClaimsIdentity identity) { ctx.Fail("This session is no longer valid."); return; }

            if (access.ClientId != null) identity.AddClaim(new Claim(ClaimNames.ClientId, access.ClientId.Value.ToString()));
            if (access.CompanyRefused) identity.AddClaim(new Claim(ClaimNames.CompanyRefused, "1"));
            if (access.IsPlatform) identity.AddClaim(new Claim(ClaimNames.PlatformOperator, "1"));
            if (access.MustChangePassword) identity.AddClaim(new Claim(ClaimNames.MustChangePassword, "1"));
            foreach (var p in access.Permissions) identity.AddClaim(new Claim(ClaimNames.Permission, p));
        },
    };
});
// read when first used, so the key can come from user secrets, the environment or a test host
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<JwtService>((o, jwt) =>
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer, ValidAudience = jwt.Audience, IssuerSigningKey = jwt.SigningKey,
        ValidateIssuerSigningKey = true, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30), NameClaimType = ClaimTypes.Name,
    });

builder.Services.AddAuthorization();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();

builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "anon", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("RateLimit:PerMinute", 300), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
        }));
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "anon", _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimit:LoginPerMinute", 10), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
    }));
});

builder.Services.AddHealthChecks();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Payroll API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = Array.Empty<string>(),
    });
});

var app = builder.Build();

_ = app.Services.GetRequiredService<JwtService>().SigningKey;   // fail at start when the signing key is missing

if (app.Configuration.GetValue<bool>("Database:AutoMigrate"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<PayrollDbContext>().Database.MigrateAsync();
}
if (app.Configuration.GetValue("Seed:Enabled", true)) await DatabaseSeeder.SeedAsync(app.Services);

app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
    if (ctx.Request.IsHttps && !app.Environment.IsDevelopment()) h["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    if (ctx.Request.Path.StartsWithSegments("/api")) h["Cache-Control"] = "no-store";   // answers carry company data
    if (ctx.Request.Path.StartsWithSegments("/app"))
        h["Content-Security-Policy"] =
            "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseAuthentication();
app.UseMiddleware<PasswordChangeGateMiddleware>();
app.UseMiddleware<WorkingCompanyGateMiddleware>();
app.UseAuthorization();
app.MapGet("/", () => Results.Redirect("/app/")).ExcludeFromDescription();
app.MapControllers();
app.MapHealthChecks("/health");
app.MapFallbackToFile("/app/{*path}", "app/index.html");   // Angular client-side routes

app.Run();

public partial class Program { }
