using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Payroll.Application.Abstractions;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Tests;

/// <summary>The real API over an in-memory SQLite database, one per test.</summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public const string AdminEmail = "operator@example.test";
    public const string Password = "Passw0rd!Passw0rd";
    public const string NewPassword = "Changed0!Changed0";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public TestApp() => _connection.Open();

    /// <summary>Extra settings, and a stand-in for the payment gateway.</summary>
    public Dictionary<string, string> Settings { get; } = new();
    public HttpMessageHandler? Paynow { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:Key", "test-only-signing-key-0123456789-abcdefgh");
        builder.UseSetting("Seed:Enabled", "false");
        builder.UseSetting("DataProtection:KeysPath", Path.Combine(Path.GetTempPath(), "payroll-test-keys"));
        builder.UseSetting("RateLimit:PerMinute", "100000");
        builder.UseSetting("RateLimit:LoginPerMinute", "100000");
        builder.UseSetting("Seed:AdminEmail", AdminEmail);
        builder.UseSetting("Seed:AdminPassword", Password);
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
        builder.ConfigureServices(services =>
        {
            if (Paynow != null) services.AddSingleton(new Payroll.Infrastructure.Services.PaynowTransport(Paynow));
            services.RemoveAll<DbContextOptions<PayrollDbContext>>();
            services.AddDbContext<PayrollDbContext>(o => o.UseSqlite(_connection));
        });
    }

    /// <summary>Creates the schema and seeds it, then returns a client signed in as the platform operator.</summary>
    public async Task<HttpClient> StartAsync()
    {
        using (var scope = Services.CreateScope())
        {
            var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<PayrollDbContext>>();
            await using var db = new PayrollDbContext(options, new SystemCallerScope());
            await db.Database.EnsureCreatedAsync();
        }
        await Payroll.Infrastructure.Auth.DatabaseSeeder.SeedAsync(Services);
        return await SignInAndSetPasswordAsync(AdminEmail);
    }

    /// <summary>First sign-in with a temporary password, then the forced change.</summary>
    public async Task<HttpClient> SignInAndSetPasswordAsync(string email)
    {
        var client = CreateClient();
        var first = await LoginAsync(client, email, Password);
        Use(client, first);
        var changed = await client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = Password, newPassword = NewPassword });
        changed.EnsureSuccessStatusCode();
        Use(client, await changed.Content.ReadFromJsonAsync<JsonElement>());
        return client;
    }

    public static async Task<JsonElement> LoginAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static void Use(HttpClient client, JsonElement auth) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());

    /// <summary>A company with its administrator already signed in.</summary>
    public async Task<(Guid Id, HttpClient Admin, string Email)> CompanyAsync(HttpClient platform, string name)
    {
        var email = $"admin@{name.ToLowerInvariant()}.test";
        var response = await platform.PostAsJsonAsync("/api/v1/clients", new
        {
            company = new { name },
            administrator = new { email, name = "Ada", surname = name, temporaryPassword = Password },
        });
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        return (id, await SignInAndSetPasswordAsync(email), email);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}
