using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Auth;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

internal static class Guard
{
    public static string Required(string? value, string field, int max)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) throw new AppException($"{field} is required.");
        if (v.Length > max) throw new AppException($"{field} may be at most {max} characters.");
        return v;
    }

    public static string? Optional(string? value, string field, int max)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (v.Length > max) throw new AppException($"{field} may be at most {max} characters.");
        return v;
    }

    /// <summary>The company a new row goes into: a company user's own, or the one a platform operator names.</summary>
    public static Guid Company(ICallerScope scope, Guid? requested)
    {
        if (scope.ClientId is { } own) return own;
        if (!scope.IsUnrestricted) throw AppException.Forbidden("No company.");
        return requested ?? throw new AppException("Choose a company.");
    }
}

/// <summary>
/// A username is 3 to 50 letters, digits, dots, dashes or underscores, or the person's own email. Nobody else's email can be
/// used as a username, so signing in with either is never ambiguous.
/// </summary>
public static class SignInNames
{
    public static string Email(string? value)
    {
        var address = Guard.Required(value, "Email", 256);
        return System.Net.Mail.MailAddress.TryCreate(address, out var parsed) && parsed.Address == address ? address : throw new AppException("Enter a valid email address.");
    }

    public static string UserName(string? value, string email)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Equals(email, StringComparison.OrdinalIgnoreCase)) return email;
        return System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9._-]{3,50}\z")
            ? name : throw new AppException("A username is 3 to 50 letters, digits, dots, dashes or underscores.");
    }
}

public sealed class UserService : IUserService
{
    private readonly PayrollDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public UserService(PayrollDbContext db, UserManager<ApplicationUser> users, ICallerScope scope, IAuditService audit)
    {
        _db = db; _users = users; _scope = scope; _audit = audit;
    }

    /// <summary>Users carry no query filter (sign-in needs them), so every query here goes through this.</summary>
    private IQueryable<ApplicationUser> Visible() =>
        _scope.IsUnrestricted ? _db.Users : _db.Users.Where(u => _scope.ClientId != null && u.ClientId == _scope.ClientId);

