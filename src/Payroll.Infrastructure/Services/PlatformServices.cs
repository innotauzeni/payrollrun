using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Security;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Auth;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

public sealed class ClientService : IClientService
{
    private readonly PayrollDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IAuditService _audit;
    private readonly ICallerScope _scope;

    public ClientService(PayrollDbContext db, UserManager<ApplicationUser> users, IAuditService audit, ICallerScope scope)
    {
        _db = db; _users = users; _audit = audit; _scope = scope;
    }

    private static ClientDto ToDto(Client c) => new(c.Id, c.Name, c.TradingName, c.Email, c.Phone, c.Address, c.IsActive, c.CreatedAt);

    /// <summary>Companies are managed by the platform operator only, whatever permissions a role was given.</summary>
    private void RequirePlatform()
    {
        if (!_scope.IsUnrestricted) throw AppException.Forbidden("Only the platform operator manages companies.");
    }

    public async Task<IReadOnlyList<ClientDto>> ListAsync(CancellationToken ct)
    {
        RequirePlatform();
        return (await _db.Clients.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Select(ToDto).ToList();
    }

    /// <summary>A company is created together with its first administrator, who must change the temporary password.</summary>
    public async Task<ClientDto> CreateAsync(CreateClientRequest request, CancellationToken ct)
    {
        RequirePlatform();
        if (request.Company == null || request.Administrator == null) throw new AppException("Company and administrator details are required.");
        var client = new Client();
        await ApplyAsync(client, request.Company, ct);
        var admin = UserService.NewUser(request.Administrator.Email, request.Administrator.Name, request.Administrator.Surname, client.Id);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        _db.Clients.Add(client);
        await _db.SaveChangesAsync(ct);
        (await _users.CreateAsync(admin, request.Administrator.TemporaryPassword ?? "")).ThrowIfFailed();
        (await _users.AddToRoleAsync(admin, DatabaseSeeder.ClientAdmin)).ThrowIfFailed();
        await CompanyDefaults.AddMissingAsync(_db, client.Id, ct);
        _audit.Add("company.created", $"{client.Name}; administrator {admin.Email}", client.Id);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToDto(client);
    }

    public async Task<ClientDto> UpdateAsync(Guid id, SaveClientRequest request, CancellationToken ct)
    {
        RequirePlatform();
        var client = await FindAsync(id, ct);
        await ApplyAsync(client, request, ct);
        _audit.Add("company.updated", client.Name, client.Id);
        await _db.SaveChangesAsync(ct);
        return ToDto(client);
    }

    public async Task<ClientDto> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        RequirePlatform();
        var client = await FindAsync(id, ct);
        client.IsActive = active;
        _audit.Add(active ? "company.activated" : "company.suspended", client.Name, client.Id);
        await _db.SaveChangesAsync(ct);
        return ToDto(client);
    }

    private async Task<Client> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Clients.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Company");

    private async Task ApplyAsync(Client c, SaveClientRequest r, CancellationToken ct)
    {
        var name = Guard.Required(r.Name, "Company name", 200);
        if (await _db.Clients.AnyAsync(x => x.Id != c.Id && x.Name == name, ct)) throw AppException.Conflict("A company with this name already exists.");
        c.Name = name;
        c.TradingName = Guard.Optional(r.TradingName, "Trading name", 200);
        c.Email = Guard.Optional(r.Email, "Email", 200);
        c.Phone = Guard.Optional(r.Phone, "Phone", 50);
        c.Address = Guard.Optional(r.Address, "Address", 500);
    }
}

