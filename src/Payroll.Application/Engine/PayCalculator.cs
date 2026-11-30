using System.Globalization;
using Payroll.Domain.Entities;

namespace Payroll.Application.Engine;

public sealed record PayItem(string Code, string Name, CodeType Type, CalcMethod Method, TaxTreatment Treatment, string Currency,
    decimal? Amount, decimal? Rate, decimal? Units, DateOnly StartDate, DateOnly? EndDate,
    bool Taxable, bool NssaApplicable, bool LevyApplicable, bool Prorated)
{
    /// <summary>What produced the item, such as a loan; copied to its payslip line.</summary>
    public Guid? SourceId { get; init; }
}

public sealed record PayEmployee(DateOnly? DateOfBirth, bool IsBlind, bool IsDisabled, DateOnly HireDate, DateOnly? TerminationDate);

/// <summary>Rates are units of the currency for one unit of the rules' base currency.</summary>
public sealed record PayInput(StatutoryRules Rules, PayFrequency Frequency, DateOnly PeriodStart, DateOnly PeriodEnd, PayEmployee Employee,
    IReadOnlyList<PayItem> Items, IReadOnlyDictionary<string, decimal> Rates, decimal ApwcsPercent = 0, bool ChargeZimdef = true,
    bool ChargeStandardsLevy = true, decimal BonusExemptUsed = 0, decimal PensionDeductedUsed = 0);

public sealed record PayLine(string Code, string Name, CodeType Type, string Currency, decimal Amount)
{
    public Guid? SourceId { get; init; }
}
/// <summary>Net = cash earnings − deductions. Benefits are taxed but not paid out.</summary>
public sealed record CurrencyTotal(string Currency, decimal Earnings, decimal Benefits, decimal TaxableIncome, decimal Deductions, decimal NetPay,
    decimal EmployerCost)
{
    /// <summary>Earnings NSSA is charged on, after the ceiling, and the wage bill the employer levies are charged on.</summary>
    public decimal InsurableEarnings { get; init; }
    public decimal LevyBase { get; init; }
}
public sealed record PayResult(IReadOnlyList<PayLine> Lines, IReadOnlyList<CurrencyTotal> Totals, IReadOnlyList<string> Trace,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Counted toward the yearly limits, in the rules' base currency.</summary>
    public decimal BonusExempt { get; init; }
    public decimal PensionDeducted { get; init; }
}

public sealed class PayCalculationException : Exception
{
    public PayCalculationException(string message) : base(message) { }
}

/// <summary>
/// Works out one employee's pay for one period. Pure: the same input always gives the same result.
/// Every amount is rounded to cents, halves away from zero, as it becomes a line.
/// </summary>
public static class PayCalculator
{
    public const string BasicCode = "BASIC";

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static int PeriodsPerYear(PayFrequency f) => f switch
    {
        PayFrequency.Monthly => 12, PayFrequency.Fortnightly => 26, PayFrequency.Weekly => 52, _ => 365,
    };

    /// <summary>Tax on one period's taxable income, before credits and levy.</summary>
    public static decimal TableTax(TaxTable table, decimal income)
    {
        var taxed = Round(income);
        if (taxed <= 0) return 0;
        var band = table.Bands.First(b => b.Upper == null || taxed <= b.Upper);
        return Math.Max(0, Round(taxed * band.Rate / 100 - band.Deduct));
    }

