using Microsoft.EntityFrameworkCore;
using Payroll.Domain.Entities;

namespace Payroll.Infrastructure.Persistence;

public partial class PayrollDbContext
{
    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<CostCentre> CostCentres => Set<CostCentre>();
    public DbSet<Grade> Grades => Set<Grade>();
    public DbSet<JobTitle> JobTitles => Set<JobTitle>();
    public DbSet<LabourBody> LabourBodies => Set<LabourBody>();
    public DbSet<Bank> Banks => Set<Bank>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<PayGroup> PayGroups => Set<PayGroup>();
    public DbSet<PayPeriod> PayPeriods => Set<PayPeriod>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeBankAccount> EmployeeBankAccounts => Set<EmployeeBankAccount>();
    public DbSet<Dependant> Dependants => Set<Dependant>();
    public DbSet<TransactionCode> TransactionCodes => Set<TransactionCode>();
    public DbSet<RecurringItem> RecurringItems => Set<RecurringItem>();
    public DbSet<EmployeeChange> EmployeeChanges => Set<EmployeeChange>();
    public DbSet<TaxRuleSet> TaxRuleSets => Set<TaxRuleSet>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<WorkPattern> WorkPatterns => Set<WorkPattern>();
    public DbSet<AttendanceProfile> AttendanceProfiles => Set<AttendanceProfile>();
    public DbSet<RosterDay> RosterDays => Set<RosterDay>();
    public DbSet<ClockPunch> ClockPunches => Set<ClockPunch>();
    public DbSet<TimesheetDay> TimesheetDays => Set<TimesheetDay>();
    public DbSet<AttendanceSettings> AttendanceSettings => Set<AttendanceSettings>();
    public DbSet<OpeningFigure> OpeningFigures => Set<OpeningFigure>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<PlatformSetting> PlatformSettings => Set<PlatformSetting>();
    public DbSet<UserCompany> UserCompanies => Set<UserCompany>();
    public DbSet<EmployeeRequest> EmployeeRequests => Set<EmployeeRequest>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanPayment> LoanPayments => Set<LoanPayment>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
    public DbSet<LeaveEntry> LeaveEntries => Set<LeaveEntry>();
    public DbSet<LeaveAdjustment> LeaveAdjustments => Set<LeaveAdjustment>();
    public DbSet<RunAdjustment> RunAdjustments => Set<RunAdjustment>();
    public DbSet<ReturnLayout> ReturnLayouts => Set<ReturnLayout>();
    public DbSet<GlMapping> GlMappings => Set<GlMapping>();
    public DbSet<GeneralSetting> GeneralSettings => Set<GeneralSetting>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<RunInput> RunInputs => Set<RunInput>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayslipLine> PayslipLines => Set<PayslipLine>();
    public DbSet<PayslipTotal> PayslipTotals => Set<PayslipTotal>();
    public DbSet<PayslipPayment> PayslipPayments => Set<PayslipPayment>();

    private void ConfigurePayroll(ModelBuilder b)
    {
        b.Entity<CompanySettings>(e =>
        {
            e.ToTable("CompanySettings");
            e.HasKey(x => x.ClientId);
            e.Property(x => x.ApwcsPercent).HasPrecision(9, 4);
        });

        b.Entity<TaxRuleSet>(e =>
        {
            e.ToTable("TaxRuleSet");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Source).HasMaxLength(2000);
            e.Property(x => x.ApprovedBy).HasMaxLength(256);
            e.HasIndex(x => x.EffectiveFrom);
        });

