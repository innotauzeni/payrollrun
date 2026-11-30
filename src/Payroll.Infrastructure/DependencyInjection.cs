using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Auth;
using Payroll.Infrastructure.Persistence;
using Payroll.Infrastructure.Services;

namespace Payroll.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // the connection string is read when first used, so tests and hosts can override it
        services.AddDbContext<PayrollDbContext>((sp, o) => o.UseMySql(
            sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("Set ConnectionStrings:Default."),
            new MySqlServerVersion(new Version(8, 0, 36))));

        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = configuration.GetValue("Identity:MinPasswordLength", 10);
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<PayrollDbContext>()
            .AddDefaultTokenProviders();
        services.AddDataProtection();

        services.AddSingleton<JwtService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IClientService, ClientService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<IBranchService, BranchService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddSingleton<ISecretProtector, SecretProtector>();
        services.AddScoped<ISetupService, SetupService>();
        services.AddScoped<ITransactionCodeService, TransactionCodeService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IEmployeeImportService, EmployeeImportService>();
        services.AddScoped<IRuleService, RuleService>();
        services.AddScoped<ICalculationService, CalculationService>();
        services.AddScoped<IGeneralSettingsService, GeneralSettingsService>();
        services.AddScoped<IPayrollRunService, PayrollRunService>();
        services.AddScoped<IDeletionService, DeletionService>();
        services.AddScoped<IReturnService, ReturnService>();
        services.AddScoped<ILedgerService, LedgerService>();
        services.AddScoped<ILoanService, LoanService>();
        services.AddScoped<ILeaveService, LeaveService>();
        services.AddScoped<IPayChangeService, PayChangeService>();
        services.AddScoped<ISelfService, Services.SelfService>();
        services.AddScoped<IRequestService, RequestService>();
        services.AddScoped<IMigrationService, MigrationService>();
        services.AddScoped<IBillingService, BillingService>();
        services.AddScoped<IPlanGate, PlanGate>();
        services.AddScoped<ICompanyAccessService, CompanyAccessService>();
        services.AddSingleton<PaynowTransport>();
        services.AddScoped<IPaymentGateway, PaynowGateway>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<INumberingService, NumberingService>();
        return services;
    }
}
