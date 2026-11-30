namespace Payroll.Domain.Entities;

public enum RequestKind { Loan, Overtime, PersonalDetails, BankAccount }
public enum RequestStatus { Pending, Approved, Rejected, Cancelled }

/// <summary>Something an employee asks for. Nothing changes until someone else approves it.</summary>
public class EmployeeRequest : ITenantOwned, INumbered
{
    /// <summary>Given when the record is first saved.</summary>
    public string? Number { get; set; }
    string INumbered.NumberType => DocumentTypes.Request;
    Guid INumbered.NumberOwner => ClientId;
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public RequestKind Kind { get; set; }
    /// <summary>The details as encrypted JSON: they can hold account numbers.</summary>
    public string PayloadProtected { get; set; } = "";
    public RequestStatus Status { get; set; }
    public string CreatedById { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}
