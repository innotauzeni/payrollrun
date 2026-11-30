using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Payroll.Application.Engine;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Services;

namespace Payroll.Tests;

public class CalculatorTests
{
    private static readonly StatutoryRules Rules = ZimbabweRules.Rules();
    private static readonly DateOnly Start = new(2026, 6, 1), End = new(2026, 6, 30);

    /// <summary>The worked examples printed on ZIMRA's 2025 tables.</summary>
    [Theory]
    [InlineData("USD", PayFrequency.Daily, 9, 1.14)]
    [InlineData("USD", PayFrequency.Weekly, 65, 8.38)]
    [InlineData("USD", PayFrequency.Fortnightly, 420, 88.85)]
    [InlineData("USD", PayFrequency.Monthly, 1800, 455.00)]
    [InlineData("ZWG", PayFrequency.Daily, 100, 1.59)]
    [InlineData("ZWG", PayFrequency.Weekly, 2000, 273.85)]
    [InlineData("ZWG", PayFrequency.Fortnightly, 20000, 4901.54)]
    [InlineData("ZWG", PayFrequency.Monthly, 18000, 3520.00)]
    public void Matches_the_ZIMRA_worked_examples(string currency, PayFrequency frequency, double income, double expected)
    {
        var table = Rules.TaxTables.Single(t => t.Currency == currency && t.Frequency == frequency);
        Assert.Equal((decimal)expected, PayCalculator.TableTax(table, (decimal)income));
    }

    [Fact]
    public void The_loaded_tables_are_consistent() => Assert.Empty(Rules.Problems());

    [Theory]
    [InlineData(100, 0)]
    [InlineData(100.01, 0)]
    [InlineData(300, 40)]
    [InlineData(300.01, 40)]
    [InlineData(1000, 215)]
    [InlineData(2000, 515)]
    [InlineData(3000, 865)]
    [InlineData(5000, 1665)]
    public void Band_edges_of_the_monthly_USD_table(double income, double expected) =>
        Assert.Equal((decimal)expected, PayCalculator.TableTax(Rules.TaxTables.Single(t => t.Currency == "USD" && t.Frequency == PayFrequency.Monthly), (decimal)income));

    private static PayItem Basic(decimal amount, string currency = "USD", DateOnly? start = null, DateOnly? end = null) =>
        new("BASIC", "Basic salary", CodeType.Earning, CalcMethod.FixedAmount, TaxTreatment.Normal, currency, amount, null, null,
            start ?? new DateOnly(2026, 1, 1), end, true, true, true, true);

    private static PayItem Fixed(string code, CodeType type, decimal amount, TaxTreatment treatment = TaxTreatment.Normal, bool taxable = false) =>
        new(code, code, type, CalcMethod.FixedAmount, treatment, "USD", amount, null, null, new DateOnly(2026, 1, 1), null, taxable, false, false, false);

    private static PayInput Input(IEnumerable<PayItem> items, PayEmployee? employee = null) =>
        new(Rules, PayFrequency.Monthly, Start, End, employee ?? new PayEmployee(new DateOnly(1990, 1, 1), false, false, new DateOnly(2020, 1, 1), null),
            items.ToList(), new Dictionary<string, decimal> { ["USD"] = 1, ["ZWG"] = 26m });

    private static decimal Line(PayResult r, string code, string currency = "USD") => r.Lines.Where(l => l.Code == code && l.Currency == currency).Sum(l => l.Amount);

    [Fact]
    public void A_whole_month_in_US_dollars()
    {
        var r = PayCalculator.Calculate(Input(new[] { Basic(1000) }));

        Assert.Equal(31.50m, Line(r, "NSSA"));          // 4.5% of the 700 ceiling
        Assert.Equal(31.50m, Line(r, "NSSA-ER"));
        Assert.Equal(968.50m, r.Totals.Single().TaxableIncome);
        Assert.Equal(207.13m, Line(r, "PAYE"));          // 968.50 × 25% − 35 = 207.125
        Assert.Equal(6.21m, Line(r, "AIDS"));
        Assert.Equal(755.16m, r.Totals.Single().NetPay);
        Assert.Equal(10m, Line(r, "ZIMDEF"));
        Assert.Equal(5m, Line(r, "SDL"));
        Assert.Contains(r.Trace, t => t.Contains("968.50 × 25% − 35.00 = 207.13"));
    }

