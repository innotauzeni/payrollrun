using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>Everything needed to calculate pay for one period, loaded once for one employee or a whole run.</summary>
public sealed class PayContext
{
    public required TaxRuleSet RuleSet { get; init; }
    public required StatutoryRules Rules { get; init; }
    public required PayPeriod Period { get; init; }
    public required PayGroup Group { get; init; }
    public required Dictionary<string, decimal> Rates { get; init; }
    /// <summary>Warnings that apply to every payslip of the period.</summary>
    public required List<string> Warnings { get; init; }
    private CompanySettings? Settings { get; init; }
    private Dictionary<Guid, TransactionCode> Codes { get; init; } = new();
    private ILookup<Guid, RecurringItem> Items { get; init; } = null!;
    private Dictionary<Guid, (decimal Bonus, decimal Pension)> YearToDate { get; init; } = new();

    private ILookup<Guid, RunAdjustment> OneOffs { get; init; } = null!;
    private ILookup<Guid, (Loan Loan, decimal Balance)> Loans { get; init; } = null!;
    private ILookup<Guid, LeaveEntry> UnpaidLeave { get; init; } = null!;
    private HashSet<DateOnly> Holidays { get; init; } = new();

    public static async Task<PayContext> LoadAsync(PayrollDbContext db, Guid company, PayPeriod period, Guid? onlyEmployee, Guid? runId, CancellationToken ct)
    {
        var group = await db.PayGroups.AsNoTracking().FirstAsync(g => g.Id == period.PayGroupId && g.ClientId == company, ct);

        // the rules in force when the pay is made; an approved set wins over a draft
        var set = await db.TaxRuleSets.AsNoTracking().Where(s => s.EffectiveFrom <= period.PayDate)
                .OrderByDescending(s => s.IsApproved).ThenByDescending(s => s.EffectiveFrom).FirstOrDefaultAsync(ct)
            ?? throw new AppException($"There are no tax rules for {period.PayDate:yyyy-MM-dd}.");
        var newerDraft = await db.TaxRuleSets.AsNoTracking()
            .AnyAsync(s => !s.IsApproved && s.EffectiveFrom <= period.PayDate && s.EffectiveFrom > set.EffectiveFrom, ct);
        var rules = RulesJson.Read(set.RulesJson);
        var settings = await db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(s => s.ClientId == company, ct);

        var warnings = new List<string>();
        if (set.EffectiveFrom.Year < period.PayDate.Year)
            warnings.Add($"These tax rules start in {set.EffectiveFrom.Year} and the pay date is in {period.PayDate.Year}. Confirm that no later budget changed them.");
        if (newerDraft) warnings.Add("Newer tax rules exist but are not approved, so they were not used.");
        if (!set.IsApproved) warnings.Add($"The tax rules \"{set.Name}\" are not approved. Do not pay from these figures.");
        if ((settings?.ApwcsPercent ?? 0) == 0) warnings.Add("No accident insurance rate is set for the company, so none is calculated.");

        var items = await db.RecurringItems.AsNoTracking()
            .Where(i => i.ClientId == company && (onlyEmployee == null || i.EmployeeId == onlyEmployee)).ToListAsync(ct);

        // amounts already counted against the yearly limits by approved pay earlier in the same tax year
        var yearStart = new DateOnly(period.PayDate.Year, 1, 1);
        var earlier = await (from slip in db.Payslips.AsNoTracking()
                             join run in db.PayrollRuns.AsNoTracking() on slip.RunId equals run.Id
                             join p in db.PayPeriods.AsNoTracking() on run.PayPeriodId equals p.Id
                             where slip.ClientId == company && (onlyEmployee == null || slip.EmployeeId == onlyEmployee)
                                   && (run.Status == RunStatus.Approved || run.Status == RunStatus.Closed)
                                   && p.Id != period.Id && p.PayDate >= yearStart && p.PayDate <= period.PayDate
                             select new { slip.EmployeeId, slip.BonusExempt, slip.PensionDeducted }).ToListAsync(ct);

        var opening = await db.OpeningFigures.AsNoTracking()
            .Where(o => o.ClientId == company && (onlyEmployee == null || o.EmployeeId == onlyEmployee) && o.Year == period.PayDate.Year).ToListAsync(ct);
        earlier.AddRange(opening.Select(o => new { o.EmployeeId, o.BonusExempt, o.PensionDeducted }));

        var oneOffs = runId == null ? new List<RunAdjustment>()
            : await db.RunAdjustments.AsNoTracking().Where(a => a.ClientId == company && a.RunId == runId).ToListAsync(ct);
        var repaid = await Ledgers.LoanRepaidAsync(db, company, period.Id, ct);
        var loans = await db.Loans.AsNoTracking()
            .Where(l => l.ClientId == company && (onlyEmployee == null || l.EmployeeId == onlyEmployee) && l.Status == LoanStatus.Active).ToListAsync(ct);
        var unpaidTypes = db.LeaveTypes.Where(t => t.ClientId == company && !t.IsPaid).Select(t => t.Id);
        var unpaid = await db.LeaveEntries.AsNoTracking()
            .Where(x => x.ClientId == company && (onlyEmployee == null || x.EmployeeId == onlyEmployee) && x.Status == LeaveStatus.Approved
                        && x.StartDate <= period.EndDate && x.EndDate >= period.StartDate && unpaidTypes.Contains(x.LeaveTypeId)).ToListAsync(ct);

        return new PayContext
        {
            OneOffs = oneOffs.ToLookup(a => a.EmployeeId),
            Loans = loans.Select(l => (Loan: l, Balance: l.TotalToRepay - repaid.GetValueOrDefault(l.Id))).ToLookup(l => l.Loan.EmployeeId),
            UnpaidLeave = unpaid.ToLookup(x => x.EmployeeId),
            Holidays = await Ledgers.HolidaysAsync(db, company, ct),
            RuleSet = set, Rules = rules, Period = period, Group = group, Warnings = warnings, Settings = settings,
            Rates = await RatesAsync(db, company, rules.BaseCurrency, period.PayDate, ct),
            Codes = await db.TransactionCodes.AsNoTracking().Where(c => c.ClientId == company).ToDictionaryAsync(c => c.Id, ct),
            Items = items.ToLookup(i => i.EmployeeId),
            YearToDate = earlier.GroupBy(e => e.EmployeeId).ToDictionary(g => g.Key, g => (g.Sum(x => x.BonusExempt), g.Sum(x => x.PensionDeducted))),
        };
    }

