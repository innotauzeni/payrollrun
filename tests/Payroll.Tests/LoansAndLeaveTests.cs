using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Payroll.Application.Engine;

namespace Payroll.Tests;

public class LoansAndLeaveTests
{
    [Theory]
    [InlineData("2026-01-01", "2026-01-30", 0)]
    [InlineData("2026-01-01", "2026-01-31", 1)]
    [InlineData("2026-01-15", "2026-02-14", 1)]
    [InlineData("2026-01-31", "2026-02-28", 1)]
    [InlineData("2026-01-01", "2026-12-31", 12)]
    public void Completed_months(string from, string to, int expected) =>
        Assert.Equal(expected, WorkingDays.CompletedMonths(DateOnly.Parse(from), DateOnly.Parse(to)));

    [Fact]
    public void Weekends_and_holidays_are_not_working_days() =>
        Assert.Equal(4, WorkingDays.Count(new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 11), new HashSet<DateOnly> { new(2026, 1, 6) }));

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static async Task<Guid> RunAsync(PayrollRunTests.World w, int period)
    {
        var run = (await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[period])))).GetProperty("run");
        return Id(run);
    }

    private static Task<JsonElement> Do(HttpClient c, Guid run, string action) => Ok(c.PostAsync($"/api/v1/payroll-runs/{run}/{action}", null));

    private static async Task<List<JsonElement>> LinesAsync(PayrollRunTests.World w, Guid run)
    {
        var calculated = await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/payroll-runs/{run}");
        var slip = await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/payroll-runs/{run}/payslips/{Id(calculated.GetProperty("payslips")[0])}");
        return slip.GetProperty("lines").EnumerateArray().ToList();
    }

    private static decimal Amount(List<JsonElement> lines, string code) =>
        lines.Where(l => l.GetProperty("code").GetString() == code).Sum(l => l.GetProperty("amount").GetDecimal());

    private static object Loan(Guid employee, decimal total = 250, decimal instalment = 100) => new
    {
        employeeId = employee, name = "School fees", currency = "USD", principal = total, totalToRepay = total, instalment, issuedOn = "2026-01-02",
        firstDeduction = "2026-01-31", status = "Active",
    };

    [Fact]
    public async Task A_loan_is_deducted_until_repaid_and_the_balance_follows_approved_pay()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var loan = Id(await Ok(w.Officer.PostAsJsonAsync("/api/v1/loans", Loan(w.Employee))));
        async Task<decimal> Balance() => (await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/loans"))[0].GetProperty("balance").GetDecimal();

        var january = await RunAsync(w, 0);
        await Do(w.Officer, january, "calculate");
        Assert.Equal(100m, Amount(await LinesAsync(w, january), "LOAN"));
        Assert.Equal(250m, await Balance());        // nothing is repaid until approval
        await Do(w.Officer, january, "calculate");   // recalculating does not deduct twice
        Assert.Equal(100m, Amount(await LinesAsync(w, january), "LOAN"));
        await Do(w.Officer, january, "submit");
        await Do(w.Approver, january, "approve");
        Assert.Equal(150m, await Balance());

        await Ok(w.Officer.PostAsJsonAsync($"/api/v1/loans/{loan}/payments", new { paidOn = "2026-02-01", amount = 90 }));
        var february = await RunAsync(w, 1);
        await Do(w.Officer, february, "calculate");
        Assert.Equal(60m, Amount(await LinesAsync(w, february), "LOAN"));   // only what is left
        await Do(w.Officer, february, "submit");

        // a payment after the calculation makes the run out of date
        await Ok(w.Officer.PostAsJsonAsync($"/api/v1/loans/{loan}/payments", new { paidOn = "2026-02-02", amount = 20 }));
        Assert.Equal(HttpStatusCode.Conflict, (await w.Approver.PostAsync($"/api/v1/payroll-runs/{february}/approve", null)).StatusCode);
        await Do(w.Approver, february, "return");
        await Do(w.Officer, february, "calculate");
        await Do(w.Officer, february, "submit");
        await Do(w.Approver, february, "approve");
        Assert.Equal(0m, await Balance());
        var statement = await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/loans/{loan}/statement");
        Assert.Equal(5, statement.GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await w.Officer.DeleteAsync($"/api/v1/loans/{loan}")).StatusCode);
    }

    [Fact]
    public async Task A_run_calculated_before_an_earlier_approval_must_be_calculated_again()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var january = await RunAsync(w, 0);
        var february = await RunAsync(w, 1);
        foreach (var run in new[] { january, february })
        {
            await Do(w.Officer, run, "calculate");
            await Do(w.Officer, run, "submit");
        }
        await Do(w.Approver, january, "approve");

        var stale = await w.Approver.PostAsync($"/api/v1/payroll-runs/{february}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        await Do(w.Approver, february, "return");
        await Do(w.Officer, february, "calculate");
        await Do(w.Officer, february, "submit");
        await Do(w.Approver, february, "approve");
    }

    [Fact]
    public async Task Leave_is_earned_approved_within_the_balance_and_unpaid_leave_reduces_pay()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var c = w.Officer;
        var annual = Id(await Ok(c.PostAsJsonAsync("/api/v1/leave/types", new { code = "ANNUAL", name = "Annual leave", daysPerYear = 24, isPaid = true, isActive = true })));
        var unpaid = Id(await Ok(c.PostAsJsonAsync("/api/v1/leave/types", new { code = "UNPAID", name = "Unpaid leave", daysPerYear = 0, isPaid = false, isActive = true })));
        await Ok(c.PostAsJsonAsync("/api/v1/leave/holidays", new { date = "2026-01-06", name = "Holiday" }));
        object Leave(Guid type, string from, string to) => new { employeeId = w.Employee, leaveTypeId = type, startDate = from, endDate = to };

        // hired 1 January: four days earned by the end of February
        var balances = await c.GetFromJsonAsync<JsonElement>("/api/v1/leave/balances?asAt=2026-02-28");
        Assert.Equal(4m, balances.EnumerateArray().Single(b => b.GetProperty("leaveTypeId").GetGuid() == annual).GetProperty("balance").GetDecimal());

        var tooMuch = Id(await Ok(c.PostAsJsonAsync("/api/v1/leave", Leave(annual, "2026-03-02", "2026-03-10"))));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/api/v1/leave/{tooMuch}/status/Approved", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/v1/leave", Leave(annual, "2026-03-10", "2026-03-11"))).StatusCode);

        // 5 to 9 January less the holiday: 4 of the 21 working days
        var away = await Ok(c.PostAsJsonAsync("/api/v1/leave", Leave(unpaid, "2026-01-05", "2026-01-09")));
        Assert.Equal(4m, away.GetProperty("days").GetDecimal());
        await Ok(c.PostAsync($"/api/v1/leave/{Id(away)}/status/Approved", null));
        var january = await RunAsync(w, 0);
        await Do(c, january, "calculate");
        var lines = await LinesAsync(w, january);
        Assert.Equal(-190.48m, Amount(lines, "UNPAID"));   // 1,000 × 4 / 21
        Assert.Equal(1000m, Amount(lines, "BASIC"));
        Assert.Equal(31.50m, Amount(lines, "NSSA"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await ViewerAsync(w)).PostAsJsonAsync("/api/v1/leave", Leave(annual, "2026-04-01", "2026-04-01"))).StatusCode);
    }

    private static async Task<HttpClient> ViewerAsync(PayrollRunTests.World w)
    {
        await Ok(w.Admin.PostAsJsonAsync("/api/v1/users", new { email = "v@alpha.test", name = "V", surname = "V", temporaryPassword = TestApp.Password, roles = new[] { "Viewer" } }));
        return await w.App.SignInAndSetPasswordAsync("v@alpha.test");
    }

    [Fact]
    public async Task One_off_pay_increase_with_backpay_final_pay_and_gross_up()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var c = w.Officer;
        var january = await RunAsync(w, 0);
        await Do(c, january, "calculate");
        await Do(c, january, "submit");
        await Do(w.Approver, january, "approve");
        var february = await RunAsync(w, 1);

        // 10% from 1 January: 100 a month, one month already paid
        var increase = new { employeeId = w.Employee, currency = "USD", mode = "Percent", value = 10, effectiveDate = "2026-01-01", runId = february };
        var preview = await Ok(c.PostAsJsonAsync("/api/v1/pay-changes/increase/preview", increase));
        Assert.Equal(1100m, preview[0].GetProperty("newAmount").GetDecimal());
        Assert.Equal(100m, preview[0].GetProperty("backpay").GetDecimal());
        await Ok(c.PostAsJsonAsync("/api/v1/pay-changes/increase", increase));

        var codes = await c.GetFromJsonAsync<JsonElement>("/api/v1/transaction-codes");
        var bonus = Id(codes.EnumerateArray().Single(x => x.GetProperty("code").GetString() == "BONUS"));
        await Ok(c.PostAsJsonAsync($"/api/v1/payroll-runs/{february}/one-offs", new { employeeId = w.Employee, transactionCodeId = bonus, currency = "USD", amount = 50 }));
        await Do(c, february, "calculate");
        var lines = await LinesAsync(w, february);
        Assert.Equal(1100m, Amount(lines, "BASIC"));
        Assert.Equal(100m, Amount(lines, "BACKPAY"));
        Assert.Equal(350m, Amount(lines, "BONUS"));   // 300 recurring and 50 one-off

        // leaving at the end of February with 4 days of leave and a loan
        var annual = Id(await Ok(c.PostAsJsonAsync("/api/v1/leave/types", new { code = "ANNUAL", name = "Annual leave", daysPerYear = 24, isPaid = true, isActive = true })));
        await Ok(c.PostAsJsonAsync("/api/v1/loans", Loan(w.Employee, 300, 50)));
        var figures = await c.GetFromJsonAsync<JsonElement>($"/api/v1/pay-changes/{w.Employee}/final-pay?date=2026-02-28");
        Assert.Equal(4m, figures.GetProperty("leave")[0].GetProperty("days").GetDecimal());
        var end = new { date = "2026-02-28", reason = "Resigned", runId = february, leaveTypeId = annual, encashDays = 4, settleLoans = true };
        await Ok(c.PostAsJsonAsync($"/api/v1/pay-changes/{w.Employee}/end-employment", end));
        await Do(c, february, "calculate");
        lines = await LinesAsync(w, february);
        Assert.Equal(220m, Amount(lines, "LEAVEPAY"));   // 1,100 × 4 / 20 working days
        Assert.Equal(300m, Amount(lines, "LOAN"));
        Assert.Equal(0m, (await c.GetFromJsonAsync<JsonElement>("/api/v1/leave/balances?asAt=2026-02-28&employeeId=" + w.Employee))[0].GetProperty("balance").GetDecimal());

        // gross-up: the basic found gives the wanted net to within a few cents
        var grossUp = await Ok(c.PostAsJsonAsync($"/api/v1/pay-changes/{w.Employee}/gross-up", new { payPeriodId = Id(w.Periods[1]), currency = "USD", targetNet = 1500 }));
        Assert.InRange(grossUp.GetProperty("net").GetDecimal(), 1500m, 1500.05m);

        var other = await app.CompanyAsync(w.Platform, "Bravo");
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PostAsJsonAsync($"/api/v1/pay-changes/{w.Employee}/end-employment", end)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync($"/api/v1/payroll-runs/{february}/one-offs")).StatusCode);
        Assert.Empty((await other.Admin.GetFromJsonAsync<JsonElement>("/api/v1/loans")).EnumerateArray());
    }
}
