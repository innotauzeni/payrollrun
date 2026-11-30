using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>A rule broken by one field, so an import can name the column.</summary>
public sealed class RuleException : AppException
{
    public string Field { get; }
    public RuleException(string field, string message) : base(message) => Field = field;
}

/// <summary>Everything about one company needed to check employee data. Loaded once, also for a whole import.</summary>
public sealed class CompanyData
{
    public required Guid ClientId { get; init; }
    public required List<PayGroup> PayGroups { get; init; }
    public required List<Branch> Branches { get; init; }
    public required List<Department> Departments { get; init; }
    public required List<CostCentre> CostCentres { get; init; }
    public required List<Grade> Grades { get; init; }
    public required List<JobTitle> JobTitles { get; init; }
    public required List<LabourBody> LabourBodies { get; init; }
    public required List<Bank> Banks { get; init; }
    public required List<Currency> Currencies { get; init; }
    public required List<TransactionCode> Codes { get; init; }
    /// <summary>Employee number to employee id.</summary>
    public required Dictionary<string, Guid> Numbers { get; init; }
    /// <summary>Normalised national id to employee id.</summary>
    public required Dictionary<string, Guid> NationalIds { get; init; }

    public static async Task<CompanyData> LoadAsync(PayrollDbContext db, ISecretProtector protector, Guid company, CancellationToken ct)
    {
        Task<List<T>> All<T>() where T : class, ITenantOwned => db.Set<T>().AsNoTracking().Where(x => x.ClientId == company).ToListAsync(ct);
        var people = await db.Employees.AsNoTracking().Where(e => e.ClientId == company)
            .Select(e => new { e.Id, e.EmployeeNumber, e.NationalIdProtected }).ToListAsync(ct);
        var ids = new Dictionary<string, Guid>();
        foreach (var p in people.Where(p => p.NationalIdProtected != null)) ids[EmployeeRules.Normalise(protector.Unprotect(p.NationalIdProtected!))] = p.Id;
        return new CompanyData
        {
            ClientId = company,
            PayGroups = await All<PayGroup>(), Branches = await All<Branch>(), Departments = await All<Department>(), CostCentres = await All<CostCentre>(),
            Grades = await All<Grade>(), JobTitles = await All<JobTitle>(), LabourBodies = await All<LabourBody>(), Banks = await All<Bank>(),
            Currencies = await All<Currency>(), Codes = await All<TransactionCode>(),
            Numbers = people.ToDictionary(p => p.EmployeeNumber, p => p.Id, StringComparer.OrdinalIgnoreCase),
            NationalIds = ids,
        };
    }
}

