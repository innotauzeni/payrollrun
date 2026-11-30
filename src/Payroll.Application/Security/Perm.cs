using Microsoft.AspNetCore.Authorization;

namespace Payroll.Application.Security;

/// <summary>Permission names. Controllers use [HasPermission(Perm.X)]; table Permission holds the same names.</summary>
public static class Perm
{
    public const string DashboardView = "dashboard.view";
    public const string ClientsManage = "clients.manage";
    public const string UsersManage = "users.manage";
    public const string RolesManage = "roles.manage";
    public const string BranchesView = "branches.view";
    public const string BranchesManage = "branches.manage";
    public const string AuditView = "audit.view";
    public const string SetupView = "setup.view";
    public const string SetupManage = "setup.manage";
    public const string EmployeesView = "employees.view";
    public const string EmployeesManage = "employees.manage";
    public const string EmployeesImport = "employees.import";
    /// <summary>Salaries, recurring items and bank accounts.</summary>
    public const string PayView = "pay.view";
    public const string PayManage = "pay.manage";
    public const string RulesView = "rules.view";
    public const string RulesManage = "rules.manage";
    public const string SettingsManage = "settings.manage";
    public const string PayrollView = "payroll.view";
    public const string PayrollRun = "payroll.run";
    public const string PayrollApprove = "payroll.approve";
    public const string PaymentsExport = "payments.export";
    public const string ReturnsView = "returns.view";
    public const string ReturnsManage = "returns.manage";
    public const string LedgerView = "ledger.view";
    public const string LedgerManage = "ledger.manage";
    public const string LeaveView = "leave.view";
    public const string LeaveManage = "leave.manage";
    public const string RequestsManage = "requests.manage";
    /// <summary>See one's own payslips and leave, and send requests.</summary>
    public const string SelfService = "self.service";
    public const string AttendanceView = "attendance.view";
    public const string AttendanceManage = "attendance.manage";
    public const string BillingView = "billing.view";
    public const string PlansManage = "plans.manage";
}

/// <summary>[HasPermission("users.manage")] on a controller or action, checked against the caller's "permission" claims.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute : AuthorizeAttribute
{
    public const string PolicyPrefix = "Permission:";

    public HasPermissionAttribute(string permission) : base(PolicyPrefix + permission) { }
}

public static class ClaimNames
{
    public const string CompanyRefused = "company_refused";
    public const string Permission = "permission";
    public const string ClientId = "client_id";
    public const string PlatformOperator = "platform";
    public const string MustChangePassword = "must_change_password";
    public const string SecurityStamp = "stamp";
}
