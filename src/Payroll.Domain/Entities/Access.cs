using Microsoft.AspNetCore.Identity;

namespace Payroll.Domain.Entities;

// Access-control model: users have roles; roles see menus (RoleMenu) and hold permissions (RolePermission).
// Menus form the tree SectionModule -> SystemModule -> Submodule.

public class ApplicationUser : IdentityUser
{
    public string Name { get; set; } = "";
    public string Surname { get; set; } = "";
    /// <summary>The company the user belongs to. Null for platform operators.</summary>
    public Guid? ClientId { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class RoleLevels
{
    /// <summary>For the platform operator only.</summary>
    public const string Platform = "platform";
    /// <summary>Can be given to a company's users.</summary>
    public const string Client = "client";
}

public class Role : IdentityRole
{
    public string Level { get; set; } = RoleLevels.Client;
    public string? Description { get; set; }
    /// <summary>Seeded roles cannot be deleted.</summary>
    public bool IsSystem { get; set; }
}

public class Permission
{
    public int Id { get; set; }
    /// <summary>e.g. "users.manage" - checked by [HasPermission("users.manage")].</summary>
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Module { get; set; } = "";
}

public class RolePermission
{
    public string RoleId { get; set; } = "";
    public int PermissionId { get; set; }
}

public class SectionModule
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public List<SystemModule> Modules { get; set; } = new();
}

public class SystemModule
{
    public int Id { get; set; }
    public int SectionModuleId { get; set; }
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public int SortOrder { get; set; }
    public List<Submodule> Submodules { get; set; } = new();
}

public class Submodule
{
    public int Id { get; set; }
    public int SystemModuleId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The console route, e.g. "/users".</summary>
    public string Route { get; set; } = "";
    public int SortOrder { get; set; }
}

public class RoleMenu
{
    public string RoleId { get; set; } = "";
    public int SubmoduleId { get; set; }
}

/// <summary>Only the hash is stored. A token is used once; using it again signs the user out everywhere.</summary>
public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