    [Fact]
    public void A_month_in_ZiG_uses_the_ZiG_table_and_converts_the_ceiling()
    {
        var r = PayCalculator.Calculate(Input(new[] { Basic(26000, "ZWG") }));

        Assert.Equal(819m, Line(r, "NSSA", "ZWG"));      // ceiling 700 × 26 = 18,200; 4.5%
        Assert.Equal(5315.25m, Line(r, "PAYE", "ZWG"));  // 25,181 × 25% − 980
        Assert.Equal(159.46m, Line(r, "AIDS", "ZWG"));
    }

    [Fact]
    public void Mixed_pay_is_taxed_once_on_the_US_dollar_table_and_split()
    {
        // 500 USD + 13,000 ZWG (500 USD at 26)
        var r = PayCalculator.Calculate(Input(new[] { Basic(500), Basic(13000, "ZWG") }));

        // insurable 700 of 1,000: 350 USD and 9,100 ZWG
        Assert.Equal(15.75m, Line(r, "NSSA"));
        Assert.Equal(409.50m, Line(r, "NSSA", "ZWG"));
        // taxable 484.25 USD each side = 968.50; tax 207.13 split in half
        Assert.Equal(103.57m, Line(r, "PAYE"));
        Assert.Equal(2692.69m, Line(r, "PAYE", "ZWG"));  // 103.565 × 26
        Assert.Equal(3.11m, Line(r, "AIDS"));
        Assert.Equal(80.73m, Line(r, "AIDS", "ZWG"));
    }

    [Fact]
    public void Credits_reduce_tax_before_the_levy_and_never_below_zero()
    {
        var older = new PayEmployee(new DateOnly(1960, 1, 1), false, true, new DateOnly(2020, 1, 1), null);
        var r = PayCalculator.Calculate(Input(new[] { Basic(1000), Fixed("MEDAID", CodeType.Deduction, 40, TaxTreatment.MedicalContribution) }, older));
        // 207.13 − 75 elderly − 75 disabled − 20 medical = 37.13
        Assert.Equal(37.13m, Line(r, "PAYE"));
        Assert.Equal(1.11m, Line(r, "AIDS"));

        var small = PayCalculator.Calculate(Input(new[] { Basic(200) }, older));
        Assert.Equal(0m, Line(small, "PAYE"));
        Assert.Equal(0m, Line(small, "AIDS"));
    }

    [Fact]
    public void Bonus_is_exempt_up_to_the_limit_and_pension_reduces_taxable_income()
    {
        var items = new[]
        {
            Basic(1000), Fixed("BONUS", CodeType.Earning, 1000, TaxTreatment.Bonus, taxable: true),
            Fixed("PENSION", CodeType.Deduction, 100, TaxTreatment.PensionContribution),
        };
        var r = PayCalculator.Calculate(Input(items));
        // 2,000 − 400 exempt − 100 pension − 31.50 NSSA
        Assert.Equal(1468.50m, r.Totals.Single().TaxableIncome);
        Assert.Equal(355.55m, Line(r, "PAYE"));
        Assert.Contains(r.Warnings, w => w.Contains("pension"));

        var used = PayCalculator.Calculate(Input(items) with { BonusExemptUsed = 400 });
        Assert.Equal(1868.50m, used.Totals.Single().TaxableIncome);
    }

    [Fact]
    public void Pay_is_prorated_by_days_and_a_salary_change_splits_the_month()
    {
        var joined = new PayEmployee(null, false, false, new DateOnly(2026, 6, 16), null);
        Assert.Equal(500m, Line(PayCalculator.Calculate(Input(new[] { Basic(1000) }, joined)), "BASIC"));

        var changed = new[] { Basic(900, end: new DateOnly(2026, 6, 10)), Basic(1200, start: new DateOnly(2026, 6, 11)) };
        Assert.Equal(1100m, Line(PayCalculator.Calculate(Input(changed)), "BASIC"));   // 900×10/30 + 1200×20/30
    }

    [Fact]
    public void Percentages_units_benefits_and_exemption_from_levies()
    {
        var items = new[]
        {
            Basic(1000),
            new PayItem("HOUSE", "Housing", CodeType.Earning, CalcMethod.PercentOfBasic, TaxTreatment.Normal, "USD", null, 10, null, new DateOnly(2026, 1, 1), null, true, false, false, true),
            new PayItem("OT", "Overtime", CodeType.Earning, CalcMethod.RateTimesUnits, TaxTreatment.Normal, "USD", null, 7.5m, 8, new DateOnly(2026, 1, 1), null, true, false, false, false),
            Fixed("CAR", CodeType.Benefit, 200, taxable: true),
        };
        var r = PayCalculator.Calculate(Input(items) with { ChargeZimdef = false, ApwcsPercent = 2 });

        Assert.Equal(100m, Line(r, "HOUSE"));
        Assert.Equal(60m, Line(r, "OT"));
        var total = r.Totals.Single();
        Assert.Equal(1160m, total.Earnings);
        Assert.Equal(200m, total.Benefits);
        Assert.Equal(1328.50m, total.TaxableIncome);
        Assert.Equal(total.Earnings - total.Deductions, total.NetPay);
        Assert.Equal(14m, Line(r, "APWCS"));
        Assert.Equal(0m, Line(r, "ZIMDEF"));
    }

