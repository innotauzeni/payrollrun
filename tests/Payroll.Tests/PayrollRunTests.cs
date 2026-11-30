using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Payroll.Application.Engine;
using Payroll.Domain.Entities;

namespace Payroll.Tests;

public class PayrollRunTests
{
    [Fact]
    public void Net_pay_is_split_without_losing_a_cent()
    {
        var rules = new[] { new SplitRule<string>("rest", SplitType.Remainder, 0), new SplitRule<string>("third", SplitType.Percent, 33.33m), new SplitRule<string>("fixed", SplitType.Amount, 100) };
        var parts = NetPaySplit.Divide(755.16m, rules);
        Assert.Equal(new[] { ("fixed", 100m), ("third", 251.69m), ("rest", 403.47m) }, parts);
        Assert.Equal(new[] { ("fixed", 50m) }, NetPaySplit.Divide(50m, rules));
        Assert.Empty(NetPaySplit.Divide(0m, rules));
    }

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();
    private static string Status(JsonElement run) => run.GetProperty("run").GetProperty("status").GetString()!;

    internal sealed record World(TestApp App, HttpClient Platform, HttpClient Admin, HttpClient Officer, HttpClient Approver, JsonElement Periods, Guid Employee, Guid Overtime);

    internal static async Task<World> SetUpAsync(TestApp app, bool approveRules = true)
    {
        var platform = await app.StartAsync();
        var (_, admin, _) = await app.CompanyAsync(platform, "Alpha");
        if (approveRules)
        {
            var set = (await platform.GetFromJsonAsync<JsonElement>("/api/v1/tax-rules"))[0];
            await Ok(platform.PostAsync($"/api/v1/tax-rules/{Id(set)}/approve", null));
        }
        async Task<HttpClient> User(string email, string role)
        {
            await Ok(admin.PostAsJsonAsync("/api/v1/users", new { email, name = "U", surname = role, temporaryPassword = TestApp.Password, roles = new[] { role } }));
            return await app.SignInAndSetPasswordAsync(email);
        }
        var officer = await User("officer@alpha.test", "PayrollOfficer");
        var approver = await User("approver@alpha.test", "PayrollApprover");

        var group = Id(await Ok(admin.PostAsJsonAsync("/api/v1/setup/pay-groups", new { code = "M", name = "Monthly", frequency = "Monthly", isActive = true })));
        var periods = await Ok(admin.PostAsync($"/api/v1/setup/pay-groups/{group}/periods/2026", null));
        var bank = Id(await Ok(admin.PostAsJsonAsync("/api/v1/setup/lists/Banks", new { code = "CBZ", name = "CBZ Bank", isActive = true })));
        var codes = await admin.GetFromJsonAsync<JsonElement>("/api/v1/transaction-codes");
        var basic = Id(codes.EnumerateArray().Single(c => c.GetProperty("code").GetString() == "BASIC"));
        var overtime = Id(await Ok(admin.PostAsJsonAsync("/api/v1/transaction-codes", new { code = "OT", name = "Overtime", type = "Earning", method = "RateTimesUnits", taxable = true, isActive = true })));
        var bonus = Id(await Ok(admin.PostAsJsonAsync("/api/v1/transaction-codes", new { code = "BONUS", name = "Bonus", type = "Earning", method = "FixedAmount", taxable = true, taxTreatment = "Bonus", isActive = true })));

        var employee = Id(await Ok(admin.PostAsJsonAsync("/api/v1/employees", new { employeeNumber = "E1", firstName = "=Rudo", surname = "Dube", payGroupId = group, hireDate = "2026-01-01" })));
        await Ok(admin.PostAsJsonAsync($"/api/v1/employees/{employee}/items", new { transactionCodeId = basic, currency = "USD", amount = 1000, startDate = "2026-01-01" }));
        var ot = (await Ok(admin.PostAsJsonAsync($"/api/v1/employees/{employee}/items", new { transactionCodeId = overtime, currency = "USD", rate = 10, startDate = "2026-01-01" })))
            .EnumerateArray().Single(i => i.GetProperty("code").GetString() == "OT");
        // a bonus of 300 in January and again in February: together above the yearly exemption of 400
        await Ok(admin.PostAsJsonAsync($"/api/v1/employees/{employee}/items", new { transactionCodeId = bonus, currency = "USD", amount = 300, startDate = "2026-01-01", endDate = "2026-02-28" }));
        await Ok(admin.PutAsJsonAsync($"/api/v1/employees/{employee}/bank-accounts", new[]
        {
            new { method = "Bank", currency = "USD", bankId = bank, accountNumber = "00123456789", splitType = "Remainder", splitValue = 0 },
        }));
        return new World(app, platform, admin, officer, approver, periods, employee, Id(ot));
    }

