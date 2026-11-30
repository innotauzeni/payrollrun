using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Application.Security;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

public sealed class EmployeeService : IEmployeeService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly ISecretProtector _protector;
    private readonly IAuditService _audit;

    private readonly IPlanGate _plan;

    public EmployeeService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, ISecretProtector protector, IAuditService audit, IPlanGate plan)
    {
        _plan = plan;
        _db = db; _company = company; _scope = scope; _protector = protector; _audit = audit;
    }

    private IQueryable<T> Of<T>() where T : class, ITenantOwned
    {
        var id = _company.Require();
        return _db.Set<T>().Where(x => x.ClientId == id);
    }

    private bool May(string permission) => _scope.Permissions.Contains(permission);

    private async Task<Employee> FindAsync(Guid id, CancellationToken ct) =>
        await Of<Employee>().FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw AppException.NotFound("Employee");

    private Task<CompanyData> LoadAsync(CancellationToken ct) => CompanyData.LoadAsync(_db, _protector, _company.Require(), ct);

    private void Change(Employee e, string field, string? old, string? now, bool pay = false) =>
        _db.EmployeeChanges.Add(new EmployeeChange
        {
            ClientId = e.ClientId, EmployeeId = e.Id, Field = field, OldValue = Cut(old), NewValue = Cut(now), IsPayData = pay, UserName = _scope.UserName,
        });

    private static string? Cut(string? value) => value is { Length: > 600 } ? value[..600] : value;

    // ---- list and details --------------------------------------------------------------------------------------
    public async Task<PagedResult<EmployeeListItem>> ListAsync(EmployeeFilter f, CancellationToken ct)
    {
        var page = Math.Max(f.Page, 1);
        var size = Math.Clamp(f.PageSize, 1, 200);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var q = Of<Employee>().AsNoTracking();
        if (!f.IncludeTerminated) q = q.Where(e => e.TerminationDate == null || e.TerminationDate >= today);
        if (f.PayGroupId != null) q = q.Where(e => e.PayGroupId == f.PayGroupId);
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var s = f.Search.Trim();
            q = q.Where(e => e.EmployeeNumber.Contains(s) || e.FirstName.Contains(s) || e.Surname.Contains(s));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(e => e.Surname).ThenBy(e => e.FirstName).ThenBy(e => e.EmployeeNumber).Skip((page - 1) * size).Take(size)
            .ToListAsync(ct);
        var groups = await Of<PayGroup>().AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Code, ct);
        var departments = await Of<Department>().AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct);
        var titles = await Of<JobTitle>().AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct);
        var items = rows.Select(e => new EmployeeListItem(e.Id, e.EmployeeNumber, e.FirstName, e.Surname, e.PayGroupId, groups.GetValueOrDefault(e.PayGroupId, ""),
            e.DepartmentId is { } d ? departments.GetValueOrDefault(d) : null, e.JobTitleId is { } t ? titles.GetValueOrDefault(t) : null,
            e.HireDate, e.TerminationDate)).ToList();
        return new PagedResult<EmployeeListItem>(items, total, page, size);
    }

    public async Task<EmployeeOptions> OptionsAsync(CancellationToken ct)
    {
        var company = _company.Require();
        async Task<IReadOnlyList<LookupDto>> Lookup<T>() where T : CodedItem =>
            (await _db.Set<T>().AsNoTracking().Where(x => x.ClientId == company).OrderBy(x => x.Code).ToListAsync(ct))
            .Select(x => new LookupDto(x.Id, x.Code, x.Name, x.IsActive)).ToList();

        var groups = await Of<PayGroup>().AsNoTracking().OrderBy(g => g.Code).ToListAsync(ct);
        var branches = await Of<Branch>().AsNoTracking().OrderBy(g => g.Code).ToListAsync(ct);
        var currencies = await Of<Currency>().AsNoTracking().OrderByDescending(c => c.IsBase).ThenBy(c => c.Code).ToListAsync(ct);
        var codes = await Of<TransactionCode>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);
        return new EmployeeOptions(
            groups.Select(g => new PayGroupDto(g.Id, g.Code, g.Name, g.Frequency, g.AnchorDate, g.IsActive)).ToList(),
            branches.Select(b => new BranchDto(b.Id, b.ClientId, b.Code, b.Name, b.Address, b.Phone, b.IsActive)).ToList(),
            await Lookup<Department>(), await Lookup<CostCentre>(), await Lookup<Grade>(), await Lookup<JobTitle>(), await Lookup<LabourBody>(), await Lookup<Bank>(),
            currencies.Select(c => new CurrencyDto(c.Id, c.Code, c.Name, c.IsBase, c.IsActive)).ToList(),
            codes.Select(TransactionCodeService.ToDto).ToList());
    }

    private EmployeeDto ToDto(Employee e)
    {
        var nationalId = e.NationalIdProtected == null ? null : _protector.Unprotect(e.NationalIdProtected);
        // people who may only look at the list of staff see just the end of the number
        if (nationalId != null && !May(Perm.EmployeesManage) && !May(Perm.PayView)) nationalId = EmployeeRules.Mask(nationalId);
        return new EmployeeDto(e.Id, new EmployeeData(e.EmployeeNumber, e.Title, e.FirstName, e.MiddleName, e.Surname, nationalId, e.Gender, e.DateOfBirth,
            e.MaritalStatus, e.Email, e.Phone, e.Address, e.TaxNumber, e.NssaNumber, e.IsDisabled, e.IsBlind, e.PayGroupId, e.BranchId, e.DepartmentId,
            e.CostCentreId, e.GradeId, e.JobTitleId, e.LabourBodyId, e.EmploymentType, e.HireDate, e.ContractEndDate, e.TerminationDate, e.TerminationReason));
    }

    public async Task<EmployeeDto> GetAsync(Guid id, CancellationToken ct) => ToDto(await FindAsync(id, ct));

    public async Task<EmployeeDto> CreateAsync(EmployeeData data, CancellationToken ct)
    {
        var company = await LoadAsync(ct);
        var employee = new Employee { ClientId = company.ClientId };
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        if (string.IsNullOrWhiteSpace(data.EmployeeNumber))
            data = data with { EmployeeNumber = await EmployeeNumbers.NextAsync(_db, company.ClientId, company.Numbers.ContainsKey, ct) };
        EmployeeRules.Apply(employee, data, company, _protector);
        await _plan.EnsureRoomForAsync(company.ClientId, 1, ct);
        _db.Employees.Add(employee);
        Change(employee, "Created", null, $"{employee.EmployeeNumber} {employee.FirstName} {employee.Surname}");
        _audit.Add("employee.created", employee.EmployeeNumber, company.ClientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToDto(employee);
    }

    public async Task<EmployeeDto> UpdateAsync(Guid id, EmployeeData data, CancellationToken ct)
    {
        var employee = await FindAsync(id, ct);
        var company = await LoadAsync(ct);
        var before = Values(employee, company);
        if (string.IsNullOrWhiteSpace(data.EmployeeNumber)) data = data with { EmployeeNumber = employee.EmployeeNumber };
        EmployeeRules.Apply(employee, data, company, _protector);
        var after = Values(employee, company);
        var changed = before.Keys.Where(k => before[k] != after[k]).ToList();
        foreach (var field in changed)
        {
            var secret = field == "National ID";
            Change(employee, field, secret && before[field] != null ? EmployeeRules.Mask(before[field]!) : before[field],
                secret && after[field] != null ? EmployeeRules.Mask(after[field]!) : after[field]);
        }
        if (changed.Count > 0) _audit.Add("employee.updated", $"{employee.EmployeeNumber}: {string.Join(", ", changed)}", employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return ToDto(employee);
    }

    /// <summary>The employee's fields as readable text, for the change history.</summary>
    private Dictionary<string, string?> Values(Employee e, CompanyData c)
    {
        static string? Name<T>(IEnumerable<T> items, Guid? id) where T : CodedItem => items.FirstOrDefault(x => x.Id == id)?.Code;
        static string? Day(DateOnly? d) => d?.ToString("yyyy-MM-dd");
        return new Dictionary<string, string?>
        {
            ["Employee number"] = e.EmployeeNumber, ["Title"] = e.Title, ["First name"] = e.FirstName, ["Middle name"] = e.MiddleName, ["Surname"] = e.Surname,
            ["National ID"] = e.NationalIdProtected == null ? null : _protector.Unprotect(e.NationalIdProtected),
            ["Gender"] = e.Gender.ToString(), ["Date of birth"] = Day(e.DateOfBirth), ["Marital status"] = e.MaritalStatus.ToString(),
            ["Email"] = e.Email, ["Phone"] = e.Phone, ["Address"] = e.Address, ["Tax number"] = e.TaxNumber, ["NSSA number"] = e.NssaNumber,
            ["Disabled"] = e.IsDisabled ? "Yes" : "No", ["Blind"] = e.IsBlind ? "Yes" : "No",
            ["Pay group"] = Name(c.PayGroups, e.PayGroupId), ["Branch"] = c.Branches.FirstOrDefault(x => x.Id == e.BranchId)?.Code,
            ["Department"] = Name(c.Departments, e.DepartmentId), ["Cost centre"] = Name(c.CostCentres, e.CostCentreId), ["Grade"] = Name(c.Grades, e.GradeId),
            ["Job title"] = Name(c.JobTitles, e.JobTitleId), ["NEC or union"] = Name(c.LabourBodies, e.LabourBodyId),
            ["Employment type"] = e.EmploymentType.ToString(), ["Hire date"] = Day(e.HireDate), ["Contract end"] = Day(e.ContractEndDate),
            ["Termination date"] = Day(e.TerminationDate), ["Termination reason"] = e.TerminationReason,
        };
    }

    // ---- bank accounts -----------------------------------------------------------------------------------------
    private async Task<List<BankAccountDto>> AccountsAsync(Guid employeeId, CancellationToken ct) =>
        (await Of<EmployeeBankAccount>().AsNoTracking().Where(a => a.EmployeeId == employeeId).OrderBy(a => a.Currency).ThenBy(a => a.SplitType).ToListAsync(ct))
        .Select(a => new BankAccountDto(a.Method, a.Currency, a.BankId, a.BranchCode, a.AccountName,
            a.AccountNumberProtected == null ? null : _protector.Unprotect(a.AccountNumberProtected), a.SplitType, a.SplitValue)).ToList();

    public async Task<IReadOnlyList<BankAccountDto>> GetBankAccountsAsync(Guid employeeId, CancellationToken ct)
    {
        var employee = await FindAsync(employeeId, ct);
        var accounts = await AccountsAsync(employeeId, ct);
        _audit.Add("employee.bank-viewed", employee.EmployeeNumber, employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return accounts;
    }

    public async Task<IReadOnlyList<BankAccountDto>> SaveBankAccountsAsync(Guid employeeId, IReadOnlyList<BankAccountDto> input, CancellationToken ct)
    {
        var employee = await FindAsync(employeeId, ct);
        var company = await LoadAsync(ct);
        var accounts = EmployeeRules.Accounts(input, employeeId, company, _protector);

        string Summary(IEnumerable<BankAccountDto> list) => string.Join("; ", list.Select(a =>
            $"{a.Currency} {a.Method} {company.Banks.FirstOrDefault(b => b.Id == a.BankId)?.Code} {(a.AccountNumber == null ? "" : EmployeeRules.Mask(a.AccountNumber.Trim()))} {a.SplitType} {(a.SplitType == SplitType.Remainder ? "" : a.SplitValue.ToString("0.####"))}".Trim()));
        var before = await AccountsAsync(employeeId, ct);

        _db.EmployeeBankAccounts.RemoveRange(await Of<EmployeeBankAccount>().Where(a => a.EmployeeId == employeeId).ToListAsync(ct));
        _db.EmployeeBankAccounts.AddRange(accounts);
        Change(employee, "Bank accounts", Summary(before), Summary(input), pay: true);
        _audit.Add("employee.bank-changed", employee.EmployeeNumber, employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return await AccountsAsync(employeeId, ct);
    }

    // ---- dependants --------------------------------------------------------------------------------------------
    public async Task<IReadOnlyList<DependantDto>> GetDependantsAsync(Guid employeeId, CancellationToken ct)
    {
        await FindAsync(employeeId, ct);
        return (await Of<Dependant>().AsNoTracking().Where(d => d.EmployeeId == employeeId).OrderBy(d => d.Name).ToListAsync(ct))
            .Select(d => new DependantDto(d.Name, d.Relationship, d.DateOfBirth)).ToList();
    }

    public async Task<IReadOnlyList<DependantDto>> SaveDependantsAsync(Guid employeeId, IReadOnlyList<DependantDto> input, CancellationToken ct)
    {
        var employee = await FindAsync(employeeId, ct);
        if (input.Count > 30) throw new AppException("At most thirty dependants per employee.");
        var rows = input.Select(d => new Dependant
        {
            ClientId = employee.ClientId, EmployeeId = employeeId, Name = Guard.Required(d.Name, "Name", 200),
            Relationship = Guard.Required(d.Relationship, "Relationship", 50), DateOfBirth = d.DateOfBirth,
        }).ToList();
        var old = await Of<Dependant>().Where(d => d.EmployeeId == employeeId).ToListAsync(ct);
        _db.Dependants.RemoveRange(old);
        _db.Dependants.AddRange(rows);
        Change(employee, "Dependants", string.Join("; ", old.Select(d => $"{d.Name} ({d.Relationship})")), string.Join("; ", rows.Select(d => $"{d.Name} ({d.Relationship})")));
        _audit.Add("employee.dependants-changed", employee.EmployeeNumber, employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return await GetDependantsAsync(employeeId, ct);
    }

    // ---- recurring items ---------------------------------------------------------------------------------------
    private async Task<List<RecurringItemDto>> ItemsAsync(Guid employeeId, CancellationToken ct)
    {
        var items = await Of<RecurringItem>().AsNoTracking().Where(i => i.EmployeeId == employeeId).ToListAsync(ct);
        var codes = await Of<TransactionCode>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        return items.Select(i =>
            {
                var c = codes[i.TransactionCodeId];
                return new RecurringItemDto(i.Id, i.TransactionCodeId, c.Code, c.Name, c.Type, c.Method, i.Currency, i.Amount, i.Rate, i.StartDate, i.EndDate);
            })
            .OrderBy(i => i.Type).ThenBy(i => i.Code).ThenBy(i => i.Currency).ThenByDescending(i => i.StartDate).ToList();
    }

    public async Task<IReadOnlyList<RecurringItemDto>> GetItemsAsync(Guid employeeId, CancellationToken ct)
    {
        var employee = await FindAsync(employeeId, ct);
        var items = await ItemsAsync(employeeId, ct);
        _audit.Add("employee.pay-viewed", employee.EmployeeNumber, employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return items;
    }

    public async Task<IReadOnlyList<RecurringItemDto>> SaveItemAsync(Guid employeeId, Guid? itemId, SaveRecurringItemRequest request, CancellationToken ct)
    {
        var employee = await FindAsync(employeeId, ct);
        var company = await LoadAsync(ct);
        var all = await Of<RecurringItem>().Where(i => i.EmployeeId == employeeId).ToListAsync(ct);
        var item = itemId == null
            ? new RecurringItem { ClientId = employee.ClientId, EmployeeId = employeeId }
            : all.FirstOrDefault(i => i.Id == itemId) ?? throw AppException.NotFound("Recurring item");
        var before = itemId == null ? null : EmployeeRules.Describe(item);
        EmployeeRules.Apply(item, request, company, all);
        if (itemId == null) _db.RecurringItems.Add(item);
        var label = $"{company.Codes.First(c => c.Id == item.TransactionCodeId).Code} {item.Currency}";
        Change(employee, label, before, EmployeeRules.Describe(item), pay: true);
        _audit.Add("employee.pay-changed", $"{employee.EmployeeNumber}: {label}", employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return await ItemsAsync(employeeId, ct);
    }

    public async Task<IReadOnlyList<RecurringItemDto>> DeleteItemAsync(Guid employeeId, Guid itemId, CancellationToken ct)
    {
        var employee = await FindAsync(employeeId, ct);
        var item = await Of<RecurringItem>().FirstOrDefaultAsync(i => i.Id == itemId && i.EmployeeId == employeeId, ct)
            ?? throw AppException.NotFound("Recurring item");
        var code = await Of<TransactionCode>().Where(c => c.Id == item.TransactionCodeId).Select(c => c.Code).FirstAsync(ct);
        _db.RecurringItems.Remove(item);
        Change(employee, $"{code} {item.Currency}", EmployeeRules.Describe(item), null, pay: true);
        _audit.Add("employee.pay-changed", $"{employee.EmployeeNumber}: removed {code} {item.Currency}", employee.ClientId);
        await _db.SaveChangesAsync(ct);
        return await ItemsAsync(employeeId, ct);
    }

    public async Task<IReadOnlyList<EmployeeChangeDto>> HistoryAsync(Guid employeeId, CancellationToken ct)
    {
        await FindAsync(employeeId, ct);
        var pay = May(Perm.PayView);
        return await Of<EmployeeChange>().AsNoTracking().Where(c => c.EmployeeId == employeeId && (pay || !c.IsPayData))
            .OrderByDescending(c => c.Id).Take(500)
            .Select(c => new EmployeeChangeDto(c.Field, c.OldValue, c.NewValue, c.UserName, c.CreatedAt)).ToListAsync(ct);
    }
}