    /// <summary>basic replaces the employee's basic pay in one currency (used to search for a gross figure).</summary>
    public PayResult Calculate(Employee employee, IReadOnlyDictionary<Guid, decimal>? units, (string Currency, decimal Amount)? basic = null)
    {
        var items = Items[employee.Id]
            .Where(i => basic == null || !(Codes[i.TransactionCodeId].Code == PayCalculator.BasicCode && i.Currency == basic.Value.Currency)).Select(i =>
        {
            var c = Codes[i.TransactionCodeId];
            decimal? entered = units != null && units.TryGetValue(i.Id, out var u) ? u : null;
            return new PayItem(c.Code, c.Name, c.Type, c.Method, c.TaxTreatment, i.Currency, i.Amount, i.Rate, entered, i.StartDate, i.EndDate,
                c.Taxable, c.NssaApplicable, c.LevyApplicable, c.Prorated);
        }).ToList();
        if (basic is { } b)
        {
            var c = Codes.Values.First(x => x.Code == PayCalculator.BasicCode);
            items.Add(new PayItem(c.Code, c.Name, c.Type, CalcMethod.FixedAmount, c.TaxTreatment, b.Currency, b.Amount, null, null, Period.StartDate, null,
                c.Taxable, c.NssaApplicable, c.LevyApplicable, c.Prorated));
        }
        AddUnpaidLeave(employee, items);
        foreach (var a in OneOffs[employee.Id])
        {
            var c = Codes[a.TransactionCodeId];
            items.Add(new PayItem(c.Code, c.Name, c.Type, CalcMethod.FixedAmount, c.TaxTreatment, a.Currency, a.Amount, null, null, Period.StartDate, null,
                c.Taxable, c.NssaApplicable, c.LevyApplicable, false));
        }
        foreach (var (loan, balance) in Loans[employee.Id].Where(l => l.Balance > 0 && (l.Loan.FirstDeduction <= Period.EndDate || l.Loan.DeductInFull)))
            items.Add(new PayItem("LOAN", loan.Name, CodeType.Deduction, CalcMethod.FixedAmount, TaxTreatment.Normal, loan.Currency,
                loan.DeductInFull ? balance : Math.Min(loan.Instalment, balance), null, null, Period.StartDate, null, false, false, false, false) { SourceId = loan.Id });
        var (bonus, pension) = YearToDate.GetValueOrDefault(employee.Id);
        return PayCalculator.Calculate(new PayInput(Rules, Group.Frequency, Period.StartDate, Period.EndDate,
            new PayEmployee(employee.DateOfBirth, employee.IsBlind, employee.IsDisabled, employee.HireDate, employee.TerminationDate),
            items, Rates, Settings?.ApwcsPercent ?? 0, Settings?.ExemptFromZimdef != true, Settings?.ExemptFromStandardsLevy != true, bonus, pension));
    }

