using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>
/// A run goes Draft → Submitted → Approved → Closed. Only a draft is calculated. Whoever calculated or submitted it
/// cannot approve it. Closed is final.
/// </summary>
public sealed class PayrollRunService : IPayrollRunService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly ISecretProtector _protector;
    private readonly IAuditService _audit;

    private readonly IPlanGate _plan;

    public PayrollRunService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, ISecretProtector protector, IAuditService audit, IPlanGate plan)
    {
        _plan = plan;
        _db = db; _company = company; _scope = scope; _protector = protector; _audit = audit;
    }

    private IQueryable<T> Of<T>() where T : class, ITenantOwned
    {
        var id = _company.Require();
        return _db.Set<T>().Where(x => x.ClientId == id);
    }

    private async Task<PayrollRun> FindAsync(Guid id, CancellationToken ct) =>
        await Of<PayrollRun>().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw AppException.NotFound("Payroll run");

    private Task<PayPeriod> PeriodAsync(PayrollRun run, CancellationToken ct) => Of<PayPeriod>().FirstAsync(p => p.Id == run.PayPeriodId, ct);

    private static void Require(PayrollRun run, params RunStatus[] allowed)
    {
        if (!allowed.Contains(run.Status)) throw AppException.Conflict($"This is not possible while the run is {run.Status.ToString().ToLowerInvariant()}.");
    }

    private async Task SaveAsync(PayrollRun run, string action, CancellationToken ct, string? detail = null)
    {
        run.Version++;
        var period = await PeriodAsync(run, ct);
        _audit.Add(action, $"{period.Year}/{period.Number}{(detail == null ? "" : ": " + detail)}", run.ClientId);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw AppException.Conflict("Someone else changed this run just now. Reload it."); }
    }

    // ---- reading ------------------------------------------------------------------------------------------------
    private async Task<List<RunListItem>> ItemsAsync(IReadOnlyList<PayrollRun> runs, CancellationToken ct)
    {
        var ids = runs.Select(r => r.Id).ToList();
        var periodIds = runs.Select(r => r.PayPeriodId).ToList();
        var periods = await Of<PayPeriod>().AsNoTracking().Where(p => periodIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var groups = await Of<PayGroup>().AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct);
        var slips = await Of<Payslip>().AsNoTracking().Where(s => ids.Contains(s.RunId)).Select(s => new { s.Id, s.RunId, Bad = s.Error != null }).ToListAsync(ct);
        var totals = await (from t in Of<PayslipTotal>().AsNoTracking()
                            join s in Of<Payslip>() on t.PayslipId equals s.Id
                            where ids.Contains(s.RunId)
                            select new { s.RunId, t.Currency, t.Earnings, t.Deductions, t.NetPay, t.EmployerCost }).ToListAsync(ct);
        // summed here rather than in SQL, so decimals stay exact on every database
        return runs.Select(r =>
        {
            var p = periods[r.PayPeriodId];
            return new RunListItem(r.Id, groups.GetValueOrDefault(r.PayGroupId, ""), p.Year, p.Number, p.StartDate, p.EndDate, p.PayDate, r.Status,
                slips.Count(s => s.RunId == r.Id), slips.Count(s => s.RunId == r.Id && s.Bad),
                totals.Where(t => t.RunId == r.Id).GroupBy(t => t.Currency).OrderBy(g => g.Key)
                    .Select(g => new MoneyTotal(g.Key, g.Sum(x => x.Earnings), g.Sum(x => x.Deductions), g.Sum(x => x.NetPay), g.Sum(x => x.EmployerCost))).ToList()) { Reference = r.Number };
        }).ToList();
    }

    public async Task<IReadOnlyList<RunListItem>> ListAsync(int year, CancellationToken ct)
    {
        var inYear = Of<PayPeriod>().Where(p => p.Year == year).Select(p => p.Id);
        var runs = await Of<PayrollRun>().AsNoTracking().Where(r => inYear.Contains(r.PayPeriodId)).ToListAsync(ct);
        return (await ItemsAsync(runs, ct)).OrderByDescending(r => r.PayDate).ThenBy(r => r.PayGroup).ToList();
    }

    public async Task<RunDto> GetAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        var item = (await ItemsAsync(new[] { run }, ct))[0];
        var slips = await Of<Payslip>().AsNoTracking().Include(s => s.Totals).Where(s => s.RunId == id)
            .OrderBy(s => s.EmployeeName).ThenBy(s => s.EmployeeNumber).AsSplitQuery().ToListAsync(ct);

        // compare with the group's previous approved pay
        var previous = await (from r in Of<PayrollRun>().AsNoTracking()
                              join p in Of<PayPeriod>() on r.PayPeriodId equals p.Id
                              where r.PayGroupId == run.PayGroupId && r.Id != id && (r.Status == RunStatus.Approved || r.Status == RunStatus.Closed)
                                    && p.EndDate < item.StartDate
                              orderby p.EndDate descending
                              select r.Id).FirstOrDefaultAsync(ct);
        var before = previous == Guid.Empty
            ? new Dictionary<(Guid, string), decimal>()
            : (await (from t in Of<PayslipTotal>().AsNoTracking()
                      join s in Of<Payslip>() on t.PayslipId equals s.Id
                      where s.RunId == previous
                      select new { s.EmployeeId, t.Currency, t.NetPay }).ToListAsync(ct)).ToDictionary(x => (x.EmployeeId, x.Currency), x => x.NetPay);

        var summaries = slips.Select(s => new PayslipSummary(s.Id, s.EmployeeId, s.EmployeeNumber, s.EmployeeName, s.Department, s.Error,
            Strings(s.WarningsJson).Count, s.Totals.OrderBy(t => t.Currency).Select(ToMoney).ToList(),
            s.Totals.ToDictionary(t => t.Currency, t => before.TryGetValue((s.EmployeeId, t.Currency), out var old) ? t.NetPay - old : (decimal?)null)) { Number = s.Number }).ToList();
        var own = _scope.UserId != null && (_scope.UserId == run.CalculatedById || _scope.UserId == run.SubmittedById);
        return new RunDto(item, run.RuleSetName, run.RulesApproved, run.CalculatedByName, run.SubmittedByName, run.ApprovedByName, !own, summaries);
    }

    private static MoneyTotal ToMoney(PayslipTotal t) => new(t.Currency, t.Earnings, t.Deductions, t.NetPay, t.EmployerCost);
    private static List<string> Strings(string json) => JsonSerializer.Deserialize<List<string>>(json) ?? new();

    // ---- preparing ----------------------------------------------------------------------------------------------
    public async Task<RunDto> CreateAsync(Guid payPeriodId, CancellationToken ct)
    {
        var period = await Of<PayPeriod>().FirstOrDefaultAsync(p => p.Id == payPeriodId, ct) ?? throw AppException.NotFound("Pay period");
        if (period.Status != PeriodStatus.Open) throw new AppException("This period is closed.");
        if (await Of<PayrollRun>().AnyAsync(r => r.PayPeriodId == payPeriodId, ct)) throw AppException.Conflict("This period already has a payroll run.");
        await _plan.EnsureCanStartPayrollAsync(period.ClientId, ct);
        var run = new PayrollRun { ClientId = period.ClientId, PayGroupId = period.PayGroupId, PayPeriodId = period.Id, CreatedById = _scope.UserId };
        _db.PayrollRuns.Add(run);
        await SaveAsync(run, "payroll.created", ct);
        return await GetAsync(run.Id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Draft);
        _db.Payslips.RemoveRange(await Of<Payslip>().Where(s => s.RunId == id).ToListAsync(ct));
        _db.RunInputs.RemoveRange(await Of<RunInput>().Where(s => s.RunId == id).ToListAsync(ct));
        _db.RunAdjustments.RemoveRange(await Of<RunAdjustment>().Where(s => s.RunId == id).ToListAsync(ct));
        foreach (var day in await Of<TimesheetDay>().Where(d => d.RunId == id).ToListAsync(ct)) day.RunId = null;
        _db.PayrollRuns.Remove(run);
        await SaveAsync(run, "payroll.deleted", ct);
    }

    private IQueryable<Employee> Employed(PayrollRun run, PayPeriod period) =>
        Of<Employee>().Where(e => e.PayGroupId == run.PayGroupId && e.HireDate <= period.EndDate
                                  && (e.TerminationDate == null || e.TerminationDate >= period.StartDate));

    public async Task<IReadOnlyList<UnitRow>> UnitsAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        var period = await PeriodAsync(run, ct);
        var employed = Employed(run, period).Select(e => e.Id);
        var rows = await (from i in Of<RecurringItem>().AsNoTracking()
                          join c in Of<TransactionCode>() on i.TransactionCodeId equals c.Id
                          join e in Of<Employee>() on i.EmployeeId equals e.Id
                          where employed.Contains(e.Id) && c.Method == CalcMethod.RateTimesUnits && i.StartDate <= period.EndDate
                                && (i.EndDate == null || i.EndDate >= period.StartDate)
                          orderby e.Surname, e.FirstName, c.Code
                          select new { i.Id, e.EmployeeNumber, e.FirstName, e.Surname, c.Code, i.Currency, i.Rate }).ToListAsync(ct);
        var entered = await Of<RunInput>().AsNoTracking().Where(x => x.RunId == id).ToDictionaryAsync(x => x.RecurringItemId, x => x.Units, ct);
        return rows.Select(r => new UnitRow(r.Id, r.EmployeeNumber, $"{r.FirstName} {r.Surname}", r.Code, r.Currency, r.Rate ?? 0,
            entered.TryGetValue(r.Id, out var u) ? u : null)).ToList();
    }

    public async Task<IReadOnlyList<UnitRow>> SaveUnitsAsync(Guid id, IReadOnlyList<UnitEntry> units, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Draft);
        var allowed = (await UnitsAsync(id, ct)).Select(u => u.RecurringItemId).ToHashSet();
        if (units.Any(u => !allowed.Contains(u.RecurringItemId))) throw new AppException("Units were given for an item that is not part of this run.");
        if (units.Any(u => u.Units is < 0 or > 1_000_000 || decimal.Round(u.Units, 4) != u.Units))
            throw new AppException("Units lie between 0 and 1,000,000, with at most four decimals.");
        if (units.Select(u => u.RecurringItemId).Distinct().Count() != units.Count) throw new AppException("An item appears twice.");
        _db.RunInputs.RemoveRange(await Of<RunInput>().Where(x => x.RunId == id).ToListAsync(ct));
        _db.RunInputs.AddRange(units.Select(u => new RunInput { ClientId = run.ClientId, RunId = id, RecurringItemId = u.RecurringItemId, Units = u.Units }));
        run.CalculatedAt = null;   // the figures no longer reflect the inputs
        await SaveAsync(run, "payroll.units-saved", ct, $"{units.Count} entries");
        return await UnitsAsync(id, ct);
    }

    public async Task<RunDto> CalculateAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Draft);
        var period = await PeriodAsync(run, ct);
        var context = await PayContext.LoadAsync(_db, run.ClientId, period, null, id, ct);
        var employees = await Employed(run, period).AsNoTracking().ToListAsync(ct);
        if (employees.Count == 0) throw new AppException("Nobody in this pay group was employed during the period.");

        var units = await Of<RunInput>().AsNoTracking().Where(x => x.RunId == id).ToDictionaryAsync(x => x.RecurringItemId, x => x.Units, ct);
        var departments = await Of<Department>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var centres = await Of<CostCentre>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        var titles = await Of<JobTitle>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var banks = await Of<Bank>().AsNoTracking().ToDictionaryAsync(b => b.Id, ct);
        var accounts = (await Of<EmployeeBankAccount>().AsNoTracking().ToListAsync(ct)).ToLookup(a => a.EmployeeId);

        var earlier = await Of<Payslip>().Where(s => s.RunId == id).ToListAsync(ct);
        var numbers = earlier.Where(s => s.Number != null).ToDictionary(s => s.EmployeeId, s => s.Number);
        _db.Payslips.RemoveRange(earlier);
        foreach (var e in employees)
        {
            var slip = new Payslip
            {
                ClientId = run.ClientId, RunId = id, Number = numbers.GetValueOrDefault(e.Id), EmployeeId = e.Id, EmployeeNumber = e.EmployeeNumber, EmployeeName = $"{e.Surname}, {e.FirstName}",
                Department = e.DepartmentId is { } d ? departments.GetValueOrDefault(d) : null,
                JobTitle = e.JobTitleId is { } t ? titles.GetValueOrDefault(t) : null,
                CostCentre = e.CostCentreId is { } cc ? centres.GetValueOrDefault(cc) : null, TaxNumber = e.TaxNumber, NssaNumber = e.NssaNumber,
            };
            try
            {
                var result = context.Calculate(e, units);
                var warnings = result.Warnings.ToList();
                slip.Lines = result.Lines.Select((l, i) => new PayslipLine
                {
                    ClientId = run.ClientId, Position = i, Code = l.Code, Name = l.Name, Type = l.Type, Currency = l.Currency, Amount = l.Amount, SourceId = l.SourceId,
                }).ToList();
                slip.Totals = result.Totals.Select(t => new PayslipTotal
                {
                    ClientId = run.ClientId, Currency = t.Currency, Earnings = t.Earnings, Benefits = t.Benefits, TaxableIncome = t.TaxableIncome,
                    Deductions = t.Deductions, NetPay = t.NetPay, EmployerCost = t.EmployerCost, InsurableEarnings = t.InsurableEarnings,
                    LevyBase = t.LevyBase,
                }).ToList();
                foreach (var total in result.Totals.Where(t => t.NetPay > 0))
                {
                    var mine = accounts[e.Id].Where(a => a.Currency == total.Currency).ToList();
                    if (mine.Count == 0)
                    {
                        warnings.Add($"No payment details in {total.Currency}: the pay is listed as cash.");
                        slip.Payments.Add(new PayslipPayment { ClientId = run.ClientId, Currency = total.Currency, Method = PaymentMethod.Cash, Amount = total.NetPay });
                        continue;
                    }
                    foreach (var (account, amount) in NetPaySplit.Divide(total.NetPay, mine.Select(a => new SplitRule<EmployeeBankAccount>(a, a.SplitType, a.SplitValue)).ToList()))
                    {
                        var bank = account.BankId is { } b ? banks.GetValueOrDefault(b) : null;
                        slip.Payments.Add(new PayslipPayment
                        {
                            ClientId = run.ClientId, Currency = total.Currency, Method = account.Method, BankCode = bank?.Code, BankName = bank?.Name,
                            BranchCode = account.BranchCode, AccountName = account.AccountName, AccountNumberProtected = account.AccountNumberProtected,
                            Amount = amount,
                        });
                    }
                }
                if (result.Totals.Any(t => t.NetPay < 0)) slip.Error = "Deductions are larger than the pay.";
                slip.BonusExempt = result.BonusExempt;
                slip.PensionDeducted = result.PensionDeducted;
                slip.WarningsJson = JsonSerializer.Serialize(warnings);
                slip.TraceJson = JsonSerializer.Serialize(result.Trace);
            }
            catch (PayCalculationException ex) { slip.Error = ex.Message; }
            _db.Payslips.Add(slip);
        }

        run.RuleSetName = context.RuleSet.Name;
        run.RulesApproved = context.RuleSet.IsApproved;
        run.CalculatedAt = DateTime.UtcNow;
        run.CalculatedById = _scope.UserId;
        run.CalculatedByName = _scope.UserName;
        await SaveAsync(run, "payroll.calculated", ct, $"{employees.Count} employees");
        return await GetAsync(id, ct);
    }

    // ---- approval -----------------------------------------------------------------------------------------------
    public async Task<RunDto> SubmitAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Draft);
        if (run.CalculatedAt == null) throw new AppException("Calculate the run first.");
        var bad = await Of<Payslip>().CountAsync(s => s.RunId == id && s.Error != null, ct);
        if (bad > 0) throw new AppException($"{bad} payslips have errors. Fix them and calculate again.");
        run.Status = RunStatus.Submitted;
        run.SubmittedById = _scope.UserId;
        run.SubmittedByName = _scope.UserName;
        run.SubmittedAt = DateTime.UtcNow;
        await SaveAsync(run, "payroll.submitted", ct);
        return await GetAsync(id, ct);
    }

    public async Task<RunDto> ReturnAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Submitted);
        run.Status = RunStatus.Draft;
        run.SubmittedById = null; run.SubmittedByName = null; run.SubmittedAt = null;
        await SaveAsync(run, "payroll.returned", ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Runs of the same group, by period, for the ordering rules.</summary>
    private async Task<bool> OtherRunAsync(PayrollRun run, PayPeriod period, bool later, RunStatus[] statuses, CancellationToken ct) =>
        await (from r in Of<PayrollRun>()
               join p in Of<PayPeriod>() on r.PayPeriodId equals p.Id
               where r.PayGroupId == run.PayGroupId && r.Id != run.Id && statuses.Contains(r.Status)
                     && (later ? p.StartDate > period.StartDate : p.StartDate < period.StartDate)
               select r.Id).AnyAsync(ct);

    public async Task<RunDto> ApproveAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Submitted);
        if (_scope.UserId == null || _scope.UserId == run.CalculatedById || _scope.UserId == run.SubmittedById)
            throw AppException.Forbidden("Someone else must approve a run you calculated or submitted.");
        if (!run.RulesApproved) throw new AppException("The run was calculated with tax rules that are not approved. Approve the rules, return the run and calculate it again.");
        var period = await PeriodAsync(run, ct);
        // yearly limits are counted from approved pay, so periods are approved in order
        if (await OtherRunAsync(run, period, later: false, new[] { RunStatus.Draft, RunStatus.Submitted }, ct))
            throw new AppException("Approve the earlier periods of this pay group first.");
        if (await OtherRunAsync(run, period, later: true, new[] { RunStatus.Approved, RunStatus.Closed }, ct))
            throw new AppException("A later period is already approved.");
        // figures taken before an earlier period was approved, or before a loan was paid off, are out of date
        if (run.CalculatedAt == null || await (from r in Of<PayrollRun>()
                                              join p in Of<PayPeriod>() on r.PayPeriodId equals p.Id
                                              where r.Id != id && r.ApprovedAt > run.CalculatedAt && p.PayDate <= period.PayDate
                                              select r.Id).AnyAsync(ct))
            throw AppException.Conflict("The figures behind this run changed after it was calculated. Return it and calculate again.");
        // pay brought over from an earlier system must not be paid a second time
        var doubled = await (from o in Of<OpeningFigure>()
                             join s in Of<Payslip>() on o.EmployeeId equals s.EmployeeId
                             where s.RunId == id && o.Year == period.PayDate.Year && o.ThroughMonth >= period.PayDate.Month
                             select o.EmployeeId).Distinct().CountAsync(ct);
        if (doubled > 0)
            throw AppException.Conflict($"{doubled} employee(s) have opening figures that already cover this month. Correct them under Opening balances, then calculate again.");
        var deductions = await (from l in Of<PayslipLine>().AsNoTracking()
                                join s in Of<Payslip>() on l.PayslipId equals s.Id
                                where s.RunId == id && l.SourceId != null
                                select new { Loan = l.SourceId!.Value, l.Amount }).ToListAsync(ct);
        if (deductions.Count > 0)
        {
            var repaid = await Ledgers.LoanRepaidAsync(_db, run.ClientId, run.PayPeriodId, ct);
            var loans = await Of<Loan>().AsNoTracking().ToDictionaryAsync(l => l.Id, ct);
            if (deductions.Any(d => !loans.TryGetValue(d.Loan, out var loan) || loan.Status != LoanStatus.Active || d.Amount > loan.TotalToRepay - repaid.GetValueOrDefault(d.Loan)))
                throw AppException.Conflict("A loan changed after this run was calculated. Return it and calculate again.");
        }
        run.Status = RunStatus.Approved;
        run.ApprovedByName = _scope.UserName;
        run.ApprovedAt = DateTime.UtcNow;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var unnumbered = await Of<Payslip>().Where(s => s.RunId == id && s.Number == null).OrderBy(s => s.EmployeeName).ThenBy(s => s.EmployeeNumber).ToListAsync(ct);
        var issued = await Numbering.IssueAsync(_db, run.ClientId, DocumentTypes.Payslip, unnumbered.Count, period.PayDate, ct);
        for (var i = 0; i < unnumbered.Count; i++) unnumbered[i].Number = issued[i];
        await SaveAsync(run, "payroll.approved", ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<RunDto> ReopenAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Approved);
        var period = await PeriodAsync(run, ct);
        if (await OtherRunAsync(run, period, later: true, new[] { RunStatus.Approved, RunStatus.Closed }, ct))
            throw new AppException("Reopen the later periods first.");
        run.Status = RunStatus.Draft;
        run.SubmittedById = null; run.SubmittedByName = null; run.SubmittedAt = null; run.ApprovedByName = null; run.ApprovedAt = null;
        await SaveAsync(run, "payroll.reopened", ct);
        return await GetAsync(id, ct);
    }

    public async Task<RunDto> CloseAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        Require(run, RunStatus.Approved);
        var period = await PeriodAsync(run, ct);
        period.Status = PeriodStatus.Closed;
        run.Status = RunStatus.Closed;
        run.ClosedAt = DateTime.UtcNow;
        await SaveAsync(run, "payroll.closed", ct);
        return await GetAsync(id, ct);
    }

    // ---- output -------------------------------------------------------------------------------------------------
    public async Task<PayslipDto> PayslipAsync(Guid runId, Guid payslipId, CancellationToken ct)
    {
        var s = await Of<Payslip>().AsNoTracking().Include(x => x.Lines).Include(x => x.Totals).AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == payslipId && x.RunId == runId, ct) ?? throw AppException.NotFound("Payslip");
        _audit.Add("payroll.payslip-viewed", s.EmployeeNumber, s.ClientId);
        await _db.SaveChangesAsync(ct);
        return new PayslipDto(s.Id, s.EmployeeNumber, s.EmployeeName, s.Department, s.JobTitle, s.Error,
            s.Lines.OrderBy(l => l.Position).Select(l => new PayLine(l.Code, l.Name, l.Type, l.Currency, l.Amount)).ToList(),
            s.Totals.OrderBy(t => t.Currency).Select(ToMoney).ToList(), Strings(s.WarningsJson), Strings(s.TraceJson)) { Number = s.Number };
    }

    private async Task<(PayrollRun Run, PayPeriod Period)> ReleasedAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        if (run.Status is not (RunStatus.Approved or RunStatus.Closed)) throw new AppException("Payslips and payment files are available once the run is approved.");
        return (run, await PeriodAsync(run, ct));
    }

    public async Task<FileResult> PayslipPdfAsync(Guid runId, Guid? payslipId, CancellationToken ct)
    {
        var (run, period) = await ReleasedAsync(runId, ct);
        var slips = await Of<Payslip>().AsNoTracking().Include(x => x.Lines).Include(x => x.Totals).AsSplitQuery()
            .Where(x => x.RunId == runId && (payslipId == null || x.Id == payslipId)).OrderBy(x => x.EmployeeName).ToListAsync(ct);
        if (slips.Count == 0) throw AppException.NotFound("Payslip");
        var company = await _db.Clients.AsNoTracking().FirstAsync(c => c.Id == run.ClientId, ct);
        var settings = await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(c => c.ClientId == run.ClientId, ct);
        var general = await GeneralSettingsService.ResolveAsync(_db, run.ClientId, ct);
        var group = await Of<PayGroup>().AsNoTracking().FirstAsync(g => g.Id == run.PayGroupId, ct);
        var heading = new PayslipHeading(company.TradingName ?? company.Name, company.Address, settings?.TaxNumber, group.Name, period.StartDate,
            period.EndDate, period.PayDate, general.PayslipMessage, general.PrimaryColor ?? "#0f766e");
        _audit.Add("payroll.payslips-downloaded", $"{period.Year}/{period.Number}: {(payslipId == null ? $"all {slips.Count}" : slips[0].EmployeeNumber)}", run.ClientId);
        await _db.SaveChangesAsync(ct);
        var name = payslipId == null ? $"payslips-{period.Year}-{period.Number}.pdf" : $"payslip-{period.Year}-{period.Number}-{Safe(slips[0].EmployeeNumber)}.pdf";
        return new FileResult(PayslipPdf.Render(heading, slips), "application/pdf", name);
    }

    private static string Safe(string value) => new(value.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_').ToArray());

    /// <summary>A CSV cell. Text a spreadsheet would run as a formula is neutralised.</summary>
    private static string Cell(string? value, bool text = true)
    {
        var v = value ?? "";
        if (text && v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }

    private static byte[] Csv(StringBuilder text) => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
    private static string Amount(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    public async Task<FileResult> PaymentFileAsync(Guid runId, string currency, PaymentMethod method, CancellationToken ct)
    {
        var (run, period) = await ReleasedAsync(runId, ct);
        var code = (currency ?? "").Trim().ToUpperInvariant();
        var rows = await (from p in Of<PayslipPayment>().AsNoTracking()
                          join s in Of<Payslip>() on p.PayslipId equals s.Id
                          where s.RunId == runId && p.Currency == code && p.Method == method
                          orderby p.BankCode, s.EmployeeName
                          select new { s.EmployeeNumber, s.EmployeeName, Payment = p }).ToListAsync(ct);
        if (rows.Count == 0) throw new AppException($"There are no {method} payments in {code} in this run.");
        var text = new StringBuilder("EmployeeNumber,EmployeeName,BankCode,BankName,BranchCode,AccountName,AccountNumber,Currency,Amount,Reference\r\n");
        foreach (var r in rows)
        {
            var p = r.Payment;
            var number = p.AccountNumberProtected == null ? "" : _protector.Unprotect(p.AccountNumberProtected);
            // account numbers were limited to digits, letters, spaces, + and - when saved, so they are written unchanged
            text.AppendJoin(',', Cell(r.EmployeeNumber), Cell(r.EmployeeName), Cell(p.BankCode), Cell(p.BankName), Cell(p.BranchCode),
                Cell(p.AccountName ?? r.EmployeeName), Cell(number, text: false), code, Amount(p.Amount), $"SAL {period.Year}-{period.Number:00}").Append("\r\n");
        }
        _audit.Add("payroll.payment-file", $"{period.Year}/{period.Number} {code} {method}: {rows.Count} payments, {Amount(rows.Sum(r => r.Payment.Amount))}", run.ClientId);
        await _db.SaveChangesAsync(ct);
        return new FileResult(Csv(text), "text/csv", $"{method.ToString().ToLowerInvariant()}-{code}-{period.Year}-{period.Number}.csv");
    }

    public async Task<RunReport> ReportAsync(Guid id, CancellationToken ct)
    {
        await FindAsync(id, ct);
        var lines = await (from l in Of<PayslipLine>().AsNoTracking()
                           join s in Of<Payslip>() on l.PayslipId equals s.Id
                           where s.RunId == id
                           select new { l.Code, l.Type, l.Currency, l.Amount, s.Id }).ToListAsync(ct);
        var nets = await (from t in Of<PayslipTotal>().AsNoTracking()
                          join s in Of<Payslip>() on t.PayslipId equals s.Id
                          where s.RunId == id
                          select new { s.Department, t.Currency, t.NetPay, s.Id }).ToListAsync(ct);
        return new RunReport(
            lines.GroupBy(l => new { l.Type, l.Code, l.Currency }).OrderBy(g => g.Key.Type).ThenBy(g => g.Key.Code).ThenBy(g => g.Key.Currency)
                .Select(g => new ReportRow($"{g.Key.Type}: {g.Key.Code}", g.Key.Currency, g.Sum(x => x.Amount), g.Select(x => x.Id).Distinct().Count())).ToList(),
            nets.GroupBy(n => new { Department = n.Department ?? "No department", n.Currency }).OrderBy(g => g.Key.Department).ThenBy(g => g.Key.Currency)
                .Select(g => new ReportRow(g.Key.Department, g.Key.Currency, g.Sum(x => x.NetPay), g.Select(x => x.Id).Distinct().Count())).ToList());
    }

    /// <summary>Every payslip line of the run, for checking in a spreadsheet.</summary>
    public async Task<FileResult> SummaryCsvAsync(Guid id, CancellationToken ct)
    {
        var run = await FindAsync(id, ct);
        var period = await PeriodAsync(run, ct);
        var rows = await (from l in Of<PayslipLine>().AsNoTracking()
                          join s in Of<Payslip>() on l.PayslipId equals s.Id
                          where s.RunId == id
                          orderby s.EmployeeName, s.EmployeeNumber, l.Position
                          select new { s.EmployeeNumber, s.EmployeeName, s.Department, l.Code, l.Name, l.Type, l.Currency, l.Amount }).ToListAsync(ct);
        var text = new StringBuilder("EmployeeNumber,EmployeeName,Department,Code,Name,Type,Currency,Amount\r\n");
        foreach (var r in rows)
            text.AppendJoin(',', Cell(r.EmployeeNumber), Cell(r.EmployeeName), Cell(r.Department), Cell(r.Code), Cell(r.Name), r.Type, r.Currency, Amount(r.Amount)).Append("\r\n");
        _audit.Add("payroll.summary-downloaded", $"{period.Year}/{period.Number}", run.ClientId);
        await _db.SaveChangesAsync(ct);
        return new FileResult(Csv(text), "text/csv", $"payroll-{period.Year}-{period.Number}.csv");
    }
}
