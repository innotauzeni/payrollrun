namespace Payroll.Domain.Entities;

public enum PayFrequency { Monthly, Fortnightly, Weekly, Daily }
public enum PeriodStatus { Open, Closed }

/// <summary>Statutory registration details of an employer. One row per company.</summary>
public class CompanySettings : ITenantOwned
{
    public Guid ClientId { get; set; }
    public string? TaxNumber { get; set; }
    public string? NssaNumber { get; set; }
    public string? ZimdefNumber { get; set; }
    public string? NecNumber { get; set; }
    /// <summary>Accident insurance rate for the company's industry; zero until entered.</summary>
    public decimal ApwcsPercent { get; set; }
    public bool ExemptFromZimdef { get; set; }
    public bool ExemptFromStandardsLevy { get; set; }
}

/// <summary>A company's own short list: a code and a name.</summary>
public abstract class CodedItem : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public class Department : CodedItem { }
public class CostCentre : CodedItem { }
public class Grade : CodedItem { }
public class JobTitle : CodedItem { }
/// <summary>An employment council (NEC) or trade union.</summary>
public class LabourBody : CodedItem { }
public class Bank : CodedItem { }

public class Currency : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    /// <summary>Three letters, e.g. USD or ZWG.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsBase { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ExchangeRate : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public DateOnly EffectiveDate { get; set; }
    /// <summary>Units of this currency for one unit of the base currency.</summary>
    public decimal Rate { get; set; }
}

/// <summary>People paid on the same calendar.</summary>
public class PayGroup : CodedItem
{
    public PayFrequency Frequency { get; set; }
    /// <summary>For weekly and fortnightly groups: the first day of any one period; all others follow from it.</summary>
    public DateOnly? AnchorDate { get; set; }
}

public class PayPeriod : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid PayGroupId { get; set; }
    public int Year { get; set; }
    public int Number { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public DateOnly PayDate { get; set; }
    public PeriodStatus Status { get; set; }
}