        b.Entity<GeneralSetting>(e =>
        {
            e.ToTable("GeneralSetting");
            e.Property(x => x.SystemName).HasMaxLength(60);
            foreach (var colour in new[] { nameof(GeneralSetting.PrimaryColor), nameof(GeneralSetting.SidebarBackground), nameof(GeneralSetting.SidebarText),
                         nameof(GeneralSetting.SidebarActiveBackground), nameof(GeneralSetting.SidebarActiveText), nameof(GeneralSetting.TopbarBackground),
                         nameof(GeneralSetting.TopbarText) })
                e.Property(colour).HasMaxLength(7);
            e.Property(x => x.PayslipMessage).HasMaxLength(500);
            e.HasIndex(x => x.ClientId).IsUnique();
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
        });
        b.Entity<PayrollRun>(e =>
        {
            e.ToTable("PayrollRun");
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.RuleSetName).HasMaxLength(200);
            e.Property(x => x.CalculatedByName).HasMaxLength(256);
            e.Property(x => x.SubmittedByName).HasMaxLength(256);
            e.Property(x => x.ApprovedByName).HasMaxLength(256);
            e.HasIndex(x => x.PayPeriodId).IsUnique();
            e.HasOne<PayPeriod>().WithMany().HasForeignKey(x => x.PayPeriodId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RunInput>(e =>
        {
            e.ToTable("RunInput");
            e.Property(x => x.Units).HasPrecision(18, 4);
            e.HasIndex(x => new { x.RunId, x.RecurringItemId }).IsUnique();
            e.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.RunId);
        });
        b.Entity<Payslip>(e =>
        {
            e.ToTable("Payslip");
            e.Property(x => x.EmployeeNumber).HasMaxLength(30);
            e.Property(x => x.EmployeeName).HasMaxLength(210);
            e.Property(x => x.Department).HasMaxLength(200);
            e.Property(x => x.JobTitle).HasMaxLength(200);
            e.Property(x => x.CostCentre).HasMaxLength(20);
            e.Property(x => x.TaxNumber).HasMaxLength(50);
            e.Property(x => x.NssaNumber).HasMaxLength(50);
            e.Property(x => x.Error).HasMaxLength(500);
            e.Property(x => x.BonusExempt).HasPrecision(18, 4);
            e.Property(x => x.PensionDeducted).HasPrecision(18, 4);
            e.HasIndex(x => new { x.RunId, x.EmployeeId }).IsUnique();
            e.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.RunId);
            // an employee who has been paid cannot be removed
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.PayslipId);
            e.HasMany(x => x.Totals).WithOne().HasForeignKey(x => x.PayslipId);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.PayslipId);
        });
        b.Entity<PayslipLine>(e =>
        {
            e.ToTable("PayslipLine");
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Amount).HasPrecision(18, 4);
            e.HasIndex(x => x.SourceId);
        });
        b.Entity<PayslipTotal>(e =>
        {
            e.ToTable("PayslipTotal");
            e.Property(x => x.Currency).HasMaxLength(3);
            foreach (var amount in new[] { nameof(PayslipTotal.Earnings), nameof(PayslipTotal.Benefits), nameof(PayslipTotal.TaxableIncome),
                         nameof(PayslipTotal.Deductions), nameof(PayslipTotal.NetPay), nameof(PayslipTotal.EmployerCost), nameof(PayslipTotal.InsurableEarnings),
                         nameof(PayslipTotal.LevyBase) })
                e.Property(amount).HasPrecision(18, 4);
        });
        b.Entity<PayslipPayment>(e =>
        {
            e.ToTable("PayslipPayment");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.BankCode).HasMaxLength(20);
            e.Property(x => x.BankName).HasMaxLength(200);
            e.Property(x => x.BranchCode).HasMaxLength(20);
            e.Property(x => x.AccountName).HasMaxLength(200);
            e.Property(x => x.AccountNumberProtected).HasMaxLength(500);
            e.Property(x => x.Amount).HasPrecision(18, 4);
        });

        b.Entity<ReturnLayout>(e =>
        {
            e.ToTable("ReturnLayout");
            e.Property(x => x.ColumnsJson).HasMaxLength(8000);
            e.HasIndex(x => new { x.ClientId, x.Kind }).IsUnique();
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
        });
        b.Entity<GlMapping>(e =>
        {
            e.ToTable("GlMapping");
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.DebitAccount).HasMaxLength(50);
            e.Property(x => x.CreditAccount).HasMaxLength(50);
            e.HasIndex(x => new { x.ClientId, x.Code }).IsUnique();
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
        });

        Coded<LeaveType>(b, "LeaveType");
        b.Entity<LeaveType>().Property(x => x.DaysPerYear).HasPrecision(9, 2);
        b.Entity<Loan>(e =>
        {
            e.ToTable("Loan");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Principal).HasPrecision(18, 4);
            e.Property(x => x.TotalToRepay).HasPrecision(18, 4);
            e.Property(x => x.Instalment).HasPrecision(18, 4);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        });
        b.Entity<LoanPayment>(e =>
        {
            e.ToTable("LoanPayment");
            e.Property(x => x.Amount).HasPrecision(18, 4);
            e.Property(x => x.Note).HasMaxLength(200);
            e.HasOne<Loan>().WithMany().HasForeignKey(x => x.LoanId);
        });
        b.Entity<PublicHoliday>(e =>
        {
            e.ToTable("PublicHoliday");
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.ClientId, x.Date }).IsUnique();
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
        });
        b.Entity<LeaveEntry>(e =>
        {
            e.ToTable("LeaveEntry");
            e.Property(x => x.Days).HasPrecision(9, 2);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.RecordedBy).HasMaxLength(256);
            e.Property(x => x.DecidedBy).HasMaxLength(256);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LeaveAdjustment>(e =>
        {
            e.ToTable("LeaveAdjustment");
            e.Property(x => x.Days).HasPrecision(9, 2);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RunAdjustment>(e =>
        {
            e.ToTable("RunAdjustment");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Amount).HasPrecision(18, 4);
            e.Property(x => x.Note).HasMaxLength(200);
            e.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.RunId);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<TransactionCode>().WithMany().HasForeignKey(x => x.TransactionCodeId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<EmployeeRequest>(e =>
        {
            e.ToTable("EmployeeRequest");
            e.Property(x => x.PayloadProtected).HasMaxLength(4000);
            e.Property(x => x.CreatedById).HasMaxLength(255);
            e.Property(x => x.DecidedBy).HasMaxLength(256);
            e.Property(x => x.DecisionNote).HasMaxLength(300);
            e.HasIndex(x => new { x.ClientId, x.Status });
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        });

        b.Entity<OpeningFigure>(e =>
        {
            e.ToTable("OpeningFigure");
            e.Property(x => x.Currency).HasMaxLength(3);
            foreach (var amount in new[] { nameof(OpeningFigure.Gross), nameof(OpeningFigure.Benefits), nameof(OpeningFigure.Taxable), nameof(OpeningFigure.NssaEmployee),
                         nameof(OpeningFigure.Paye), nameof(OpeningFigure.AidsLevy), nameof(OpeningFigure.BonusExempt), nameof(OpeningFigure.PensionDeducted) })
                e.Property(amount).HasPrecision(18, 4);
            e.HasIndex(x => new { x.EmployeeId, x.Year, x.Currency }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.Year });
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        });
        b.Entity<Plan>(e =>
        {
            e.ToTable("Plan");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.MonthlyFee).HasPrecision(18, 2);
            e.Property(x => x.FeePerEmployee).HasPrecision(18, 2);
            e.HasIndex(x => x.Name).IsUnique();
        });
        b.Entity<Subscription>(e =>
        {
            e.ToTable("Subscription");
            e.HasKey(x => x.ClientId);
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
            e.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Invoice>(e =>
        {
            e.ToTable("Invoice");
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.PlanName).HasMaxLength(100);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.PaymentMethod).HasMaxLength(50);
            e.Property(x => x.PaymentReference).HasMaxLength(100);
            e.Property(x => x.PollUrl).HasMaxLength(500);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.Status });
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PlatformSetting>(e => { e.ToTable("PlatformSetting"); e.Property(x => x.Id).ValueGeneratedNever(); });
        b.Entity<UserCompany>(e =>
        {
            e.ToTable("UserCompany");
            e.HasKey(x => new { x.UserId, x.ClientId });
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
        });

        b.Entity<DocumentSequence>(e =>
        {
            e.ToTable("DocumentSequence");
            e.Property(x => x.Type).HasMaxLength(20);
            e.Property(x => x.Prefix).HasMaxLength(20);
            e.Property(x => x.Suffix).HasMaxLength(20);
            e.HasIndex(x => new { x.ClientId, x.Type }).IsUnique();
        });
        foreach (var numbered in new[] { typeof(PayrollRun), typeof(Payslip), typeof(Loan), typeof(LeaveEntry), typeof(EmployeeRequest) })
            b.Entity(numbered).Property<string?>("Number").HasMaxLength(60);

        Coded<Shift>(b, "Shift");
        Coded<WorkPattern>(b, "WorkPattern");
        b.Entity<AttendanceProfile>(e =>
        {
            e.ToTable("AttendanceProfile");
            e.Property(x => x.ClockCode).HasMaxLength(30);
            e.HasIndex(x => x.EmployeeId).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.ClockCode }).IsUnique();
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<WorkPattern>().WithMany().HasForeignKey(x => x.PatternId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RosterDay>(e =>
        {
            e.ToTable("RosterDay");
            e.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.Date });
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ClockPunch>(e =>
        {
            e.ToTable("ClockPunch");
            e.Property(x => x.EnteredBy).HasMaxLength(256);
            e.HasIndex(x => new { x.EmployeeId, x.At }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.At });
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        });
        b.Entity<TimesheetDay>(e =>
        {
            e.ToTable("TimesheetDay");
            e.Property(x => x.ShiftName).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.ApprovedBy).HasMaxLength(256);
            foreach (var hours in new[] { nameof(TimesheetDay.NormalHours), nameof(TimesheetDay.OvertimeHours), nameof(TimesheetDay.PremiumHours) })
                e.Property(hours).HasPrecision(9, 2);
            e.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.Date });
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<AttendanceSettings>(e => { e.ToTable("AttendanceSettings"); e.HasIndex(x => x.ClientId).IsUnique(); e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId); });

        Coded<Department>(b, "Department");
        Coded<CostCentre>(b, "CostCentre");
        Coded<Grade>(b, "Grade");
        Coded<JobTitle>(b, "JobTitle");
        Coded<LabourBody>(b, "LabourBody");
        Coded<Bank>(b, "Bank");
        Coded<PayGroup>(b, "PayGroup");
        Coded<TransactionCode>(b, "TransactionCode");

        b.Entity<Currency>(e =>
        {
            e.ToTable("Currency");
            e.Property(x => x.Code).HasMaxLength(3);
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.ClientId, x.Code }).IsUnique();
        });
        b.Entity<ExchangeRate>(e =>
        {
            e.ToTable("ExchangeRate");
            e.Property(x => x.CurrencyCode).HasMaxLength(3);
            e.Property(x => x.Rate).HasPrecision(18, 6);
            e.HasIndex(x => new { x.ClientId, x.CurrencyCode, x.EffectiveDate }).IsUnique();
        });
        b.Entity<PayPeriod>(e =>
        {
            e.ToTable("PayPeriod");
            e.HasIndex(x => new { x.PayGroupId, x.Year, x.Number }).IsUnique();
            e.HasOne<PayGroup>().WithMany().HasForeignKey(x => x.PayGroupId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Employee>(e =>
        {
            e.ToTable("Employee");
            e.Property(x => x.EmployeeNumber).HasMaxLength(30);
            e.Property(x => x.Title).HasMaxLength(20);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.MiddleName).HasMaxLength(100);
            e.Property(x => x.Surname).HasMaxLength(100);
            e.Property(x => x.NationalIdProtected).HasMaxLength(500);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(50);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.TaxNumber).HasMaxLength(50);
            e.Property(x => x.NssaNumber).HasMaxLength(50);
            e.Property(x => x.TerminationReason).HasMaxLength(300);
            e.HasIndex(x => new { x.ClientId, x.EmployeeNumber }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.Surname });
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<PayGroup>().WithMany().HasForeignKey(x => x.PayGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCentre>().WithMany().HasForeignKey(x => x.CostCentreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Grade>().WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JobTitle>().WithMany().HasForeignKey(x => x.JobTitleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LabourBody>().WithMany().HasForeignKey(x => x.LabourBodyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EmployeeBankAccount>(e =>
        {
            e.ToTable("EmployeeBankAccount");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.BranchCode).HasMaxLength(20);
            e.Property(x => x.AccountName).HasMaxLength(200);
            e.Property(x => x.AccountNumberProtected).HasMaxLength(500);
            e.Property(x => x.SplitValue).HasPrecision(18, 4);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<Bank>().WithMany().HasForeignKey(x => x.BankId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Dependant>(e =>
        {
            e.ToTable("Dependant");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Relationship).HasMaxLength(50);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        });
        b.Entity<TransactionCode>().Property(x => x.GlAccount).HasMaxLength(50);
        b.Entity<RecurringItem>(e =>
        {
            e.ToTable("RecurringItem");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Amount).HasPrecision(18, 4);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
            e.HasOne<TransactionCode>().WithMany().HasForeignKey(x => x.TransactionCodeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EmployeeChange>(e =>
        {
            e.ToTable("EmployeeChange");
            e.Property(x => x.Field).HasMaxLength(100);
            e.Property(x => x.OldValue).HasMaxLength(600);
            e.Property(x => x.NewValue).HasMaxLength(600);
            e.Property(x => x.UserName).HasMaxLength(256);
            e.HasIndex(x => new { x.EmployeeId, x.Id });
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        });

        // every company-owned table gets the company filter, so a new one cannot be forgotten
        foreach (var type in b.Model.GetEntityTypes().Select(t => t.ClrType).Where(typeof(ITenantOwned).IsAssignableFrom).ToList())
            typeof(PayrollDbContext).GetMethod(nameof(FilterByCompany), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(type).Invoke(this, new object[] { b });
    }

    private void FilterByCompany<T>(ModelBuilder b) where T : class, ITenantOwned =>
        b.Entity<T>().HasQueryFilter(x => Unrestricted || x.ClientId == TenantId);

    private static void Coded<T>(ModelBuilder b, string table) where T : CodedItem => b.Entity<T>(e =>
    {
        e.ToTable(table);
        e.Property(x => x.Code).HasMaxLength(20);
        e.Property(x => x.Name).HasMaxLength(200);
        e.HasIndex(x => new { x.ClientId, x.Code }).IsUnique();
        e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
    });
}
