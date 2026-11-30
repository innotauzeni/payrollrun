using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

public static class RulesJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public static string Write(StatutoryRules rules) => JsonSerializer.Serialize(rules, Options);
    public static StatutoryRules Read(string json) => JsonSerializer.Deserialize<StatutoryRules>(json, Options)!;
}

public sealed class RuleService : IRuleService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public RuleService(PayrollDbContext db, ICallerScope scope, IAuditService audit) { _db = db; _scope = scope; _audit = audit; }

    private static RuleSetDto ToDto(TaxRuleSet s) =>
        new(s.Id, s.Name, s.EffectiveFrom, RulesJson.Read(s.RulesJson), s.Source, s.IsApproved, s.ApprovedBy, s.ApprovedAt);

    /// <summary>The figures apply to every company, so only the platform operator changes them.</summary>
    private void RequirePlatform()
    {
        if (!_scope.IsUnrestricted) throw AppException.Forbidden("Only the platform operator changes tax rules.");
    }

    private async Task<TaxRuleSet> FindDraftAsync(Guid id, CancellationToken ct)
    {
        var set = await _db.TaxRuleSets.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw AppException.NotFound("Rule set");
        return set.IsApproved ? throw new AppException("An approved rule set cannot change. Make a copy instead.") : set;
    }

    public async Task<IReadOnlyList<RuleSetDto>> ListAsync(CancellationToken ct) =>
        (await _db.TaxRuleSets.AsNoTracking().OrderByDescending(s => s.EffectiveFrom).ThenBy(s => s.Name).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<RuleSetDto> SaveAsync(Guid? id, SaveRuleSetRequest r, CancellationToken ct)
    {
        RequirePlatform();
        TaxRuleSet set;
        if (id == null) _db.TaxRuleSets.Add(set = new TaxRuleSet());
        else set = await FindDraftAsync(id.Value, ct);
        if (r.Rules == null) throw new AppException("The rules are missing.");
        var problems = r.Rules.Problems();
        if (problems.Count > 0) throw new AppException(string.Join(" ", problems.Take(5)));
        if (r.EffectiveFrom.Year is < 2000 or > 2100) throw new AppException("Enter the date the rules apply from.");
        set.Name = Guard.Required(r.Name, "Name", 200);
        set.EffectiveFrom = r.EffectiveFrom;
        set.Source = Guard.Required(r.Source, "Source", 2000);
        set.RulesJson = RulesJson.Write(r.Rules);
        _audit.Add("rules.saved", $"{set.Name} from {set.EffectiveFrom:yyyy-MM-dd}", null);
        await _db.SaveChangesAsync(ct);
        return ToDto(set);
    }

    public async Task<RuleSetDto> ApproveAsync(Guid id, CancellationToken ct)
    {
        RequirePlatform();
        var set = await FindDraftAsync(id, ct);
        if (await _db.TaxRuleSets.AnyAsync(s => s.Id != id && s.IsApproved && s.EffectiveFrom == set.EffectiveFrom, ct))
            throw AppException.Conflict("Another approved set already starts on that date.");
        set.IsApproved = true;
        set.ApprovedBy = _scope.UserName;
        set.ApprovedAt = DateTime.UtcNow;
        _audit.Add("rules.approved", set.Name, null);
        await _db.SaveChangesAsync(ct);
        return ToDto(set);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        RequirePlatform();
        var set = await FindDraftAsync(id, ct);
        _db.TaxRuleSets.Remove(set);
        _audit.Add("rules.deleted", set.Name, null);
        await _db.SaveChangesAsync(ct);
    }
}

public sealed class CalculationService : ICalculationService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public CalculationService(PayrollDbContext db, ICompanyContext company, IAuditService audit) { _db = db; _company = company; _audit = audit; }

    public async Task<CalculationDto> PreviewAsync(Guid employeeId, CalculateRequest request, CancellationToken ct)
    {
        var company = _company.Require();
        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId && e.ClientId == company, ct)
            ?? throw AppException.NotFound("Employee");
        var period = await _db.PayPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.PayPeriodId && p.ClientId == company, ct)
            ?? throw AppException.NotFound("Pay period");
        if (period.PayGroupId != employee.PayGroupId) throw new AppException("That period belongs to another pay group.");
        if (request.Units?.Values.Any(u => u is < 0 or > 1_000_000) == true) throw new AppException("Units must be between 0 and 1,000,000.");

        var context = await PayContext.LoadAsync(_db, company, period, employee.Id,
            await _db.PayrollRuns.Where(r => r.ClientId == company && r.PayPeriodId == period.Id).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct), ct);
        PayResult result;
        try { result = context.Calculate(employee, request.Units); }
        catch (PayCalculationException ex) { throw new AppException(ex.Message); }

        _audit.Add("employee.pay-calculated", $"{employee.EmployeeNumber} {period.Year}/{period.Number}", company);
        await _db.SaveChangesAsync(ct);
        return new CalculationDto(result with { Warnings = context.Warnings.Concat(result.Warnings).ToList() }, context.RuleSet.Name,
            context.RuleSet.IsApproved, $"{period.Year}/{period.Number}", period.PayDate,
            context.Rates.Where(r => result.Totals.Any(t => t.Currency == r.Key)).ToDictionary(r => r.Key, r => r.Value));
    }
}
