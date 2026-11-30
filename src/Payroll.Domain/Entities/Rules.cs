namespace Payroll.Domain.Entities;

/// <summary>How a code affects tax beyond its flags.</summary>
public enum TaxTreatment
{
    Normal,
    /// <summary>An earning that is exempt up to the yearly bonus amount.</summary>
    Bonus,
    /// <summary>A deduction that reduces taxable income.</summary>
    PensionContribution,
    /// <summary>A deduction that earns the medical tax credit.</summary>
    MedicalContribution,
}

/// <summary>
/// The statutory figures that apply from a date. Shared by all companies and maintained by the platform operator.
/// An approved set never changes: a new law means a new set.
/// </summary>
public class TaxRuleSet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DateOnly EffectiveFrom { get; set; }
    /// <summary>StatutoryRules as JSON.</summary>
    public string RulesJson { get; set; } = "{}";
    /// <summary>Where the figures came from and what still needs checking.</summary>
    public string Source { get; set; } = "";
    public bool IsApproved { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
}