    private static string N(decimal v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static PayResult Calculate(PayInput input)
    {
        var rules = input.Rules;
        var trace = new List<string>();
        var warnings = new List<string>();
        var lines = new List<PayLine>();

        var from = input.Employee.HireDate > input.PeriodStart ? input.Employee.HireDate : input.PeriodStart;
        var to = input.Employee.TerminationDate < input.PeriodEnd ? input.Employee.TerminationDate.Value : input.PeriodEnd;
        if (from > to) throw new PayCalculationException("The employee was not employed in this period.");
        var periodDays = input.PeriodEnd.DayNumber - input.PeriodStart.DayNumber + 1;

        decimal Rate(string currency)
        {
            if (currency == rules.BaseCurrency) return 1;
            return input.Rates.TryGetValue(currency, out var r) && r > 0 ? r
                : throw new PayCalculationException($"Enter an exchange rate for {currency} dated on or before the pay date.");
        }
        decimal ToBase(decimal amount, string currency) => amount / Rate(currency);

        // ---- 1. earnings, benefits and the user's own deductions and contributions ------------------------------
        var computed = new List<(PayItem Item, decimal Amount)>();
        var basic = new Dictionary<string, decimal>();
        var active = input.Items.Where(i => i.StartDate <= to && (i.EndDate == null || i.EndDate >= from))
            // basic pay first, because percentages are taken from it
            .OrderBy(i => i.Code == BasicCode ? 0 : 1).ThenBy(i => i.Type).ThenBy(i => i.Code, StringComparer.Ordinal)
            .ThenBy(i => i.Currency, StringComparer.Ordinal).ThenBy(i => i.StartDate).ToList();

        foreach (var item in active)
        {
            var start = item.StartDate > from ? item.StartDate : from;
            var end = item.EndDate < to ? item.EndDate.Value : to;
            var days = end.DayNumber - start.DayNumber + 1;
            var share = item.Prorated && days < periodDays ? (decimal)days / periodDays : 1m;
            decimal amount;
            string how;
            switch (item.Method)
            {
                case CalcMethod.FixedAmount:
                    amount = Round((item.Amount ?? 0) * share);
                    how = share == 1 ? N(item.Amount ?? 0) : $"{N(item.Amount ?? 0)} × {days}/{periodDays} days";
                    break;
                case CalcMethod.PercentOfBasic:
                    // basic is already prorated, so the percentage is not prorated again
                    if (!basic.TryGetValue(item.Currency, out var b)) warnings.Add($"{item.Code}: there is no basic pay in {item.Currency}, so it is zero.");
                    amount = Round(b * (item.Rate ?? 0) / 100);
                    how = $"{item.Rate:0.####}% of basic {N(b)}";
                    break;
                default:
                    if (item.Units == null) warnings.Add($"{item.Code}: no units entered, so it is zero.");
                    amount = Round((item.Rate ?? 0) * (item.Units ?? 0));
                    how = $"{item.Units ?? 0:0.####} units × {item.Rate:0.####}";
                    break;
            }
            if (item.Code == BasicCode) basic[item.Currency] = basic.GetValueOrDefault(item.Currency) + amount;
            computed.Add((item, amount));
            lines.Add(new PayLine(item.Code, item.Name, item.Type, item.Currency, amount) { SourceId = item.SourceId });
            trace.Add($"{item.Code} {item.Currency}: {how} = {N(amount)}");
        }

        var currencies = computed.Select(c => c.Item.Currency).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (currencies.Count == 0) warnings.Add("Nothing is due in this period.");

        decimal Sum(string currency, Func<PayItem, bool> which) => computed.Where(c => c.Item.Currency == currency && which(c.Item)).Sum(c => c.Amount);

        /* Splits an amount held in the base currency over currencies in proportion to their weights (also in base). */
        Dictionary<string, decimal> Apportion(decimal totalBase, Dictionary<string, decimal> weights)
        {
            var all = weights.Values.Sum();
            return weights.ToDictionary(w => w.Key, w => all == 0 ? 0 : Round(totalBase * w.Value / all * Rate(w.Key)));
        }

        /* The share each currency contributes to a base, expressed in the base currency; conversion only where needed. */
        Dictionary<string, decimal> Weights(Dictionary<string, decimal> amounts)
        {
            var used = amounts.Where(a => a.Value > 0).ToList();
            return used.Count == 1 ? new() { [used[0].Key] = 1 } : used.ToDictionary(a => a.Key, a => ToBase(a.Value, a.Key));
        }

        // ---- 2. NSSA ---------------------------------------------------------------------------------------------
        var nssaEmployee = new Dictionary<string, decimal>();
        var insurable = new Dictionary<string, decimal>();
        var nssaBase = currencies.ToDictionary(c => c, c => Sum(c, i => i.Type == CodeType.Earning && i.NssaApplicable));
        var nssaUsed = nssaBase.Where(x => x.Value > 0).ToList();
        if (nssaUsed.Count > 0 && (rules.NssaEmployeePercent > 0 || rules.NssaEmployerPercent > 0 || input.ApwcsPercent > 0))
        {
            var ceiling = rules.NssaCeilingMonthly * 12 / PeriodsPerYear(input.Frequency);
            if (nssaUsed.Count == 1)
            {
                var (currency, earned) = (nssaUsed[0].Key, nssaUsed[0].Value);
                var limit = Round(ceiling * Rate(currency));
                insurable[currency] = Math.Min(earned, limit);
                trace.Add($"NSSA insurable earnings {currency}: lower of {N(earned)} and ceiling {N(limit)} = {N(insurable[currency])}");
            }
            else
            {
                var totalBase = nssaUsed.Sum(x => ToBase(x.Value, x.Key));
                var factor = totalBase > ceiling ? ceiling / totalBase : 1;
                foreach (var x in nssaUsed) insurable[x.Key] = x.Value * factor;
                trace.Add($"NSSA insurable earnings: {N(totalBase)} {rules.BaseCurrency} in all, ceiling {N(ceiling)}; each currency scaled by {factor:0.######}");
            }
            foreach (var (currency, amount) in insurable)
            {
                nssaEmployee[currency] = Round(amount * rules.NssaEmployeePercent / 100);
                Add("NSSA", "NSSA pension (employee)", CodeType.Deduction, currency, nssaEmployee[currency],
                    $"{rules.NssaEmployeePercent:0.####}% of {N(amount)}");
                Add("NSSA-ER", "NSSA pension (employer)", CodeType.EmployerContribution, currency, Round(amount * rules.NssaEmployerPercent / 100),
                    $"{rules.NssaEmployerPercent:0.####}% of {N(amount)}");
                if (input.ApwcsPercent > 0)
                    Add("APWCS", "Accident insurance (employer)", CodeType.EmployerContribution, currency, Round(amount * input.ApwcsPercent / 100),
                        $"{input.ApwcsPercent:0.####}% of {N(amount)}");
            }
        }

        // ---- 3. taxable income -----------------------------------------------------------------------------------
        var bonusExempt = 0m;
        var pensionDeducted = 0m;
        var taxable = currencies.ToDictionary(c => c, c => Sum(c, i => i.Type is CodeType.Earning or CodeType.Benefit && i.Taxable));

        var bonus = currencies.ToDictionary(c => c, c => Sum(c, i => i.Type == CodeType.Earning && i.Taxable && i.Treatment == TaxTreatment.Bonus));
        if (bonus.Values.Any(v => v > 0))
        {
            var left = Math.Max(0, rules.BonusExemptAnnual - input.BonusExemptUsed);
            var totalBase = bonus.Where(b => b.Value > 0).Sum(b => ToBase(b.Value, b.Key));
            var factor = totalBase > 0 ? Math.Min(1, left / totalBase) : 0;
            foreach (var (currency, amount) in bonus.Where(b => b.Value > 0))
            {
                var exempt = Round(amount * factor);
                taxable[currency] -= exempt;
                bonusExempt += ToBase(exempt, currency);
                trace.Add($"Bonus exemption {currency}: {N(exempt)} of {N(amount)} is exempt (yearly limit {N(rules.BonusExemptAnnual)} {rules.BaseCurrency})");
            }
        }

        var pension = currencies.ToDictionary(c => c, c => Sum(c, i => i.Type == CodeType.Deduction && i.Treatment == TaxTreatment.PensionContribution));
        if (pension.Values.Any(v => v > 0))
        {
            var factor = 1m;
            if (rules.PensionCapAnnual is { } cap)
            {
                var totalBase = pension.Where(p => p.Value > 0).Sum(p => ToBase(p.Value, p.Key));
                factor = Math.Min(1, Math.Max(0, cap - input.PensionDeductedUsed) / totalBase);
            }
            else warnings.Add("No yearly limit is set for deducting pension contributions, so they are deducted in full.");
            foreach (var (currency, amount) in pension.Where(p => p.Value > 0))
            {
                var allowed = Round(amount * factor);
                taxable[currency] -= allowed;
                // without a limit there is nothing to count against, so no exchange rate is needed
                if (rules.PensionCapAnnual != null) pensionDeducted += ToBase(allowed, currency);
                trace.Add($"Pension contributions {currency}: {N(allowed)} deducted from taxable income");
            }
        }
        if (rules.NssaDeductible)
            foreach (var (currency, amount) in nssaEmployee.Where(n => n.Value > 0))
            {
                taxable[currency] -= amount;
                trace.Add($"NSSA {currency}: {N(amount)} deducted from taxable income");
            }
        foreach (var currency in currencies)
        {
            if (taxable[currency] < 0)
                warnings.Add($"{currency}: deductions from taxable income exceed it by {N(-taxable[currency])}. The excess is not moved to another currency.");
            taxable[currency] = Math.Max(0, taxable[currency]);
            trace.Add($"Taxable income {currency}: {N(taxable[currency])}");
        }

        // ---- 4. PAYE and AIDS levy -------------------------------------------------------------------------------
        var taxed = taxable.Where(t => t.Value > 0).ToDictionary(t => t.Key, t => t.Value);
        if (taxed.Count > 0)
        {
            var tableCurrency = rules.SingleTableCurrency ?? (taxed.Count == 1 ? taxed.Keys.First() : rules.BaseCurrency);
            var table = rules.TaxTables.FirstOrDefault(t => t.Currency == tableCurrency && t.Frequency == input.Frequency)
                ?? throw new PayCalculationException($"There is no {input.Frequency} tax table for {tableCurrency}.");
            var own = taxed.Count == 1 && taxed.ContainsKey(tableCurrency);
            var income = own ? taxed[tableCurrency] : Round(taxed.Sum(t => ToBase(t.Value, t.Key)) * Rate(tableCurrency));
            if (!own) trace.Add($"Taxable income converted to {tableCurrency}: {N(income)}");

            var tax = TableTax(table, income);
            var band = table.Bands.First(b => b.Upper == null || Round(income) <= b.Upper);
            trace.Add($"PAYE on the {input.Frequency} {tableCurrency} table: {N(income)} × {band.Rate:0.##}% − {N(band.Deduct)} = {N(tax)}");

            // credits are set in the base currency, per year or as a share of what was paid
            var credits = 0m;
            void Credit(string what, decimal inBase)
            {
                var value = Round(inBase * Rate(tableCurrency));
                credits += value;
                trace.Add($"{what}: {N(value)} {tableCurrency}");
            }
            var periods = PeriodsPerYear(input.Frequency);
            if (input.Employee.DateOfBirth is { } born && rules.ElderlyAge > 0 && born.AddYears(rules.ElderlyAge) <= input.PeriodEnd)
                Credit("Elderly credit", rules.ElderlyCreditAnnual / periods);
            if (input.Employee.IsBlind) Credit("Blind person's credit", rules.BlindCreditAnnual / periods);
            else if (input.Employee.IsDisabled) Credit("Disability credit", rules.DisabledCreditAnnual / periods);
            var medical = computed.Where(c => c.Item.Type == CodeType.Deduction && c.Item.Treatment == TaxTreatment.MedicalContribution && c.Amount > 0)
                .Sum(c => ToBase(c.Amount, c.Item.Currency));
            if (medical > 0) Credit($"Medical credit {rules.MedicalCreditPercent:0.##}%", medical * rules.MedicalCreditPercent / 100);

            var due = Math.Max(0, tax - credits);
            var levy = Round(due * rules.AidsLevyPercent / 100);
            if (credits > 0) trace.Add($"PAYE after credits: {N(due)}");
            trace.Add($"AIDS levy: {rules.AidsLevyPercent:0.##}% of {N(due)} = {N(levy)}");

            Dictionary<string, decimal> paye, aids;
            if (own)
            {
                paye = new() { [tableCurrency] = due };
                aids = new() { [tableCurrency] = levy };
            }
            else
            {
                var weights = Weights(taxed);
                paye = Apportion(due / Rate(tableCurrency), weights);
                aids = Apportion(levy / Rate(tableCurrency), weights);
            }
            foreach (var currency in paye.Keys.OrderBy(c => c, StringComparer.Ordinal))
            {
                Add("PAYE", "PAYE", CodeType.Deduction, currency, paye[currency], "share of tax");
                Add("AIDS", "AIDS levy", CodeType.Deduction, currency, aids[currency], "share of levy");
            }
        }

        // ---- 5. employer levies ----------------------------------------------------------------------------------
        foreach (var currency in currencies)
        {
            var levyBase = Sum(currency, i => i.Type == CodeType.Earning && i.LevyApplicable);
            if (levyBase <= 0) continue;
            if (input.ChargeZimdef && rules.ZimdefPercent > 0)
                Add("ZIMDEF", "ZIMDEF levy (employer)", CodeType.EmployerContribution, currency, Round(levyBase * rules.ZimdefPercent / 100),
                    $"{rules.ZimdefPercent:0.####}% of {N(levyBase)}");
            if (input.ChargeStandardsLevy && rules.StandardsLevyPercent > 0)
                Add("SDL", "Standards development levy (employer)", CodeType.EmployerContribution, currency,
                    Round(levyBase * rules.StandardsLevyPercent / 100), $"{rules.StandardsLevyPercent:0.####}% of {N(levyBase)}");
        }

        // ---- 6. totals -------------------------------------------------------------------------------------------
        var totals = currencies.Select(c =>
        {
            decimal Total(CodeType type) => lines.Where(l => l.Currency == c && l.Type == type).Sum(l => l.Amount);
            var earnings = Total(CodeType.Earning);
            var deductions = Total(CodeType.Deduction);
            var net = earnings - deductions;
            if (net < 0) warnings.Add($"{c}: deductions exceed pay by {N(-net)}.");
            return new CurrencyTotal(c, earnings, Total(CodeType.Benefit), taxable[c], deductions, net, Total(CodeType.EmployerContribution))
            {
                InsurableEarnings = Round(insurable.GetValueOrDefault(c)), LevyBase = Sum(c, i => i.Type == CodeType.Earning && i.LevyApplicable),
            };
        }).ToList();

        return new PayResult(lines, totals, trace, warnings) { BonusExempt = Round(bonusExempt), PensionDeducted = Round(pensionDeducted) };

        void Add(string code, string name, CodeType type, string currency, decimal amount, string how)
        {
            lines.Add(new PayLine(code, name, type, currency, amount));
            trace.Add($"{code} {currency}: {how} = {N(amount)}");
        }
    }
}
