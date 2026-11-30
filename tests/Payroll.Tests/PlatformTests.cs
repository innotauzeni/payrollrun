using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Tests;

public class PlatformTests
{
    private static object Branch(string code, Guid? clientId = null) => new { code, name = code + " branch", isActive = true, clientId };

    private static async Task<JsonElement> Json(HttpClient client, string url) =>
        await client.GetFromJsonAsync<JsonElement>(url);

    private static async Task<JsonElement> Post(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Company_administrator_sees_only_their_own_company()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Bravo");
        var aBranch = (await Post(a.Admin, "/api/v1/branches", Branch("HQ"))).GetProperty("id").GetGuid();
        await Post(b.Admin, "/api/v1/branches", Branch("HQ"));

        var branches = await Json(a.Admin, "/api/v1/branches");
        Assert.Equal(a.Id, Assert.Single(branches.EnumerateArray()).GetProperty("clientId").GetGuid());
        Assert.Empty((await Json(a.Admin, $"/api/v1/branches?clientId={b.Id}")).EnumerateArray());

        var users = await Json(a.Admin, "/api/v1/users");
        Assert.Equal(a.Email, Assert.Single(users.EnumerateArray()).GetProperty("email").GetString());

        var audit = await Json(a.Admin, "/api/v1/audit?pageSize=200");
        Assert.NotEmpty(audit.GetProperty("items").EnumerateArray());
        Assert.All(audit.GetProperty("items").EnumerateArray(), i => Assert.Equal(a.Id, i.GetProperty("clientId").GetGuid()));

        var dashboard = await Json(a.Admin, "/api/v1/dashboard");
        Assert.Equal(1, dashboard.GetProperty("users").GetInt32());
        Assert.Equal(1, dashboard.GetProperty("branches").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.GetAsync($"/api/v1/branches/{aBranch}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.PutAsJsonAsync($"/api/v1/branches/{aBranch}", Branch("X"))).StatusCode);
    }

    [Fact]
    public async Task Naming_another_company_in_a_request_has_no_effect()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Bravo");

        var branch = await Post(a.Admin, "/api/v1/branches", Branch("SNEAK", b.Id));
        Assert.Equal(a.Id, branch.GetProperty("clientId").GetGuid());

        var user = await Post(a.Admin, "/api/v1/users", new
        {
            email = "new@alpha.test", name = "New", surname = "User", temporaryPassword = TestApp.Password, roles = new[] { "Viewer" }, clientId = b.Id,
        });
        Assert.Equal(a.Id, user.GetProperty("clientId").GetGuid());

        var bAdminId = (await Json(b.Admin, "/api/v1/auth/me")).GetProperty("id").GetString();
        var attack = await a.Admin.PostAsJsonAsync($"/api/v1/users/{bAdminId}/reset-password", new { temporaryPassword = TestApp.Password });
        Assert.Equal(HttpStatusCode.NotFound, attack.StatusCode);
    }

    [Fact]
    public async Task Company_administrator_cannot_use_platform_pages_or_give_platform_roles()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");

        Assert.Equal(HttpStatusCode.Forbidden, (await a.Admin.GetAsync("/api/v1/clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Admin.GetAsync("/api/v1/roles")).StatusCode);
        var response = await a.Admin.PostAsJsonAsync("/api/v1/users", new
        {
            email = "boss@alpha.test", name = "B", surname = "Boss", temporaryPassword = TestApp.Password, roles = new[] { "SuperAdmin" },
        });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var routes = (await Json(a.Admin, "/api/v1/auth/me")).GetProperty("menus").EnumerateArray()
            .SelectMany(s => s.GetProperty("modules").EnumerateArray()).SelectMany(m => m.GetProperty("items").EnumerateArray())
            .Select(i => i.GetProperty("route").GetString()).ToList();
        Assert.Contains("/users", routes);
        Assert.DoesNotContain("/companies", routes);
    }

    [Fact]
    public async Task Platform_permissions_cannot_be_given_to_a_company_role()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var role = await Post(platform, "/api/v1/roles", new { name = "Custom" });
        var catalogue = await Json(platform, "/api/v1/roles/catalogue");
        var clientsManage = catalogue.GetProperty("permissions").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "clients.manage").GetProperty("id").GetInt32();

        var response = await platform.PutAsJsonAsync($"/api/v1/roles/{role.GetProperty("id").GetString()}/access",
            new { permissionIds = new[] { clientsManage }, submoduleIds = Array.Empty<int>() });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Temporary_password_blocks_everything_until_changed()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var response = await platform.PostAsJsonAsync("/api/v1/clients", new
        {
            company = new { name = "Alpha" },
            administrator = new { email = "a@alpha.test", name = "A", surname = "A", temporaryPassword = TestApp.Password },
        });
        response.EnsureSuccessStatusCode();

        var client = app.CreateClient();
        TestApp.Use(client, await TestApp.LoginAsync(client, "a@alpha.test", TestApp.Password));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/branches")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Suspending_a_company_ends_its_sessions_at_once()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        Assert.Equal(HttpStatusCode.OK, (await a.Admin.GetAsync("/api/v1/branches")).StatusCode);

        (await platform.PutAsJsonAsync($"/api/v1/clients/{a.Id}/active", false)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await a.Admin.GetAsync("/api/v1/branches")).StatusCode);
        var login = await app.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new { email = a.Email, password = TestApp.NewPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task Reusing_a_refresh_token_ends_every_session()
    {
        await using var app = new TestApp();
        await app.StartAsync();
        var client = app.CreateClient();
        var first = await TestApp.LoginAsync(client, TestApp.AdminEmail, TestApp.NewPassword);
        var old = first.GetProperty("refreshToken").GetString();
        var second = await Post(client, "/api/v1/auth/refresh", new { refreshToken = old });

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = old })).StatusCode);
        var next = second.GetProperty("refreshToken").GetString();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = next })).StatusCode);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        await using var app = new TestApp();
        await app.StartAsync();
        var client = app.CreateClient();
        for (var i = 0; i < 5; i++)
            await client.PostAsJsonAsync("/api/v1/auth/login", new { email = TestApp.AdminEmail, password = "wrong-password" });

        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = TestApp.AdminEmail, password = TestApp.NewPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Database_context_refuses_to_write_another_companys_row()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Bravo");

        using var scope = app.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<PayrollDbContext>>();
        await using var db = new PayrollDbContext(options, new CompanyScope(a.Id));
        db.Branches.Add(new Branch { ClientId = b.Id, Code = "BAD", Name = "Bad" });

        var error = await Assert.ThrowsAsync<AppException>(() => db.SaveChangesAsync());
        Assert.Equal(403, error.Status);
    }

    private sealed record CompanyScope(Guid Company) : ICallerScope
    {
        public string? UserId => "test";
        public string? UserName => "test";
        public string? IpAddress => null;
        public Guid? ClientId => Company;
        public bool IsUnrestricted => false;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
    }
}
