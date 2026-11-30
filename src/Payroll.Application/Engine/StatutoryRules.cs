using Payroll.Domain.Entities;

namespace Payroll.Application.Engine;

/// <summary>One band of a ZIMRA table: income up to Upper (null = no limit) is taxed at income × Rate% − Deduct.</summary>
public sealed record TaxBand(decimal? Upper, decimal Rate, decimal Deduct);
public sealed record TaxTable(string Currency, PayFrequency Frequency, IReadOnlyList<TaxBand> Bands);

/// <summary>Money amounts here are in BaseCurrency unless a tax table says otherwise.</summary>
public sealed record StatutoryRules
{
    public string BaseCurrency { get; init; } = "USD";
    public IReadOnlyList<TaxTable> TaxTables { get; init; } = Array.Empty<TaxTable>();
    /// <summary>Set when all pay, in any currency, is taxed on this one currency's table.</summary>
    public string? SingleTableCurrency { get; init; }
    public decimal AidsLevyPercent { get; init; }

    public int ElderlyAge { get; init; }
    public decimal ElderlyCreditAnnual { get; init; }
    public decimal BlindCreditAnnual { get; init; }
    public decimal DisabledCreditAnnual { get; init; }
    public decimal MedicalCreditPercent { get; init; }

    public decimal BonusExemptAnnual { get; init; }
    /// <summary>The most pension contributions deductible in a year; null = no limit applied.</summary>
    public decimal? PensionCapAnnual { get; init; }

    public decimal NssaEmployeePercent { get; init; }
    public decimal NssaEmployerPercent { get; init; }
    public decimal NssaCeilingMonthly { get; init; }
    public bool NssaDeductible { get; init; }

    public decimal ZimdefPercent { get; init; }
    public decimal StandardsLevyPercent { get; init; }

    /// <summary>Problems that make the figures unusable; empty when they are consistent.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(BaseCurrency) || BaseCurrency.Length != 3) problems.Add("The base currency is a three-letter code.");
        if (TaxTables == null || TaxTables.Count == 0) { problems.Add("There are no tax tables."); return problems; }
        foreach (var t in TaxTables)
        {
            var name = $"{t.Currency} {t.Frequency}";
            if (t.Currency is not { Length: 3 } || !Enum.IsDefined(t.Frequency)) { problems.Add($"{name}: unknown currency or frequency."); continue; }
            if (t.Bands == null || t.Bands.Count == 0 || t.Bands[^1].Upper != null) { problems.Add($"{name}: the last band must have no upper limit."); continue; }
            decimal previous = 0;
            for (var i = 0; i < t.Bands.Count; i++)
            {
                var band = t.Bands[i];
                if (band.Rate is < 0 or > 100 || band.Deduct < 0) problems.Add($"{name}: band {i + 1} has an impossible rate or deduction.");
                if (i == t.Bands.Count - 1) break;
                if (band.Upper == null || band.Upper <= previous) { problems.Add($"{name}: upper limits must rise."); break; }
                previous = band.Upper.Value;
                // the tax must be the same on both sides of a limit, to within rounding
                var next = t.Bands[i + 1];
                var here = previous * band.Rate / 100 - band.Deduct;
                var there = previous * next.Rate / 100 - next.Deduct;
                if (Math.Abs(here - there) > 0.05m) problems.Add($"{name}: the tax jumps at {previous}. Check the rate and deduction of band {i + 2}.");
            }
        }
        if (TaxTables.GroupBy(t => (t.Currency, t.Frequency)).Any(g => g.Count() > 1)) problems.Add("A table appears twice.");
        var percents = new[] { AidsLevyPercent, MedicalCreditPercent, NssaEmployeePercent, NssaEmployerPercent, ZimdefPercent, StandardsLevyPercent };
        if (percents.Any(p => p is < 0 or > 100)) problems.Add("Percentages lie between 0 and 100.");
        var amounts = new[] { ElderlyCreditAnnual, BlindCreditAnnual, DisabledCreditAnnual, BonusExemptAnnual, NssaCeilingMonthly, PensionCapAnnual ?? 0 };
        if (amounts.Any(a => a < 0)) problems.Add("Amounts cannot be negative.");
        return problems;
    }
}
