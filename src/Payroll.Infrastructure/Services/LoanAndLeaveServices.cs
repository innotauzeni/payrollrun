using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>Balances worked out from what has actually happened.</summary>
public static class Ledgers
{
    /// <summary>
    /// Payroll deductions per loan from approved and closed runs. exceptPeriod leaves out the period being calculated.
    /// </summary>
    public static async Task<List<(Guid LoanId, DateOnly PayDate, decimal Amount)>> LoanDeductionsAsync(PayrollDbContext db, Guid company, Guid? exceptPeriod, CancellationToken ct)
    {
        var rows = await (from l in db.PayslipLines.AsNoTracking()
                          join s in db.Payslips on l.PayslipId equals s.Id
                          join r in db.PayrollRuns on s.RunId equals r.Id
                          join p in db.PayPeriods on r.PayPeriodId equals p.Id
                          where l.ClientId == company && l.SourceId != null && (r.Status == RunStatus.Approved || r.Status == RunStatus.Closed)
                                && (exceptPeriod == null || p.Id != exceptPeriod)
                          select new { Loan = l.SourceId!.Value, p.PayDate, l.Amount }).ToListAsync(ct);
        return rows.Select(x => (x.Loan, x.PayDate, x.Amount)).ToList();
    }

    public static async Task<Dictionary<Guid, decimal>> LoanRepaidAsync(PayrollDbContext db, Guid company, Guid? exceptPeriod, CancellationToken ct)
    {
        var paid = await db.LoanPayments.AsNoTracking().Where(p => p.ClientId == company).Select(p => new { p.LoanId, p.Amount }).ToListAsync(ct);
        return (await LoanDeductionsAsync(db, company, exceptPeriod, ct)).Select(d => new { d.LoanId, d.Amount }).Concat(paid)
            .GroupBy(x => x.LoanId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
    }

    public static async Task<HashSet<DateOnly>> HolidaysAsync(PayrollDbContext db, Guid company, CancellationToken ct) =>
        (await db.PublicHolidays.AsNoTracking().Where(h => h.ClientId == company).Select(h => h.Date).ToListAsync(ct)).ToHashSet();

    public static async Task<List<LeaveBalanceDto>> LeaveBalancesAsync(PayrollDbContext db, Guid company, DateOnly asAt, Guid? employeeId, CancellationToken ct)
    {
        var types = await db.LeaveTypes.AsNoTracking().Where(t => t.ClientId == company && t.IsActive).OrderBy(t => t.Code).ToListAsync(ct);
        var staff = await db.Employees.AsNoTracking()
            .Where(e => e.ClientId == company && (employeeId == null ? e.TerminationDate == null || e.TerminationDate >= asAt : e.Id == employeeId))
            .OrderBy(e => e.Surname).ThenBy(e => e.FirstName).ToListAsync(ct);
        var entries = await db.LeaveEntries.AsNoTracking()
            .Where(x => x.ClientId == company && (employeeId == null || x.EmployeeId == employeeId) && (x.Status == LeaveStatus.Approved || x.Status == LeaveStatus.Pending))
            .ToListAsync(ct);
        var adjustments = await db.LeaveAdjustments.AsNoTracking()
            .Where(x => x.ClientId == company && (employeeId == null || x.EmployeeId == employeeId) && x.Date <= asAt).ToListAsync(ct);

        return (from e in staff
                from t in types
                let start = t.AccrueFrom > e.HireDate ? t.AccrueFrom.Value : e.HireDate
                let until = e.TerminationDate < asAt ? e.TerminationDate.Value : asAt
                let earned = PayCalculator.Round(WorkingDays.CompletedMonths(start, until) * t.DaysPerYear / 12)
                let adjusted = adjustments.Where(a => a.EmployeeId == e.Id && a.LeaveTypeId == t.Id).Sum(a => a.Days)
                let mine = entries.Where(x => x.EmployeeId == e.Id && x.LeaveTypeId == t.Id && x.StartDate >= start).ToList()
                // all approved leave counts, also leave booked for later
                let taken = mine.Where(x => x.Status == LeaveStatus.Approved).Sum(x => x.Days)
                let pending = mine.Where(x => x.Status == LeaveStatus.Pending).Sum(x => x.Days)
                select new LeaveBalanceDto(e.Id, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", t.Id, t.Name, earned, adjusted, taken, pending, earned + adjusted - taken))
            .ToList();
    }
}

public sealed class LoanService : ILoanService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public LoanService(PayrollDbContext db, ICompanyContext company, IAuditService audit) { _db = db; _company = company; _audit = audit; }

    private async Task<Loan> FindAsync(Guid id, CancellationToken ct)
    {
        var company = _company.Require();
        return await _db.Loans.FirstOrDefaultAsync(l => l.Id == id && l.ClientId == company, ct) ?? throw AppException.NotFound("Loan");
    }

    public async Task<IReadOnlyList<LoanDto>> ListAsync(CancellationToken ct)
    {
        var company = _company.Require();
        var loans = await _db.Loans.AsNoTracking().Where(l => l.ClientId == company).ToListAsync(ct);
        var people = await _db.Employees.AsNoTracking().Where(e => e.ClientId == company).ToDictionaryAsync(e => e.Id, ct);
        var repaid = await Ledgers.LoanRepaidAsync(_db, company, null, ct);
        return loans.Select(l =>
        {
            var e = people[l.EmployeeId];
            var paid = repaid.GetValueOrDefault(l.Id);
            return new LoanDto(l.Id, l.EmployeeId, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", l.Name, l.Currency, l.Principal, l.TotalToRepay,
                l.Instalment, l.IssuedOn, l.FirstDeduction, l.Status, l.DeductInFull, paid, l.TotalToRepay - paid) { Number = l.Number };
        }).OrderByDescending(l => l.Balance > 0).ThenBy(l => l.EmployeeName).ThenByDescending(l => l.IssuedOn).ToList();
    }

    public async Task<LoanDto> SaveAsync(Guid? id, SaveLoanRequest r, CancellationToken ct)
    {
        var company = _company.Require();
        Loan loan;
        if (id == null) loan = new Loan { ClientId = company };
        else loan = await FindAsync(id.Value, ct);
        if (!await _db.Employees.AnyAsync(e => e.Id == r.EmployeeId && e.ClientId == company, ct)) throw AppException.NotFound("Employee");
        var currency = (r.Currency ?? "").Trim().ToUpperInvariant();
        if (!await _db.Currencies.AnyAsync(c => c.ClientId == company && c.Code == currency && c.IsActive, ct)) throw new AppException("Choose an active currency.");
        static bool Money(decimal v) => v > 0 && v <= 1_000_000_000m && decimal.Round(v, 2) == v;
        if (!Money(r.Principal) || !Money(r.TotalToRepay) || !Money(r.Instalment)) throw new AppException("Amounts must be above zero, with at most two decimals.");
        if (r.TotalToRepay < r.Principal) throw new AppException("The total to repay cannot be less than the amount lent.");
        if (r.FirstDeduction < r.IssuedOn) throw new AppException("Deductions cannot start before the loan is issued.");
        if (!Enum.IsDefined(r.Status)) throw new AppException("Unknown status.");
        var repaid = id == null ? 0 : (await Ledgers.LoanRepaidAsync(_db, company, null, ct)).GetValueOrDefault(loan.Id);
        if (repaid > 0 && (r.EmployeeId != loan.EmployeeId || currency != loan.Currency)) throw new AppException("A loan with repayments keeps its employee and currency.");
        if (r.TotalToRepay < repaid) throw new AppException($"{repaid:0.00} has already been repaid.");

        loan.EmployeeId = r.EmployeeId; loan.Name = Guard.Required(r.Name, "Name", 100); loan.Currency = currency; loan.Principal = r.Principal;
        loan.TotalToRepay = r.TotalToRepay; loan.Instalment = r.Instalment; loan.IssuedOn = r.IssuedOn; loan.FirstDeduction = r.FirstDeduction; loan.Status = r.Status;
        if (id == null) _db.Loans.Add(loan);
        _audit.Add("loan.saved", $"{loan.Name} {currency} {loan.TotalToRepay:0.00}, instalment {loan.Instalment:0.00}, {loan.Status}", company);
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(ct)).First(l => l.Id == loan.Id);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var loan = await FindAsync(id, ct);
        if ((await Ledgers.LoanRepaidAsync(_db, loan.ClientId, null, ct)).GetValueOrDefault(id) > 0
            || await _db.PayslipLines.AnyAsync(l => l.ClientId == loan.ClientId && l.SourceId == id, ct))
            throw AppException.Conflict("This loan has repayments or appears on a payroll run. Suspend it instead.");
        _db.Loans.Remove(loan);
        _audit.Add("loan.deleted", loan.Name, loan.ClientId);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<LoanEntryDto>> StatementAsync(Guid id, CancellationToken ct)
    {
        var loan = await FindAsync(id, ct);
        var rows = (await Ledgers.LoanDeductionsAsync(_db, loan.ClientId, null, ct)).Where(d => d.LoanId == id)
            .Select(d => (Date: d.PayDate, Text: "Payroll deduction", d.Amount))
            .Concat((await _db.LoanPayments.AsNoTracking().Where(p => p.LoanId == id).ToListAsync(ct))
                .Select(p => (Date: p.PaidOn, Text: p.Note ?? "Payment outside payroll", p.Amount)))
            .OrderBy(x => x.Date).ToList();
        var balance = loan.TotalToRepay;
        var statement = new List<LoanEntryDto> { new(loan.IssuedOn, "Loan issued", loan.TotalToRepay, balance) };
        foreach (var row in rows) statement.Add(new LoanEntryDto(row.Date, row.Text, -row.Amount, balance -= row.Amount));
        return statement;
    }

    public async Task<LoanDto> PayAsync(Guid id, LoanPaymentRequest r, CancellationToken ct)
    {
        var loan = await FindAsync(id, ct);
        var balance = loan.TotalToRepay - (await Ledgers.LoanRepaidAsync(_db, loan.ClientId, null, ct)).GetValueOrDefault(id);
        if (r.Amount <= 0 || r.Amount > balance || decimal.Round(r.Amount, 2) != r.Amount)
            throw new AppException($"Enter an amount above zero and no more than the balance of {balance:0.00}.");
        if (r.PaidOn < loan.IssuedOn) throw new AppException("The payment cannot be before the loan was issued.");
        _db.LoanPayments.Add(new LoanPayment { ClientId = loan.ClientId, LoanId = id, PaidOn = r.PaidOn, Amount = r.Amount, Note = Guard.Optional(r.Note, "Note", 200) });
        _audit.Add("loan.payment", $"{loan.Name}: {r.Amount:0.00}", loan.ClientId);
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(ct)).First(l => l.Id == id);
    }
}

public sealed class LeaveService : ILeaveService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public LeaveService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, IAuditService audit)
    {
        _db = db; _company = company; _scope = scope; _audit = audit;
    }

    private IQueryable<T> Of<T>() where T : class, ITenantOwned
    {
        var id = _company.Require();
        return _db.Set<T>().Where(x => x.ClientId == id);
    }

    private async Task SaveAsync(string action, string detail, CancellationToken ct)
    {
        _audit.Add(action, detail, _company.Require());
        await _db.SaveChangesAsync(ct);
    }

    private static LeaveTypeDto ToDto(LeaveType t) => new(t.Id, t.Code, t.Name, t.DaysPerYear, t.IsPaid, t.AllowNegative, t.AccrueFrom, t.IsActive);

    public async Task<IReadOnlyList<LeaveTypeDto>> TypesAsync(CancellationToken ct) =>
        (await Of<LeaveType>().AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<LeaveTypeDto> SaveTypeAsync(Guid? id, SaveLeaveTypeRequest r, CancellationToken ct)
    {
        LeaveType type;
        if (id == null) _db.LeaveTypes.Add(type = new LeaveType { ClientId = _company.Require() });
        else type = await Of<LeaveType>().FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw AppException.NotFound("Leave type");
        var code = Guard.Required(r.Code, "Code", 20).ToUpperInvariant();
        if (await Of<LeaveType>().AnyAsync(t => t.Id != type.Id && t.Code == code, ct)) throw AppException.Conflict($"The code {code} is already used.");
        if (r.DaysPerYear is < 0 or > 366 || decimal.Round(r.DaysPerYear, 2) != r.DaysPerYear) throw new AppException("Days per year lie between 0 and 366.");
        type.Code = code; type.Name = Guard.Required(r.Name, "Name", 200); type.DaysPerYear = r.DaysPerYear; type.IsPaid = r.IsPaid;
        type.AllowNegative = r.AllowNegative || !r.IsPaid; type.AccrueFrom = r.AccrueFrom; type.IsActive = r.IsActive;
        await SaveAsync("leave.type-saved", $"{code}: {r.DaysPerYear} days, {(r.IsPaid ? "paid" : "unpaid")}", ct);
        return ToDto(type);
    }

    public async Task DeleteTypeAsync(Guid id, CancellationToken ct)
    {
        var type = await Of<LeaveType>().FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw AppException.NotFound("Leave type");
        if (await Of<LeaveEntry>().AnyAsync(x => x.LeaveTypeId == id, ct) || await Of<LeaveAdjustment>().AnyAsync(x => x.LeaveTypeId == id, ct))
            throw AppException.Conflict("Leave has been recorded against this type. Make it inactive instead.");
        _db.LeaveTypes.Remove(type);
        await SaveAsync("leave.type-deleted", type.Code, ct);
    }

    public async Task<IReadOnlyList<HolidayDto>> HolidaysAsync(CancellationToken ct) =>
        (await Of<PublicHoliday>().AsNoTracking().OrderByDescending(h => h.Date).ToListAsync(ct)).Select(h => new HolidayDto(h.Id, h.Date, h.Name)).ToList();

    public async Task<HolidayDto> SaveHolidayAsync(Guid? id, SaveHolidayRequest r, CancellationToken ct)
    {
        PublicHoliday holiday;
        if (id == null) _db.PublicHolidays.Add(holiday = new PublicHoliday { ClientId = _company.Require() });
        else holiday = await Of<PublicHoliday>().FirstOrDefaultAsync(h => h.Id == id, ct) ?? throw AppException.NotFound("Holiday");
        if (r.Date.Year is < 2000 or > 2100) throw new AppException("Enter the date.");
        if (await Of<PublicHoliday>().AnyAsync(h => h.Id != holiday.Id && h.Date == r.Date, ct)) throw AppException.Conflict("There is already a holiday on that date.");
        holiday.Date = r.Date;
        holiday.Name = Guard.Required(r.Name, "Name", 100);
        await SaveAsync("leave.holiday-saved", $"{r.Date:yyyy-MM-dd} {holiday.Name}", ct);
        return new HolidayDto(holiday.Id, holiday.Date, holiday.Name);
    }

    public async Task DeleteHolidayAsync(Guid id, CancellationToken ct)
    {
        var holiday = await Of<PublicHoliday>().FirstOrDefaultAsync(h => h.Id == id, ct) ?? throw AppException.NotFound("Holiday");
        _db.PublicHolidays.Remove(holiday);
        await SaveAsync("leave.holiday-deleted", $"{holiday.Date:yyyy-MM-dd}", ct);
    }

    public async Task<IReadOnlyList<LeaveDto>> ListAsync(CancellationToken ct)
    {
        var entries = await Of<LeaveEntry>().AsNoTracking().OrderByDescending(x => x.StartDate).Take(2000).ToListAsync(ct);
        var people = await Of<Employee>().AsNoTracking().ToDictionaryAsync(e => e.Id, ct);
        var types = await Of<LeaveType>().AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        return entries.Select(x =>
        {
            var e = people[x.EmployeeId];
            var t = types[x.LeaveTypeId];
            return new LeaveDto(x.Id, x.EmployeeId, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", t.Id, t.Name, t.IsPaid, x.StartDate, x.EndDate, x.Days,
                x.Status, x.Note, x.RecordedBy, x.DecidedBy) { Number = x.Number };
        }).ToList();
    }

    public async Task<LeaveDto> SaveAsync(Guid? id, SaveLeaveRequest r, CancellationToken ct)
    {
        var company = _company.Require();
        LeaveEntry entry;
        if (id == null) entry = new LeaveEntry { ClientId = company, RecordedBy = _scope.UserName };
        else entry = await Of<LeaveEntry>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Leave");
        if (entry.Status != LeaveStatus.Pending) throw AppException.Conflict("Only pending leave can be changed. Cancel it and record it again.");
        var employee = await Of<Employee>().FirstOrDefaultAsync(e => e.Id == r.EmployeeId, ct) ?? throw AppException.NotFound("Employee");
        var type = await Of<LeaveType>().FirstOrDefaultAsync(t => t.Id == r.LeaveTypeId && t.IsActive, ct) ?? throw AppException.NotFound("Leave type");
        if (r.EndDate < r.StartDate || r.EndDate.DayNumber - r.StartDate.DayNumber > 366) throw new AppException("Check the first and last day of leave.");
        if (r.StartDate < employee.HireDate || r.EndDate > employee.TerminationDate) throw new AppException("The leave falls outside the employment dates.");
        var days = WorkingDays.Count(r.StartDate, r.EndDate, await Ledgers.HolidaysAsync(_db, company, ct));
        if (days == 0) throw new AppException("Those dates have no working days.");
        if (await Of<LeaveEntry>().AnyAsync(x => x.Id != entry.Id && x.EmployeeId == employee.Id && (x.Status == LeaveStatus.Pending || x.Status == LeaveStatus.Approved)
                                                 && x.StartDate <= r.EndDate && x.EndDate >= r.StartDate, ct))
            throw AppException.Conflict("The employee already has leave on some of those days.");
        entry.EmployeeId = employee.Id; entry.LeaveTypeId = type.Id; entry.StartDate = r.StartDate; entry.EndDate = r.EndDate; entry.Days = days;
        entry.Note = Guard.Optional(r.Note, "Note", 300);
        if (id == null) _db.LeaveEntries.Add(entry);
        await SaveAsync("leave.recorded", $"{employee.EmployeeNumber} {type.Code} {r.StartDate:yyyy-MM-dd} to {r.EndDate:yyyy-MM-dd}: {days} days", ct);
        return (await ListAsync(ct)).First(x => x.Id == entry.Id);
    }

    public async Task<LeaveDto> DecideAsync(Guid id, LeaveStatus status, CancellationToken ct)
    {
        var entry = await Of<LeaveEntry>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Leave");
        var allowed = status is LeaveStatus.Approved or LeaveStatus.Rejected ? entry.Status == LeaveStatus.Pending
            : status == LeaveStatus.Cancelled && entry.Status is LeaveStatus.Pending or LeaveStatus.Approved;
        if (!allowed) throw AppException.Conflict($"Leave that is {entry.Status.ToString().ToLowerInvariant()} cannot become {status.ToString().ToLowerInvariant()}.");
        if (status == LeaveStatus.Approved)
        {
            var type = await Of<LeaveType>().FirstAsync(t => t.Id == entry.LeaveTypeId, ct);
            if (!type.AllowNegative)
            {
                var balance = (await Ledgers.LeaveBalancesAsync(_db, entry.ClientId, entry.StartDate, entry.EmployeeId, ct))
                    .FirstOrDefault(b => b.LeaveTypeId == type.Id)?.Balance ?? 0;
                if (balance < entry.Days) throw new AppException($"Not enough leave: {balance:0.##} days are available on the first day, {entry.Days:0.##} are asked for.");
            }
        }
        entry.Status = status;
        entry.DecidedBy = _scope.UserName;
        await SaveAsync($"leave.{status.ToString().ToLowerInvariant()}", $"{entry.StartDate:yyyy-MM-dd}: {entry.Days} days", ct);
        return (await ListAsync(ct)).First(x => x.Id == id);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var entry = await Of<LeaveEntry>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Leave");
        if (entry.Status == LeaveStatus.Approved) throw AppException.Conflict("Cancel approved leave rather than deleting it.");
        _db.LeaveEntries.Remove(entry);
        await SaveAsync("leave.deleted", $"{entry.StartDate:yyyy-MM-dd}: {entry.Days} days", ct);
    }

    public async Task<IReadOnlyList<LeaveBalanceDto>> BalancesAsync(DateOnly asAt, Guid? employeeId, CancellationToken ct) =>
        await Ledgers.LeaveBalancesAsync(_db, _company.Require(), asAt, employeeId, ct);

    public async Task AdjustAsync(SaveAdjustmentRequest r, CancellationToken ct)
    {
        var employee = await Of<Employee>().FirstOrDefaultAsync(e => e.Id == r.EmployeeId, ct) ?? throw AppException.NotFound("Employee");
        var type = await Of<LeaveType>().FirstOrDefaultAsync(t => t.Id == r.LeaveTypeId, ct) ?? throw AppException.NotFound("Leave type");
        if (r.Days == 0 || Math.Abs(r.Days) > 1000 || decimal.Round(r.Days, 2) != r.Days) throw new AppException("Enter the days to add, or a minus figure to take away.");
        if (r.Date.Year is < 2000 or > 2100) throw new AppException("Enter the date.");
        _db.LeaveAdjustments.Add(new LeaveAdjustment
        {
            ClientId = employee.ClientId, EmployeeId = employee.Id, LeaveTypeId = type.Id, Date = r.Date, Days = r.Days, Reason = Guard.Required(r.Reason, "Reason", 200),
        });
        await SaveAsync("leave.adjusted", $"{employee.EmployeeNumber} {type.Code}: {r.Days:+0.##;-0.##} ({r.Reason})", ct);
    }
}
