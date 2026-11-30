using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payroll.Application.Abstractions;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Tests;

public class SelfServiceTests
{
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static async Task<(HttpClient Client, Guid Employee)> StaffAsync(PayrollRunTests.World w, string number, Guid? existing = null)
    {
        var group = (await w.Admin.GetFromJsonAsync<JsonElement>("/api/v1/setup/pay-groups"))[0];
        var employee = existing ?? Id(await Ok(w.Admin.PostAsJsonAsync("/api/v1/employees",
            new { employeeNumber = number, firstName = number, surname = "Staff", payGroupId = Id(group), hireDate = "2026-01-01" })));
        var email = $"{number.ToLowerInvariant()}@alpha.test";
        await Ok(w.Officer.PostAsJsonAsync($"/api/v1/employees/{employee}/access", new { email, temporaryPassword = TestApp.Password }));
        return (await w.App.SignInAndSetPasswordAsync(email), employee);
    }

    [Fact]
    public async Task An_employee_sees_only_their_own_released_pay_and_no_office_pages()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var me = await StaffAsync(w, "E1", w.Employee);
        var other = await StaffAsync(w, "E2");

        var run = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0])))).GetProperty("run"));
        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/calculate", null));
        Assert.Empty((await me.Client.GetFromJsonAsync<JsonElement>("/api/v1/self/payslips")).EnumerateArray());   // a draft is not shown
        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/submit", null));
        await Ok(w.Approver.PostAsync($"/api/v1/payroll-runs/{run}/approve", null));

        var mine = (await me.Client.GetFromJsonAsync<JsonElement>("/api/v1/self/payslips"))[0];
        var slip = await me.Client.GetFromJsonAsync<JsonElement>($"/api/v1/self/payslips/{Id(mine)}");
        Assert.Equal("E1", slip.GetProperty("employeeNumber").GetString());
        Assert.Empty(slip.GetProperty("trace").EnumerateArray());
        Assert.Equal("%PDF", Encoding.ASCII.GetString(await me.Client.GetByteArrayAsync($"/api/v1/self/payslips/{Id(mine)}/pdf"), 0, 4));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(await me.Client.GetByteArrayAsync("/api/v1/self/tax-statement?year=2026"), 0, 4));
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync($"/api/v1/self/payslips/{Id(mine)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync($"/api/v1/self/payslips/{Id(mine)}/pdf")).StatusCode);

        foreach (var url in new[]
                 {
                     "employees", $"employees/{w.Employee}", $"employees/{w.Employee}/items", "payroll-runs?year=2026", $"payroll-runs/{run}", "loans", "leave",
                     "requests", "users", "dashboard", "returns/Paye?year=2026&month=1", "ledger/mappings", "setup/currencies", "audit", "pay-changes/employees",
                     $"employees/{w.Employee}/access", "settings/general", "branches",
                 })
            Assert.Equal(HttpStatusCode.Forbidden, (await me.Client.GetAsync("/api/v1/" + url)).StatusCode);

        // someone in the office without a linked record gets an explanation, not another person's data
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Admin.GetAsync("/api/v1/self")).StatusCode);
        var overview = await me.Client.GetFromJsonAsync<JsonElement>("/api/v1/self");
        Assert.Equal("E1", overview.GetProperty("employeeNumber").GetString());

        await Ok(w.Officer.DeleteAsync($"/api/v1/employees/{w.Employee}/access"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await me.Client.GetAsync("/api/v1/self")).StatusCode);
    }

    [Fact]
    public async Task A_manager_approves_team_leave_but_not_their_own()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var boss = await StaffAsync(w, "BOSS");
        var worker = await StaffAsync(w, "WORK");
        var stranger = await StaffAsync(w, "OTHER");
        await Ok(w.Officer.PutAsJsonAsync($"/api/v1/employees/{worker.Employee}/access/manager", boss.Employee));
        var annual = Id(await Ok(w.Officer.PostAsJsonAsync("/api/v1/leave/types", new { code = "ANNUAL", name = "Annual", daysPerYear = 24, isPaid = true, isActive = true })));
        object Leave(string day) => new { leaveTypeId = annual, startDate = day, endDate = day };

        var asked = (await Ok(worker.Client.PostAsJsonAsync("/api/v1/self/leave", Leave("2026-04-01")))).GetProperty("mine")[0];
        var own = (await Ok(boss.Client.PostAsJsonAsync("/api/v1/self/leave", Leave("2026-04-02")))).GetProperty("mine")[0];
        var team = (await boss.Client.GetFromJsonAsync<JsonElement>("/api/v1/self/leave")).GetProperty("team");
        Assert.Equal(Id(asked), Id(Assert.Single(team.EnumerateArray())));

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.PostAsJsonAsync($"/api/v1/self/team-leave/{Id(asked)}", true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await boss.Client.PostAsJsonAsync($"/api/v1/self/team-leave/{Id(own)}", true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await worker.Client.PostAsync($"/api/v1/self/leave/{Id(own)}/cancel", null)).StatusCode);
        await Ok(boss.Client.PostAsJsonAsync($"/api/v1/self/team-leave/{Id(asked)}", true));
        Assert.Equal("Approved", (await worker.Client.GetFromJsonAsync<JsonElement>("/api/v1/self/leave")).GetProperty("mine")[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await worker.Client.PostAsync($"/api/v1/self/leave/{Id(asked)}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task Requests_change_nothing_until_someone_else_approves_them()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var me = await StaffAsync(w, "E1", w.Employee);
        var bank = (await w.Admin.GetFromJsonAsync<JsonElement>("/api/v1/setup/lists/Banks"))[0];
        async Task<Guid> Ask(string kind, object details) =>
            Id((await Ok(me.Client.PostAsJsonAsync("/api/v1/self/requests", new { kind, details }))).EnumerateArray().First(r => r.GetProperty("kind").GetString() == kind));
        Task<HttpResponseMessage> Decide(HttpClient c, Guid id, object body) => c.PostAsJsonAsync($"/api/v1/requests/{id}/decide", body);

        var account = await Ask("BankAccount", new { method = "Bank", currency = "USD", bankId = Id(bank), accountNumber = "99887766" });
        var accounts = $"/api/v1/employees/{w.Employee}/bank-accounts";
        Assert.Equal("00123456789", (await w.Officer.GetFromJsonAsync<JsonElement>(accounts))[0].GetProperty("accountNumber").GetString());
        // the employee sees the number masked; it is stored encrypted
        Assert.Contains("•••766", (await me.Client.GetFromJsonAsync<JsonElement>("/api/v1/self/requests")).ToString().Replace("\\u2022", "•"));
        using (var scope = app.Services.CreateScope())
        {
            await using var db = new PayrollDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<PayrollDbContext>>(), new SystemCallerScope());
            Assert.DoesNotContain("99887766", (await db.EmployeeRequests.SingleAsync()).PayloadProtected);
        }
        await Ok(Decide(w.Officer, account, new { approve = true }));
        Assert.Equal("99887766", (await w.Officer.GetFromJsonAsync<JsonElement>(accounts))[0].GetProperty("accountNumber").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(w.Officer, account, new { approve = false })).StatusCode);

        var details = await Ask("PersonalDetails", new { phone = "0772000000" });
        await Ok(Decide(w.Admin, details, new { approve = true }));
        Assert.Equal("0772000000", (await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{w.Employee}")).GetProperty("data").GetProperty("phone").GetString());

        var loan = await Ask("Loan", new { amount = 200, currency = "USD", months = 2, reason = "Fees" });
        Assert.Equal(HttpStatusCode.BadRequest, (await Decide(w.Officer, loan, new { approve = true })).StatusCode);   // terms missing
        Assert.Empty((await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/loans")).EnumerateArray());
        await Ok(Decide(w.Officer, loan, new { approve = true, instalment = 100, firstDeduction = "2099-01-01" }));
        Assert.Equal(200m, (await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/loans"))[0].GetProperty("balance").GetDecimal());

        var run = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0])))).GetProperty("run"));
        var overtime = await Ask("Overtime", new { date = "2026-01-10", hours = 3, reason = "Stock count" });
        await Ok(Decide(w.Officer, overtime, new { approve = true, runId = run, recurringItemId = w.Overtime }));
        var second = await Ask("Overtime", new { date = "2026-01-11", hours = 2, reason = "Stock count" });
        await Ok(Decide(w.Officer, second, new { approve = true, runId = run, recurringItemId = w.Overtime }));
        Assert.Equal(5m, (await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/payroll-runs/{run}/units"))[0].GetProperty("units").GetDecimal());

        var withdrawn = await Ask("PersonalDetails", new { address = "New" });
        await Ok(me.Client.PostAsync($"/api/v1/self/requests/{withdrawn}/cancel", null));
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(w.Officer, withdrawn, new { approve = true })).StatusCode);

        var company = await app.CompanyAsync(w.Platform, "Bravo");
        Assert.Equal(HttpStatusCode.NotFound, (await Decide(company.Admin, details, new { approve = true })).StatusCode);
    }
}
