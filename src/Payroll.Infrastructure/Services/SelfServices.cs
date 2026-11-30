using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Application.Security;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Auth;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>Reading requests, shared by the employee's and HR's side.</summary>
internal static class Requests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static string Pack(RequestDetails d, ISecretProtector protector) => protector.Protect(JsonSerializer.Serialize(d, Json));
    public static RequestDetails Unpack(string value, ISecretProtector protector) => JsonSerializer.Deserialize<RequestDetails>(protector.Unprotect(value), Json)!;

    private static string N(decimal? v) => (v ?? 0).ToString("#,##0.##", CultureInfo.InvariantCulture);

    public static async Task<List<RequestDto>> ToDtosAsync(PayrollDbContext db, ISecretProtector protector, Guid company, IReadOnlyList<EmployeeRequest> rows,
        bool showAccountNumbers, CancellationToken ct)
    {
        var people = await db.Employees.AsNoTracking().Where(e => e.ClientId == company).ToDictionaryAsync(e => e.Id, ct);
        var banks = await db.Banks.AsNoTracking().Where(b => b.ClientId == company).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        return rows.OrderByDescending(r => r.Status == RequestStatus.Pending).ThenByDescending(r => r.CreatedAt).Select(r =>
        {
            var e = people[r.EmployeeId];
            var d = Unpack(r.PayloadProtected, protector);
            if (!showAccountNumbers && d.AccountNumber != null) d = d with { AccountNumber = EmployeeRules.Mask(d.AccountNumber) };
            var lines = new List<string[]>();
            void Line(string label, string? value) { if (!string.IsNullOrEmpty(value)) lines.Add(new[] { label, value }); }
            string summary;
            switch (r.Kind)
            {
                case RequestKind.Loan:
                    summary = $"Loan of {d.Currency} {N(d.Amount)} over {d.Months} month(s)";
                    Line("Amount", $"{d.Currency} {N(d.Amount)}"); Line("Months to repay", d.Months?.ToString()); Line("Reason", d.Reason);
                    break;
                case RequestKind.Overtime:
                    summary = $"{N(d.Hours)} hours of overtime on {d.Date:yyyy-MM-dd}";
                    Line("Date", d.Date?.ToString("yyyy-MM-dd")); Line("Hours", N(d.Hours)); Line("Work done", d.Reason);
                    break;
                case RequestKind.PersonalDetails:
                    summary = "Change of personal details";
                    Line("New phone", d.Phone); Line("New email", d.Email); Line("New address", d.Address);
                    break;
                default:
                    summary = $"New {d.Currency} payment details";
                    Line("Paid by", d.Method?.ToString()); Line("Currency", d.Currency);
                    Line("Bank", d.BankId is { } b ? banks.GetValueOrDefault(b) : null); Line("Branch code", d.BranchCode);
                    Line("Account name", d.AccountName); Line("Account number", d.AccountNumber);
                    break;
            }
            return new RequestDto(r.Id, e.Id, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", r.Kind, summary, lines, d, r.Status, r.CreatedAt, r.DecidedBy, r.DecisionNote) { Number = r.Number };
        }).ToList();
    }
}

