using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Payroll.Application.Abstractions;
using Payroll.Application.Security;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;
using Payroll.Infrastructure.Services;

namespace Payroll.Infrastructure.Auth;

/// <summary>
/// Creates permissions, menus, roles and the first platform administrator. Safe to run on every start: it only adds what is
/// missing. A role's permissions and menus are set when the role (or a new permission or menu) is first created, so later
/// changes made in the console are kept.
/// </summary>
public static class DatabaseSeeder
{
    public const string SuperAdmin = "SuperAdmin";
    public const string ClientAdmin = "ClientAdmin";
    public const string PayrollOfficer = "PayrollOfficer";
    public const string PayrollApprover = "PayrollApprover";
    public const string Viewer = "Viewer";
    public const string Employee = "Employee";

    /// <summary>Permissions that reach across companies: no company role may hold them.</summary>
    public static readonly string[] PlatformOnly = { Perm.ClientsManage, Perm.RolesManage, Perm.RulesManage, Perm.PlansManage };

    private sealed record RoleSeed(string Name, string Level, string Description, string[] Permissions);
    private sealed record MenuSeed(string Section, string Module, string Icon, string Name, string Route, string Permission);

    private static readonly (string Name, string Display, string Module)[] Permissions =
    {
        (Perm.DashboardView, "View the dashboard", "Dashboard"),
        (Perm.ClientsManage, "Manage companies", "Platform"),
        (Perm.RolesManage, "Manage roles and menus", "Platform"),
        (Perm.UsersManage, "Manage users", "Administration"),
        (Perm.BranchesView, "View branches", "Company"),
        (Perm.BranchesManage, "Manage branches", "Company"),
        (Perm.AuditView, "View the audit log", "Administration"),
        (Perm.SetupView, "View payroll setup", "Payroll"),
        (Perm.SetupManage, "Change payroll setup", "Payroll"),
        (Perm.EmployeesView, "View employees", "Payroll"),
        (Perm.EmployeesManage, "Add and change employees", "Payroll"),
        (Perm.EmployeesImport, "Import employees", "Payroll"),
        (Perm.PayView, "View salaries and bank accounts", "Payroll"),
        (Perm.PayManage, "Change salaries and bank accounts", "Payroll"),
        (Perm.RulesView, "View tax rules", "Payroll"),
        (Perm.RulesManage, "Change and approve tax rules", "Platform"),
        (Perm.SettingsManage, "Change general settings", "Administration"),
        (Perm.PayrollView, "View payroll runs and payslips", "Payroll"),
        (Perm.PayrollRun, "Prepare and submit payroll", "Payroll"),
        (Perm.PayrollApprove, "Approve, reopen and close payroll", "Payroll"),
        (Perm.PaymentsExport, "Download payment files", "Payroll"),
        (Perm.ReturnsView, "View and download statutory returns", "Payroll"),
        (Perm.ReturnsManage, "Change return columns", "Payroll"),
        (Perm.LedgerView, "View payroll journals", "Payroll"),
        (Perm.LedgerManage, "Change ledger accounts", "Payroll"),
        (Perm.LeaveView, "View leave", "Payroll"),
        (Perm.LeaveManage, "Record and approve leave", "Payroll"),
        (Perm.RequestsManage, "Decide employee requests", "Payroll"),
        (Perm.SelfService, "Use employee self-service", "Self-service"),
        (Perm.AttendanceView, "View timesheets and rosters", "Payroll"),
        (Perm.AttendanceManage, "Change clockings, rosters and timesheets", "Payroll"),
        (Perm.BillingView, "See and pay the subscription", "Administration"),
        (Perm.PlansManage, "Manage plans and payments", "Platform"),
    };

