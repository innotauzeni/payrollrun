using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Payroll.Infrastructure.Persistence;
using Payroll.Application.Abstractions;
using Payroll.Application.Security;

namespace Payroll.Api.Security;

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>Builds the "Permission:x.y" policies that [HasPermission] asks for.</summary>
public sealed class PermissionPolicyProvider : DefaultAuthorizationPolicyProvider
{
    public PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : base(options) { }

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName) =>
        policyName.StartsWith(HasPermissionAttribute.PolicyPrefix, StringComparison.Ordinal)
            ? new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(policyName[HasPermissionAttribute.PolicyPrefix.Length..])).Build()
            : await base.GetPolicyAsync(policyName);
}

public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.HasClaim(ClaimNames.Permission, requirement.Permission)) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

/// <summary>The caller of the current request, read from the claims added when the token was checked.</summary>
public sealed class HttpCallerScope : ICallerScope
{
    private readonly IHttpContextAccessor _http;
    public HttpCallerScope(IHttpContextAccessor http) => _http = http;

    private ClaimsPrincipal? User => _http.HttpContext?.User;

    public string? UserId => User?.FindFirstValue(ClaimTypes.NameIdentifier);
    public string? UserName => User?.Identity?.Name;
    public string? IpAddress => _http.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public Guid? ClientId => Guid.TryParse(User?.FindFirstValue(ClaimNames.ClientId), out var id) ? id : null;
    public bool IsUnrestricted => User?.HasClaim(ClaimNames.PlatformOperator, "1") == true;
    public IReadOnlySet<string> Permissions => User?.FindAll(ClaimNames.Permission).Select(c => c.Value).ToHashSet() ?? new HashSet<string>();
}

/// <summary>
/// A company user always works on their own company. A platform operator names one in the X-Company-Id header;
/// the header is ignored for everyone else.
/// </summary>
public sealed class HttpCompanyContext : ICompanyContext
{
    public const string Header = "X-Company-Id";
    private readonly ICallerScope _scope;
    private readonly IHttpContextAccessor _http;
    private readonly IServiceProvider _services;
    private Guid? _checked;

    public HttpCompanyContext(ICallerScope scope, IHttpContextAccessor http, IServiceProvider services) { _scope = scope; _http = http; _services = services; }

    public Guid Require()
    {
        if (_scope.ClientId is { } own) return own;
        if (!_scope.IsUnrestricted) throw AppException.Forbidden("No company.");
        if (_checked is { } known) return known;
        if (!Guid.TryParse(_http.HttpContext?.Request.Headers[Header], out var id)) throw new AppException("Choose a company first.");
        if (!_services.GetRequiredService<PayrollDbContext>().Clients.AsNoTracking().Any(c => c.Id == id)) throw AppException.NotFound("Company");
        _checked = id;
        return id;
    }
}

/// <summary>Someone holding a temporary password can only look at their own account, change the password, or sign out.</summary>
public sealed class PasswordChangeGateMiddleware
{
    private static readonly string[] Allowed = { "/api/v1/auth/me", "/api/v1/auth/change-password", "/api/v1/auth/logout", "/api/v1/auth/refresh", "/api/v1/auth/login" };
    private readonly RequestDelegate _next;
    public PasswordChangeGateMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.HasClaim(ClaimNames.MustChangePassword, "1") && context.Request.Path.StartsWithSegments("/api")
            && !Allowed.Any(a => context.Request.Path.Equals(a, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ProblemDetails { Status = 403, Title = "Change your temporary password first." },
                options: null, contentType: "application/problem+json");
            return;
        }
        await _next(context);
    }
}

/// <summary>A user working in several companies names the one meant; a company they may not use is refused outright.</summary>
public sealed class WorkingCompanyGateMiddleware
{
    public const string Header = "X-Working-Company";
    private readonly RequestDelegate _next;
    public WorkingCompanyGateMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        // the account pages stay reachable, so the console can find out what changed
        if (context.User.HasClaim(ClaimNames.CompanyRefused, "1") && context.Request.Path.StartsWithSegments("/api")
            && !context.Request.Path.StartsWithSegments("/api/v1/auth"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ProblemDetails { Status = 403, Title = "You no longer have access to that company. Choose another." },
                options: null, contentType: "application/problem+json");
            return;
        }
        await _next(context);
    }
}

public sealed class ProblemExceptionHandler : IExceptionHandler
{
    private readonly ILogger<ProblemExceptionHandler> _logger;
    public ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title) = exception switch
        {
            AppException a => (a.Status, a.Message),
            BadHttpRequestException b => (b.StatusCode, "The request could not be read."),
            _ => (500, "Something went wrong on the server."),
        };
        if (status >= 500) _logger.LogError(exception, "Unhandled error on {Path}", context.Request.Path);
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new ProblemDetails { Status = status, Title = title }, options: null, contentType: "application/problem+json", ct);
        return true;
    }
}