    /// <summary>
    /// Approved unpaid leave takes basic pay away: each working day away is one share of the period's working days.
    /// </summary>
    private void AddUnpaidLeave(Employee employee, List<PayItem> items)
    {
        var away = UnpaidLeave[employee.Id].Sum(x => WorkingDays.Count(x.StartDate > Period.StartDate ? x.StartDate : Period.StartDate,
            x.EndDate < Period.EndDate ? x.EndDate : Period.EndDate, Holidays));
        var working = WorkingDays.Count(Period.StartDate, Period.EndDate, Holidays);
        if (away == 0 || working == 0) return;
        foreach (var basic in items.Where(i => i.Code == PayCalculator.BasicCode && i.Amount > 0 && i.StartDate <= Period.EndDate
                                               && (i.EndDate == null || i.EndDate >= Period.StartDate))
                     .GroupBy(i => i.Currency).Select(g => g.OrderByDescending(i => i.StartDate).First()).ToList())
            items.Add(basic with
            {
                Code = "UNPAID", Name = $"Unpaid leave ({away} days)", Prorated = false, StartDate = Period.StartDate, EndDate = null,
                Amount = -PayCalculator.Round(basic.Amount!.Value * Math.Min(away, working) / working),
            });
    }

    /// <summary>The latest company rate on or before the date, restated per unit of the rules' base currency.</summary>
    private static async Task<Dictionary<string, decimal>> RatesAsync(PayrollDbContext db, Guid company, string rulesBase, DateOnly date, CancellationToken ct)
    {
        var currencies = await db.Currencies.AsNoTracking().Where(c => c.ClientId == company).ToListAsync(ct);
        var quoted = await db.ExchangeRates.AsNoTracking().Where(r => r.ClientId == company && r.EffectiveDate <= date).ToListAsync(ct);
        var perCompanyBase = quoted.GroupBy(r => r.CurrencyCode).ToDictionary(g => g.Key, g => g.MaxBy(r => r.EffectiveDate)!.Rate);
        foreach (var c in currencies.Where(c => c.IsBase)) perCompanyBase[c.Code] = 1;
        // without a quote for the rules' base currency no conversion is possible; the calculator says so if it needs one
        return perCompanyBase.TryGetValue(rulesBase, out var pivot)
            ? perCompanyBase.ToDictionary(r => r.Key, r => r.Value / pivot)
            : new Dictionary<string, decimal>();
    }
}
