using Payroll.Application.Engine;
using Payroll.Domain.Entities;

namespace Payroll.Infrastructure.Services;

/// <summary>The first rule set, loaded unapproved. Tax tables are ZIMRA's published 2025 tables.</summary>
public static class ZimbabweRules
{
    public const string Name = "Zimbabwe, ZIMRA 2025 tables";
    public static readonly DateOnly EffectiveFrom = new(2025, 1, 1);

    public const string Source =
        "CONFIRMED from ZIMRA (read 29 November 2026): the 2025 USD and ZWG PAYE tables " +
        "(zimra.co.zw/domestic-taxes/tax-tables), AIDS levy 3% of tax, mixed-currency pay taxed on the USD table and apportioned, " +
        "elderly/blind/disabled credit US$900 a year, medical credit 50%. " +
        "CHECK BEFORE APPROVING: that the 2025 tables still applied in 2026 (ZIMRA listed no 2026 tables); " +
        "bonus exemption US$400 comes from a ZIMRA page dated 2024; elderly age 55; NSSA 4.5% + 4.5% to US$700 a month, " +
        "ZIMDEF 1% and standards levy 0.5% come from a consultancy summary; NSSA treated as deductible; no pension limit set. " +
        "The 2027 budget changes are a draft and are NOT included.";

    private static TaxTable Table(string currency, PayFrequency frequency, params (decimal? Upper, decimal Deduct)[] bands)
    {
        decimal[] rates = { 0, 20, 25, 30, 35, 40 };
        return new TaxTable(currency, frequency, bands.Select((b, i) => new TaxBand(b.Upper, rates[i], b.Deduct)).ToList());
    }

    public static StatutoryRules Rules() => new()
    {
        BaseCurrency = "USD",
        TaxTables = new[]
        {
            Table("USD", PayFrequency.Daily, (3.29m, 0), (9.86m, 0.66m), (32.88m, 1.15m), (65.75m, 2.79m), (98.63m, 6.08m), (null, 11.01m)),
            Table("USD", PayFrequency.Weekly, (23.08m, 0), (69.23m, 4.62m), (230.77m, 8.08m), (461.54m, 19.62m), (692.31m, 42.69m), (null, 77.31m)),
            Table("USD", PayFrequency.Fortnightly, (46.15m, 0), (138.46m, 9.23m), (461.54m, 16.15m), (923.08m, 39.23m), (1384.62m, 85.38m), (null, 154.62m)),
            Table("USD", PayFrequency.Monthly, (100m, 0), (300m, 20m), (1000m, 35m), (2000m, 85m), (3000m, 185m), (null, 335m)),
            Table("ZWG", PayFrequency.Daily, (92.05m, 0), (276.16m, 18.41m), (920.55m, 32.22m), (1841.10m, 78.25m), (2761.64m, 170.30m), (null, 308.38m)),
            Table("ZWG", PayFrequency.Weekly, (646.15m, 0), (1938.46m, 129.23m), (6461.54m, 226.15m), (12923.08m, 549.23m), (19384.62m, 1195.38m), (null, 2164.62m)),
            Table("ZWG", PayFrequency.Fortnightly, (1292.31m, 0), (3876.92m, 258.46m), (12923.08m, 452.31m), (25846.15m, 1098.46m), (38769.23m, 2390.77m), (null, 4329.23m)),
            Table("ZWG", PayFrequency.Monthly, (2800m, 0), (8400m, 560m), (28000m, 980m), (56000m, 2380m), (84000m, 5180m), (null, 9380m)),
        },
        AidsLevyPercent = 3,
        ElderlyAge = 55,
        ElderlyCreditAnnual = 900,
        BlindCreditAnnual = 900,
        DisabledCreditAnnual = 900,
        MedicalCreditPercent = 50,
        BonusExemptAnnual = 400,
        PensionCapAnnual = null,
        NssaEmployeePercent = 4.5m,
        NssaEmployerPercent = 4.5m,
        NssaCeilingMonthly = 700,
        NssaDeductible = true,
        ZimdefPercent = 1,
        StandardsLevyPercent = 0.5m,
    };
}
