using MediatR;
using Payroll.Domain.Entities;

namespace Payroll.Application.Features;

// ---- general settings ------------------------------------------------------------------------------------------
public sealed record GeneralSettingsDto(string? SystemName, string? PrimaryColor, string? SidebarBackground, string? SidebarText,
    string? SidebarActiveBackground, string? SidebarActiveText, string? TopbarBackground, string? TopbarText, string? PayslipMessage);

public interface IGeneralSettingsService
{
    /// <summary>What applies to the caller: the company's values over the platform's.</summary>
    Task<GeneralSettingsDto> EffectiveAsync(CancellationToken ct);
    /// <summary>Only the values stored at the level being edited (company, or platform default).</summary>
    Task<GeneralSettingsDto> OwnAsync(CancellationToken ct);
    Task<GeneralSettingsDto> SaveAsync(GeneralSettingsDto request, CancellationToken ct);
}

// ---- payroll runs ----------------------------------------------------------------------------------------------
public sealed record MoneyTotal(string Currency, decimal Earnings, decimal Deductions, decimal NetPay, decimal EmployerCost);
public sealed record RunListItem(Guid Id, string PayGroup, int Year, int Number, DateOnly StartDate, DateOnly EndDate, DateOnly PayDate,
    RunStatus Status, int Employees, int Errors, IReadOnlyList<MoneyTotal> Totals)
{
    public string? Reference { get; init; }
}
public sealed record PayslipSummary(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, string? Department, string? Error,
    int Warnings, IReadOnlyList<MoneyTotal> Totals, IReadOnlyDictionary<string, decimal?> NetChange)
{
    public string? Number { get; init; }
}
public sealed record RunDto(RunListItem Run, string? RuleSetName, bool RulesApproved, string? CalculatedBy, string? SubmittedBy, string? ApprovedBy,
    bool CanApproveSelf, IReadOnlyList<PayslipSummary> Payslips);
public sealed record UnitRow(Guid RecurringItemId, string EmployeeNumber, string EmployeeName, string Code, string Currency, decimal Rate, decimal? Units);
public sealed record UnitEntry(Guid RecurringItemId, decimal Units);
public sealed record PayslipDto(Guid Id, string EmployeeNumber, string EmployeeName, string? Department, string? JobTitle, string? Error,
    IReadOnlyList<Engine.PayLine> Lines, IReadOnlyList<MoneyTotal> Totals, IReadOnlyList<string> Warnings, IReadOnlyList<string> Trace)
{
    public string? Number { get; init; }
}
public sealed record ReportRow(string Group, string Currency, decimal Amount, int Employees);
public sealed record RunReport(IReadOnlyList<ReportRow> ByCode, IReadOnlyList<ReportRow> NetByDepartment);
public sealed record FileResult(byte[] Content, string ContentType, string Name);

