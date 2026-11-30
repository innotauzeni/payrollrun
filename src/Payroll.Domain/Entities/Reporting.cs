namespace Payroll.Domain.Entities;

public enum ReturnKind { Paye, Nssa, Levies, Annual }

/// <summary>A company's own columns for a return, so it can follow the authority's current template.</summary>
public class ReturnLayout : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public ReturnKind Kind { get; set; }
    /// <summary>List of { field, header } as JSON.</summary>
    public string ColumnsJson { get; set; } = "[]";
}

/// <summary>The ledger accounts a payslip code is posted to.</summary>
public class GlMapping : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    /// <summary>A transaction code, a statutory code such as PAYE, or NETPAY.</summary>
    public string Code { get; set; } = "";
    public string? DebitAccount { get; set; }
    public string? CreditAccount { get; set; }
}