public sealed class BranchService : IBranchService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public BranchService(PayrollDbContext db, ICallerScope scope, IAuditService audit) { _db = db; _scope = scope; _audit = audit; }

    private static BranchDto ToDto(Branch b) => new(b.Id, b.ClientId, b.Code, b.Name, b.Address, b.Phone, b.IsActive);

    // the query filter on Branch already limits these to the caller's company
    public async Task<IReadOnlyList<BranchDto>> ListAsync(Guid? clientId, CancellationToken ct) =>
        (await _db.Branches.AsNoTracking().Where(b => clientId == null || b.ClientId == clientId).OrderBy(b => b.Code).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<BranchDto> GetAsync(Guid id, CancellationToken ct) => ToDto(await FindAsync(id, ct));

    public async Task<BranchDto> CreateAsync(SaveBranchRequest request, CancellationToken ct)
    {
        var branch = new Branch { ClientId = Guard.Company(_scope, request.ClientId) };
        if (!await _db.Clients.AnyAsync(c => c.Id == branch.ClientId, ct)) throw AppException.NotFound("Company");
        await ApplyAsync(branch, request, ct);
        _db.Branches.Add(branch);
        _audit.Add("branch.created", $"{branch.Code} {branch.Name}", branch.ClientId);
        await _db.SaveChangesAsync(ct);
        return ToDto(branch);
    }

    public async Task<BranchDto> UpdateAsync(Guid id, SaveBranchRequest request, CancellationToken ct)
    {
        var branch = await FindAsync(id, ct);
        await ApplyAsync(branch, request, ct);
        _audit.Add("branch.updated", $"{branch.Code} {branch.Name}", branch.ClientId);
        await _db.SaveChangesAsync(ct);
        return ToDto(branch);
    }

    private async Task<Branch> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Branches.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw AppException.NotFound("Branch");

    private async Task ApplyAsync(Branch b, SaveBranchRequest r, CancellationToken ct)
    {
        var code = Guard.Required(r.Code, "Code", 20).ToUpperInvariant();
        if (await _db.Branches.AnyAsync(x => x.Id != b.Id && x.ClientId == b.ClientId && x.Code == code, ct))
            throw AppException.Conflict("This branch code is already used.");
        b.Code = code;
        b.Name = Guard.Required(r.Name, "Name", 200);
        b.Address = Guard.Optional(r.Address, "Address", 500);
        b.Phone = Guard.Optional(r.Phone, "Phone", 50);
        b.IsActive = r.IsActive;
    }
}

public sealed class AuditService : IAuditService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;

    public AuditService(PayrollDbContext db, ICallerScope scope) { _db = db; _scope = scope; }

    public void Add(string action, string? details, Guid? clientId, string? userId = null, string? userName = null) =>
        _db.AuditLogs.Add(new AuditLog
        {
            Action = action, Details = details is { Length: > 1000 } ? details[..1000] : details, ClientId = clientId,
            UserId = userId ?? _scope.UserId, UserName = userName ?? _scope.UserName, IpAddress = _scope.IpAddress,
        });

    public async Task<PagedResult<AuditDto>> ListAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var q = _db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(a => a.Action.Contains(s) || (a.UserName != null && a.UserName.Contains(s)) || (a.Details != null && a.Details.Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(a => a.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new AuditDto(a.Id, a.ClientId, a.UserName, a.Action, a.Details, a.IpAddress, a.CreatedAt)).ToListAsync(ct);
        return new PagedResult<AuditDto>(items, total, page, pageSize);
    }
}

