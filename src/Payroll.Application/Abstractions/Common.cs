namespace Payroll.Application.Abstractions;

/// <summary>Who is calling. It limits which company's rows the database context returns and accepts.</summary>
public interface ICallerScope
{
    string? UserId { get; }
    string? UserName { get; }
    string? IpAddress { get; }
    /// <summary>The caller's company; null for platform operators and anonymous callers.</summary>
    Guid? ClientId { get; }
    /// <summary>True for platform operators and background work. False + no ClientId = sees no company data.</summary>
    bool IsUnrestricted { get; }
    IReadOnlySet<string> Permissions { get; }
}

/// <summary>Work done by the application itself (startup seeding, background jobs).</summary>
public sealed class SystemCallerScope : ICallerScope
{
    public string? UserId => null;
    public string? UserName => "system";
    public string? IpAddress => null;
    public Guid? ClientId => null;
    public bool IsUnrestricted => true;
    public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
}

/// <summary>A business rule said no. The API turns it into a problem response with this status.</summary>
public class AppException : Exception
{
    public int Status { get; }
    public AppException(string message, int status = 400) : base(message) => Status = status;

    public static AppException NotFound(string what) => new($"{what} was not found.", 404);
    public static AppException Forbidden(string message) => new(message, 403);
    public static AppException Conflict(string message) => new(message, 409);
    public static AppException Unauthorized(string message) => new(message, 401);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
