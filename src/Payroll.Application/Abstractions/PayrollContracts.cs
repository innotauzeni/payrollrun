using Payroll.Domain.Entities;

namespace Payroll.Application.Abstractions;

/// <summary>The company the current request works on: the user's own, or the one a platform operator picked.</summary>
public interface ICompanyContext
{
    Guid Require();
}

/// <summary>Encrypts sensitive values before they are stored.</summary>
public interface ISecretProtector
{
    string Protect(string value);
    string Unprotect(string value);
}

// ---- company setup ---------------------------------------------------------------------------------------------
public sealed record CompanySettingsDto(string? TaxNumber, string? NssaNumber, string? ZimdefNumber, string? NecNumber,
    decimal ApwcsPercent = 0, bool ExemptFromZimdef = false, bool ExemptFromStandardsLevy = false);

public enum LookupKind { Departments, CostCentres, Grades, JobTitles, LabourBodies, Banks }
public sealed record LookupDto(Guid Id, string Code, string Name, bool IsActive);
public sealed record SaveLookupRequest(string Code, string Name, bool IsActive);

public sealed record CurrencyDto(Guid Id, string Code, string Name, bool IsBase, bool IsActive);
public sealed record SaveCurrencyRequest(string Code, string Name, bool IsBase, bool IsActive);
public sealed record ExchangeRateDto(Guid Id, string CurrencyCode, DateOnly EffectiveDate, decimal Rate);
public sealed record SaveExchangeRateRequest(string CurrencyCode, DateOnly EffectiveDate, decimal Rate);

public sealed record PayGroupDto(Guid Id, string Code, string Name, PayFrequency Frequency, DateOnly? AnchorDate, bool IsActive);
public sealed record SavePayGroupRequest(string Code, string Name, PayFrequency Frequency, DateOnly? AnchorDate, bool IsActive);
public sealed record PayPeriodDto(Guid Id, int Year, int Number, DateOnly StartDate, DateOnly EndDate, DateOnly PayDate, PeriodStatus Status);

public interface ISetupService
{
    Task<CompanySettingsDto> GetSettingsAsync(CancellationToken ct);
    Task<CompanySettingsDto> SaveSettingsAsync(CompanySettingsDto request, CancellationToken ct);
    Task<IReadOnlyList<LookupDto>> ListLookupsAsync(LookupKind kind, CancellationToken ct);
    Task<LookupDto> SaveLookupAsync(LookupKind kind, Guid? id, SaveLookupRequest request, CancellationToken ct);
    Task<IReadOnlyList<CurrencyDto>> ListCurrenciesAsync(CancellationToken ct);
    Task<CurrencyDto> SaveCurrencyAsync(Guid? id, SaveCurrencyRequest request, CancellationToken ct);
    Task<IReadOnlyList<ExchangeRateDto>> ListRatesAsync(CancellationToken ct);
    Task<ExchangeRateDto> SaveRateAsync(SaveExchangeRateRequest request, CancellationToken ct);
    Task DeleteRateAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<PayGroupDto>> ListPayGroupsAsync(CancellationToken ct);
    Task<PayGroupDto> SavePayGroupAsync(Guid? id, SavePayGroupRequest request, CancellationToken ct);
    Task<IReadOnlyList<PayPeriodDto>> ListPeriodsAsync(Guid payGroupId, int year, CancellationToken ct);
    Task<IReadOnlyList<PayPeriodDto>> GeneratePeriodsAsync(Guid payGroupId, int year, CancellationToken ct);
    Task<PayPeriodDto> SetPayDateAsync(Guid periodId, DateOnly payDate, CancellationToken ct);
}

// ---- transaction codes -----------------------------------------------------------------------------------------
public sealed record TransactionCodeDto(Guid Id, string Code, string Name, CodeType Type, CalcMethod Method, bool Taxable, bool Pensionable,
    bool NssaApplicable, bool LevyApplicable, bool Prorated, string? GlAccount, bool IsSystem, bool IsActive, TaxTreatment TaxTreatment);
public sealed record SaveTransactionCodeRequest(string Code, string Name, CodeType Type, CalcMethod Method, bool Taxable, bool Pensionable,
    bool NssaApplicable, bool LevyApplicable, bool Prorated, string? GlAccount, bool IsActive, TaxTreatment TaxTreatment = TaxTreatment.Normal);

public interface ITransactionCodeService
{
    Task<IReadOnlyList<TransactionCodeDto>> ListAsync(CancellationToken ct);
    Task<TransactionCodeDto> SaveAsync(Guid? id, SaveTransactionCodeRequest request, CancellationToken ct);
}

// ---- employees -------------------------------------------------------------------------------------------------
public sealed record EmployeeListItem(Guid Id, string EmployeeNumber, string FirstName, string Surname, Guid PayGroupId, string PayGroup,
    string? Department, string? JobTitle, DateOnly HireDate, DateOnly? TerminationDate);