public interface IPayrollRunService
{
    Task<IReadOnlyList<RunListItem>> ListAsync(int year, CancellationToken ct);
    Task<RunDto> CreateAsync(Guid payPeriodId, CancellationToken ct);
    Task<RunDto> GetAsync(Guid id, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<UnitRow>> UnitsAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<UnitRow>> SaveUnitsAsync(Guid id, IReadOnlyList<UnitEntry> units, CancellationToken ct);
    Task<RunDto> CalculateAsync(Guid id, CancellationToken ct);
    Task<RunDto> SubmitAsync(Guid id, CancellationToken ct);
    Task<RunDto> ReturnAsync(Guid id, CancellationToken ct);
    Task<RunDto> ApproveAsync(Guid id, CancellationToken ct);
    Task<RunDto> ReopenAsync(Guid id, CancellationToken ct);
    Task<RunDto> CloseAsync(Guid id, CancellationToken ct);
    Task<PayslipDto> PayslipAsync(Guid runId, Guid payslipId, CancellationToken ct);
    /// <summary>One payslip, or all of the run when payslipId is null.</summary>
    Task<FileResult> PayslipPdfAsync(Guid runId, Guid? payslipId, CancellationToken ct);
    Task<FileResult> PaymentFileAsync(Guid runId, string currency, PaymentMethod method, CancellationToken ct);
    Task<RunReport> ReportAsync(Guid id, CancellationToken ct);
    Task<FileResult> SummaryCsvAsync(Guid id, CancellationToken ct);
}

// ---- handlers --------------------------------------------------------------------------------------------------
public record EffectiveSettingsQuery : IRequest<GeneralSettingsDto>;
public record OwnSettingsQuery : IRequest<GeneralSettingsDto>;
public record SaveGeneralSettingsCommand(GeneralSettingsDto Body) : IRequest<GeneralSettingsDto>;

public sealed class GeneralSettingsHandlers :
    IRequestHandler<EffectiveSettingsQuery, GeneralSettingsDto>,
    IRequestHandler<OwnSettingsQuery, GeneralSettingsDto>,
    IRequestHandler<SaveGeneralSettingsCommand, GeneralSettingsDto>
{
    private readonly IGeneralSettingsService _s;
    public GeneralSettingsHandlers(IGeneralSettingsService s) => _s = s;

    public Task<GeneralSettingsDto> Handle(EffectiveSettingsQuery r, CancellationToken ct) => _s.EffectiveAsync(ct);
    public Task<GeneralSettingsDto> Handle(OwnSettingsQuery r, CancellationToken ct) => _s.OwnAsync(ct);
    public Task<GeneralSettingsDto> Handle(SaveGeneralSettingsCommand r, CancellationToken ct) => _s.SaveAsync(r.Body, ct);
}

public enum RunAction { Calculate, Submit, Return, Approve, Reopen, Close }

public record ListRunsQuery(int Year) : IRequest<IReadOnlyList<RunListItem>>;
public record CreateRunCommand(Guid PayPeriodId) : IRequest<RunDto>;
public record GetRunQuery(Guid Id) : IRequest<RunDto>;
public record DeleteRunCommand(Guid Id) : IRequest<Unit>;
public record RunActionCommand(Guid Id, RunAction Action) : IRequest<RunDto>;
public record RunUnitsQuery(Guid Id) : IRequest<IReadOnlyList<UnitRow>>;
public record SaveRunUnitsCommand(Guid Id, IReadOnlyList<UnitEntry> Units) : IRequest<IReadOnlyList<UnitRow>>;
public record PayslipQuery(Guid RunId, Guid PayslipId) : IRequest<PayslipDto>;
public record PayslipPdfQuery(Guid RunId, Guid? PayslipId) : IRequest<FileResult>;
public record PaymentFileQuery(Guid RunId, string Currency, PaymentMethod Method) : IRequest<FileResult>;
public record RunReportQuery(Guid Id) : IRequest<RunReport>;
public record RunSummaryCsvQuery(Guid Id) : IRequest<FileResult>;

public sealed class PayrollRunHandlers :
    IRequestHandler<ListRunsQuery, IReadOnlyList<RunListItem>>,
    IRequestHandler<CreateRunCommand, RunDto>,
    IRequestHandler<GetRunQuery, RunDto>,
    IRequestHandler<DeleteRunCommand, Unit>,
    IRequestHandler<RunActionCommand, RunDto>,
    IRequestHandler<RunUnitsQuery, IReadOnlyList<UnitRow>>,
    IRequestHandler<SaveRunUnitsCommand, IReadOnlyList<UnitRow>>,
    IRequestHandler<PayslipQuery, PayslipDto>,
    IRequestHandler<PayslipPdfQuery, FileResult>,
    IRequestHandler<PaymentFileQuery, FileResult>,
    IRequestHandler<RunReportQuery, RunReport>,
    IRequestHandler<RunSummaryCsvQuery, FileResult>
{
    private readonly IPayrollRunService _s;
    public PayrollRunHandlers(IPayrollRunService s) => _s = s;

    public Task<IReadOnlyList<RunListItem>> Handle(ListRunsQuery r, CancellationToken ct) => _s.ListAsync(r.Year, ct);
    public Task<RunDto> Handle(CreateRunCommand r, CancellationToken ct) => _s.CreateAsync(r.PayPeriodId, ct);
    public Task<RunDto> Handle(GetRunQuery r, CancellationToken ct) => _s.GetAsync(r.Id, ct);
    public async Task<Unit> Handle(DeleteRunCommand r, CancellationToken ct) { await _s.DeleteAsync(r.Id, ct); return Unit.Value; }
    public Task<RunDto> Handle(RunActionCommand r, CancellationToken ct) => r.Action switch
    {
        RunAction.Calculate => _s.CalculateAsync(r.Id, ct),
        RunAction.Submit => _s.SubmitAsync(r.Id, ct),
        RunAction.Return => _s.ReturnAsync(r.Id, ct),
        RunAction.Approve => _s.ApproveAsync(r.Id, ct),
        RunAction.Reopen => _s.ReopenAsync(r.Id, ct),
        _ => _s.CloseAsync(r.Id, ct),
    };
    public Task<IReadOnlyList<UnitRow>> Handle(RunUnitsQuery r, CancellationToken ct) => _s.UnitsAsync(r.Id, ct);
    public Task<IReadOnlyList<UnitRow>> Handle(SaveRunUnitsCommand r, CancellationToken ct) => _s.SaveUnitsAsync(r.Id, r.Units, ct);
    public Task<PayslipDto> Handle(PayslipQuery r, CancellationToken ct) => _s.PayslipAsync(r.RunId, r.PayslipId, ct);
    public Task<FileResult> Handle(PayslipPdfQuery r, CancellationToken ct) => _s.PayslipPdfAsync(r.RunId, r.PayslipId, ct);
    public Task<FileResult> Handle(PaymentFileQuery r, CancellationToken ct) => _s.PaymentFileAsync(r.RunId, r.Currency, r.Method, ct);
    public Task<RunReport> Handle(RunReportQuery r, CancellationToken ct) => _s.ReportAsync(r.Id, ct);
    public Task<FileResult> Handle(RunSummaryCsvQuery r, CancellationToken ct) => _s.SummaryCsvAsync(r.Id, ct);
}
