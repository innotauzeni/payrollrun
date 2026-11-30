using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Auth;

public sealed class AuthService : IAuthService
{
    private const string BadLogin = "The sign-in name or password is not correct, or the account is locked or inactive.";

    private readonly PayrollDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly JwtService _jwt;
    private readonly IAuditService _audit;
    private readonly IConfiguration _config;

    public AuthService(PayrollDbContext db, UserManager<ApplicationUser> users, JwtService jwt, IAuditService audit, IConfiguration config)
    {
        _db = db; _users = users; _jwt = jwt; _audit = audit; _config = config;
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var name = (request.Identifier ?? request.Email)?.Trim();
        var user = string.IsNullOrEmpty(name) ? null
            : await _users.FindByNameAsync(name) ?? (name.Contains('@') ? await _users.FindByEmailAsync(name) : null);
        // one message for every failure, so the answer does not reveal which accounts exist
        if (user == null || await _users.IsLockedOutAsync(user)) throw AppException.Unauthorized(BadLogin);
        if (!await _users.CheckPasswordAsync(user, request.Password ?? ""))
        {
            await _users.AccessFailedAsync(user);
            _audit.Add("login.failed", null, user.ClientId, user.Id, user.Email);
            await _db.SaveChangesAsync(ct);
            throw AppException.Unauthorized(BadLogin);
        }
        if (!await IsActiveAsync(user, ct)) throw AppException.Unauthorized(BadLogin);

        await _users.ResetAccessFailedCountAsync(user);
        user.LastLoginAt = DateTime.UtcNow;
        _audit.Add("login", null, user.ClientId, user.Id, user.Email);
        return await IssueAsync(user, ct);
    }

    public async Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var hash = JwtService.Hash(refreshToken ?? "");
        var stored = await _db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
            ?? throw AppException.Unauthorized("Sign in again.");

        // claim the token in one statement so two requests cannot both use it
        var now = DateTime.UtcNow;
        var claimed = await _db.RefreshTokens.Where(t => t.Id == stored.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        if (claimed == 0)
        {
            // a used token came back: assume it was copied and end every session of this user
            await RevokeAllAsync(stored.UserId, ct);
            throw AppException.Unauthorized("Sign in again.");
        }

        var user = await _users.FindByIdAsync(stored.UserId);
        if (user == null || stored.ExpiresAt <= now || !await IsActiveAsync(user, ct)) throw AppException.Unauthorized("Sign in again.");
        return await IssueAsync(user, ct);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        var hash = JwtService.Hash(refreshToken ?? "");
        var now = DateTime.UtcNow;
        await _db.RefreshTokens.Where(t => t.TokenHash == hash && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    public async Task<AuthResult> ChangePasswordAsync(string userId, ChangePasswordRequest request, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(userId) ?? throw AppException.Unauthorized("Sign in again.");
        if (request.NewPassword == request.CurrentPassword) throw new AppException("The new password must be different from the current one.");
        var result = await _users.ChangePasswordAsync(user, request.CurrentPassword ?? "", request.NewPassword ?? "");
        result.ThrowIfFailed();
        user.MustChangePassword = false;
        await RevokeAllAsync(user.Id, ct);
        _audit.Add("password.changed", null, user.ClientId, user.Id, user.Email);
        return await IssueAsync(user, ct);
    }

    public async Task<AuthResult> UpdateProfileAsync(string userId, Payroll.Application.Features.UpdateProfileRequest r, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(userId) ?? throw AppException.Unauthorized("Sign in again.");
        var email = Services.SignInNames.Email(r.Email);
        var userName = Services.SignInNames.UserName(r.UserName, email);
        var identityChanged = email != user.Email || userName != user.UserName;
        if (identityChanged && !await _users.CheckPasswordAsync(user, r.CurrentPassword ?? ""))
        {
            await _users.AccessFailedAsync(user);
            throw new AppException("Enter your current password to change your email or username.");
        }
        var name = (r.Name ?? "").Trim();
        var surname = (r.Surname ?? "").Trim();
        if (name.Length is 0 or > 100 || surname.Length is 0 or > 100) throw new AppException("Name and surname are required, at most 100 characters.");
        var phone = r.Phone?.Trim();
        if (phone?.Length > 50) throw new AppException("Phone may be at most 50 characters.");

        user.Name = name; user.Surname = surname; user.PhoneNumber = string.IsNullOrEmpty(phone) ? null : phone;
        user.Email = email; user.UserName = userName;
        (await _users.UpdateAsync(user)).ThrowIfFailed();
        if (identityChanged) (await _users.UpdateSecurityStampAsync(user)).ThrowIfFailed();
        await RevokeAllAsync(user.Id, ct);
        _audit.Add("profile.updated", identityChanged ? $"{email} / {userName}" : null, user.ClientId, user.Id, user.Email);
        return await IssueAsync(user, ct);
    }

    public async Task<MeDto> MeAsync(string userId, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(userId) ?? throw AppException.Unauthorized("Sign in again.");
        return await ToMeAsync(user, ct);
    }

    public async Task<UserAccess?> AccessAsync(string userId, string securityStamp, Guid? workingCompany, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null || user.SecurityStamp != securityStamp || !await IsActiveAsync(user, ct)) return null;
        var roleIds = RoleIds(user.Id);
        var isPlatform = user.ClientId == null && await _db.Roles.AnyAsync(r => roleIds.Contains(r.Id) && r.Level == RoleLevels.Platform, ct);
        var company = user.ClientId;
        var refused = false;
        if (company != null && workingCompany is { } other && other != company)
        {
            // never fall back quietly: the change would land in a company the user did not mean
            if (await _db.UserCompanies.AnyAsync(x => x.UserId == user.Id && x.ClientId == other, ct)
                && await _db.Clients.AnyAsync(c => c.Id == other && c.IsActive, ct)) company = other;
            else refused = true;
        }
        return new UserAccess(company, isPlatform, user.MustChangePassword, await PermissionsAsync(user.Id, ct)) { CompanyRefused = refused };
    }

    private IQueryable<string> RoleIds(string userId) => _db.UserRoles.Where(x => x.UserId == userId).Select(x => x.RoleId);

    private async Task<bool> IsActiveAsync(ApplicationUser user, CancellationToken ct) =>
        user.IsActive && (user.ClientId == null || await _db.Clients.AnyAsync(c => c.Id == user.ClientId && c.IsActive, ct));

    private async Task<IReadOnlyList<string>> PermissionsAsync(string userId, CancellationToken ct)
    {
        var roleIds = RoleIds(userId);
        var ids = _db.RolePermissions.Where(x => roleIds.Contains(x.RoleId)).Select(x => x.PermissionId);
        return await _db.Permissions.Where(p => ids.Contains(p.Id)).Select(p => p.Name).OrderBy(n => n).ToListAsync(ct);
    }

    private async Task RevokeAllAsync(string userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await _db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    private async Task<AuthResult> IssueAsync(ApplicationUser user, CancellationToken ct)
    {
        var refresh = JwtService.NewRefreshToken();
        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id, TokenHash = JwtService.Hash(refresh), ExpiresAt = DateTime.UtcNow.AddDays(_config.GetValue("Jwt:RefreshTokenDays", 7)),
        });
        await _db.SaveChangesAsync(ct);
        var (access, expires) = _jwt.CreateAccessToken(user);
        return new AuthResult(access, refresh, expires, await ToMeAsync(user, ct));
    }