    private static readonly MenuSeed[] Menus =
    {
        new("Main", "Home", "home", "Dashboard", "/dashboard", Perm.DashboardView),
        new("Payroll", "Processing", "money", "Payroll runs", "/runs", Perm.PayrollView),
        new("Payroll", "Processing", "money", "Statutory returns", "/returns", Perm.ReturnsView),
        new("Payroll", "Processing", "money", "Ledger accounts", "/ledger", Perm.LedgerView),
        new("Payroll", "People", "users", "Employees", "/employees", Perm.EmployeesView),
        new("Payroll", "People", "users", "Import employees", "/import", Perm.EmployeesImport),
        new("Payroll", "People", "users", "Leave", "/leave", Perm.LeaveView),
        new("Payroll", "People", "users", "Loans and advances", "/loans", Perm.PayView),
        new("Payroll", "People", "users", "Opening balances", "/opening", Perm.PayManage),
        new("Payroll", "People", "users", "Pay increases", "/increases", Perm.PayManage),
        new("Payroll", "People", "users", "Employee requests", "/requests", Perm.RequestsManage),
        new("Payroll", "Time", "calendar", "Timesheets", "/timesheets", Perm.AttendanceView),
        new("Payroll", "Time", "calendar", "Shifts and rosters", "/shifts", Perm.AttendanceView),
        new("My work", "Self-service", "home", "My overview", "/me", Perm.SelfService),
        new("My work", "Self-service", "home", "My payslips", "/me/payslips", Perm.SelfService),
        new("My work", "Self-service", "home", "My leave", "/me/leave", Perm.SelfService),
        new("My work", "Self-service", "home", "My requests", "/me/requests", Perm.SelfService),
        new("Payroll", "Setup", "settings", "Company setup", "/setup", Perm.SetupView),
        new("Payroll", "Setup", "settings", "Earnings and deductions", "/codes", Perm.SetupView),
        new("Payroll", "Setup", "settings", "Tax rules", "/rules", Perm.RulesView),
        new("Company", "Organisation", "building", "Branches", "/branches", Perm.BranchesView),
        new("Administration", "Access", "users", "Users", "/users", Perm.UsersManage),
        new("Administration", "Access", "users", "Audit log", "/audit", Perm.AuditView),
        new("Administration", "Access", "users", "General settings", "/settings", Perm.SettingsManage),
        new("Administration", "Access", "users", "Billing", "/billing", Perm.BillingView),
        new("Administration", "Access", "users", "Document numbering", "/numbering", Perm.SettingsManage),
        new("Platform", "Operator", "settings", "Plans and billing", "/plans", Perm.PlansManage),
        new("Platform", "Operator", "settings", "Companies", "/companies", Perm.ClientsManage),
        new("Platform", "Operator", "settings", "Roles and menus", "/roles", Perm.RolesManage),
    };

    private static readonly RoleSeed[] Roles =
    {
        new(SuperAdmin, RoleLevels.Platform, "Platform operator", Permissions.Select(p => p.Name).Where(p => p != Perm.SelfService && p != Perm.BillingView).ToArray()),
        new(Employee, RoleLevels.Client, "Sees their own payslips and leave", new[] { Perm.SelfService }),
        new(ClientAdmin, RoleLevels.Client, "Company administrator",
            new[] { Perm.DashboardView, Perm.UsersManage, Perm.BranchesView, Perm.BranchesManage, Perm.AuditView, Perm.SetupView, Perm.SetupManage,
                Perm.EmployeesView, Perm.EmployeesManage, Perm.EmployeesImport, Perm.PayView, Perm.PayManage, Perm.RulesView, Perm.SettingsManage, Perm.PayrollView, Perm.PayrollRun, Perm.PayrollApprove,
                Perm.PaymentsExport, Perm.ReturnsView, Perm.ReturnsManage, Perm.LedgerView, Perm.LedgerManage, Perm.LeaveView, Perm.LeaveManage, Perm.RequestsManage, Perm.BillingView, Perm.AttendanceView, Perm.AttendanceManage }),
        new(PayrollOfficer, RoleLevels.Client, "Prepares payroll",
            new[] { Perm.DashboardView, Perm.BranchesView, Perm.SetupView, Perm.EmployeesView, Perm.EmployeesManage, Perm.EmployeesImport, Perm.PayView, Perm.PayManage, Perm.RulesView, Perm.PayrollView, Perm.PayrollRun, Perm.ReturnsView, Perm.ReturnsManage, Perm.LedgerView, Perm.LedgerManage, Perm.LeaveView, Perm.LeaveManage, Perm.RequestsManage, Perm.AttendanceView, Perm.AttendanceManage }),
        new(PayrollApprover, RoleLevels.Client, "Approves payroll",
            new[] { Perm.DashboardView, Perm.BranchesView, Perm.AuditView, Perm.SetupView, Perm.EmployeesView, Perm.PayView, Perm.RulesView, Perm.PayrollView, Perm.PayrollApprove, Perm.PaymentsExport, Perm.ReturnsView, Perm.LedgerView, Perm.LeaveView, Perm.AttendanceView }),
        new(Viewer, RoleLevels.Client, "Read only", new[] { Perm.DashboardView, Perm.BranchesView, Perm.SetupView, Perm.EmployeesView }),
    };

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var config = sp.GetRequiredService<IConfiguration>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseSeeder");
        // seeding runs outside any request, so it works with the system's reach
        await using var db = new PayrollDbContext(sp.GetRequiredService<DbContextOptions<PayrollDbContext>>(), new SystemCallerScope());
        var roleManager = sp.GetRequiredService<RoleManager<Role>>();

