namespace Payroll.Domain.Entities;

/// <summary>A row that belongs to one company. The database context filters and guards every such row by the caller's company.</summary>
public interface ITenantOwned
{
    Guid ClientId { get; }
}

/// <summary>A tenant: the employer whose payroll is run.</summary>
public class Client
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? TradingName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A site, depot or office of a company.</summary>
public class Branch : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Who did what. ClientId null = a platform action; only the platform operator sees those.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public Guid? ClientId { get; set; }
    public string? UserId { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
