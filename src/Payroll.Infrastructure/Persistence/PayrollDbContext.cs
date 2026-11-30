using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;

namespace Payroll.Infrastructure.Persistence;

public partial class PayrollDbContext : IdentityDbContext<ApplicationUser, Role, string>
{
    private readonly ICallerScope _scope;

    public PayrollDbContext(DbContextOptions<PayrollDbContext> options, ICallerScope scope) : base(options) => _scope = scope;

    // read by the query filters on every query, so they follow the current caller
    private bool Unrestricted => _system > 0 || _scope.IsUnrestricted;
    private Guid? TenantId => _scope.ClientId;

    private int _system;

    /// <summary>For the few actions nobody is signed in for, such as signing up. Ends when disposed.</summary>
    internal IDisposable ActAsSystem()
    {
        _system++;
        return new Ending(() => _system--);
    }

    private sealed class Ending : IDisposable
    {
        private readonly Action _end;
        public Ending(Action end) => _end = end;
        public void Dispose() => _end();
    }

    public DbSet<Client> Clients => Set<Client>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<SectionModule> SectionModules => Set<SectionModule>();
    public DbSet<SystemModule> SystemModules => Set<SystemModule>();
    public DbSet<Submodule> Submodules => Set<Submodule>();
    public DbSet<RoleMenu> RoleMenus => Set<RoleMenu>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<ApplicationUser>(e =>
        {
            e.ToTable("User");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Surname).HasMaxLength(100);
            e.HasIndex(x => x.ClientId);
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Role>(e => { e.ToTable("Role"); e.Property(x => x.Level).HasMaxLength(20); e.Property(x => x.Description).HasMaxLength(300); });
        b.Entity<IdentityUserRole<string>>().ToTable("UserRole");
        b.Entity<IdentityUserClaim<string>>().ToTable("UserClaim");
        b.Entity<IdentityUserLogin<string>>().ToTable("UserLogin");
        b.Entity<IdentityUserToken<string>>().ToTable("UserToken");
        b.Entity<IdentityRoleClaim<string>>().ToTable("RoleClaim");

        b.Entity<Client>(e =>
        {
            e.ToTable("Client");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TradingName).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(50);
            e.Property(x => x.Address).HasMaxLength(500);
            e.HasIndex(x => x.Name).IsUnique();
        });
        b.Entity<Branch>(e =>
        {
            e.ToTable("Branch");
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.Phone).HasMaxLength(50);
            e.HasIndex(x => new { x.ClientId, x.Code }).IsUnique();
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLog");
            e.Property(x => x.UserName).HasMaxLength(256);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.Details).HasMaxLength(1000);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.HasIndex(x => new { x.ClientId, x.CreatedAt });
            e.HasQueryFilter(x => Unrestricted || (TenantId != null && x.ClientId == TenantId));
        });

        b.Entity<Permission>(e =>
        {
            e.ToTable("Permission");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Module).HasMaxLength(100);
            e.HasIndex(x => x.Name).IsUnique();
        });
        b.Entity<RolePermission>(e =>
        {
            e.ToTable("RolePermission");
            e.HasKey(x => new { x.RoleId, x.PermissionId });
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId);
            e.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionId);
        });
        b.Entity<SectionModule>(e => { e.ToTable("SectionModule"); e.Property(x => x.Name).HasMaxLength(100); });
        b.Entity<SystemModule>(e => { e.ToTable("SystemModule"); e.Property(x => x.Name).HasMaxLength(100); e.Property(x => x.Icon).HasMaxLength(50); });
        b.Entity<Submodule>(e =>
        {
            e.ToTable("Submodule");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Route).HasMaxLength(200);
            e.HasIndex(x => x.Route).IsUnique();
        });
        b.Entity<RoleMenu>(e =>
        {
            e.ToTable("RoleMenu");
            e.HasKey(x => new { x.RoleId, x.SubmoduleId });
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId);
            e.HasOne<Submodule>().WithMany().HasForeignKey(x => x.SubmoduleId);
        });
        b.Entity<RefreshToken>(e =>
        {
            e.ToTable("RefreshToken");
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId);
        });

        ConfigurePayroll(b);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardTenant();
        var unnumbered = ChangeTracker.Entries<INumbered>().Where(e => e.State == EntityState.Added && string.IsNullOrEmpty(e.Entity.Number))
            .Select(e => e.Entity).ToList();
        if (unnumbered.Count == 0) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        // the numbers and the records are saved together or not at all
        await using var own = Database.CurrentTransaction == null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var group in unnumbered.GroupBy(r => (r.NumberOwner, r.NumberType)))
        {
            var records = group.ToList();
            var numbers = await Numbering.IssueAsync(this, group.Key.NumberOwner, group.Key.NumberType, records.Count, today, cancellationToken);
            for (var i = 0; i < records.Count; i++) records[i].Number = numbers[i];
        }
        var written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (own != null) await own.CommitAsync(cancellationToken);
        return written;
    }

    /// <summary>Second line of defence behind the query filters: a company user can never write another company's row.</summary>
    private void GuardTenant()
    {
        if (Unrestricted) return;
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            var original = entry.State == EntityState.Added ? entry.Entity.ClientId : entry.OriginalValues.GetValue<Guid>(nameof(ITenantOwned.ClientId));
            if (TenantId == null || entry.Entity.ClientId != TenantId || original != TenantId)
                throw AppException.Forbidden("That record belongs to another company.");
        }
    }
}
