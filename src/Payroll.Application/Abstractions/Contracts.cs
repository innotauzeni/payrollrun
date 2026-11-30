namespace Payroll.Application.Abstractions;

// ---- sign-in ---------------------------------------------------------------------------------------------------
/// <summary>Identifier is an email or a username. Email is still accepted from older clients.</summary>
public sealed record LoginRequest(string? Identifier, string Password, string? Email = null);
public sealed record RefreshRequest(string RefreshToken);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record MenuItemDto(int Id, string Name, string Route);
public sealed record MenuModuleDto(string Name, string Icon, IReadOnlyList<MenuItemDto> Items);
public sealed record MenuSectionDto(string Name, IReadOnlyList<MenuModuleDto> Modules);

public sealed record MeDto(string Id, string Email, string Name, string Surname, Guid? ClientId, string? ClientName, bool MustChangePassword,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions, IReadOnlyList<MenuSectionDto> Menus)
{
    public string UserName { get; init; } = "";
    public string? Phone { get; init; }
    public DateTime? LastLoginAt { get; init; }
    public DateTime CreatedAt { get; init; }
    /// <summary>The companies this user may work in, when there is more than their own.</summary>
    public IReadOnlyList<Payroll.Application.Features.CompanyChoice> Companies { get; init; } = Array.Empty<Payroll.Application.Features.CompanyChoice>();
}

public sealed record AuthResult(string AccessToken, string RefreshToken, DateTime ExpiresAt, MeDto User);

/// <summary>What the token check needs about a user on each request.</summary>
public sealed record UserAccess(Guid? ClientId, bool IsPlatform, bool MustChangePassword, IReadOnlyList<string> Permissions)
{
    /// <summary>The request named a company this user may not work in.</summary>
    public bool CompanyRefused { get; init; }
}

public interface IAuthService
{
    Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken ct);
    Task LogoutAsync(string refreshToken, CancellationToken ct);
    Task<AuthResult> ChangePasswordAsync(string userId, ChangePasswordRequest request, CancellationToken ct);
    Task<MeDto> MeAsync(string userId, CancellationToken ct);
    /// <summary>Returns a new session: changing the email or username ends the others.</summary>
    Task<AuthResult> UpdateProfileAsync(string userId, Features.UpdateProfileRequest request, CancellationToken ct);
    /// <summary>Null when the token must no longer be accepted (user or company deactivated, password changed).</summary>
    Task<UserAccess?> AccessAsync(string userId, string securityStamp, Guid? workingCompany, CancellationToken ct);
}

// ---- companies -------------------------------------------------------------------------------------------------
public sealed record ClientDto(Guid Id, string Name, string? TradingName, string? Email, string? Phone, string? Address, bool IsActive, DateTime CreatedAt);
public sealed record SaveClientRequest(string Name, string? TradingName, string? Email, string? Phone, string? Address);
public sealed record NewAdminRequest(string Email, string Name, string Surname, string TemporaryPassword);
public sealed record CreateClientRequest(SaveClientRequest Company, NewAdminRequest Administrator);

public interface IClientService
{
    Task<IReadOnlyList<ClientDto>> ListAsync(CancellationToken ct);
    Task<ClientDto> CreateAsync(CreateClientRequest request, CancellationToken ct);
    Task<ClientDto> UpdateAsync(Guid id, SaveClientRequest request, CancellationToken ct);
    Task<ClientDto> SetActiveAsync(Guid id, bool active, CancellationToken ct);
}

// ---- users -----------------------------------------------------------------------------------------------------
public sealed record UserDto(string Id, string Email, string Name, string Surname, Guid? ClientId, string? ClientName, bool IsActive,
    bool MustChangePassword, DateTime? LastLoginAt, IReadOnlyList<string> Roles)
{
    public string UserName { get; init; } = "";
    public string? Phone { get; init; }
    public DateTime CreatedAt { get; init; }
}
/// <summary>ClientId is read only from a platform operator; a company user always creates users in their own company.</summary>
public sealed record CreateUserRequest(string Email, string Name, string Surname, string TemporaryPassword, IReadOnlyList<string> Roles, Guid? ClientId,
    string? UserName = null, string? Phone = null);
/// <summary>Email, UserName and Phone stay as they are when left out.</summary>
public sealed record UpdateUserRequest(string Name, string Surname, IReadOnlyList<string> Roles, bool IsActive, string? Email = null,
    string? UserName = null, string? Phone = null);
