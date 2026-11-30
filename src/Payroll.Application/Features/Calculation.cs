using MediatR;
using Payroll.Application.Engine;

namespace Payroll.Application.Features;

public sealed record RuleSetDto(Guid Id, string Name, DateOnly EffectiveFrom, StatutoryRules Rules, string Source, bool IsApproved,
    string? ApprovedBy, DateTime? ApprovedAt);
public sealed record SaveRuleSetRequest(string Name, DateOnly EffectiveFrom, StatutoryRules Rules, string Source);
/// <summary>Units are keyed by recurring item id, for items priced per unit.</summary>
public sealed record CalculateRequest(Guid PayPeriodId, Dictionary<Guid, decimal>? Units);
public sealed record CalculationDto(PayResult Result, string RuleSetName, bool RulesApproved, string Period, DateOnly PayDate,
    IReadOnlyDictionary<string, decimal> Rates);

public interface IRuleService
{
    Task<IReadOnlyList<RuleSetDto>> ListAsync(CancellationToken ct);
    Task<RuleSetDto> SaveAsync(Guid? id, SaveRuleSetRequest request, CancellationToken ct);
    Task<RuleSetDto> ApproveAsync(Guid id, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
}

public interface ICalculationService
{
    /// <summary>Works out one employee's pay for a period without storing it.</summary>
    Task<CalculationDto> PreviewAsync(Guid employeeId, CalculateRequest request, CancellationToken ct);
}

public record ListRuleSetsQuery : IRequest<IReadOnlyList<RuleSetDto>>;
public record SaveRuleSetCommand(Guid? Id, SaveRuleSetRequest Body) : IRequest<RuleSetDto>;
public record ApproveRuleSetCommand(Guid Id) : IRequest<RuleSetDto>;
public record DeleteRuleSetCommand(Guid Id) : IRequest<Unit>;
public record PreviewPayCommand(Guid EmployeeId, CalculateRequest Body) : IRequest<CalculationDto>;

public sealed class CalculationHandlers :
    IRequestHandler<ListRuleSetsQuery, IReadOnlyList<RuleSetDto>>,
    IRequestHandler<SaveRuleSetCommand, RuleSetDto>,
    IRequestHandler<ApproveRuleSetCommand, RuleSetDto>,
    IRequestHandler<DeleteRuleSetCommand, Unit>,
    IRequestHandler<PreviewPayCommand, CalculationDto>
{
    private readonly IRuleService _rules;
    private readonly ICalculationService _calculation;
    public CalculationHandlers(IRuleService rules, ICalculationService calculation) { _rules = rules; _calculation = calculation; }

    public Task<IReadOnlyList<RuleSetDto>> Handle(ListRuleSetsQuery r, CancellationToken ct) => _rules.ListAsync(ct);
    public Task<RuleSetDto> Handle(SaveRuleSetCommand r, CancellationToken ct) => _rules.SaveAsync(r.Id, r.Body, ct);
    public Task<RuleSetDto> Handle(ApproveRuleSetCommand r, CancellationToken ct) => _rules.ApproveAsync(r.Id, ct);
    public async Task<Unit> Handle(DeleteRuleSetCommand r, CancellationToken ct) { await _rules.DeleteAsync(r.Id, ct); return Unit.Value; }
    public Task<CalculationDto> Handle(PreviewPayCommand r, CancellationToken ct) => _calculation.PreviewAsync(r.EmployeeId, r.Body, ct);
}
