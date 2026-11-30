using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Payroll.Application.Engine;
using Payroll.Domain.Entities;

namespace Payroll.Tests;

public class ReturnsAndLedgerTests
{
    [Fact]
    public void A_journal_balances_in_every_currency_and_splits_expense_by_cost_centre()
    {
        var accounts = new Dictionary<string, Accounts>
        {
            ["NETPAY"] = new(null, "2100"), ["BASIC"] = new("5000", null), ["PAYE"] = new(null, "2200"), ["NSSA-ER"] = new("5100", "2300"),
        };
        var journal = PayrollJournal.Build(new[]
        {
            new JournalSource("BASIC", CodeType.Earning, "USD", "OPS", 1000), new JournalSource("BASIC", CodeType.Earning, "USD", "FIN", 500),
            new JournalSource("PAYE", CodeType.Deduction, "USD", "OPS", 200), new JournalSource("NSSA-ER", CodeType.EmployerContribution, "USD", "OPS", 31.5m),
            new JournalSource("BASIC", CodeType.Earning, "ZWG", "OPS", 700), new JournalSource("CAR", CodeType.Benefit, "USD", "OPS", 90),
        }, accounts);

        Assert.Empty(journal.Missing);
        Assert.All(journal.Lines.GroupBy(l => l.Currency), g => Assert.Equal(g.Sum(l => l.Debit), g.Sum(l => l.Credit)));
        Assert.Equal(new[] { "FIN", "OPS" }, journal.Lines.Where(l => l.Account == "5000" && l.Currency == "USD").Select(l => l.CostCentre));
        Assert.Equal(1300m, journal.Lines.Single(l => l.Account == "2100" && l.Currency == "USD").Credit);
        Assert.DoesNotContain(journal.Lines, l => l.Description == "CAR");

        var incomplete = PayrollJournal.Build(new[] { new JournalSource("BASIC", CodeType.Earning, "USD", null, 1) }, new Dictionary<string, Accounts>());
        Assert.Equal(new[] { "BASIC: expense account", "NETPAY: account" }, incomplete.Missing);
    }

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Cell(JsonElement data, string field, string from = "rows")
    {
        var index = data.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("field").GetString()).ToList().IndexOf(field);
        var cells = from == "rows" ? data.GetProperty("rows")[0].GetProperty("cells") : data.GetProperty("totals");
        return cells[index].GetString()!;
    }

    [Fact]
    public async Task Returns_and_journals_come_from_approved_payroll_only()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var run = (await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", w.Periods[0].GetProperty("id").GetGuid()))).GetProperty("run").GetProperty("id").GetGuid();
        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/calculate", null));
        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/submit", null));
        const string paye = "/api/v1/returns/Paye?year=2026&month=1";

        var before = await w.Officer.GetFromJsonAsync<JsonElement>(paye);
        Assert.Empty(before.GetProperty("rows").EnumerateArray());
        Assert.Contains("not approved", before.GetProperty("warnings").ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Officer.GetAsync($"/api/v1/ledger/runs/{run}")).StatusCode);

        await Ok(w.Approver.PostAsync($"/api/v1/payroll-runs/{run}/approve", null));
        var slips = (await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/payroll-runs/{run}")).GetProperty("payslips")[0];
        var slip = await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/payroll-runs/{run}/payslips/{slips.GetProperty("id").GetGuid()}");
        decimal Line(string code) => slip.GetProperty("lines").EnumerateArray().Where(l => l.GetProperty("code").GetString() == code).Sum(l => l.GetProperty("amount").GetDecimal());

        var data = await w.Officer.GetFromJsonAsync<JsonElement>(paye);
        Assert.Equal(Line("PAYE").ToString("0.00"), Cell(data, "paye"));
        Assert.Equal((Line("PAYE") + Line("AIDS")).ToString("0.00"), Cell(data, "totalTax", "totals"));
        var nssa = await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/returns/Nssa?year=2026&month=1");
        Assert.Equal("700.00", Cell(nssa, "insurable"));
        var levies = await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/returns/Levies?year=2026&month=1");
        Assert.Equal("10.00", Cell(levies, "zimdef"));   // 1% of basic 1,000: the test bonus code is not marked for levies
        Assert.NotEmpty((await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/returns/Annual?year=2026")).GetProperty("rows").EnumerateArray());
        Assert.Empty((await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/returns/Paye?year=2026&month=2")).GetProperty("rows").EnumerateArray());

        var pdf = await w.Officer.GetByteArrayAsync("/api/v1/returns/certificates?year=2026");
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        // the company's own columns, including a blank one
        await Ok(w.Officer.PutAsJsonAsync("/api/v1/returns/Paye/columns", new[]
        {
            new { field = "employeeName", header = "NAME OF EMPLOYEE" }, new { field = "", header = "REMARKS" }, new { field = "paye", header = "TAX" },
        }));
        var csv = await w.Officer.GetStringAsync("/api/v1/returns/Paye/csv?year=2026&month=1");
        Assert.Contains("NAME OF EMPLOYEE,REMARKS,TAX", csv);
        Assert.Contains($",,{Line("PAYE"):0.00}", csv);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Approver.PutAsJsonAsync("/api/v1/returns/Paye/columns", Array.Empty<object>())).StatusCode);
        await Ok(w.Officer.PutAsJsonAsync("/api/v1/returns/Paye/columns", Array.Empty<object>()));

        // the journal needs every account before it can leave
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Officer.GetAsync($"/api/v1/ledger/runs/{run}/csv")).StatusCode);
        foreach (var m in (await w.Officer.GetFromJsonAsync<JsonElement>("/api/v1/ledger/mappings")).EnumerateArray())
            await Ok(w.Officer.PutAsJsonAsync($"/api/v1/ledger/mappings/{m.GetProperty("code").GetString()}", new { debitAccount = "5000", creditAccount = "2000" }));
        var journal = await w.Officer.GetFromJsonAsync<JsonElement>($"/api/v1/ledger/runs/{run}");
        Assert.Empty(journal.GetProperty("missing").EnumerateArray());
        var lines = journal.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(lines.Sum(l => l.GetProperty("debit").GetDecimal()), lines.Sum(l => l.GetProperty("credit").GetDecimal()));
        Assert.Contains("PAY-2026-01", await w.Officer.GetStringAsync($"/api/v1/ledger/runs/{run}/csv"));

        var other = await app.CompanyAsync(w.Platform, "Bravo");
        Assert.Empty((await other.Admin.GetFromJsonAsync<JsonElement>(paye)).GetProperty("rows").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync($"/api/v1/ledger/runs/{run}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.Admin.GetAsync("/api/v1/returns/certificates?year=2026")).StatusCode);
    }
}
