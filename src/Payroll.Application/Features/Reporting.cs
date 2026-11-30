using MediatR;
using Payroll.Application.Engine;
using Payroll.Domain.Entities;

namespace Payroll.Application.Features;

public sealed record ReturnColumn(string Field, string Header);
/// <summary>Month is ignored for the annual return.</summary>
public sealed record ReturnQuery(ReturnKind Kind, int Year, int Month, string? Currency);
public sealed record ReturnRow(Guid EmployeeId, IReadOnlyList<string> Cells);
public sealed record ReturnDto(string Title, string? Currency, IReadOnlyList<string> Currencies, IReadOnlyList<ReturnColumn> Columns,
    IReadOnlyList<ReturnRow> Rows, IReadOnlyList<string> Totals, IReadOnlyList<string> Warnings);
/// <summary>Columns in use, and every field that can be chosen with its standard heading.</summary>
public sealed record LayoutDto(IReadOnlyList<ReturnColumn> Columns, IReadOnlyList<ReturnColumn> Available);

public sealed record LedgerCodeDto(string Code, string Name, string Type, string? DebitAccount, string? CreditAccount, bool NeedsDebit, bool NeedsCredit);
public sealed record SaveMappingRequest(string? DebitAccount, string? CreditAccount);

public interface IReturnService
{
    Task<ReturnDto> GetAsync(ReturnQuery query, CancellationToken ct);
    Task<FileResult> CsvAsync(ReturnQuery query, CancellationToken ct);
    Task<LayoutDto> LayoutAsync(ReturnKind kind, CancellationToken ct);
    /// <summary>An empty list restores the standard columns.</summary>
    Task<LayoutDto> SaveLayoutAsync(ReturnKind kind, IReadOnlyList<ReturnColumn> columns, CancellationToken ct);
    /// <summary>One employee's tax certificate for a year, or everyone's when no employee is named.</summary>
    Task<FileResult> CertificatesAsync(int year, Guid? employeeId, CancellationToken ct);
}

public interface ILedgerService
{
    Task<IReadOnlyList<LedgerCodeDto>> MappingsAsync(CancellationToken ct);
    Task<LedgerCodeDto> SaveMappingAsync(string code, SaveMappingRequest request, CancellationToken ct);
    Task<Journal> JournalAsync(Guid runId, CancellationToken ct);
    Task<FileResult> JournalCsvAsync(Guid runId, CancellationToken ct);
}

public record ReturnDataQuery(ReturnQuery Query) : IRequest<ReturnDto>;
public record ReturnCsvQuery(ReturnQuery Query) : IRequest<FileResult>;
public record ReturnLayoutQuery(ReturnKind Kind) : IRequest<LayoutDto>;
public record SaveReturnLayoutCommand(ReturnKind Kind, IReadOnlyList<ReturnColumn> Columns) : IRequest<LayoutDto>;
public record CertificatesQuery(int Year, Guid? EmployeeId) : IRequest<FileResult>;
public record LedgerMappingsQuery : IRequest<IReadOnlyList<LedgerCodeDto>>;
public record SaveLedgerMappingCommand(string Code, SaveMappingRequest Body) : IRequest<LedgerCodeDto>;
public record RunJournalQuery(Guid RunId) : IRequest<Journal>;
public record RunJournalCsvQuery(Guid RunId) : IRequest<FileResult>;

public sealed class ReportingHandlers :
    IRequestHandler<ReturnDataQuery, ReturnDto>,
    IRequestHandler<ReturnCsvQuery, FileResult>,
    IRequestHandler<ReturnLayoutQuery, LayoutDto>,
    IRequestHandler<SaveReturnLayoutCommand, LayoutDto>,
    IRequestHandler<CertificatesQuery, FileResult>,
    IRequestHandler<LedgerMappingsQuery, IReadOnlyList<LedgerCodeDto>>,
    IRequestHandler<SaveLedgerMappingCommand, LedgerCodeDto>,
    IRequestHandler<RunJournalQuery, Journal>,
    IRequestHandler<RunJournalCsvQuery, FileResult>
{
    private readonly IReturnService _returns;
    private readonly ILedgerService _ledger;
    public ReportingHandlers(IReturnService returns, ILedgerService ledger) { _returns = returns; _ledger = ledger; }

    public Task<ReturnDto> Handle(ReturnDataQuery r, CancellationToken ct) => _returns.GetAsync(r.Query, ct);
    public Task<FileResult> Handle(ReturnCsvQuery r, CancellationToken ct) => _returns.CsvAsync(r.Query, ct);
    public Task<LayoutDto> Handle(ReturnLayoutQuery r, CancellationToken ct) => _returns.LayoutAsync(r.Kind, ct);
    public Task<LayoutDto> Handle(SaveReturnLayoutCommand r, CancellationToken ct) => _returns.SaveLayoutAsync(r.Kind, r.Columns, ct);
    public Task<FileResult> Handle(CertificatesQuery r, CancellationToken ct) => _returns.CertificatesAsync(r.Year, r.EmployeeId, ct);
    public Task<IReadOnlyList<LedgerCodeDto>> Handle(LedgerMappingsQuery r, CancellationToken ct) => _ledger.MappingsAsync(ct);
    public Task<LedgerCodeDto> Handle(SaveLedgerMappingCommand r, CancellationToken ct) => _ledger.SaveMappingAsync(r.Code, r.Body, ct);
    public Task<Journal> Handle(RunJournalQuery r, CancellationToken ct) => _ledger.JournalAsync(r.RunId, ct);
    public Task<FileResult> Handle(RunJournalCsvQuery r, CancellationToken ct) => _ledger.JournalCsvAsync(r.RunId, ct);
}
