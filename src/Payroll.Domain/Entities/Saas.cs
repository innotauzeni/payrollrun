namespace Payroll.Domain.Entities;

/// <summary>
/// Pay already given this tax year by an earlier system, for one employee in one currency. It counts toward the yearly
/// limits and appears on the annual return and tax statements.
/// </summary>
public class OpeningFigure : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public int Year { get; set; }
    /// <summary>The figures cover January to this month.</summary>
    public int ThroughMonth { get; set; }
    public string Currency { get; set; } = "";
    public decimal Gross { get; set; }
    public decimal Benefits { get; set; }
    public decimal Taxable { get; set; }
    public decimal NssaEmployee { get; set; }
    public decimal Paye { get; set; }
    public decimal AidsLevy { get; set; }
    /// <summary>Held only on the row in the tax rules' base currency.</summary>
    public decimal BonusExempt { get; set; }
    public decimal PensionDeducted { get; set; }
}

/// <summary>What a company pays to use the system each month.</summary>
public class Plan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Currency { get; set; } = "USD";
    public decimal MonthlyFee { get; set; }
    public decimal FeePerEmployee { get; set; }
    /// <summary>Null = no limit.</summary>
    public int? MaxEmployees { get; set; }
    /// <summary>Offered on the sign-up page.</summary>
    public bool IsPublic { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A company's plan. A company without one is not limited.</summary>
public class Subscription
{
    public Guid ClientId { get; set; }
    public Guid PlanId { get; set; }
    public DateOnly TrialEndsOn { get; set; }
    public DateOnly? PaidThrough { get; set; }
}

public enum InvoiceStatus { Open, Paid, Void }

public class Invoice : INumbered
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public string Number { get; set; } = "";
    string? INumbered.Number { get => Number; set => Number = value ?? ""; }
    string INumbered.NumberType => DocumentTypes.Invoice;
    Guid INumbered.NumberOwner => Guid.Empty;   // one series for the whole platform
    public string PlanName { get; set; } = "";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int Employees { get; set; }
    public string Currency { get; set; } = "";
    public decimal Amount { get; set; }
    public InvoiceStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }
    public string? PaymentMethod { get; set; }
    public string? PaymentReference { get; set; }
    /// <summary>Where the gateway is asked how the latest payment attempt went.</summary>
    public string? PollUrl { get; set; }
}

/// <summary>The platform operator's choices; one row.</summary>
public class PlatformSetting
{
    public int Id { get; set; } = 1;
    public bool SignUpEnabled { get; set; }
    public int TrialDays { get; set; } = 30;
    /// <summary>Days after the trial or paid period ends before new payroll is stopped.</summary>
    public int GraceDays { get; set; } = 14;
}

/// <summary>Another company a user may work in, besides their own: a payroll bureau's accountant.</summary>
public class UserCompany
{
    public string UserId { get; set; } = "";
    public Guid ClientId { get; set; }
}