        var newPermissions = new HashSet<string>();
        foreach (var (name, display, module) in Permissions)
        {
            if (await db.Permissions.AnyAsync(p => p.Name == name, ct)) continue;
            db.Permissions.Add(new Permission { Name = name, DisplayName = display, Module = module });
            newPermissions.Add(name);
        }
        await db.SaveChangesAsync(ct);

        var newRoutes = new HashSet<string>();
        foreach (var (menu, index) in Menus.Select((m, i) => (m, i)))
        {
            if (await db.Submodules.AnyAsync(s => s.Route == menu.Route, ct)) continue;
            var section = await db.SectionModules.FirstOrDefaultAsync(s => s.Name == menu.Section, ct);
            if (section == null) { section = new SectionModule { Name = menu.Section, SortOrder = index }; db.SectionModules.Add(section); await db.SaveChangesAsync(ct); }
            var module = await db.SystemModules.FirstOrDefaultAsync(m => m.SectionModuleId == section.Id && m.Name == menu.Module, ct);
            if (module == null) { module = new SystemModule { SectionModuleId = section.Id, Name = menu.Module, Icon = menu.Icon, SortOrder = index }; db.SystemModules.Add(module); await db.SaveChangesAsync(ct); }
            db.Submodules.Add(new Submodule { SystemModuleId = module.Id, Name = menu.Name, Route = menu.Route, SortOrder = index });
            await db.SaveChangesAsync(ct);
            newRoutes.Add(menu.Route);
        }

        foreach (var (menu, index) in Menus.Select((m, i) => (m, i)))
        {
            var item = await db.Submodules.FirstAsync(s => s.Route == menu.Route, ct);
            var module = await db.SystemModules.FirstAsync(m => m.Id == item.SystemModuleId, ct);
            var section = await db.SectionModules.FirstAsync(s => s.Id == module.SectionModuleId, ct);
            item.SortOrder = index;
            module.SortOrder = Array.FindIndex(Menus, m => m.Section == menu.Section && m.Module == menu.Module);
            section.SortOrder = Array.FindIndex(Menus, m => m.Section == menu.Section);
        }
        await db.SaveChangesAsync(ct);

        if (!await db.TaxRuleSets.AnyAsync(ct))
            db.TaxRuleSets.Add(new TaxRuleSet
            {
                Name = ZimbabweRules.Name, EffectiveFrom = ZimbabweRules.EffectiveFrom, Source = ZimbabweRules.Source,
                RulesJson = RulesJson.Write(ZimbabweRules.Rules()),
            });

        foreach (var company in await db.Clients.Select(c => c.Id).ToListAsync(ct)) await CompanyDefaults.AddMissingAsync(db, company, ct);
        if (!await db.DocumentSequences.AnyAsync(s => s.ClientId == Guid.Empty && s.Type == DocumentTypes.Invoice, ct))
            db.DocumentSequences.Add(Numbering.New(Guid.Empty, DocumentTypes.PlatformInvoice));
        await db.SaveChangesAsync(ct);
        await NumberEarlierRecordsAsync(db, ct);

