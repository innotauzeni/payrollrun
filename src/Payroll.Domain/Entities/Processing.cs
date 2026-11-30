namespace Payroll.Domain.Entities;

/// <summary>
/// How the system looks and what is printed on payslips. The row without a company is the platform default;
/// a company's row overrides it value by value.
/// </summary>
public class GeneralSetting
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ClientId { get; set; }
    public string? SystemName { get; set; }
    public string? PrimaryColor { get; set; }
    public string? SidebarBackground { get; set; }
    public string? SidebarText { get; set; }
    public string? SidebarActiveBackground { get; set; }
    public string? SidebarActiveText { get; set; }
    public string? TopbarBackground { get; set; }
    public string? TopbarText { get; set; }
    public string? PayslipMessage { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public enum RunStatus { Draft, Submitted, Approved, Closed }

/// <summary>The payroll of one pay period.</summary>
public class PayrollRun : ITenantOwned, INumbered
{
    /// <summary>Given when the record is first saved.</summary>
    public string? Number { get; set; }
    string INumbered.NumberType => DocumentTypes.PayrollRun;
    Guid INumbered.NumberOwner => ClientId;
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid PayGroupId { get; set; }
    public Guid PayPeriodId { get; set; }
    public RunStatus Status { get; set; }
    /// <summary>Changes on every action, so two people cannot act on the same state.</summary>
    public int Version { get; set; }
    public string? RuleSetName { get; set; }
    public bool RulesApproved { get; set; }
    public DateTime? CalculatedAt { get; set; }
    public string? CalculatedById { get; set; }
    public string? CalculatedByName { get; set; }
    public string? SubmittedById { get; set; }
    public string? SubmittedByName { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string? ApprovedByName { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedById { get; set; }
}

/// <summary>Units entered for a run, for items priced per unit.</summary>
public class RunInput : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid RunId { get; set; }
    public Guid RecurringItemId { get; set; }
    public decimal Units { get; set; }
}

/// <summary>One employee's result in a run, with the employee details used at the time.</summary>
public class Payslip : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid RunId { get; set; }
    /// <summary>Given when the pay is approved, and kept after that.</summary>
    public string? Number { get; set; }
    public Guid EmployeeId { get; set; }
    public string EmployeeNumber { get; set; } = "";
    public string EmployeeName { get; set; } = "";
    public string? Department { get; set; }
    public string? JobTitle { get; set; }
    /// <summary>The cost centre code at the time, for the journal.</summary>
    public string? CostCentre { get; set; }
    public string? TaxNumber { get; set; }
    public string? NssaNumber { get; set; }
    /// <summary>Why nothing could be calculated; null when the payslip is good.</summary>
    public string? Error { get; set; }
    public string WarningsJson { get; set; } = "[]";
    public string TraceJson { get; set; } = "[]";
    /// <summary>Counted toward the yearly limits, in the tax rules' base currency.</summary>
    public decimal BonusExempt { get; set; }
    public decimal PensionDeducted { get; set; }
    public List<PayslipLine> Lines { get; set; } = new();
    public List<PayslipTotal> Totals { get; set; } = new();
    public List<PayslipPayment> Payments { get; set; } = new();
}

public class PayslipLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid PayslipId { get; set; }
    public int Position { get; set; }
    /// <summary>The loan a deduction repays.</summary>
    public Guid? SourceId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public CodeType Type { get; set; }
    public string Currency { get; set; } = "";
    public decimal Amount { get; set; }
}

public class PayslipTotal : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid PayslipId { get; set; }
    public string Currency { get; set; } = "";
    public decimal Earnings { get; set; }
    public decimal Benefits { get; set; }
    public decimal TaxableIncome { get; set; }
    public decimal Deductions { get; set; }
    public decimal NetPay { get; set; }
    public decimal EmployerCost { get; set; }
    public decimal InsurableEarnings { get; set; }
    public decimal LevyBase { get; set; }
}

/// <summary>How part of the net pay reaches the employee, fixed when the payslip was calculated.</summary>
public class PayslipPayment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid PayslipId { get; set; }
    public string Currency { get; set; } = "";
    public PaymentMethod Method { get; set; }
    public string? BankCode { get; set; }
    public string? BankName { get; set; }
    public string? BranchCode { get; set; }
    public string? AccountName { get; set; }
    /// <summary>Encrypted.</summary>
    public string? AccountNumberProtected { get; set; }
    public decimal Amount { get; set; }
}