public sealed record EmployeeFilter(string? Search, Guid? PayGroupId, bool IncludeTerminated, int Page, int PageSize);

public sealed record EmployeeData(string EmployeeNumber, string? Title, string FirstName, string? MiddleName, string Surname, string? NationalId,
    Gender Gender, DateOnly? DateOfBirth, MaritalStatus MaritalStatus, string? Email, string? Phone, string? Address, string? TaxNumber,
    string? NssaNumber, bool IsDisabled, bool IsBlind, Guid PayGroupId, Guid? BranchId, Guid? DepartmentId, Guid? CostCentreId, Guid? GradeId,
    Guid? JobTitleId, Guid? LabourBodyId, EmploymentType EmploymentType, DateOnly HireDate, DateOnly? ContractEndDate,
    DateOnly? TerminationDate, string? TerminationReason);
public sealed record EmployeeDto(Guid Id, EmployeeData Data);

public sealed record BankAccountDto(PaymentMethod Method, string Currency, Guid? BankId, string? BranchCode, string? AccountName,
    string? AccountNumber, SplitType SplitType, decimal SplitValue);
public sealed record DependantDto(string Name, string Relationship, DateOnly? DateOfBirth);
public sealed record RecurringItemDto(Guid Id, Guid TransactionCodeId, string Code, string Name, CodeType Type, CalcMethod Method,
    string Currency, decimal? Amount, decimal? Rate, DateOnly StartDate, DateOnly? EndDate);
public sealed record SaveRecurringItemRequest(Guid TransactionCodeId, string Currency, decimal? Amount, decimal? Rate, DateOnly StartDate, DateOnly? EndDate);
public sealed record EmployeeChangeDto(string Field, string? OldValue, string? NewValue, string? UserName, DateTime CreatedAt);

/// <summary>What the employee form offers to choose from.</summary>
public sealed record EmployeeOptions(IReadOnlyList<PayGroupDto> PayGroups, IReadOnlyList<BranchDto> Branches, IReadOnlyList<LookupDto> Departments,
    IReadOnlyList<LookupDto> CostCentres, IReadOnlyList<LookupDto> Grades, IReadOnlyList<LookupDto> JobTitles, IReadOnlyList<LookupDto> LabourBodies,
    IReadOnlyList<LookupDto> Banks, IReadOnlyList<CurrencyDto> Currencies, IReadOnlyList<TransactionCodeDto> TransactionCodes);

public interface IEmployeeService
{
    Task<PagedResult<EmployeeListItem>> ListAsync(EmployeeFilter filter, CancellationToken ct);
    Task<EmployeeOptions> OptionsAsync(CancellationToken ct);
    Task<EmployeeDto> GetAsync(Guid id, CancellationToken ct);
    Task<EmployeeDto> CreateAsync(EmployeeData data, CancellationToken ct);
    Task<EmployeeDto> UpdateAsync(Guid id, EmployeeData data, CancellationToken ct);
    Task<IReadOnlyList<BankAccountDto>> GetBankAccountsAsync(Guid employeeId, CancellationToken ct);
    Task<IReadOnlyList<BankAccountDto>> SaveBankAccountsAsync(Guid employeeId, IReadOnlyList<BankAccountDto> accounts, CancellationToken ct);
    Task<IReadOnlyList<DependantDto>> GetDependantsAsync(Guid employeeId, CancellationToken ct);
    Task<IReadOnlyList<DependantDto>> SaveDependantsAsync(Guid employeeId, IReadOnlyList<DependantDto> dependants, CancellationToken ct);
    Task<IReadOnlyList<RecurringItemDto>> GetItemsAsync(Guid employeeId, CancellationToken ct);
    Task<IReadOnlyList<RecurringItemDto>> SaveItemAsync(Guid employeeId, Guid? itemId, SaveRecurringItemRequest request, CancellationToken ct);
    Task<IReadOnlyList<RecurringItemDto>> DeleteItemAsync(Guid employeeId, Guid itemId, CancellationToken ct);
    Task<IReadOnlyList<EmployeeChangeDto>> HistoryAsync(Guid employeeId, CancellationToken ct);
}

// ---- import ----------------------------------------------------------------------------------------------------
public sealed record ImportError(string Sheet, int Row, string Column, string Message);
/// <summary>Imported is false for a check-only run and whenever there are errors: nothing is stored then.</summary>
public sealed record ImportResult(bool Imported, int Employees, int RecurringItems, int BankAccounts, IReadOnlyList<string> NewLookups,
    IReadOnlyList<ImportError> Errors);

public interface IEmployeeImportService
{
    Task<byte[]> TemplateAsync(CancellationToken ct);
    Task<ImportResult> ImportAsync(Stream file, bool checkOnly, bool createMissingLookups, CancellationToken ct);
}