        var permissionIds = await db.Permissions.ToDictionaryAsync(p => p.Name, p => p.Id, ct);
        var menuIds = await db.Submodules.ToDictionaryAsync(s => s.Route, s => s.Id, ct);
        foreach (var seed in Roles)
        {
            var role = await roleManager.FindByNameAsync(seed.Name);
            var isNew = role == null;
            if (role == null)
            {
                role = new Role { Name = seed.Name, Level = seed.Level, Description = seed.Description, IsSystem = true };
                (await roleManager.CreateAsync(role)).ThrowIfFailed();
            }
            var has = await db.RolePermissions.Where(x => x.RoleId == role.Id).Select(x => x.PermissionId).ToListAsync(ct);
            db.RolePermissions.AddRange(seed.Permissions.Where(p => (isNew || newPermissions.Contains(p)) && !has.Contains(permissionIds[p]))
                .Select(p => new RolePermission { RoleId = role.Id, PermissionId = permissionIds[p] }));

            var sees = await db.RoleMenus.Where(x => x.RoleId == role.Id).Select(x => x.SubmoduleId).ToListAsync(ct);
            db.RoleMenus.AddRange(Menus.Where(m => seed.Permissions.Contains(m.Permission) && (isNew || newRoutes.Contains(m.Route)) && !sees.Contains(menuIds[m.Route]))
                .Select(m => new RoleMenu { RoleId = role.Id, SubmoduleId = menuIds[m.Route] }));
            await db.SaveChangesAsync(ct);
        }

        await SeedAdministratorAsync(sp, config, logger);
    }

    /// <summary>Records made before numbering existed get numbers too, oldest first.</summary>
    private static async Task NumberEarlierRecordsAsync(PayrollDbContext db, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        async Task Give<T>(List<T> records, Func<T, Guid> owner, string type, Action<T, string> set)
        {
            if (records.Count == 0) return;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            foreach (var company in records.GroupBy(owner))
            {
                var list = company.ToList();
                var numbers = await Numbering.IssueAsync(db, company.Key, type, list.Count, today, ct);
                for (var i = 0; i < list.Count; i++) set(list[i], numbers[i]);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await Give(await db.PayrollRuns.Where(r => r.Number == null).OrderBy(r => r.CreatedAt).ToListAsync(ct), r => r.ClientId, DocumentTypes.PayrollRun, (r, n) => r.Number = n);
        await Give(await db.Loans.Where(r => r.Number == null).OrderBy(r => r.IssuedOn).ToListAsync(ct), r => r.ClientId, DocumentTypes.Loan, (r, n) => r.Number = n);
        await Give(await db.LeaveEntries.Where(r => r.Number == null).OrderBy(r => r.CreatedAt).ToListAsync(ct), r => r.ClientId, DocumentTypes.Leave, (r, n) => r.Number = n);
        await Give(await db.EmployeeRequests.Where(r => r.Number == null).OrderBy(r => r.CreatedAt).ToListAsync(ct), r => r.ClientId, DocumentTypes.Request, (r, n) => r.Number = n);
        var released = db.PayrollRuns.Where(r => r.Status == RunStatus.Approved || r.Status == RunStatus.Closed).Select(r => r.Id);
        await Give(await db.Payslips.Where(s => s.Number == null && released.Contains(s.RunId)).OrderBy(s => s.EmployeeName).ToListAsync(ct), s => s.ClientId, DocumentTypes.Payslip, (s, n) => s.Number = n);
    }

    private static async Task SeedAdministratorAsync(IServiceProvider sp, IConfiguration config, ILogger logger)
    {
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        if ((await users.GetUsersInRoleAsync(SuperAdmin)).Count > 0) return;

        var email = config["Seed:AdminEmail"];
        var password = config["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("No platform administrator exists. Set Seed:AdminEmail and Seed:AdminPassword, then restart.");
            return;
        }
        var admin = new ApplicationUser
        {
            UserName = email, Email = email, Name = "Platform", Surname = "Administrator",
            MustChangePassword = config.GetValue("Seed:ForcePasswordChange", true),
        };
        (await users.CreateAsync(admin, password)).ThrowIfFailed();
        (await users.AddToRoleAsync(admin, SuperAdmin)).ThrowIfFailed();
        logger.LogInformation("Created the platform administrator {Email}", email);
    }
}