    private static Task<HttpResponseMessage> Act(HttpClient c, Guid run, string action) => c.PostAsync($"/api/v1/payroll-runs/{run}/{action}", null);

    [Fact]
    public async Task A_run_is_prepared_approved_by_someone_else_paid_and_closed()
    {
        await using var app = new TestApp();
        var w = await SetUpAsync(app);
        var run = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0])))).GetProperty("run"));
        var url = $"/api/v1/payroll-runs/{run}";

        Assert.Equal(HttpStatusCode.Conflict, (await w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(w.Officer, run, "submit")).StatusCode);   // not calculated
        await Ok(w.Officer.PutAsJsonAsync($"{url}/units", new[] { new { recurringItemId = w.Overtime, units = 5 } }));
        var calculated = await Ok(Act(w.Officer, run, "calculate"));
        var slip = calculated.GetProperty("payslips")[0];
        var net = slip.GetProperty("totals")[0].GetProperty("netPay").GetDecimal();
        Assert.True(net > 0);
        Assert.Equal(1350m, slip.GetProperty("totals")[0].GetProperty("earnings").GetDecimal());

        // nothing leaves the system before approval
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.GetAsync($"{url}/payslips.pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Approver.GetAsync($"{url}/payments?currency=USD&method=Bank")).StatusCode);

        await Ok(Act(w.Officer, run, "submit"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(w.Officer, run, "approve")).StatusCode);      // no permission
        Assert.Equal(HttpStatusCode.Conflict, (await Act(w.Officer, run, "calculate")).StatusCode);     // not a draft
        Assert.Equal("Approved", Status(await Ok(Act(w.Approver, run, "approve"))));

        var pdf = await w.Officer.GetByteArrayAsync($"{url}/payslips.pdf");
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Officer.GetAsync($"{url}/payments?currency=USD&method=Bank")).StatusCode);
        var file = await w.Approver.GetStringAsync($"{url}/payments?currency=USD&method=Bank");
        Assert.Contains("00123456789", file);
        Assert.Contains($",USD,{net:0.00},SAL 2026-01", file);
        Assert.Contains("\"Dube, =Rudo\"", file);
        Assert.NotEmpty((await Ok(w.Approver.GetAsync($"{url}/report"))).GetProperty("byCode").EnumerateArray());
        Assert.Contains("E1", await w.Approver.GetStringAsync($"{url}/summary.csv"));

        Assert.Equal("Closed", Status(await Ok(Act(w.Approver, run, "close"))));
        foreach (var action in new[] { "reopen", "calculate", "submit" })
            Assert.Equal(HttpStatusCode.Conflict, (await Act(w.Admin, run, action)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Admin.DeleteAsync(url)).StatusCode);
        var periods = await w.Admin.GetFromJsonAsync<JsonElement>($"/api/v1/setup/pay-groups/{w.Periods[0].GetProperty("id").GetGuid()}/periods/2026");
        Assert.NotNull(periods.ToString());

        var dashboard = await w.Admin.GetFromJsonAsync<JsonElement>("/api/v1/dashboard");
        Assert.Equal(1, dashboard.GetProperty("employees").GetInt32());
    }

    [Fact]
    public async Task Preparer_cannot_approve_and_unapproved_rules_block_approval()
    {
        await using var app = new TestApp();
        var w = await SetUpAsync(app, approveRules: false);
        var run = Id((await Ok(w.Admin.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0])))).GetProperty("run"));
        await Ok(Act(w.Admin, run, "calculate"));
        await Ok(Act(w.Admin, run, "submit"));

        var self = await Act(w.Admin, run, "approve");
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        var unapproved = await Act(w.Approver, run, "approve");
        Assert.Equal(HttpStatusCode.BadRequest, unapproved.StatusCode);
        Assert.Contains("not approved", await unapproved.Content.ReadAsStringAsync());
        Assert.Equal("Draft", Status(await Ok(Act(w.Approver, run, "return"))));
    }

    [Fact]
    public async Task Periods_are_approved_in_order_and_the_bonus_limit_carries_across_them()
    {
        await using var app = new TestApp();
        var w = await SetUpAsync(app);
        async Task<Guid> Prepare(int period)
        {
            var id = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[period])))).GetProperty("run"));
            await Ok(Act(w.Officer, id, "calculate"));
            await Ok(Act(w.Officer, id, "submit"));
            return id;
        }
        var january = await Prepare(0);
        var february = await Prepare(1);
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(w.Approver, february, "approve")).StatusCode);
        await Ok(Act(w.Approver, january, "approve"));

        // recalculated after January is approved: only 100 of the bonus is still exempt
        await Ok(Act(w.Approver, february, "return"));
        var run = await Ok(Act(w.Officer, february, "calculate"));
        var slip = await Ok(w.Officer.GetAsync($"/api/v1/payroll-runs/{february}/payslips/{Id(run.GetProperty("payslips")[0])}"));
        Assert.Contains("100.00 of 300.00 is exempt", slip.GetProperty("trace").ToString());

        await Ok(Act(w.Officer, february, "submit"));
        await Ok(Act(w.Approver, february, "approve"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(w.Approver, january, "reopen")).StatusCode);
        Assert.Equal("Draft", Status(await Ok(Act(w.Approver, february, "reopen"))));
    }

    [Fact]
    public async Task Another_company_cannot_reach_a_run_and_viewers_see_no_payroll()
    {
        await using var app = new TestApp();
        var w = await SetUpAsync(app);
        var run = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0])))).GetProperty("run"));
        var other = await app.CompanyAsync(w.Platform, "Bravo");

        foreach (var url in new[] { "", "/units", "/report", "/summary.csv", "/payslips.pdf" })
            Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync($"/api/v1/payroll-runs/{run}{url}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[1]))).StatusCode);

        await Ok(w.Admin.PostAsJsonAsync("/api/v1/users", new { email = "v@alpha.test", name = "V", surname = "V", temporaryPassword = TestApp.Password, roles = new[] { "Viewer" } }));
        var viewer = await app.SignInAndSetPasswordAsync("v@alpha.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/v1/payroll-runs?year=2026")).StatusCode);
        var dashboard = await viewer.GetFromJsonAsync<JsonElement>("/api/v1/dashboard");
        Assert.False(dashboard.TryGetProperty("payByMonth", out var pay) && pay.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task General_settings_layer_company_over_platform_and_refuse_bad_colours()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Bravo");
        object Look(string? name, string? colour) => new { systemName = name, primaryColor = colour };

        await Ok(platform.PutAsJsonAsync("/api/v1/settings/general", Look("PayPlatform", "#111111")));
        await Ok(a.Admin.PutAsJsonAsync("/api/v1/settings/general", Look(null, "#AA0000")));

        var mine = await a.Admin.GetFromJsonAsync<JsonElement>("/api/v1/settings/appearance");
        Assert.Equal("PayPlatform", mine.GetProperty("systemName").GetString());
        Assert.Equal("#aa0000", mine.GetProperty("primaryColor").GetString());
        var theirs = await b.Admin.GetFromJsonAsync<JsonElement>("/api/v1/settings/appearance");
        Assert.Equal("#111111", theirs.GetProperty("primaryColor").GetString());

        var bad = await a.Admin.PutAsJsonAsync("/api/v1/settings/general", Look(null, "red;}body{display:none"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }
}
