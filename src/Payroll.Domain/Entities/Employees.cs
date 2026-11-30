namespace Payroll.Domain.Entities;

public enum Gender { Unspecified, Female, Male }
public enum MaritalStatus { Unspecified, Single, Married, Divorced, Widowed }
public enum EmploymentType { Permanent, Contract, Casual, Intern }
public enum PaymentMethod { Bank, MobileWallet, Cash }
/// <summary>How an account shares the net pay: a fixed amount, a percentage, or whatever is left.</summary>
public enum SplitType { Remainder, Amount, Percent }

public enum CodeType { Earning, Deduction, Benefit, EmployerContribution }
public enum CalcMethod { FixedAmount, PercentOfBasic, RateTimesUnits }

public class Employee : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public string EmployeeNumber { get; set; } = "";
    public string? Title { get; set; }
    public string FirstName { get; set; } = "";
    public string? MiddleName { get; set; }
    public string Surname { get; set; } = "";
    /// <summary>Encrypted.</summary>
    public string? NationalIdProtected { get; set; }
    public Gender Gender { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public MaritalStatus MaritalStatus { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? TaxNumber { get; set; }
    public string? NssaNumber { get; set; }
    public bool IsDisabled { get; set; }
    public bool IsBlind { get; set; }

    public Guid PayGroupId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? CostCentreId { get; set; }
    public Guid? GradeId { get; set; }
    public Guid? JobTitleId { get; set; }
    public Guid? LabourBodyId { get; set; }

    public EmploymentType EmploymentType { get; set; }
    public DateOnly HireDate { get; set; }
    public DateOnly? ContractEndDate { get; set; }
    public DateOnly? TerminationDate { get; set; }
    public string? TerminationReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>The sign-in that may see this record in self-service.</summary>
    public string? UserId { get; set; }
    /// <summary>The employee who approves this person's leave.</summary>
    public Guid? ManagerId { get; set; }
}

public class EmployeeBankAccount : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public PaymentMethod Method { get; set; }
    public string Currency { get; set; } = "";
    public Guid? BankId { get; set; }
    public string? BranchCode { get; set; }
    public string? AccountName { get; set; }
    /// <summary>Encrypted. Account or mobile wallet number; null for cash.</summary>
    public string? AccountNumberProtected { get; set; }
    public SplitType SplitType { get; set; }
    public decimal SplitValue { get; set; }
}

public class Dependant : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public string Name { get; set; } = "";
    public string Relationship { get; set; } = "";
    public DateOnly? DateOfBirth { get; set; }
}

/// <summary>An earning, deduction, benefit or employer contribution.</summary>
public class TransactionCode : CodedItem
{
    public CodeType Type { get; set; }
    public CalcMethod Method { get; set; }
    public TaxTreatment TaxTreatment { get; set; }
    public bool Taxable { get; set; }
    public bool Pensionable { get; set; }
    public bool NssaApplicable { get; set; }
    public bool LevyApplicable { get; set; }
    public bool Prorated { get; set; }
    public string? GlAccount { get; set; }
    /// <summary>Seeded codes keep their code and type and cannot be switched off.</summary>
    public bool IsSystem { get; set; }
}

/// <summary>Something that applies to an employee every period between two dates.</summary>
public class RecurringItem : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid TransactionCodeId { get; set; }
    public string Currency { get; set; } = "";
    /// <summary>For fixed amounts.</summary>
    public decimal? Amount { get; set; }
    /// <summary>A percentage of basic pay, or the price of one unit.</summary>
    public decimal? Rate { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
}

public class EmployeeChange : ITenantOwned
{
    public long Id { get; set; }
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public string Field { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    /// <summary>Pay and bank changes: shown only to people who may see pay.</summary>
    public bool IsPayData { get; set; }
    public string? UserName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