    public async Task<IReadOnlyList<UserDto>> ListAsync(Guid? clientId, CancellationToken ct)
    {
        var q = Visible();
        if (clientId != null) q = q.Where(u => u.ClientId == clientId);
        return await ToDtosAsync(await q.AsNoTracking().OrderBy(u => u.Email).ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<RoleDto>> AssignableRolesAsync(CancellationToken ct)
    {
        var roles = await _db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
        if (_scope.IsUnrestricted) return roles.Select(RoleService.ToDto).ToList();

        // a company user may hand out only company roles that give nothing they do not have themselves
        var grants = await (from rp in _db.RolePermissions join p in _db.Permissions on rp.PermissionId equals p.Id select new { rp.RoleId, p.Name }).ToListAsync(ct);
        return roles.Where(r => r.Level == RoleLevels.Client
                && grants.Where(g => g.RoleId == r.Id && g.Name != Application.Security.Perm.SelfService).All(g => _scope.Permissions.Contains(g.Name)))
            .Select(RoleService.ToDto).ToList();
    }

    public async Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct)
    {
        // a platform operator may create another platform user by naming no company
        var clientId = _scope.IsUnrestricted ? request.ClientId : Guard.Company(_scope, null);
        if (clientId != null && !await _db.Clients.AnyAsync(c => c.Id == clientId, ct)) throw AppException.NotFound("Company");
        var roles = await CheckRolesAsync(request.Roles, clientId, ct);
        var user = NewUser(request.Email, request.Name, request.Surname, clientId);
        user.UserName = SignInNames.UserName(request.UserName, user.Email!);
        user.PhoneNumber = Guard.Optional(request.Phone, "Phone", 50);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        (await _users.CreateAsync(user, request.TemporaryPassword ?? "")).ThrowIfFailed();
        (await _users.AddToRolesAsync(user, roles)).ThrowIfFailed();
        _audit.Add("user.created", $"{user.Email}: {string.Join(", ", roles)}", clientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ToDtosAsync(new[] { user }, ct))[0];
    }

    public async Task<UserDto> UpdateAsync(string id, UpdateUserRequest request, CancellationToken ct)
    {
        var user = await FindManageableAsync(id, ct);
        if (user.Id == _scope.UserId) throw new AppException("You cannot change your own roles or deactivate yourself.");
        var roles = await CheckRolesAsync(request.Roles, user.ClientId, ct);
        user.Name = Guard.Required(request.Name, "Name", 100);
        user.Surname = Guard.Required(request.Surname, "Surname", 100);
        user.IsActive = request.IsActive;
        var email = request.Email == null ? user.Email! : SignInNames.Email(request.Email);
        // a username that was simply the email follows the email
        var wanted = request.UserName ?? (string.Equals(user.UserName, user.Email, StringComparison.OrdinalIgnoreCase) ? email : user.UserName);
        var userName = SignInNames.UserName(wanted, email);
        var identityChanged = email != user.Email || userName != user.UserName;
        if (request.Phone != null) user.PhoneNumber = Guard.Optional(request.Phone, "Phone", 50);
        user.Email = email;
        user.UserName = userName;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var current = await _users.GetRolesAsync(user);
        (await _users.RemoveFromRolesAsync(user, current.Except(roles))).ThrowIfFailed();
        (await _users.AddToRolesAsync(user, roles.Except(current))).ThrowIfFailed();
        (await _users.UpdateAsync(user)).ThrowIfFailed();
        if (identityChanged) (await _users.UpdateSecurityStampAsync(user)).ThrowIfFailed();   // their sessions end
        _audit.Add("user.updated", $"{user.Email}: {string.Join(", ", roles)}; {(user.IsActive ? "active" : "inactive")}", user.ClientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ToDtosAsync(new[] { user }, ct))[0];
    }

    public async Task ResetPasswordAsync(string id, ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await FindManageableAsync(id, ct);
        if (user.Id == _scope.UserId) throw new AppException("Change your own password under Change password.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var token = await _users.GeneratePasswordResetTokenAsync(user);
        (await _users.ResetPasswordAsync(user, token, request.TemporaryPassword ?? "")).ThrowIfFailed();
        user.MustChangePassword = request.MustChange;
        (await _users.SetLockoutEndDateAsync(user, null)).ThrowIfFailed();
        (await _users.ResetAccessFailedCountAsync(user)).ThrowIfFailed();
        var now = DateTime.UtcNow;
        await _db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        _audit.Add("user.password-reset", user.Email, user.ClientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteAsync(string id, CancellationToken ct)
    {
        var user = await FindManageableAsync(id, ct);
        if (user.Id == _scope.UserId) throw new AppException("You cannot delete yourself.");
        if (user.ClientId != null && (await _users.GetRolesAsync(user)).Contains(DatabaseSeeder.ClientAdmin))
        {
            var admins = (await _users.GetUsersInRoleAsync(DatabaseSeeder.ClientAdmin)).Count(u => u.ClientId == user.ClientId && u.IsActive && u.Id != user.Id);
            if (admins == 0) throw AppException.Conflict("A company needs at least one active administrator.");
        }
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        _db.RefreshTokens.RemoveRange(await _db.RefreshTokens.Where(t => t.UserId == user.Id).ToListAsync(ct));
        _db.UserCompanies.RemoveRange(await _db.UserCompanies.Where(x => x.UserId == user.Id).ToListAsync(ct));
        foreach (var linked in await _db.Employees.Where(e => e.UserId == user.Id).ToListAsync(ct)) linked.UserId = null;
        _audit.Add("user.deleted", user.Email, user.ClientId);
        await _db.SaveChangesAsync(ct);
        (await _users.DeleteAsync(user)).ThrowIfFailed();
        await tx.CommitAsync(ct);
    }

    internal static ApplicationUser NewUser(string email, string name, string surname, Guid? clientId)
    {
        var address = Guard.Required(email, "Email", 256);
        if (!System.Net.Mail.MailAddress.TryCreate(address, out var parsed) || parsed.Address != address) throw new AppException("Enter a valid email address.");
        return new ApplicationUser
        {
            UserName = address, Email = address, Name = Guard.Required(name, "Name", 100), Surname = Guard.Required(surname, "Surname", 100),
            ClientId = clientId, MustChangePassword = true,
        };
    }

    /// <summary>Another company's user reads as "not found". A user holding more than the caller does cannot be changed by them.</summary>
    private async Task<ApplicationUser> FindManageableAsync(string id, CancellationToken ct)
    {
        var user = await Visible().FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw AppException.NotFound("User");
        if (_scope.IsUnrestricted) return user;
        // whoever could reset this password would reach the other companies too
        if (await _db.UserCompanies.AnyAsync(x => x.UserId == user.Id, ct))
            throw AppException.Forbidden("This user also works in other companies, so only the platform operator can change them.");
        var assignable = (await AssignableRolesAsync(ct)).Select(r => r.Name).ToHashSet();
        if ((await _users.GetRolesAsync(user)).Any(r => !assignable.Contains(r))) throw AppException.Forbidden("This user has more access than you.");
        return user;
    }

    private async Task<List<string>> CheckRolesAsync(IReadOnlyList<string>? requested, Guid? clientId, CancellationToken ct)
    {
        var names = (requested ?? Array.Empty<string>()).Distinct().ToList();
        if (names.Count == 0) throw new AppException("Choose at least one role.");
        var allowed = (await AssignableRolesAsync(ct)).Where(r => r.Level == (clientId == null ? RoleLevels.Platform : RoleLevels.Client))
            .Select(r => r.Name).ToHashSet();
        var refused = names.Where(n => !allowed.Contains(n)).ToList();
        if (refused.Count > 0) throw AppException.Forbidden($"You cannot give this user the role: {string.Join(", ", refused)}.");
        return names;
    }

    private async Task<List<UserDto>> ToDtosAsync(IReadOnlyList<ApplicationUser> users, CancellationToken ct)
    {
        var ids = users.Select(u => u.Id).ToList();
        var roles = await (from ur in _db.UserRoles join r in _db.Roles on ur.RoleId equals r.Id where ids.Contains(ur.UserId) select new { ur.UserId, r.Name }).ToListAsync(ct);
        var companies = await _db.Clients.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return users.Select(u => new UserDto(u.Id, u.Email ?? "", u.Name, u.Surname, u.ClientId,
            u.ClientId is { } c ? companies.GetValueOrDefault(c) : null, u.IsActive, u.MustChangePassword, u.LastLoginAt,
            roles.Where(r => r.UserId == u.Id).Select(r => r.Name!).OrderBy(n => n).ToList())
        { UserName = u.UserName ?? "", Phone = u.PhoneNumber, CreatedAt = u.CreatedAt }).ToList();
    }
}

public sealed class RoleService : IRoleService
{
    private readonly PayrollDbContext _db;
    private readonly RoleManager<Role> _roles;
    private readonly IAuditService _audit;

    public RoleService(PayrollDbContext db, RoleManager<Role> roles, IAuditService audit) { _db = db; _roles = roles; _audit = audit; }

    internal static RoleDto ToDto(Role r) => new(r.Id, r.Name!, r.Level, r.Description, r.IsSystem);

    public async Task<IReadOnlyList<RoleDto>> ListAsync(CancellationToken ct) =>
        (await _db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<AccessCatalogueDto> CatalogueAsync(CancellationToken ct)
    {
        var permissions = await _db.Permissions.AsNoTracking().OrderBy(p => p.Module).ThenBy(p => p.Name)
            .Select(p => new PermissionDto(p.Id, p.Name, p.DisplayName, p.Module)).ToListAsync(ct);
        return new AccessCatalogueDto(permissions, await MenuTree.LoadAsync(_db, null, ct));
    }

    public async Task<RoleAccessDto> GetAsync(string id, CancellationToken ct)
    {
        var role = await FindAsync(id, ct);
        return new RoleAccessDto(ToDto(role),
            await _db.RolePermissions.Where(x => x.RoleId == id).Select(x => x.PermissionId).ToListAsync(ct),
            await _db.RoleMenus.Where(x => x.RoleId == id).Select(x => x.SubmoduleId).ToListAsync(ct));
    }

    /// <summary>New roles are company roles. Platform roles come only from seeding.</summary>
    public async Task<RoleDto> CreateAsync(SaveRoleRequest request, CancellationToken ct)
    {
        var role = new Role { Name = Guard.Required(request.Name, "Name", 100), Description = Guard.Optional(request.Description, "Description", 300), Level = RoleLevels.Client };
        (await _roles.CreateAsync(role)).ThrowIfFailed();
        _audit.Add("role.created", role.Name, null);
        await _db.SaveChangesAsync(ct);
        return ToDto(role);
    }

    public async Task<RoleAccessDto> SetAccessAsync(string id, SetRoleAccessRequest request, CancellationToken ct)
    {
        var role = await FindAsync(id, ct);
        if (role.Level == RoleLevels.Platform) throw new AppException("The platform role cannot be changed.");
        var permissionIds = (request.PermissionIds ?? Array.Empty<int>()).Distinct().ToList();
        var menuIds = (request.SubmoduleIds ?? Array.Empty<int>()).Distinct().ToList();
        if (await _db.Permissions.CountAsync(p => permissionIds.Contains(p.Id), ct) != permissionIds.Count) throw new AppException("Unknown permission.");
        if (await _db.Submodules.CountAsync(m => menuIds.Contains(m.Id), ct) != menuIds.Count) throw new AppException("Unknown menu.");
        // permissions that reach across companies stay with the platform operator
        if (await _db.Permissions.AnyAsync(p => permissionIds.Contains(p.Id) && DatabaseSeeder.PlatformOnly.Contains(p.Name), ct))
            throw new AppException("That permission is reserved for the platform operator.");

        _db.RolePermissions.RemoveRange(_db.RolePermissions.Where(x => x.RoleId == id));
        _db.RoleMenus.RemoveRange(_db.RoleMenus.Where(x => x.RoleId == id));
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.SaveChangesAsync(ct);
        _db.RolePermissions.AddRange(permissionIds.Select(p => new RolePermission { RoleId = id, PermissionId = p }));
        _db.RoleMenus.AddRange(menuIds.Select(m => new RoleMenu { RoleId = id, SubmoduleId = m }));
        _audit.Add("role.access-changed", role.Name, null);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(string id, CancellationToken ct)
    {
        var role = await FindAsync(id, ct);
        if (role.IsSystem) throw new AppException("A built-in role cannot be deleted.");
        if (await _db.UserRoles.AnyAsync(x => x.RoleId == id, ct)) throw AppException.Conflict("Users still have this role.");
        _audit.Add("role.deleted", role.Name, null);
        (await _roles.DeleteAsync(role)).ThrowIfFailed();
        await _db.SaveChangesAsync(ct);
    }

    private async Task<Role> FindAsync(string id, CancellationToken ct) =>
        await _db.Roles.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw AppException.NotFound("Role");
}