public static class EmployeeRules
{
    /// <summary>National ids compare without spaces, dashes or letter case.</summary>
    public static string Normalise(string nationalId) => new(nationalId.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    public static string Mask(string value) => value.Length <= 3 ? "•••" : "•••" + value[^3..];

    private static string Text(string? value, string field, int max, bool required = false)
    {
        var v = value?.Trim() ?? "";
        if (required && v.Length == 0) throw new RuleException(field, $"{field} is required.");
        if (v.Length > max) throw new RuleException(field, $"{field} may be at most {max} characters.");
        return v;
    }

    private static string? Optional(string? value, string field, int max) => Text(value, field, max) is { Length: > 0 } v ? v : null;

    private static void Reference<T>(IEnumerable<T> items, Guid? id, string field, Func<T, Guid> key)
    {
        if (id != null && !items.Any(x => key(x) == id)) throw new RuleException(field, $"The {field} chosen does not exist.");
    }

    /// <summary>Checks the data and copies it onto the employee. Throws before changing anything.</summary>
    public static void Apply(Employee e, EmployeeData d, CompanyData company, ISecretProtector protector)
    {
        var number = Text(d.EmployeeNumber, "EmployeeNumber", 30, true).ToUpperInvariant();
        if (company.Numbers.TryGetValue(number, out var owner) && owner != e.Id)
            throw new RuleException("EmployeeNumber", $"The employee number {number} is already used.");
        var first = Text(d.FirstName, "FirstName", 100, true);
        var surname = Text(d.Surname, "Surname", 100, true);
        var nationalId = Optional(d.NationalId, "NationalId", 50);
        if (nationalId != null)
        {
            var key = Normalise(nationalId);
            if (key.Length == 0) throw new RuleException("NationalId", "The national ID has no letters or digits.");
            if (company.NationalIds.TryGetValue(key, out var holder) && holder != e.Id)
                throw new RuleException("NationalId", "Another employee already has this national ID.");
        }
        var email = Optional(d.Email, "Email", 200);
        if (email != null && !(System.Net.Mail.MailAddress.TryCreate(email, out var parsed) && parsed.Address == email))
            throw new RuleException("Email", "Enter a valid email address.");

        if (d.HireDate.Year is < 1940 or > 2100) throw new RuleException("HireDate", "HireDate is required.");
        if (d.DateOfBirth is { } born && (born.Year < 1900 || born >= d.HireDate))
            throw new RuleException("DateOfBirth", "The date of birth must be before the hire date.");
        if (d.ContractEndDate < d.HireDate) throw new RuleException("ContractEndDate", "The contract cannot end before the hire date.");
        if (d.TerminationDate < d.HireDate) throw new RuleException("TerminationDate", "Employment cannot end before the hire date.");
        if (!Enum.IsDefined(d.Gender)) throw new RuleException("Gender", "Unknown gender.");
        if (!Enum.IsDefined(d.MaritalStatus)) throw new RuleException("MaritalStatus", "Unknown marital status.");
        if (!Enum.IsDefined(d.EmploymentType)) throw new RuleException("EmploymentType", "Unknown employment type.");

        var group = company.PayGroups.FirstOrDefault(g => g.Id == d.PayGroupId) ?? throw new RuleException("PayGroup", "Choose a pay group.");
        if (!group.IsActive && e.PayGroupId != group.Id) throw new RuleException("PayGroup", $"The pay group {group.Code} is not active.");
        Reference(company.Branches, d.BranchId, "Branch", x => x.Id);
        Reference(company.Departments, d.DepartmentId, "Department", x => x.Id);
        Reference(company.CostCentres, d.CostCentreId, "CostCentre", x => x.Id);
        Reference(company.Grades, d.GradeId, "Grade", x => x.Id);
        Reference(company.JobTitles, d.JobTitleId, "JobTitle", x => x.Id);
        Reference(company.LabourBodies, d.LabourBodyId, "LabourBody", x => x.Id);

        var title = Optional(d.Title, "Title", 20);
        var middle = Optional(d.MiddleName, "MiddleName", 100);
        var phone = Optional(d.Phone, "Phone", 50);
        var address = Optional(d.Address, "Address", 500);
        var tax = Optional(d.TaxNumber, "TaxNumber", 50);
        var nssa = Optional(d.NssaNumber, "NssaNumber", 50);
        var reason = d.TerminationDate == null ? null : Optional(d.TerminationReason, "TerminationReason", 300);

        e.EmployeeNumber = number; e.Title = title; e.FirstName = first; e.MiddleName = middle; e.Surname = surname;
        e.NationalIdProtected = nationalId == null ? null : protector.Protect(nationalId);
        e.Gender = d.Gender; e.DateOfBirth = d.DateOfBirth; e.MaritalStatus = d.MaritalStatus;
        e.Email = email; e.Phone = phone; e.Address = address; e.TaxNumber = tax; e.NssaNumber = nssa;
        e.IsDisabled = d.IsDisabled; e.IsBlind = d.IsBlind;
        e.PayGroupId = d.PayGroupId; e.BranchId = d.BranchId; e.DepartmentId = d.DepartmentId; e.CostCentreId = d.CostCentreId;
        e.GradeId = d.GradeId; e.JobTitleId = d.JobTitleId; e.LabourBodyId = d.LabourBodyId;
        e.EmploymentType = d.EmploymentType; e.HireDate = d.HireDate; e.ContractEndDate = d.ContractEndDate;
        e.TerminationDate = d.TerminationDate; e.TerminationReason = reason;

        // remember them, so a later row of the same import cannot repeat them
        company.Numbers[number] = e.Id;
        if (nationalId != null) company.NationalIds[Normalise(nationalId)] = e.Id;
    }

    /// <summary>The whole set of an employee's payment accounts. Each currency used needs exactly one account taking the remainder.</summary>
    public static List<EmployeeBankAccount> Accounts(IReadOnlyList<BankAccountDto> input, Guid employeeId, CompanyData company, ISecretProtector protector)
    {
        if (input.Count > 10) throw new RuleException("Accounts", "At most ten accounts per employee.");
        var result = new List<EmployeeBankAccount>();
        foreach (var a in input)
        {
            var currency = ActiveCurrency(a.Currency, "AccountCurrency", company);
            if (!Enum.IsDefined(a.Method)) throw new RuleException("PaymentMethod", "Unknown payment method.");
            if (!Enum.IsDefined(a.SplitType)) throw new RuleException("SplitType", "Unknown split type.");
            var number = a.Method == PaymentMethod.Cash ? null : Text(a.AccountNumber, "AccountNumber", 34, true);
            if (number != null && !number.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '+'))
                throw new RuleException("AccountNumber", "An account number has only letters, digits, spaces, + and -.");
            Guid? bank = null;
            if (a.Method == PaymentMethod.Bank)
            {
                bank = a.BankId ?? throw new RuleException("Bank", "Choose a bank.");
                if (!company.Banks.Any(x => x.Id == bank)) throw new RuleException("Bank", "The bank chosen does not exist.");
            }
            if (a.SplitType == SplitType.Amount && a.SplitValue <= 0) throw new RuleException("SplitValue", "Enter an amount above zero.");
            if (a.SplitType == SplitType.Percent && a.SplitValue is <= 0 or > 100) throw new RuleException("SplitValue", "A percentage is above 0 and at most 100.");
            result.Add(new EmployeeBankAccount
            {
                ClientId = company.ClientId, EmployeeId = employeeId, Method = a.Method, Currency = currency, BankId = bank,
                BranchCode = a.Method == PaymentMethod.Bank ? Optional(a.BranchCode, "BranchCode", 20) : null,
                AccountName = Optional(a.AccountName, "AccountName", 200),
                AccountNumberProtected = number == null ? null : protector.Protect(number),
                SplitType = a.SplitType, SplitValue = a.SplitType == SplitType.Remainder ? 0 : a.SplitValue,
            });
        }
        foreach (var perCurrency in result.GroupBy(a => a.Currency))
        {
            if (perCurrency.Count(a => a.SplitType == SplitType.Remainder) != 1)
                throw new RuleException("SplitType", $"Exactly one {perCurrency.Key} account must take the remainder.");
            if (perCurrency.Where(a => a.SplitType == SplitType.Percent).Sum(a => a.SplitValue) > 100)
                throw new RuleException("SplitValue", $"The {perCurrency.Key} percentages add up to more than 100.");
        }
        return result;
    }

