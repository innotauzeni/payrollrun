using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

public sealed class DeletionService : IDeletionService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public DeletionService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, IAuditService audit)
    {
        _db = db; _company = company; _scope = scope; _audit = audit;
    }

    private async Task<T> FindAsync<T>(Guid id, string what, CancellationToken ct) where T : class, ITenantOwned
    {
        var company = _company.Require();
        var row = await _db.Set<T>().FirstOrDefaultAsync(x => x.ClientId == company && EF.Property<Guid>(x, "Id") == id, ct);
        return row ?? throw AppException.NotFound(what);
    }

    private static void Unused(bool inUse, string why)
    {
        if (inUse) throw AppException.Conflict(why);
    }

    private async Task RemoveCodedAsync<T>(Guid id, System.Linq.Expressions.Expression<Func<Employee, bool>> usedBy, CancellationToken ct) where T : CodedItem
    {
        var item = await FindAsync<T>(id, "Item", ct);
        Unused(await _db.Employees.AnyAsync(usedBy, ct), $"Employees use {item.Code}. Make it inactive instead.");
        await RemoveAsync(item, item.Code, item.ClientId, ct);
    }

    private async Task RemoveAsync(object row, string label, Guid? company, CancellationToken ct)
    {
        _db.Remove(row);
        _audit.Add($"{row.GetType().Name.ToLowerInvariant()}.deleted", label, company);
        await _db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(RecordKind kind, Guid id, CancellationToken ct)
    {
        switch (kind)
        {
            case RecordKind.Branch:
            {
                // the query filter limits a company user to their own branches
                var branch = await _db.Branches.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw AppException.NotFound("Branch");
                Unused(await _db.Employees.AnyAsync(e => e.BranchId == id, ct), "Employees belong to this branch. Make it inactive instead.");
                await RemoveAsync(branch, branch.Code, branch.ClientId, ct);
                break;
            }
            case RecordKind.Department: await RemoveCodedAsync<Department>(id, e => e.DepartmentId == id, ct); break;
            case RecordKind.CostCentre: await RemoveCodedAsync<CostCentre>(id, e => e.CostCentreId == id, ct); break;
            case RecordKind.Grade: await RemoveCodedAsync<Grade>(id, e => e.GradeId == id, ct); break;
            case RecordKind.JobTitle: await RemoveCodedAsync<JobTitle>(id, e => e.JobTitleId == id, ct); break;
            case RecordKind.LabourBody: await RemoveCodedAsync<LabourBody>(id, e => e.LabourBodyId == id, ct); break;
            case RecordKind.Bank:
            {
                var bank = await FindAsync<Bank>(id, "Bank", ct);
                Unused(await _db.EmployeeBankAccounts.AnyAsync(a => a.BankId == id, ct), "Employees are paid into this bank. Make it inactive instead.");
                await RemoveAsync(bank, bank.Code, bank.ClientId, ct);
                break;
            }
            case RecordKind.PayGroup:
            {
                var group = await FindAsync<PayGroup>(id, "Pay group", ct);
                Unused(await _db.Employees.AnyAsync(e => e.PayGroupId == id, ct), "Employees are in this pay group. Make it inactive instead.");
                Unused(await _db.PayrollRuns.AnyAsync(r => r.PayGroupId == id, ct), "This pay group has payroll runs. Make it inactive instead.");
                _db.PayPeriods.RemoveRange(await _db.PayPeriods.Where(p => p.PayGroupId == id).ToListAsync(ct));
                await RemoveAsync(group, group.Code, group.ClientId, ct);
                break;
            }
            case RecordKind.Currency:
            {
                var currency = await FindAsync<Currency>(id, "Currency", ct);
                var (code, company) = (currency.Code, currency.ClientId);
                Unused(currency.IsBase, "The base currency cannot be deleted.");
                Unused(await _db.ExchangeRates.AnyAsync(x => x.ClientId == company && x.CurrencyCode == code, ct)
                       || await _db.RecurringItems.AnyAsync(x => x.ClientId == company && x.Currency == code, ct)
                       || await _db.EmployeeBankAccounts.AnyAsync(x => x.ClientId == company && x.Currency == code, ct)
                       || await _db.PayslipTotals.AnyAsync(x => x.ClientId == company && x.Currency == code, ct),
                    $"{code} is in use. Make it inactive instead.");
                await RemoveAsync(currency, code, company, ct);
                break;
            }
            case RecordKind.TransactionCode:
            {
                var code = await FindAsync<TransactionCode>(id, "Code", ct);
                Unused(code.IsSystem, "A built-in code cannot be deleted.");
                Unused(await _db.RecurringItems.AnyAsync(i => i.TransactionCodeId == id, ct) || await _db.RunAdjustments.AnyAsync(i => i.TransactionCodeId == id, ct),
                    $"Employees use {code.Code}. Make it inactive instead.");
                await RemoveAsync(code, code.Code, code.ClientId, ct);
                break;
            }
            case RecordKind.Employee:
            {
                var employee = await FindAsync<Employee>(id, "Employee", ct);
                Unused(await _db.Payslips.AnyAsync(s => s.EmployeeId == id, ct),
                    "This employee appears on a payroll run. Record the date their employment ended instead.");
                _db.EmployeeBankAccounts.RemoveRange(await _db.EmployeeBankAccounts.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.Dependants.RemoveRange(await _db.Dependants.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.RecurringItems.RemoveRange(await _db.RecurringItems.Where(x => x.EmployeeId == id).ToListAsync(ct));
                var loans = await _db.Loans.Where(x => x.EmployeeId == id).ToListAsync(ct);
                var loanIds = loans.Select(l => l.Id).ToList();
                _db.LoanPayments.RemoveRange(await _db.LoanPayments.Where(x => loanIds.Contains(x.LoanId)).ToListAsync(ct));
                _db.Loans.RemoveRange(loans);
                _db.LeaveEntries.RemoveRange(await _db.LeaveEntries.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.LeaveAdjustments.RemoveRange(await _db.LeaveAdjustments.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.RunAdjustments.RemoveRange(await _db.RunAdjustments.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.EmployeeChanges.RemoveRange(await _db.EmployeeChanges.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.AttendanceProfiles.RemoveRange(await _db.AttendanceProfiles.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.RosterDays.RemoveRange(await _db.RosterDays.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.ClockPunches.RemoveRange(await _db.ClockPunches.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.TimesheetDays.RemoveRange(await _db.TimesheetDays.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.OpeningFigures.RemoveRange(await _db.OpeningFigures.Where(x => x.EmployeeId == id).ToListAsync(ct));
                _db.EmployeeRequests.RemoveRange(await _db.EmployeeRequests.Where(x => x.EmployeeId == id).ToListAsync(ct));
                foreach (var report in await _db.Employees.Where(x => x.ManagerId == id).ToListAsync(ct)) report.ManagerId = null;
                await RemoveAsync(employee, $"{employee.EmployeeNumber} {employee.FirstName} {employee.Surname}", employee.ClientId, ct);
                break;
            }
            case RecordKind.Company: await DeleteCompanyAsync(id, ct); break;
            default: throw AppException.NotFound("Record");
        }
    }

    /// <summary>Only a company that never had employees or payroll can be removed, with its users and setup.</summary>
    private async Task DeleteCompanyAsync(Guid id, CancellationToken ct)
    {
        if (!_scope.IsUnrestricted) throw AppException.Forbidden("Only the platform operator manages companies.");
        var client = await _db.Clients.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Company");
        Unused(await _db.Employees.AnyAsync(e => e.ClientId == id, ct) || await _db.PayrollRuns.AnyAsync(r => r.ClientId == id, ct),
            "This company has employees or payroll records. Suspend it instead.");

        async Task Clear<T>() where T : class, ITenantOwned => _db.RemoveRange(await _db.Set<T>().Where(x => x.ClientId == id).ToListAsync(ct));

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await Clear<PayPeriod>();
        await Clear<ExchangeRate>();
        await _db.SaveChangesAsync(ct);
        await Clear<PayGroup>(); await Clear<Department>(); await Clear<CostCentre>(); await Clear<Grade>(); await Clear<JobTitle>();
        await Clear<LabourBody>(); await Clear<Bank>(); await Clear<Currency>(); await Clear<TransactionCode>(); await Clear<CompanySettings>();
        await Clear<WorkPattern>(); await Clear<AttendanceSettings>(); await _db.SaveChangesAsync(ct); await Clear<Shift>();
        await Clear<Branch>(); await Clear<ReturnLayout>(); await Clear<GlMapping>(); await Clear<LeaveType>(); await Clear<PublicHoliday>();
        Unused(await _db.Invoices.AnyAsync(i => i.ClientId == id, ct), "This company has invoices. Suspend it instead.");
        _db.Subscriptions.RemoveRange(await _db.Subscriptions.Where(s => s.ClientId == id).ToListAsync(ct));
        var members = await _db.Users.Where(u => u.ClientId == id).Select(u => u.Id).ToListAsync(ct);
        _db.UserCompanies.RemoveRange(await _db.UserCompanies.Where(x => x.ClientId == id || members.Contains(x.UserId)).ToListAsync(ct));
        _db.DocumentSequences.RemoveRange(await _db.DocumentSequences.Where(s => s.ClientId == id).ToListAsync(ct));
        _db.GeneralSettings.RemoveRange(await _db.GeneralSettings.Where(s => s.ClientId == id).ToListAsync(ct));
        _db.Users.RemoveRange(await _db.Users.Where(u => u.ClientId == id).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
        await RemoveAsync(client, client.Name, null, ct);
        await tx.CommitAsync(ct);
    }
}