/// <summary>Everything here is about the signed-in person's own employee record, found from their user id.</summary>
public sealed class SelfService : ISelfService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly ISecretProtector _protector;
    private readonly ILeaveService _leave;
    private readonly ILoanService _loans;
    private readonly IReturnService _returns;
    private readonly IAuditService _audit;

    public SelfService(PayrollDbContext db, ICallerScope scope, ISecretProtector protector, ILeaveService leave, ILoanService loans, IReturnService returns,
        IAuditService audit)
    {
        _db = db; _scope = scope; _protector = protector; _leave = leave; _loans = loans; _returns = returns; _audit = audit;
    }

    private async Task<Employee> MeAsync(CancellationToken ct) =>
        (_scope.ClientId == null ? null : await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.ClientId == _scope.ClientId && e.UserId == _scope.UserId, ct))
        ?? throw new AppException("Your sign-in is not linked to an employee record. Ask your payroll office.", 403);

    /// <summary>Closed pay, and approved pay once its pay date has arrived.</summary>
    private async Task<List<(Payslip Slip, PayPeriod Period, PayrollRun Run)>> MySlipsAsync(Employee me, Guid? slipId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await (from s in _db.Payslips.AsNoTracking()
                          join r in _db.PayrollRuns on s.RunId equals r.Id
                          join p in _db.PayPeriods on r.PayPeriodId equals p.Id
                          where s.ClientId == me.ClientId && s.EmployeeId == me.Id && (slipId == null || s.Id == slipId)
                                && (r.Status == RunStatus.Closed || (r.Status == RunStatus.Approved && p.PayDate <= today))
                          select new { s.Id, Period = p, Run = r }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var slips = await _db.Payslips.AsNoTracking().Include(s => s.Totals).Include(s => s.Lines).AsSplitQuery().Where(s => ids.Contains(s.Id)).ToListAsync(ct);
        return rows.Select(r => (slips.First(s => s.Id == r.Id), r.Period, r.Run)).OrderByDescending(x => x.Item2.PayDate).ToList();
    }

    private static MyPayslipItem Item((Payslip Slip, PayPeriod Period, PayrollRun Run) x) => new(x.Slip.Id, x.Period.Year, x.Period.Number, x.Period.PayDate,
        x.Slip.Totals.OrderBy(t => t.Currency).Select(t => new MoneyTotal(t.Currency, t.Earnings, t.Deductions, t.NetPay, t.EmployerCost)).ToList()) { Reference = x.Slip.Number };

    public async Task<MyOverview> OverviewAsync(CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var latest = (await MySlipsAsync(me, null, ct)).Take(1).Select(Item).FirstOrDefault();
        var leave = await Ledgers.LeaveBalancesAsync(_db, me.ClientId, DateOnly.FromDateTime(DateTime.UtcNow), me.Id, ct);
        var loans = (await _loans.ListAsync(ct)).Where(l => l.EmployeeId == me.Id && l.Balance > 0).ToList();
        var pending = await _db.EmployeeRequests.CountAsync(r => r.ClientId == me.ClientId && r.EmployeeId == me.Id && r.Status == RequestStatus.Pending, ct);
        var team = _db.Employees.Where(e => e.ClientId == me.ClientId && e.ManagerId == me.Id).Select(e => e.Id);
        var waiting = await _db.LeaveEntries.CountAsync(x => x.ClientId == me.ClientId && team.Contains(x.EmployeeId) && x.Status == LeaveStatus.Pending, ct);
        var department = await _db.Departments.Where(d => d.Id == me.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var title = await _db.JobTitles.Where(d => d.Id == me.JobTitleId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        return new MyOverview(me.EmployeeNumber, $"{me.FirstName} {me.Surname}", department, title, me.HireDate, latest, leave, loans, pending, waiting);
    }

    public async Task<MyOptions> OptionsAsync(CancellationToken ct)
    {
        var me = await MeAsync(ct);
        return new MyOptions(
            await _db.LeaveTypes.Where(t => t.ClientId == me.ClientId && t.IsActive).OrderBy(t => t.Name).Select(t => new LeaveTypeOption(t.Id, t.Name, t.IsPaid)).ToListAsync(ct),
            await _db.Banks.Where(b => b.ClientId == me.ClientId && b.IsActive).OrderBy(b => b.Name).Select(b => new LookupOption(b.Id, b.Name)).ToListAsync(ct),
            await _db.Currencies.Where(c => c.ClientId == me.ClientId && c.IsActive).OrderByDescending(c => c.IsBase).Select(c => c.Code).ToListAsync(ct));
    }

    public async Task<IReadOnlyList<MyPayslipItem>> PayslipsAsync(CancellationToken ct) =>
        (await MySlipsAsync(await MeAsync(ct), null, ct)).Select(Item).ToList();

    public async Task<PayslipDto> PayslipAsync(Guid id, CancellationToken ct)
    {
        var x = (await MySlipsAsync(await MeAsync(ct), id, ct)).FirstOrDefault();
        if (x.Slip == null) throw AppException.NotFound("Payslip");
        var s = x.Slip;
        // the working notes are for the payroll office
        return new PayslipDto(s.Id, s.EmployeeNumber, s.EmployeeName, s.Department, s.JobTitle, null,
            s.Lines.Where(l => l.Type != CodeType.EmployerContribution).OrderBy(l => l.Position)
                .Select(l => new Application.Engine.PayLine(l.Code, l.Name, l.Type, l.Currency, l.Amount)).ToList(),
            Item(x).Totals, Array.Empty<string>(), Array.Empty<string>()) { Number = s.Number };
    }

    public async Task<FileResult> PayslipPdfAsync(Guid id, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var x = (await MySlipsAsync(me, id, ct)).FirstOrDefault();
        if (x.Slip == null) throw AppException.NotFound("Payslip");
        var company = await _db.Clients.AsNoTracking().FirstAsync(c => c.Id == me.ClientId, ct);
        var settings = await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(c => c.ClientId == me.ClientId, ct);
        var general = await GeneralSettingsService.ResolveAsync(_db, me.ClientId, ct);
        var group = await _db.PayGroups.AsNoTracking().FirstAsync(g => g.Id == x.Run.PayGroupId, ct);
        var heading = new PayslipHeading(company.TradingName ?? company.Name, company.Address, settings?.TaxNumber, group.Name, x.Period.StartDate,
            x.Period.EndDate, x.Period.PayDate, general.PayslipMessage, general.PrimaryColor ?? "#0f766e");
        _audit.Add("self.payslip-downloaded", $"{x.Period.Year}/{x.Period.Number}", me.ClientId);
        await _db.SaveChangesAsync(ct);
        return new FileResult(PayslipPdf.Render(heading, new[] { x.Slip }), "application/pdf", $"payslip-{x.Period.Year}-{x.Period.Number}.pdf");
    }

    public async Task<FileResult> TaxStatementAsync(int year, CancellationToken ct) => await _returns.CertificatesAsync(year, (await MeAsync(ct)).Id, ct);

    // ---- leave ---------------------------------------------------------------------------------------------------
    private async Task<MyLeave> LeaveOfAsync(Employee me, CancellationToken ct)
    {
        var all = await _leave.ListAsync(ct);
        var team = (await _db.Employees.Where(e => e.ClientId == me.ClientId && e.ManagerId == me.Id).Select(e => e.Id).ToListAsync(ct)).ToHashSet();
        return new MyLeave(all.Where(l => l.EmployeeId == me.Id).ToList(), all.Where(l => team.Contains(l.EmployeeId) && l.Status == LeaveStatus.Pending).ToList());
    }

    public async Task<MyLeave> LeaveAsync(CancellationToken ct) => await LeaveOfAsync(await MeAsync(ct), ct);

    public async Task<MyLeave> ApplyLeaveAsync(MyLeaveRequest r, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        await _leave.SaveAsync(null, new SaveLeaveRequest(me.Id, r.LeaveTypeId, r.StartDate, r.EndDate, r.Note), ct);
        return await LeaveOfAsync(me, ct);
    }

    public async Task<MyLeave> CancelLeaveAsync(Guid id, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var entry = await _db.LeaveEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.EmployeeId == me.Id, ct) ?? throw AppException.NotFound("Leave");
        if (entry.Status != LeaveStatus.Pending) throw new AppException("Only leave that is still waiting can be withdrawn. Ask your payroll office.");
        await _leave.DecideAsync(id, LeaveStatus.Cancelled, ct);
        return await LeaveOfAsync(me, ct);
    }

    public async Task<MyLeave> DecideTeamLeaveAsync(Guid id, bool approve, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var entry = await _db.LeaveEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.ClientId == me.ClientId, ct);
        if (entry == null || entry.EmployeeId == me.Id || !await _db.Employees.AnyAsync(e => e.Id == entry.EmployeeId && e.ManagerId == me.Id, ct))
            throw AppException.NotFound("Leave");
        await _leave.DecideAsync(id, approve ? LeaveStatus.Approved : LeaveStatus.Rejected, ct);
        return await LeaveOfAsync(me, ct);
    }

    // ---- requests --------------------------------------------------------------------------------------------------
    private async Task<IReadOnlyList<RequestDto>> MyRequestsAsync(Employee me, CancellationToken ct) =>
        await Requests.ToDtosAsync(_db, _protector, me.ClientId,
            await _db.EmployeeRequests.AsNoTracking().Where(r => r.ClientId == me.ClientId && r.EmployeeId == me.Id).ToListAsync(ct), false, ct);

    public async Task<IReadOnlyList<RequestDto>> RequestsAsync(CancellationToken ct) => await MyRequestsAsync(await MeAsync(ct), ct);

    public async Task<IReadOnlyList<RequestDto>> CreateRequestAsync(NewRequest r, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var d = r.Details ?? throw new AppException("Fill in the request.");
        if (await _db.EmployeeRequests.CountAsync(x => x.EmployeeId == me.Id && x.Status == RequestStatus.Pending, ct) >= 20)
            throw new AppException("You have too many requests waiting.");
        async Task<string> CurrencyAsync()
        {
            var code = (d.Currency ?? "").Trim().ToUpperInvariant();
            return await _db.Currencies.AnyAsync(c => c.ClientId == me.ClientId && c.Code == code && c.IsActive, ct) ? code : throw new AppException("Choose a currency.");
        }

        RequestDetails clean;
        switch (r.Kind)
        {
            case RequestKind.Loan:
                if (d.Amount is not (> 0 and <= 1_000_000_000m) || decimal.Round(d.Amount.Value, 2) != d.Amount) throw new AppException("Enter the amount.");
                if (d.Months is not (>= 1 and <= 120)) throw new AppException("Enter the months to repay, from 1 to 120.");
                clean = new RequestDetails(Amount: d.Amount, Currency: await CurrencyAsync(), Months: d.Months, Reason: Guard.Required(d.Reason, "Reason", 300));
                break;
            case RequestKind.Overtime:
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                if (d.Date == null || d.Date > today.AddDays(1) || d.Date < me.HireDate) throw new AppException("Enter the day the overtime was worked.");
                if (d.Hours is not (> 0 and <= 24) || decimal.Round(d.Hours.Value, 2) != d.Hours) throw new AppException("Enter the hours, up to 24.");
                clean = new RequestDetails(Date: d.Date, Hours: d.Hours, Reason: Guard.Required(d.Reason, "Work done", 300));
                break;
            case RequestKind.PersonalDetails:
                var email = Guard.Optional(d.Email, "Email", 200);
                if (email != null) email = SignInNames.Email(email);
                clean = new RequestDetails(Phone: Guard.Optional(d.Phone, "Phone", 50), Email: email, Address: Guard.Optional(d.Address, "Address", 500));
                if (clean is { Phone: null, Email: null, Address: null }) throw new AppException("Enter what should change.");
                break;
            case RequestKind.BankAccount:
                var data = await CompanyData.LoadAsync(_db, _protector, me.ClientId, ct);
                var account = EmployeeRules.Accounts(new[] { new BankAccountDto(d.Method ?? PaymentMethod.Bank, await CurrencyAsync(), d.BankId, d.BranchCode,
                    d.AccountName, d.AccountNumber, SplitType.Remainder, 0) }, me.Id, data, _protector)[0];
                clean = new RequestDetails(Method: account.Method, Currency: account.Currency, BankId: account.BankId, BranchCode: account.BranchCode,
                    AccountName: account.AccountName, AccountNumber: account.Method == PaymentMethod.Cash ? null : d.AccountNumber!.Trim());
                break;
            default: throw new AppException("Unknown request.");
        }
        _db.EmployeeRequests.Add(new EmployeeRequest
        {
            ClientId = me.ClientId, EmployeeId = me.Id, Kind = r.Kind, PayloadProtected = Requests.Pack(clean, _protector), CreatedById = _scope.UserId!,
        });
        _audit.Add("self.request-created", $"{me.EmployeeNumber}: {r.Kind}", me.ClientId);
        await _db.SaveChangesAsync(ct);
        return await MyRequestsAsync(me, ct);
    }

    public async Task<IReadOnlyList<RequestDto>> CancelRequestAsync(Guid id, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var request = await _db.EmployeeRequests.FirstOrDefaultAsync(r => r.Id == id && r.EmployeeId == me.Id, ct) ?? throw AppException.NotFound("Request");
        if (request.Status != RequestStatus.Pending) throw AppException.Conflict("This request has already been decided.");
        request.Status = RequestStatus.Cancelled;
        _audit.Add("self.request-cancelled", $"{me.EmployeeNumber}: {request.Kind}", me.ClientId);
        await _db.SaveChangesAsync(ct);
        return await MyRequestsAsync(me, ct);
    }
}