    private async Task<MeDto> ToMeAsync(ApplicationUser user, CancellationToken ct)
    {
        var roleIds = RoleIds(user.Id);
        var roles = await _db.Roles.Where(r => roleIds.Contains(r.Id)).Select(r => r.Name!).OrderBy(n => n).ToListAsync(ct);
        var allowed = await _db.RoleMenus.Where(m => roleIds.Contains(m.RoleId)).Select(m => m.SubmoduleId).Distinct().ToListAsync(ct);
        var menus = await MenuTree.LoadAsync(_db, allowed.ToHashSet(), ct);
        var company = user.ClientId == null ? null : await _db.Clients.Where(c => c.Id == user.ClientId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        var others = user.ClientId == null ? new List<Guid>() : await _db.UserCompanies.Where(x => x.UserId == user.Id).Select(x => x.ClientId).ToListAsync(ct);
        var choices = others.Count == 0 ? new List<Payroll.Application.Features.CompanyChoice>()
            : (await _db.Clients.AsNoTracking().Where(c => c.IsActive && (c.Id == user.ClientId || others.Contains(c.Id))).OrderBy(c => c.Name).ToListAsync(ct))
                .Select(c => new Payroll.Application.Features.CompanyChoice(c.Id, c.Name)).ToList();
        return new MeDto(user.Id, user.Email ?? "", user.Name, user.Surname, user.ClientId, company, user.MustChangePassword,
            roles, await PermissionsAsync(user.Id, ct), menus)
        { Companies = choices, UserName = user.UserName ?? "", Phone = user.PhoneNumber, LastLoginAt = user.LastLoginAt, CreatedAt = user.CreatedAt };
    }
}

public static class MenuTree
{
    /// <summary>The Section -> Module -> Submodule tree, limited to the given submodules (null = all of it).</summary>
    public static async Task<IReadOnlyList<MenuSectionDto>> LoadAsync(PayrollDbContext db, ISet<int>? only, CancellationToken ct)
    {
        var sections = await db.SectionModules.AsNoTracking().Include(s => s.Modules).ThenInclude(m => m.Submodules).ToListAsync(ct);
        return sections.OrderBy(s => s.SortOrder)
            .Select(s => new MenuSectionDto(s.Name, s.Modules.OrderBy(m => m.SortOrder)
                .Select(m => new MenuModuleDto(m.Name, m.Icon, m.Submodules.Where(i => only == null || only.Contains(i.Id))
                    .OrderBy(i => i.SortOrder).Select(i => new MenuItemDto(i.Id, i.Name, i.Route)).ToList()))
                .Where(m => m.Items.Count > 0).ToList()))
            .Where(s => s.Modules.Count > 0).ToList();
    }
}

public static class IdentityResultExtensions
{
    public static void ThrowIfFailed(this IdentityResult result)
    {
        if (!result.Succeeded) throw new AppException(string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
