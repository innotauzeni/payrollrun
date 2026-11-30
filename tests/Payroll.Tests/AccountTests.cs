using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Payroll.Tests;

public class AccountTests
{
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static Task<HttpResponseMessage> SignIn(TestApp app, string identifier, string password) =>
        app.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new { identifier, password });

    [Fact]
    public async Task People_sign_in_with_a_username_or_an_email()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var me = await a.Admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        Assert.Equal(a.Email, me.GetProperty("userName").GetString());

        object Profile(string userName, string? password) => new { name = "Ada", surname = "Moyo", email = a.Email, userName, phone = "0771", currentPassword = password };
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PutAsJsonAsync("/api/v1/auth/profile", Profile("ada.moyo", "wrong"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PutAsJsonAsync("/api/v1/auth/profile", Profile("someone@else.test", TestApp.NewPassword))).StatusCode);
        var updated = await Ok(a.Admin.PutAsJsonAsync("/api/v1/auth/profile", Profile("ada.moyo", TestApp.NewPassword)));
        TestApp.Use(a.Admin, updated);
        Assert.Equal("ada.moyo", (await a.Admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/me")).GetProperty("userName").GetString());

        Assert.Equal(HttpStatusCode.OK, (await SignIn(app, "ADA.MOYO", TestApp.NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignIn(app, a.Email, TestApp.NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(app, "ada", TestApp.NewPassword)).StatusCode);

        // a username is unique across the platform
        var taken = await platform.PostAsJsonAsync("/api/v1/users", new { email = "x@alpha.test", name = "X", surname = "X", temporaryPassword = TestApp.Password, roles = new[] { "Viewer" }, clientId = a.Id, userName = "ada.moyo" });
        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
    }

    [Fact]
    public async Task An_administrator_changes_a_users_username_and_password_and_deletes_them()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Bravo");
        var created = await Ok(a.Admin.PostAsJsonAsync("/api/v1/users", new { email = "t@alpha.test", name = "T", surname = "N", userName = "tendai", temporaryPassword = TestApp.Password, roles = new[] { "Viewer" } }));
        var id = created.GetProperty("id").GetString();
        var session = await app.SignInAndSetPasswordAsync("t@alpha.test");

        await Ok(a.Admin.PutAsJsonAsync($"/api/v1/users/{id}", new { name = "T", surname = "N", roles = new[] { "Viewer" }, isActive = true, userName = "tendai.n", email = "t2@alpha.test" }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/v1/auth/me")).StatusCode);   // their session ended
        Assert.Equal(HttpStatusCode.OK, (await SignIn(app, "tendai.n", TestApp.NewPassword)).StatusCode);

        await Ok(a.Admin.PostAsJsonAsync($"/api/v1/users/{id}/reset-password", new { temporaryPassword = "Another0!Password", mustChange = false }));
        var signedIn = await Ok(SignIn(app, "tendai.n", "Another0!Password"));
        Assert.False(signedIn.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());

        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.DeleteAsync($"/api/v1/users/{id}")).StatusCode);
        var me = (await a.Admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/me")).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.DeleteAsync($"/api/v1/users/{me}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await platform.DeleteAsync($"/api/v1/users/{me}")).StatusCode);   // the only administrator
        await Ok(a.Admin.DeleteAsync($"/api/v1/users/{id}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(app, "tendai.n", "Another0!Password")).StatusCode);
    }

    [Fact]
    public async Task Only_records_nothing_depends_on_can_be_deleted()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Bravo");
        var c = a.Admin;
        var group = Id(await Ok(c.PostAsJsonAsync("/api/v1/setup/pay-groups", new { code = "M", name = "Monthly", frequency = "Monthly", isActive = true })));
        await Ok(c.PostAsync($"/api/v1/setup/pay-groups/{group}/periods/2026", null));
        var department = Id(await Ok(c.PostAsJsonAsync("/api/v1/setup/lists/Departments", new { code = "OPS", name = "Ops", isActive = true })));
        var branch = Id(await Ok(c.PostAsJsonAsync("/api/v1/branches", new { code = "HQ", name = "HQ", isActive = true })));
        var employee = Id(await Ok(c.PostAsJsonAsync("/api/v1/employees", new { employeeNumber = "E1", firstName = "A", surname = "B", payGroupId = group, departmentId = department, branchId = branch, hireDate = "2026-01-01" })));
        var basic = Id((await c.GetFromJsonAsync<JsonElement>("/api/v1/transaction-codes")).EnumerateArray().Single());
        await Ok(c.PostAsJsonAsync($"/api/v1/employees/{employee}/items", new { transactionCodeId = basic, currency = "USD", amount = 500, startDate = "2026-01-01" }));
        var usd = Id((await c.GetFromJsonAsync<JsonElement>("/api/v1/setup/currencies"))[0]);

        var inUse = new[] { $"setup/pay-groups/{group}", $"setup/lists/Departments/{department}", $"branches/{branch}", $"transaction-codes/{basic}", $"setup/currencies/{usd}", $"clients/{a.Id}" };
        foreach (var url in inUse.Take(5)) Assert.Equal(HttpStatusCode.Conflict, (await c.DeleteAsync("/api/v1/" + url)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await platform.DeleteAsync($"/api/v1/clients/{a.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.DeleteAsync($"/api/v1/clients/{b.Id}")).StatusCode);

        // another company cannot delete them
        foreach (var url in new[] { $"employees/{employee}", $"setup/lists/Departments/{department}", $"branches/{branch}", $"setup/pay-groups/{group}" })
            Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.DeleteAsync("/api/v1/" + url)).StatusCode);

        await Ok(c.DeleteAsync($"/api/v1/employees/{employee}"));
        foreach (var url in new[] { $"setup/pay-groups/{group}", $"setup/lists/Departments/{department}", $"branches/{branch}" })
            await Ok(c.DeleteAsync("/api/v1/" + url));

        // an empty company goes, with its users
        await Ok(platform.DeleteAsync($"/api/v1/clients/{b.Id}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(app, b.Email, TestApp.NewPassword)).StatusCode);
        Assert.Single((await platform.GetFromJsonAsync<JsonElement>("/api/v1/clients")).EnumerateArray());
    }
}