public sealed class RequestService : IRequestService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly ISecretProtector _protector;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ILoanService _loans;
    private readonly IAuditService _audit;

    public RequestService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, ISecretProtector protector, UserManager<ApplicationUser> users,
        ILoanService loans, IAuditService audit)
    {
        _db = db; _company = company; _scope = scope; _protector = protector; _users = users; _loans = loans; _audit = audit;
    }

    private IQueryable<T> Of<T>() where T : class, ITenantOwned
    {
        var id = _company.Require();
        return _db.Set<T>().Where(x => x.ClientId == id);
    }

    private async Task<Employee> EmployeeAsync(Guid id, CancellationToken ct) =>
        await Of<Employee>().FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw AppException.NotFound("Employee");

    private async Task<EmployeeRequest> RequestAsync(Guid id, CancellationToken ct) =>
        await Of<EmployeeRequest>().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw AppException.NotFound("Request");

    public async Task<IReadOnlyList<RequestDto>> ListAsync(CancellationToken ct) =>
        await Requests.ToDtosAsync(_db, _protector, _company.Require(),
            await Of<EmployeeRequest>().AsNoTracking().OrderByDescending(r => r.CreatedAt).Take(1000).ToListAsync(ct),
            _scope.Permissions.Contains(Perm.PayView), ct);

    /// <summary>The employee's pay priced per unit, which overtime hours can be added to.</summary>
    public async Task<IReadOnlyList<UnitItem>> UnitItemsAsync(Guid requestId, CancellationToken ct)
    {
        var request = await RequestAsync(requestId, ct);
        var codes = await Of<TransactionCode>().AsNoTracking().Where(c => c.Method == CalcMethod.RateTimesUnits && c.Type == CodeType.Earning).ToDictionaryAsync(c => c.Id, ct);
        return (await Of<RecurringItem>().AsNoTracking().Where(i => i.EmployeeId == request.EmployeeId).ToListAsync(ct))
            .Where(i => codes.ContainsKey(i.TransactionCodeId))
            .Select(i => new UnitItem(i.Id, $"{codes[i.TransactionCodeId].Name} ({i.Currency} {i.Rate:0.####} a unit)")).ToList();
    }

    public async Task<RequestDto> DecideAsync(Guid id, DecideRequest r, CancellationToken ct)
    {
        var request = await RequestAsync(id, ct);
        if (request.Status != RequestStatus.Pending) throw AppException.Conflict("This request has already been decided.");
        var employee = await EmployeeAsync(request.EmployeeId, ct);
        if (_scope.UserId == request.CreatedById || _scope.UserId == employee.UserId) throw AppException.Forbidden("Someone else must decide your own request.");
        // loans and payment details change pay
        if (request.Kind is RequestKind.Loan or RequestKind.BankAccount && !(_scope.Permissions.Contains(Perm.PayView) && _scope.Permissions.Contains(Perm.PayManage)))
            throw AppException.Forbidden("Deciding this needs the right to change pay.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        if (r.Approve) await ApplyAsync(request, employee, Requests.Unpack(request.PayloadProtected, _protector), r, ct);
        request.Status = r.Approve ? RequestStatus.Approved : RequestStatus.Rejected;
        request.DecidedBy = _scope.UserName;
        request.DecidedAt = DateTime.UtcNow;
        request.DecisionNote = Guard.Optional(r.Note, "Note", 300);
        _audit.Add($"request.{(r.Approve ? "approved" : "rejected")}", $"{employee.EmployeeNumber}: {request.Kind}", request.ClientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ListAsync(ct)).First(x => x.Id == id);
    }

    private async Task ApplyAsync(EmployeeRequest request, Employee e, RequestDetails d, DecideRequest r, CancellationToken ct)
    {
        void Change(string field, string? old, string? now, bool pay = false) => _db.EmployeeChanges.Add(new EmployeeChange
        {
            ClientId = e.ClientId, EmployeeId = e.Id, Field = field, OldValue = old, NewValue = now, IsPayData = pay, UserName = _scope.UserName,
        });
        switch (request.Kind)
        {
            case RequestKind.Loan:
                var issued = DateOnly.FromDateTime(DateTime.UtcNow);
                await _loans.SaveAsync(null, new SaveLoanRequest(e.Id, d.Reason!.Length > 100 ? d.Reason[..100] : d.Reason, d.Currency!, d.Amount!.Value,
                    r.TotalToRepay ?? d.Amount.Value, r.Instalment ?? throw new AppException("Enter the instalment."), issued,
                    r.FirstDeduction ?? throw new AppException("Enter the date deductions start from."), LoanStatus.Active), ct);
                break;
            case RequestKind.Overtime:
                var run = await Of<PayrollRun>().FirstOrDefaultAsync(x => x.Id == r.RunId, ct) ?? throw new AppException("Choose the draft run that pays the overtime.");
                if (run.Status != RunStatus.Draft || run.PayGroupId != e.PayGroupId) throw new AppException("Choose a draft run of the employee's pay group.");
                var period = await Of<PayPeriod>().FirstAsync(p => p.Id == run.PayPeriodId, ct);
                var item = (await UnitItemsAsync(request.Id, ct)).Any(u => u.Id == r.RecurringItemId)
                    ? await Of<RecurringItem>().FirstAsync(i => i.Id == r.RecurringItemId, ct)
                    : throw new AppException("Choose the overtime rate. Add a per-unit earning to the employee's pay if there is none.");
                if (item.StartDate > period.EndDate || item.EndDate < period.StartDate) throw new AppException("That rate does not apply in the run's period.");
                var input = await Of<RunInput>().FirstOrDefaultAsync(x => x.RunId == run.Id && x.RecurringItemId == item.Id, ct);
                if (input == null) _db.RunInputs.Add(input = new RunInput { ClientId = e.ClientId, RunId = run.Id, RecurringItemId = item.Id });
                input.Units += d.Hours!.Value;
                run.CalculatedAt = null;
                run.Version++;
                break;
            case RequestKind.PersonalDetails:
                if (d.Phone != null) { Change("Phone", e.Phone, d.Phone); e.Phone = d.Phone; }
                if (d.Email != null) { Change("Email", e.Email, d.Email); e.Email = d.Email; }
                if (d.Address != null) { Change("Address", e.Address, d.Address); e.Address = d.Address; }
                break;
            default:
                var data = await CompanyData.LoadAsync(_db, _protector, e.ClientId, ct);
                var account = EmployeeRules.Accounts(new[] { new BankAccountDto(d.Method!.Value, d.Currency!, d.BankId, d.BranchCode, d.AccountName, d.AccountNumber,
                    SplitType.Remainder, 0) }, e.Id, data, _protector)[0];
                // the new details replace every earlier line in that currency
                var old = await Of<EmployeeBankAccount>().Where(a => a.EmployeeId == e.Id && a.Currency == account.Currency).ToListAsync(ct);
                _db.EmployeeBankAccounts.RemoveRange(old);
                _db.EmployeeBankAccounts.Add(account);
                Change("Bank accounts", $"{old.Count} {account.Currency} line(s)",
                    $"{account.Currency} {account.Method} {(d.AccountNumber == null ? "" : EmployeeRules.Mask(d.AccountNumber))} (employee's request)", pay: true);
                break;
        }
    }

    // ---- access to self-service -----------------------------------------------------------------------------------
    private async Task<AccessDto> ToAccessAsync(Employee e, CancellationToken ct)
    {
        var user = e.UserId == null ? null : await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == e.UserId, ct);
        return new AccessDto(user != null, user?.Email, user?.UserName, user?.IsActive ?? false, e.ManagerId);
    }

    public async Task<AccessDto> AccessAsync(Guid employeeId, CancellationToken ct) => await ToAccessAsync(await EmployeeAsync(employeeId, ct), ct);

    /// <summary>Links a sign-in to the employee: an existing user of the company with that email, or a new one.</summary>
    public async Task<AccessDto> GrantAsync(Guid employeeId, GrantAccessRequest r, CancellationToken ct)
    {
        var employee = await EmployeeAsync(employeeId, ct);
        if (employee.UserId != null) throw AppException.Conflict("This employee already has access.");
        var email = SignInNames.Email(r.Email);
        var user = await _users.FindByEmailAsync(email);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        if (user == null)
        {
            if (string.IsNullOrEmpty(r.TemporaryPassword)) throw new AppException("Enter a temporary password.");
            user = UserService.NewUser(email, employee.FirstName, employee.Surname, employee.ClientId);
            user.UserName = SignInNames.UserName(r.UserName, email);
            (await _users.CreateAsync(user, r.TemporaryPassword)).ThrowIfFailed();
        }
        else
        {
            if (user.ClientId != employee.ClientId) throw AppException.Conflict("That email cannot be used.");
            if (await _db.Employees.AnyAsync(e => e.UserId == user.Id, ct)) throw AppException.Conflict("That sign-in already belongs to another employee.");
        }
        if (!await _users.IsInRoleAsync(user, DatabaseSeeder.Employee)) (await _users.AddToRoleAsync(user, DatabaseSeeder.Employee)).ThrowIfFailed();
        employee.UserId = user.Id;
        _audit.Add("self.access-granted", $"{employee.EmployeeNumber}: {email}", employee.ClientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ToAccessAsync(employee, ct);
    }

    public async Task<AccessDto> RevokeAsync(Guid employeeId, CancellationToken ct)
    {
        var employee = await EmployeeAsync(employeeId, ct);
        var user = employee.UserId == null ? null : await _users.FindByIdAsync(employee.UserId);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        employee.UserId = null;
        if (user != null)
        {
            if (await _users.IsInRoleAsync(user, DatabaseSeeder.Employee)) (await _users.RemoveFromRoleAsync(user, DatabaseSeeder.Employee)).ThrowIfFailed();
            // a sign-in that existed only for self-service is switched off
            if ((await _users.GetRolesAsync(user)).Count == 0) { user.IsActive = false; (await _users.UpdateAsync(user)).ThrowIfFailed(); }
        }
        _audit.Add("self.access-removed", employee.EmployeeNumber, employee.ClientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ToAccessAsync(employee, ct);
    }

    public async Task<AccessDto> SetManagerAsync(Guid employeeId, Guid? managerId, CancellationToken ct)
    {
        var employee = await EmployeeAsync(employeeId, ct);
        if (managerId == employeeId) throw new AppException("Nobody manages themselves.");
        if (managerId != null) await EmployeeAsync(managerId.Value, ct);
        employee.ManagerId = managerId;
        _audit.Add("employee.manager-changed", employee.EmployeeNumber, employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return await ToAccessAsync(employee, ct);
    }
}