public sealed record ResetPasswordRequest(string TemporaryPassword, bool MustChange = true);

public interface IUserService
{
    Task<IReadOnlyList<UserDto>> ListAsync(Guid? clientId, CancellationToken ct);
    Task<IReadOnlyList<RoleDto>> AssignableRolesAsync(CancellationToken ct);
    Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct);
    Task<UserDto> UpdateAsync(string id, UpdateUserRequest request, CancellationToken ct);
    Task ResetPasswordAsync(string id, ResetPasswordRequest request, CancellationToken ct);
    Task DeleteAsync(string id, CancellationToken ct);
}

// ---- roles and menus -------------------------------------------------------------------------------------------
public sealed record RoleDto(string Id, string Name, string Level, string? Description, bool IsSystem);
public sealed record RoleAccessDto(RoleDto Role, IReadOnlyList<int> PermissionIds, IReadOnlyList<int> SubmoduleIds);
public sealed record PermissionDto(int Id, string Name, string DisplayName, string Module);
public sealed record AccessCatalogueDto(IReadOnlyList<PermissionDto> Permissions, IReadOnlyList<MenuSectionDto> Menus);
public sealed record SaveRoleRequest(string Name, string? Description);
public sealed record SetRoleAccessRequest(IReadOnlyList<int> PermissionIds, IReadOnlyList<int> SubmoduleIds);

public interface IRoleService
{
    Task<IReadOnlyList<RoleDto>> ListAsync(CancellationToken ct);
    Task<AccessCatalogueDto> CatalogueAsync(CancellationToken ct);
    Task<RoleAccessDto> GetAsync(string id, CancellationToken ct);
    Task<RoleDto> CreateAsync(SaveRoleRequest request, CancellationToken ct);
    Task<RoleAccessDto> SetAccessAsync(string id, SetRoleAccessRequest request, CancellationToken ct);
    Task DeleteAsync(string id, CancellationToken ct);
}

// ---- branches --------------------------------------------------------------------------------------------------
public sealed record BranchDto(Guid Id, Guid ClientId, string Code, string Name, string? Address, string? Phone, bool IsActive);
/// <summary>ClientId is read only from a platform operator.</summary>
public sealed record SaveBranchRequest(string Code, string Name, string? Address, string? Phone, bool IsActive, Guid? ClientId);

public interface IBranchService
{
    Task<IReadOnlyList<BranchDto>> ListAsync(Guid? clientId, CancellationToken ct);
    Task<BranchDto> GetAsync(Guid id, CancellationToken ct);
    Task<BranchDto> CreateAsync(SaveBranchRequest request, CancellationToken ct);
    Task<BranchDto> UpdateAsync(Guid id, SaveBranchRequest request, CancellationToken ct);
}

// ---- audit -----------------------------------------------------------------------------------------------------
public sealed record AuditDto(long Id, Guid? ClientId, string? UserName, string Action, string? Details, string? IpAddress, DateTime CreatedAt);

public interface IAuditService
{
    /// <summary>Adds the entry to the current unit of work; it is stored by the next save.</summary>
    void Add(string action, string? details, Guid? clientId, string? userId = null, string? userName = null);
    Task<PagedResult<AuditDto>> ListAsync(string? search, int page, int pageSize, CancellationToken ct);
}

public interface IDashboardService
{
    Task<DashboardDto> GetAsync(CancellationToken ct);
}

public sealed record NamedCount(string Name, int Count);
public sealed record DashboardPeriod(string PayGroup, int Year, int Number, DateOnly PayDate, bool HasRun);
public sealed record DashboardPay(int Year, int Month, string Currency, decimal NetPay, decimal EmployerCost, int Employees);
public sealed record DashboardRun(Guid Id, string PayGroup, int Year, int Number, string Status);

/// <summary>
/// Companies is null for company users. The payroll parts are null when no company is chosen or the caller may not see them.
/// </summary>
public sealed record DashboardDto(int? Companies, int Users, int Branches)
{
    public int? Employees { get; init; }
    public int? NewThisMonth { get; init; }
    public int? LeavingThisMonth { get; init; }
    public IReadOnlyList<NamedCount>? ByDepartment { get; init; }
    public IReadOnlyList<DashboardPeriod>? Upcoming { get; init; }
    public IReadOnlyList<DashboardPay>? PayByMonth { get; init; }
    public IReadOnlyList<DashboardRun>? OpenRuns { get; init; }
    public IReadOnlyList<string>? ToDo { get; init; }
}
