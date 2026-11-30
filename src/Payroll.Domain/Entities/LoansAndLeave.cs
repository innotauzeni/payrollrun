namespace Payroll.Domain.Entities;

public enum LoanStatus { Active, Suspended }

/// <summary>
/// A loan or advance repaid through payroll. The balance is never stored: it is the total to repay, less approved payroll
/// deductions, less payments made outside payroll.
/// </summary>
public class Loan : ITenantOwned, INumbered
{
    /// <summary>Given when the record is first saved.</summary>
    public string? Number { get; set; }
    string INumbered.NumberType => DocumentTypes.Loan;
    Guid INumbered.NumberOwner => ClientId;
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public string Name { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal Principal { get; set; }
    /// <summary>The principal plus any agreed interest.</summary>
    public decimal TotalToRepay { get; set; }
    public decimal Instalment { get; set; }
    public DateOnly IssuedOn { get; set; }
    /// <summary>Deductions start in the first period ending on or after this date.</summary>
    public DateOnly FirstDeduction { get; set; }
    public LoanStatus Status { get; set; }
    /// <summary>Take the whole balance from the next pay, for example when employment ends.</summary>
    public bool DeductInFull { get; set; }
}

public class LoanPayment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid LoanId { get; set; }
    public DateOnly PaidOn { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}

public class LeaveType : CodedItem
{
    /// <summary>Days earned per year, a twelfth for each completed month.</summary>
    public decimal DaysPerYear { get; set; }
    public bool IsPaid { get; set; } = true;
    public bool AllowNegative { get; set; }
    /// <summary>Earning starts here (or at the hire date if later): the day balances were brought into the system.</summary>
    public DateOnly? AccrueFrom { get; set; }
}

public class PublicHoliday : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = "";
}

public enum LeaveStatus { Pending, Approved, Rejected, Cancelled }

public class LeaveEntry : ITenantOwned, INumbered
{
    /// <summary>Given when the record is first saved.</summary>
    public string? Number { get; set; }
    string INumbered.NumberType => DocumentTypes.Leave;
    Guid INumbered.NumberOwner => ClientId;
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LeaveTypeId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    /// <summary>Working days: Monday to Friday, less public holidays.</summary>
    public decimal Days { get; set; }
    public LeaveStatus Status { get; set; }
    public string? Note { get; set; }
    public string? RecordedBy { get; set; }
    public string? DecidedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Opening balances, corrections and days paid out.</summary>
public class LeaveAdjustment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LeaveTypeId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Days { get; set; }
    public string Reason { get; set; } = "";
}

/// <summary>A one-off amount for one employee in one run: a bonus, backpay, leave pay and the like.</summary>
public class RunAdjustment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid RunId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid TransactionCodeId { get; set; }
    public string Currency { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}
