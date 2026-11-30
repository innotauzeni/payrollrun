using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

public sealed class PayChangeService : IPayChangeService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public PayChangeService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, IAuditService audit)
    {
        _db = db; _company = company; _scope = scope; _audit = audit;
    }

    private IQueryable<T> Of<T>() where T : class, ITenantOwned
    {
        var id = _company.Require();
        return _db.Set<T>().Where(x => x.ClientId == id);
    }

    public async Task<IReadOnlyList<PickerEmployee>> EmployeesAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return (await Of<Employee>().AsNoTracking().OrderBy(e => e.Surname).ThenBy(e => e.FirstName).ToListAsync(ct))
            .Select(e => new PickerEmployee(e.Id, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", e.PayGroupId, e.TerminationDate == null || e.TerminationDate >= today)).ToList();
    }

    // ---- one-off amounts of a run --------------------------------------------------------------------------------
    private async Task<PayrollRun> DraftAsync(Guid runId, CancellationToken ct)
    {
        var run = await Of<PayrollRun>().FirstOrDefaultAsync(r => r.Id == runId, ct) ?? throw AppException.NotFound("Payroll run");
        return run.Status == RunStatus.Draft ? run : throw AppException.Conflict("One-off pay can only be added to a draft run.");
    }

    /// <summary>The figures no longer match the inputs.</summary>
    private static void Stale(PayrollRun run)
    {
        run.CalculatedAt = null;
        run.Version++;
    }

    public async Task<IReadOnlyList<AdjustmentDto>> AdjustmentsAsync(Guid runId, CancellationToken ct)
    {
        if (!await Of<PayrollRun>().AnyAsync(r => r.Id == runId, ct)) throw AppException.NotFound("Payroll run");
        var rows = await Of<RunAdjustment>().AsNoTracking().Where(a => a.RunId == runId).ToListAsync(ct);
        var people = await Of<Employee>().AsNoTracking().ToDictionaryAsync(e => e.Id, ct);
        var codes = await Of<TransactionCode>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        return rows.Select(a =>
        {
            var e = people[a.EmployeeId];
            var c = codes[a.TransactionCodeId];
            return new AdjustmentDto(a.Id, e.Id, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", c.Id, c.Code, c.Name, c.Type, a.Currency, a.Amount, a.Note);
        }).OrderBy(a => a.EmployeeName).ThenBy(a => a.Code).ToList();
    }

    public async Task<IReadOnlyList<AdjustmentDto>> AddAdjustmentAsync(Guid runId, SaveRunAdjustmentRequest r, CancellationToken ct)
    {
        var run = await DraftAsync(runId, ct);
        var employee = await Of<Employee>().FirstOrDefaultAsync(e => e.Id == r.EmployeeId, ct) ?? throw AppException.NotFound("Employee");
        if (employee.PayGroupId != run.PayGroupId) throw new AppException("The employee is not in this run's pay group.");
        var code = await Of<TransactionCode>().FirstOrDefaultAsync(c => c.Id == r.TransactionCodeId && c.IsActive, ct) ?? throw AppException.NotFound("Code");
        var currency = (r.Currency ?? "").Trim().ToUpperInvariant();
        if (!await Of<Currency>().AnyAsync(c => c.Code == currency && c.IsActive, ct)) throw new AppException("Choose an active currency.");
        if (r.Amount <= 0 || r.Amount > 1_000_000_000m || decimal.Round(r.Amount, 2) != r.Amount) throw new AppException("Enter an amount above zero.");
        _db.RunAdjustments.Add(new RunAdjustment
        {
            ClientId = run.ClientId, RunId = runId, EmployeeId = employee.Id, TransactionCodeId = code.Id, Currency = currency, Amount = r.Amount,
            Note = Guard.Optional(r.Note, "Note", 200),
        });
        Stale(run);
        _audit.Add("payroll.one-off-added", $"{employee.EmployeeNumber}: {code.Code} {currency} {r.Amount:0.00}", run.ClientId);
        await _db.SaveChangesAsync(ct);
        return await AdjustmentsAsync(runId, ct);
    }

    public async Task<IReadOnlyList<AdjustmentDto>> RemoveAdjustmentAsync(Guid runId, Guid id, CancellationToken ct)
    {
        var run = await DraftAsync(runId, ct);
        var row = await Of<RunAdjustment>().FirstOrDefaultAsync(a => a.Id == id && a.RunId == runId, ct) ?? throw AppException.NotFound("One-off pay");
        _db.RunAdjustments.Remove(row);
        Stale(run);
        _audit.Add("payroll.one-off-removed", $"{row.Currency} {row.Amount:0.00}", run.ClientId);
        await _db.SaveChangesAsync(ct);
        return await AdjustmentsAsync(runId, ct);
    }

    /// <summary>A code the application needs, created the first time with ordinary earning flags.</summary>
    private async Task<TransactionCode> EarningCodeAsync(string value, string name, CancellationToken ct)
    {
        var code = await Of<TransactionCode>().FirstOrDefaultAsync(c => c.Code == value, ct);
        if (code == null)
            _db.TransactionCodes.Add(code = new TransactionCode
            {
                ClientId = _company.Require(), Code = value, Name = name, Type = CodeType.Earning, Method = CalcMethod.FixedAmount,
                Taxable = true, Pensionable = true, NssaApplicable = true, LevyApplicable = true,
            });
        return code.Type == CodeType.Earning ? code : throw new AppException($"The code {value} exists but is not an earning.");
    }

    // ---- pay increases and backpay -------------------------------------------------------------------------------
    public async Task<IReadOnlyList<IncreaseRow>> IncreaseAsync(IncreaseRequest r, bool apply, CancellationToken ct)
    {
        var company = _company.Require();
        if ((r.EmployeeId == null) == (r.PayGroupId == null)) throw new AppException("Choose either one employee or a pay group.");
        if (!Enum.IsDefined(r.Mode) || r.Value <= 0 || (r.Mode == IncreaseMode.Percent ? r.Value > 1000 : r.Value > 1_000_000_000m))
            throw new AppException("Enter the percentage, or the new amount.");
        if (r.Mode == IncreaseMode.NewAmount && r.EmployeeId == null) throw new AppException("A new amount is given to one employee at a time.");
        if (r.EffectiveDate.Year is < 2000 or > 2100) throw new AppException("Enter the date the increase applies from.");
        var currency = (r.Currency ?? "").Trim().ToUpperInvariant();
        var run = r.RunId == null ? null : await DraftAsync(r.RunId.Value, ct);

        var staff = await Of<Employee>()
            .Where(e => (e.Id == r.EmployeeId || e.PayGroupId == r.PayGroupId) && (e.TerminationDate == null || e.TerminationDate >= r.EffectiveDate))
            .OrderBy(e => e.Surname).ToListAsync(ct);
        if (staff.Count == 0) throw new AppException("Nobody to change.");
        var basic = await Of<TransactionCode>().FirstAsync(c => c.Code == CompanyDefaults.BasicCode, ct);
        var ids = staff.Select(e => e.Id).ToList();
        var items = (await Of<RecurringItem>().Where(i => i.TransactionCodeId == basic.Id && i.Currency == currency && ids.Contains(i.EmployeeId)).ToListAsync(ct))
            .ToLookup(i => i.EmployeeId);
        var paid = await (from s in Of<Payslip>().AsNoTracking()
                          join x in Of<PayrollRun>() on s.RunId equals x.Id
                          join p in Of<PayPeriod>() on x.PayPeriodId equals p.Id
                          where ids.Contains(s.EmployeeId) && (x.Status == RunStatus.Approved || x.Status == RunStatus.Closed) && p.EndDate >= r.EffectiveDate
                          select new { s.EmployeeId, p.StartDate, p.EndDate }).ToListAsync(ct);
        var backpayCode = apply && run != null ? await EarningCodeAsync("BACKPAY", "Backpay", ct) : null;

        var result = new List<IncreaseRow>();
        foreach (var e in staff)
        {
            var name = $"{e.Surname}, {e.FirstName}";
            var mine = items[e.Id].ToList();
            var current = mine.FirstOrDefault(i => i.StartDate <= r.EffectiveDate && (i.EndDate == null || i.EndDate >= r.EffectiveDate));
            var skipped = current == null ? $"No {currency} basic pay on that date."
                : mine.Any(i => i.StartDate > r.EffectiveDate) ? "A later change already exists." : null;
            if (skipped != null) { result.Add(new IncreaseRow(e.Id, e.EmployeeNumber, name, current?.Amount, null, 0, skipped)); continue; }

            var old = current!.Amount!.Value;
            var now = r.Mode == IncreaseMode.NewAmount ? PayCalculator.Round(r.Value) : PayCalculator.Round(old * (1 + r.Value / 100));
            // the difference for each approved period already paid, by the days from the effective date
            var backpay = paid.Where(p => p.EmployeeId == e.Id).Sum(p =>
            {
                var from = r.EffectiveDate > p.StartDate ? r.EffectiveDate : p.StartDate;
                var to = e.TerminationDate < p.EndDate ? e.TerminationDate.Value : p.EndDate;
                var days = Math.Max(0, to.DayNumber - from.DayNumber + 1);
                return PayCalculator.Round((now - old) * days / (p.EndDate.DayNumber - p.StartDate.DayNumber + 1));
            });
            var note = backpay > 0 && run != null && e.PayGroupId != run.PayGroupId ? "Backpay not added: the run is for another pay group." : null;
            result.Add(new IncreaseRow(e.Id, e.EmployeeNumber, name, old, now, backpay, note));
            if (!apply) continue;

            var before = EmployeeRules.Describe(current);
            var end = current.EndDate;
            if (current.StartDate == r.EffectiveDate) current.Amount = now;
            else
            {
                current.EndDate = r.EffectiveDate.AddDays(-1);
                _db.RecurringItems.Add(new RecurringItem
                {
                    ClientId = company, EmployeeId = e.Id, TransactionCodeId = basic.Id, Currency = currency, Amount = now, StartDate = r.EffectiveDate, EndDate = end,
                });
            }
            _db.EmployeeChanges.Add(new EmployeeChange
            {
                ClientId = company, EmployeeId = e.Id, Field = $"BASIC {currency}", IsPayData = true, UserName = _scope.UserName,
                OldValue = before, NewValue = $"amount {now:0.##} from {r.EffectiveDate:yyyy-MM-dd}",
            });
            if (backpayCode != null && backpay > 0 && e.PayGroupId == run!.PayGroupId)
                _db.RunAdjustments.Add(new RunAdjustment
                {
                    ClientId = company, RunId = run.Id, EmployeeId = e.Id, TransactionCodeId = backpayCode.Id, Currency = currency, Amount = backpay,
                    Note = $"Increase from {r.EffectiveDate:yyyy-MM-dd}",
                });
        }
        if (!apply) return result;
        if (run != null) Stale(run);
        _audit.Add("pay.increase", $"{(r.Mode == IncreaseMode.Percent ? r.Value + "%" : "new amount")} {currency} from {r.EffectiveDate:yyyy-MM-dd}: {result.Count(x => x.NewAmount != null)} employees", company);
        await _db.SaveChangesAsync(ct);
        return result;
    }

    // ---- ending employment ---------------------------------------------------------------------------------------
    public async Task<FinalPayDto> FinalPayAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        var company = _company.Require();
        var employee = await Of<Employee>().FirstOrDefaultAsync(e => e.Id == employeeId, ct) ?? throw AppException.NotFound("Employee");
        if (date < employee.HireDate || date.Year > 2100) throw new AppException("The date is before the employee was hired.");
        var monthStart = new DateOnly(date.Year, date.Month, 1);
        var working = WorkingDays.Count(monthStart, monthStart.AddMonths(1).AddDays(-1), await Ledgers.HolidaysAsync(_db, company, ct));

        var paidTypes = await Of<LeaveType>().Where(t => t.IsPaid && t.IsActive).Select(t => t.Id).ToListAsync(ct);
        // as if employment ended on that date
        var balances = (await Ledgers.LeaveBalancesAsync(_db, company, date, employeeId, ct)).Where(b => paidTypes.Contains(b.LeaveTypeId))
            .Select(b => new FinalPayLeave(b.LeaveTypeId, b.LeaveType, b.Balance)).ToList();
        var basicId = await Of<TransactionCode>().Where(c => c.Code == CompanyDefaults.BasicCode).Select(c => c.Id).FirstAsync(ct);
        var basic = (await Of<RecurringItem>().AsNoTracking().Where(i => i.EmployeeId == employeeId && i.TransactionCodeId == basicId
                && i.StartDate <= date && (i.EndDate == null || i.EndDate >= date)).ToListAsync(ct))
            .Select(i => new FinalPayAmount(i.Currency, i.Amount ?? 0, working == 0 ? 0 : PayCalculator.Round((i.Amount ?? 0) / working))).ToList();
        var repaid = await Ledgers.LoanRepaidAsync(_db, company, null, ct);
        var loans = (await Of<Loan>().AsNoTracking().Where(l => l.EmployeeId == employeeId).ToListAsync(ct))
            .Select(l => new FinalPayLoan(l.Name, l.Currency, l.TotalToRepay - repaid.GetValueOrDefault(l.Id))).Where(l => l.Balance > 0).ToList();
        return new FinalPayDto(working, balances, basic, loans);
    }

    public async Task EndEmploymentAsync(Guid employeeId, EndEmploymentRequest r, CancellationToken ct)
    {
        var company = _company.Require();
        var employee = await Of<Employee>().FirstOrDefaultAsync(e => e.Id == employeeId, ct) ?? throw AppException.NotFound("Employee");
        var figures = await FinalPayAsync(employeeId, r.Date, ct);
        var reason = Guard.Required(r.Reason, "Reason", 300);
        var run = r.RunId == null ? null : await DraftAsync(r.RunId.Value, ct);
        if (run != null && run.PayGroupId != employee.PayGroupId) throw new AppException("The run is for another pay group.");
        if (r.EncashDays < 0 || decimal.Round(r.EncashDays, 2) != r.EncashDays) throw new AppException("Enter the days to pay out.");
        if (r.EncashDays > 0)
        {
            if (run == null) throw new AppException("Choose the draft run that pays the leave.");
            var leave = figures.Leave.FirstOrDefault(l => l.LeaveTypeId == r.LeaveTypeId) ?? throw new AppException("Choose the paid leave to pay out.");
            if (r.EncashDays > leave.Days) throw new AppException($"Only {leave.Days:0.##} days are available.");
            var code = await EarningCodeAsync("LEAVEPAY", "Leave pay on leaving", ct);
            foreach (var pay in figures.Basic.Where(b => b.Basic > 0 && figures.WorkingDaysInMonth > 0))
                _db.RunAdjustments.Add(new RunAdjustment
                {
                    ClientId = company, RunId = run.Id, EmployeeId = employee.Id, TransactionCodeId = code.Id, Currency = pay.Currency,
                    Amount = PayCalculator.Round(pay.Basic * r.EncashDays / figures.WorkingDaysInMonth), Note = $"{r.EncashDays:0.##} days of {leave.LeaveType}",
                });
            _db.LeaveAdjustments.Add(new LeaveAdjustment
            {
                ClientId = company, EmployeeId = employee.Id, LeaveTypeId = leave.LeaveTypeId, Date = r.Date, Days = -r.EncashDays, Reason = "Paid out on leaving",
            });
        }
        if (r.SettleLoans)
            foreach (var loan in await Of<Loan>().Where(l => l.EmployeeId == employeeId).ToListAsync(ct))
            {
                loan.DeductInFull = true;
                loan.Status = LoanStatus.Active;
            }
        _db.EmployeeChanges.Add(new EmployeeChange
        {
            ClientId = company, EmployeeId = employee.Id, Field = "Termination date", UserName = _scope.UserName,
            OldValue = employee.TerminationDate?.ToString("yyyy-MM-dd"), NewValue = $"{r.Date:yyyy-MM-dd}: {reason}",
        });
        employee.TerminationDate = r.Date;
        employee.TerminationReason = reason;
        if (run != null) Stale(run);
        _audit.Add("employee.ended", $"{employee.EmployeeNumber} on {r.Date:yyyy-MM-dd}", company);
        await _db.SaveChangesAsync(ct);
    }

    // ---- gross-up --------------------------------------------------------------------------------------------------
    /// <summary>Searches for the basic pay in one currency that leaves the wanted net pay in that currency.</summary>
    public async Task<GrossUpDto> GrossUpAsync(Guid employeeId, GrossUpRequest r, CancellationToken ct)
    {
        var company = _company.Require();
        var employee = await Of<Employee>().AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId, ct) ?? throw AppException.NotFound("Employee");
        var period = await Of<PayPeriod>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.PayPeriodId && p.PayGroupId == employee.PayGroupId, ct)
            ?? throw AppException.NotFound("Pay period");
        var currency = (r.Currency ?? "").Trim().ToUpperInvariant();
        if (r.TargetNet is <= 0 or > 100_000_000m) throw new AppException("Enter the net pay wanted.");
        var context = await PayContext.LoadAsync(_db, company, period, employee.Id, null, ct);
        try
        {
            decimal Net(decimal basic) => context.Calculate(employee, null, (currency, basic)).Totals.FirstOrDefault(t => t.Currency == currency)?.NetPay ?? 0;
            decimal low = 0, high = r.TargetNet * 4 + 10_000;
            if (Net(high) < r.TargetNet) throw new AppException("That net pay cannot be reached.");
            while (high - low > 0.01m)
            {
                var middle = PayCalculator.Round((low + high) / 2);
                if (middle <= low || middle >= high) break;
                if (Net(middle) < r.TargetNet) low = middle;
                else high = middle;
            }
            _audit.Add("pay.gross-up", $"{employee.EmployeeNumber}: net {currency} {r.TargetNet:0.00}", company);
            await _db.SaveChangesAsync(ct);
            return new GrossUpDto(high, Net(high));
        }
        catch (PayCalculationException ex) { throw new AppException(ex.Message); }
    }
}
