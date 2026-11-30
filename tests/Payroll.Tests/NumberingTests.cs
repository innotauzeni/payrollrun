using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Payroll.Tests;

public class NumberingTests
{
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();
    private static string? Text(JsonElement e, string name) => e.GetProperty(name).GetString();

    [Fact]
    public async Task Records_are_numbered_in_order_and_payslips_keep_their_number()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var year = DateTime.UtcNow.Year;

        var first = await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0])));
        Assert.Equal($"PR-{year}-0001", Text(first.GetProperty("run"), "reference"));
        var run = Id(first.GetProperty("run"));

        var loan = new
        {
            employeeId = w.Employee, name = "Advance", currency = "USD", principal = 100, totalToRepay = 100, instalment = 50,
            issuedOn = "2026-01-01", firstDeduction = "2026-06-30", status = "Active",
        };
        Assert.Equal("LN-00001", Text(await Ok(w.Officer.PostAsJsonAsync("/api/v1/loans", loan)), "number"));
        Assert.Equal("LN-00002", Text(await Ok(w.Officer.PostAsJsonAsync("/api/v1/loans", loan)), "number"));
        // a loan that is refused uses no number
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Officer.PostAsJsonAsync("/api/v1/loans", loan with { instalment = 0 })).StatusCode);
        Assert.Equal("LN-00003", Text(await Ok(w.Officer.PostAsJsonAsync("/api/v1/loans", loan)), "number"));

        // a draft payslip has no number; approval gives one that survives reopening and recalculating
        var calculated = await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/calculate", null));
        Assert.Null(Text(calculated.GetProperty("payslips")[0], "number"));
        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/submit", null));
        var approved = await Ok(w.Approver.PostAsync($"/api/v1/payroll-runs/{run}/approve", null));
        Assert.Equal("PS-202601-00001", Text(approved.GetProperty("payslips")[0], "number"));
        await Ok(w.Approver.PostAsync($"/api/v1/payroll-runs/{run}/reopen", null));
        var again = await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/calculate", null));
        Assert.Equal("PS-202601-00001", Text(again.GetProperty("payslips")[0], "number"));
    }

    [Fact]
    public async Task Employee_numbers_are_issued_when_left_empty_and_numbering_can_be_changed()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var group = Id((await Ok(w.Admin.GetAsync("/api/v1/setup/pay-groups")))[0]);
        Task<HttpResponseMessage> Hire(string number) =>
            w.Admin.PostAsJsonAsync("/api/v1/employees", new { employeeNumber = number, firstName = "A", surname = "B", payGroupId = group, hireDate = "2026-01-01" });

        Assert.Equal("EMP-0001", Text((await Ok(Hire(""))).GetProperty("data"), "employeeNumber"));
        await Ok(Hire("EMP-0002"));   // typed by hand: stepped over
        Assert.Equal("EMP-0003", Text((await Ok(Hire(""))).GetProperty("data"), "employeeNumber"));

        async Task<JsonElement> Series(HttpClient c, string type) => (await Ok(c.GetAsync("/api/v1/numbering"))).EnumerateArray().Single(s => Text(s, "type") == type);
        Assert.Equal(4, (await Series(w.Admin, "EMPLOYEE")).GetProperty("nextNumber").GetInt64());
        object Change(string prefix, long next, bool automatic = true, bool yearly = false) => new { prefix, suffix = "", padding = 3, nextNumber = next, automatic, resetsYearly = yearly };
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PutAsJsonAsync("/api/v1/numbering/EMPLOYEE", Change("EMP-", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PutAsJsonAsync("/api/v1/numbering/EMPLOYEE", Change("=X", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PutAsJsonAsync("/api/v1/numbering/EMPLOYEE", Change("S", 1, yearly: true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Officer.PutAsJsonAsync("/api/v1/numbering/EMPLOYEE", Change("S", 1))).StatusCode);
        Assert.Equal($"S{DateTime.UtcNow:yy}/007", Text(await Ok(w.Admin.PutAsJsonAsync("/api/v1/numbering/EMPLOYEE", Change("S{YY}/", 7))), "preview"));
        Assert.Equal($"S{DateTime.UtcNow:yy}/007", Text((await Ok(Hire(""))).GetProperty("data"), "employeeNumber"));
        await Ok(w.Admin.PutAsJsonAsync("/api/v1/numbering/EMPLOYEE", Change("S{YY}/", 8, automatic: false)));
        Assert.Equal(HttpStatusCode.BadRequest, (await Hire("")).StatusCode);

        // each company counts for itself; the platform only has its invoices
        var other = await app.CompanyAsync(w.Platform, "Beta");
        Assert.Equal(1, (await Series(other.Admin, "EMPLOYEE")).GetProperty("nextNumber").GetInt64());
        var platform = (await Ok(w.Platform.GetAsync("/api/v1/numbering"))).EnumerateArray().ToList();
        Assert.Equal("INVOICE", Text(Assert.Single(platform), "type"));
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PutAsJsonAsync("/api/v1/numbering/INVOICE", Change("X", 1))).StatusCode);
    }
}