    private static string ActiveCurrency(string? code, string field, CompanyData company)
    {
        var value = Text(code, field, 3, true).ToUpperInvariant();
        return company.Currencies.Any(c => c.Code == value && c.IsActive) ? value : throw new RuleException(field, $"{value} is not an active currency.");
    }

    /// <summary>Checks a recurring item against the employee's other items and copies it onto the item.</summary>
    public static void Apply(RecurringItem item, SaveRecurringItemRequest r, CompanyData company, IEnumerable<RecurringItem> others)
    {
        var code = company.Codes.FirstOrDefault(c => c.Id == r.TransactionCodeId) ?? throw new RuleException("Code", "Choose a transaction code.");
        if (!code.IsActive) throw new RuleException("Code", $"The code {code.Code} is not active.");
        var currency = ActiveCurrency(r.Currency, "Currency", company);

        decimal? amount = null, rate = null;
        if (code.Method == CalcMethod.FixedAmount)
            amount = r.Amount is > 0 ? Money(r.Amount.Value, "Amount") : throw new RuleException("Amount", $"{code.Code} needs an amount above zero.");
        else
        {
            rate = r.Rate is > 0 ? Money(r.Rate.Value, "Rate") : throw new RuleException("Rate", $"{code.Code} needs a rate above zero.");
            if (code.Method == CalcMethod.PercentOfBasic && rate > 100) throw new RuleException("Rate", "A percentage of basic pay is at most 100.");
        }
        if (r.StartDate.Year is < 1940 or > 2100) throw new RuleException("StartDate", "StartDate is required.");
        if (r.EndDate < r.StartDate) throw new RuleException("EndDate", "The end date is before the start date.");

        var end = r.EndDate ?? DateOnly.MaxValue;
        if (others.Any(o => o.Id != item.Id && o.TransactionCodeId == code.Id && o.Currency == currency
                            && o.StartDate <= end && r.StartDate <= (o.EndDate ?? DateOnly.MaxValue)))
            throw new RuleException("StartDate", $"{code.Code} in {currency} already runs during those dates. End the earlier one first.");

        item.TransactionCodeId = code.Id; item.Currency = currency; item.Amount = amount; item.Rate = rate;
        item.StartDate = r.StartDate; item.EndDate = r.EndDate;
    }

    private static decimal Money(decimal value, string field) =>
        value <= 1_000_000_000_000m && decimal.Round(value, 4) == value ? value : throw new RuleException(field, $"{field} is too large or has more than four decimals.");

    public static string Describe(RecurringItem i) =>
        string.Create(CultureInfo.InvariantCulture, $"{(i.Amount != null ? "amount " + i.Amount.Value.ToString("0.####", CultureInfo.InvariantCulture) : "rate " + i.Rate!.Value.ToString("0.####", CultureInfo.InvariantCulture))} from {i.StartDate:yyyy-MM-dd}{(i.EndDate == null ? "" : $" to {i.EndDate:yyyy-MM-dd}")}");
}