    [Fact]
    public void Missing_rates_and_periods_outside_employment_are_refused()
    {
        var noRate = Input(new[] { Basic(500), Basic(13000, "ZWG") }) with { Rates = new Dictionary<string, decimal>() };
        Assert.Throws<PayCalculationException>(() => PayCalculator.Calculate(noRate));
        var gone = new PayEmployee(null, false, false, new DateOnly(2020, 1, 1), new DateOnly(2026, 5, 31));
        Assert.Throws<PayCalculationException>(() => PayCalculator.Calculate(Input(new[] { Basic(500) }, gone)));
    }

    // ---- through the API ---------------------------------------------------------------------------------------
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Preview_warns_until_the_rules_are_approved_and_approved_rules_are_frozen()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var c = a.Admin;
        Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

        var group = Id(await Ok(c.PostAsJsonAsync("/api/v1/setup/pay-groups", new { code = "M", name = "Monthly", frequency = "Monthly", isActive = true })));
        var periods = await Ok(c.PostAsync($"/api/v1/setup/pay-groups/{group}/periods/2026", null));
        var june = Id(periods[5]);
        var employee = Id(await Ok(c.PostAsJsonAsync("/api/v1/employees", new { employeeNumber = "E1", firstName = "A", surname = "B", payGroupId = group, hireDate = "2026-01-01" })));
        var basic = Id((await c.GetFromJsonAsync<JsonElement>("/api/v1/transaction-codes")).EnumerateArray().Single(x => x.GetProperty("code").GetString() == "BASIC"));
        await Ok(c.PostAsJsonAsync($"/api/v1/employees/{employee}/items", new { transactionCodeId = basic, currency = "USD", amount = 1000, startDate = "2026-01-01" }));
        var url = $"/api/v1/employees/{employee}/calculate";

        var preview = await Ok(c.PostAsJsonAsync(url, new { payPeriodId = june }));
        Assert.False(preview.GetProperty("rulesApproved").GetBoolean());
        Assert.Equal(755.16m, preview.GetProperty("result").GetProperty("totals")[0].GetProperty("netPay").GetDecimal());
        Assert.Contains("not approved", preview.GetProperty("result").GetProperty("warnings").ToString());
        Assert.Contains("start in 2025", preview.GetProperty("result").GetProperty("warnings").ToString());

        var set = (await c.GetFromJsonAsync<JsonElement>("/api/v1/tax-rules"))[0];
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/api/v1/tax-rules/{Id(set)}/approve", null)).StatusCode);
        await Ok(platform.PostAsync($"/api/v1/tax-rules/{Id(set)}/approve", null));
        Assert.True((await Ok(c.PostAsJsonAsync(url, new { payPeriodId = june }))).GetProperty("rulesApproved").GetBoolean());

        var body = new { name = "Changed", effectiveFrom = "2025-01-01", source = "x", rules = set.GetProperty("rules") };
        Assert.Equal(HttpStatusCode.BadRequest, (await platform.PutAsJsonAsync($"/api/v1/tax-rules/{Id(set)}", body)).StatusCode);

        // a newer draft is announced but not used
        await Ok(platform.PostAsJsonAsync("/api/v1/tax-rules", new { name = "Draft", effectiveFrom = "2026-01-01", source = "x", rules = set.GetProperty("rules") }));
        var after = await Ok(c.PostAsJsonAsync(url, new { payPeriodId = june }));
        Assert.True(after.GetProperty("rulesApproved").GetBoolean());
        Assert.Contains("Newer tax rules", after.GetProperty("result").GetProperty("warnings").ToString());

        var broken = new { name = "Bad", effectiveFrom = "2027-01-01", source = "x", rules = new { baseCurrency = "USD", taxTables = Array.Empty<object>() } };
        Assert.Equal(HttpStatusCode.BadRequest, (await platform.PostAsJsonAsync("/api/v1/tax-rules", broken)).StatusCode);

        var b = await app.CompanyAsync(platform, "Bravo");
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.PostAsJsonAsync(url, new { payPeriodId = june })).StatusCode);
    }
}