public sealed class DashboardService : IDashboardService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly ICompanyContext _company;

    public DashboardService(PayrollDbContext db, ICallerScope scope, ICompanyContext company) { _db = db; _scope = scope; _company = company; }

    public async Task<DashboardDto> GetAsync(CancellationToken ct)
    {
        Guid? company = _scope.ClientId;
        if (company == null && _scope.IsUnrestricted)
            try { company = _company.Require(); } catch (AppException ex) when (ex.Status == 400) { }

        var users = _scope.IsUnrestricted ? _db.Users : _db.Users.Where(u => _scope.ClientId != null && u.ClientId == _scope.ClientId);
        if (company != null) users = users.Where(u => u.ClientId == company);
        var dto = new DashboardDto(
            _scope.IsUnrestricted ? await _db.Clients.CountAsync(ct) : null,
            await users.CountAsync(ct),
            await _db.Branches.CountAsync(b => company == null || b.ClientId == company, ct));
        if (company == null) return dto;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var groups = await _db.PayGroups.AsNoTracking().Where(g => g.ClientId == company).ToDictionaryAsync(g => g.Id, g => g.Name, ct);

        if (_scope.Permissions.Contains(Perm.EmployeesView))
        {
            var staff = _db.Employees.AsNoTracking().Where(e => e.ClientId == company);
            var current = staff.Where(e => e.TerminationDate == null || e.TerminationDate >= today);
            var departments = await _db.Departments.AsNoTracking().Where(d => d.ClientId == company).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
            var perDepartment = await current.GroupBy(e => e.DepartmentId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
            dto = dto with
            {
                Employees = await current.CountAsync(ct),
                NewThisMonth = await staff.CountAsync(e => e.HireDate >= monthStart && e.HireDate <= monthEnd, ct),
                LeavingThisMonth = await staff.CountAsync(e => e.TerminationDate >= monthStart && e.TerminationDate <= monthEnd, ct),
                ByDepartment = perDepartment.Select(d => new NamedCount(d.Key is { } id ? departments.GetValueOrDefault(id, "") : "No department", d.Count))
                    .OrderByDescending(d => d.Count).Take(8).ToList(),
            };
        }

        if (_scope.Permissions.Contains(Perm.PayrollView))
        {
            var runs = await _db.PayrollRuns.AsNoTracking().Where(r => r.ClientId == company).ToListAsync(ct);
            var periods = await _db.PayPeriods.AsNoTracking().Where(p => p.ClientId == company && p.Year >= today.Year - 1).ToListAsync(ct);
            var byId = periods.ToDictionary(p => p.Id);
            var withRun = runs.Select(r => r.PayPeriodId).ToHashSet();
            var paid = runs.Where(r => r.Status is RunStatus.Approved or RunStatus.Closed && byId.ContainsKey(r.PayPeriodId)).ToDictionary(r => r.Id);
            var paidIds = paid.Keys.ToList();
            var totals = await (from t in _db.PayslipTotals.AsNoTracking()
                                join s in _db.Payslips on t.PayslipId equals s.Id
                                where t.ClientId == company && paidIds.Contains(s.RunId)
                                select new { s.RunId, s.EmployeeId, t.Currency, t.NetPay, t.EmployerCost }).ToListAsync(ct);
            dto = dto with
            {
                Upcoming = periods.Where(p => p.Status == PeriodStatus.Open && p.EndDate >= monthStart).OrderBy(p => p.PayDate).Take(5)
                    .Select(p => new DashboardPeriod(groups.GetValueOrDefault(p.PayGroupId, ""), p.Year, p.Number, p.PayDate, withRun.Contains(p.Id))).ToList(),
                PayByMonth = totals.Select(t => new { t, Date = byId[paid[t.RunId].PayPeriodId].PayDate })
                    .Where(x => x.Date > today.AddMonths(-12))
                    .GroupBy(x => new { x.Date.Year, x.Date.Month, x.t.Currency }).OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
                    .Select(g => new DashboardPay(g.Key.Year, g.Key.Month, g.Key.Currency, g.Sum(x => x.t.NetPay), g.Sum(x => x.t.EmployerCost),
                        g.Select(x => x.t.EmployeeId).Distinct().Count())).ToList(),
                OpenRuns = runs.Where(r => r.Status != RunStatus.Closed && byId.ContainsKey(r.PayPeriodId)).OrderBy(r => byId[r.PayPeriodId].PayDate).Take(6)
                    .Select(r => new DashboardRun(r.Id, groups.GetValueOrDefault(r.PayGroupId, ""), byId[r.PayPeriodId].Year, byId[r.PayPeriodId].Number, r.Status.ToString())).ToList(),
            };
        }

        if (_scope.Permissions.Contains(Perm.SetupView))
        {
            var todo = new List<string>();
            if (groups.Count == 0) todo.Add("Add a pay group under Company setup.");
            else if (!await _db.PayPeriods.AnyAsync(p => p.ClientId == company && p.Year == today.Year, ct)) todo.Add($"Create the {today.Year} pay periods.");
            if (!await _db.Employees.AnyAsync(e => e.ClientId == company, ct)) todo.Add("Add or import employees.");
            if (!await _db.TaxRuleSets.AnyAsync(s => s.IsApproved, ct)) todo.Add("Tax rules are not approved yet, so payroll cannot be approved.");
            if (!await _db.CompanySettings.AnyAsync(s => s.ClientId == company && s.ApwcsPercent > 0, ct))
                todo.Add("Enter your statutory numbers and accident insurance rate under Company setup.");
            if (_scope.Permissions.Contains(Perm.PayManage) && today.Month > 1 && await _db.Employees.AnyAsync(e => e.ClientId == company, ct)
                && !await _db.PayrollRuns.AnyAsync(r => r.ClientId == company && (r.Status == RunStatus.Approved || r.Status == RunStatus.Closed), ct)
                && !await _db.OpeningFigures.AnyAsync(o => o.ClientId == company && o.Year == today.Year, ct))
                todo.Add("Paid staff earlier this year with another system? Bring that pay in under Opening balances before the first run.");
            dto = dto with { ToDo = todo };
        }
        if (_scope.Permissions.Contains(Perm.BillingView))
        {
            var subscription = await _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.ClientId == company, ct);
            var plan = subscription == null ? null : await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == subscription.PlanId, ct);
            var grace = (await _db.PlatformSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new PlatformSetting()).GraceDays;
            var state = PlanState.Of(subscription, plan, grace, today);
            var note = state.State switch
            {
                "Lapsed" => "The subscription has run out, so new payroll runs are stopped. See Billing.",
                "Grace" => $"The subscription ended on {state.CoveredUntil:yyyy-MM-dd}. Pay under Billing to keep running payroll.",
                "Trial" when state.CoveredUntil <= today.AddDays(7) => $"The free trial ends on {state.CoveredUntil:yyyy-MM-dd}. See Billing.",
                _ => null,
            };
            if (note != null) dto = dto with { ToDo = (dto.ToDo ?? new List<string>()).Prepend(note).ToList() };
        }
        return dto;
    }
}
