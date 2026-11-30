namespace Payroll.Domain.Entities;

/// <summary>
/// How one kind of record is numbered. LastNumber is the most recent one issued. The row of the platform itself
/// (billing invoices) has an empty company id.
/// </summary>
public class DocumentSequence
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public string Type { get; set; } = "";
    /// <summary>May hold {YYYY}, {YY} and {MM}, filled in from the record's date.</summary>
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public int Padding { get; set; } = 5;
    public long LastNumber { get; set; }
    /// <summary>For employee numbers: issued when left empty.</summary>
    public bool IsAutomatic { get; set; } = true;
    public bool ResetsYearly { get; set; }
    /// <summary>The year the count belongs to, when it resets.</summary>
    public int Year { get; set; }
}

public static class DocumentTypes
{
    public const string Employee = "EMPLOYEE";
    public const string PayrollRun = "PAYRUN";
    public const string Payslip = "PAYSLIP";
    public const string Loan = "LOAN";
    public const string Leave = "LEAVE";
    public const string Request = "REQUEST";
    public const string Invoice = "INVOICE";

    public sealed record Default(string Type, string Label, string Prefix, int Padding, bool ResetsYearly);

    public static readonly IReadOnlyList<Default> Company = new[]
    {
        new Default(Employee, "Employee numbers", "EMP-", 4, false),
        new Default(PayrollRun, "Payroll runs", "PR-{YYYY}-", 4, true),
        new Default(Payslip, "Payslips", "PS-{YYYY}{MM}-", 5, false),
        new Default(Loan, "Loans and advances", "LN-", 5, false),
        new Default(Leave, "Leave applications", "LV-{YYYY}-", 5, true),
        new Default(Request, "Employee requests", "RQ-{YYYY}-", 5, true),
    };

    public static readonly Default PlatformInvoice = new(Invoice, "Billing invoices", "INV-{YYYY}{MM}-", 5, false);

    public static Default? Find(string type) => type == Invoice ? PlatformInvoice : Company.FirstOrDefault(d => d.Type == type);
}

/// <summary>A record that is given the next number of its kind when it is first saved.</summary>
public interface INumbered
{
    string? Number { get; set; }
    string NumberType { get; }
    /// <summary>Whose sequence is used.</summary>
    Guid NumberOwner { get; }
}
