using MediatR;
using Payroll.Application.Abstractions;

namespace Payroll.Application.Features;

// ---- company setup ---------------------------------------------------------------------------------------------
public record GetSettingsQuery : IRequest<CompanySettingsDto>;
public record SaveSettingsCommand(CompanySettingsDto Body) : IRequest<CompanySettingsDto>;
public record ListLookupsQuery(LookupKind Kind) : IRequest<IReadOnlyList<LookupDto>>;
public record SaveLookupCommand(LookupKind Kind, Guid? Id, SaveLookupRequest Body) : IRequest<LookupDto>;
public record ListCurrenciesQuery : IRequest<IReadOnlyList<CurrencyDto>>;
public record SaveCurrencyCommand(Guid? Id, SaveCurrencyRequest Body) : IRequest<CurrencyDto>;
public record ListRatesQuery : IRequest<IReadOnlyList<ExchangeRateDto>>;
public record SaveRateCommand(SaveExchangeRateRequest Body) : IRequest<ExchangeRateDto>;
public record DeleteRateCommand(Guid Id) : IRequest<Unit>;
public record ListPayGroupsQuery : IRequest<IReadOnlyList<PayGroupDto>>;
public record SavePayGroupCommand(Guid? Id, SavePayGroupRequest Body) : IRequest<PayGroupDto>;
public record ListPeriodsQuery(Guid PayGroupId, int Year) : IRequest<IReadOnlyList<PayPeriodDto>>;
public record GeneratePeriodsCommand(Guid PayGroupId, int Year) : IRequest<IReadOnlyList<PayPeriodDto>>;
public record SetPayDateCommand(Guid PeriodId, DateOnly PayDate) : IRequest<PayPeriodDto>;

public sealed class SetupHandlers :
    IRequestHandler<GetSettingsQuery, CompanySettingsDto>,
    IRequestHandler<SaveSettingsCommand, CompanySettingsDto>,
    IRequestHandler<ListLookupsQuery, IReadOnlyList<LookupDto>>,
    IRequestHandler<SaveLookupCommand, LookupDto>,
    IRequestHandler<ListCurrenciesQuery, IReadOnlyList<CurrencyDto>>,
    IRequestHandler<SaveCurrencyCommand, CurrencyDto>,
    IRequestHandler<ListRatesQuery, IReadOnlyList<ExchangeRateDto>>,
    IRequestHandler<SaveRateCommand, ExchangeRateDto>,
    IRequestHandler<DeleteRateCommand, Unit>,
    IRequestHandler<ListPayGroupsQuery, IReadOnlyList<PayGroupDto>>,
    IRequestHandler<SavePayGroupCommand, PayGroupDto>,
    IRequestHandler<ListPeriodsQuery, IReadOnlyList<PayPeriodDto>>,
    IRequestHandler<GeneratePeriodsCommand, IReadOnlyList<PayPeriodDto>>,
    IRequestHandler<SetPayDateCommand, PayPeriodDto>
{
    private readonly ISetupService _s;
    public SetupHandlers(ISetupService s) => _s = s;

    public Task<CompanySettingsDto> Handle(GetSettingsQuery r, CancellationToken ct) => _s.GetSettingsAsync(ct);
    public Task<CompanySettingsDto> Handle(SaveSettingsCommand r, CancellationToken ct) => _s.SaveSettingsAsync(r.Body, ct);
    public Task<IReadOnlyList<LookupDto>> Handle(ListLookupsQuery r, CancellationToken ct) => _s.ListLookupsAsync(r.Kind, ct);
    public Task<LookupDto> Handle(SaveLookupCommand r, CancellationToken ct) => _s.SaveLookupAsync(r.Kind, r.Id, r.Body, ct);
    public Task<IReadOnlyList<CurrencyDto>> Handle(ListCurrenciesQuery r, CancellationToken ct) => _s.ListCurrenciesAsync(ct);
    public Task<CurrencyDto> Handle(SaveCurrencyCommand r, CancellationToken ct) => _s.SaveCurrencyAsync(r.Id, r.Body, ct);
    public Task<IReadOnlyList<ExchangeRateDto>> Handle(ListRatesQuery r, CancellationToken ct) => _s.ListRatesAsync(ct);
    public Task<ExchangeRateDto> Handle(SaveRateCommand r, CancellationToken ct) => _s.SaveRateAsync(r.Body, ct);
    public async Task<Unit> Handle(DeleteRateCommand r, CancellationToken ct) { await _s.DeleteRateAsync(r.Id, ct); return Unit.Value; }
    public Task<IReadOnlyList<PayGroupDto>> Handle(ListPayGroupsQuery r, CancellationToken ct) => _s.ListPayGroupsAsync(ct);
    public Task<PayGroupDto> Handle(SavePayGroupCommand r, CancellationToken ct) => _s.SavePayGroupAsync(r.Id, r.Body, ct);
    public Task<IReadOnlyList<PayPeriodDto>> Handle(ListPeriodsQuery r, CancellationToken ct) => _s.ListPeriodsAsync(r.PayGroupId, r.Year, ct);
    public Task<IReadOnlyList<PayPeriodDto>> Handle(GeneratePeriodsCommand r, CancellationToken ct) => _s.GeneratePeriodsAsync(r.PayGroupId, r.Year, ct);
    public Task<PayPeriodDto> Handle(SetPayDateCommand r, CancellationToken ct) => _s.SetPayDateAsync(r.PeriodId, r.PayDate, ct);
}

// ---- transaction codes -----------------------------------------------------------------------------------------
public record ListTransactionCodesQuery : IRequest<IReadOnlyList<TransactionCodeDto>>;
public record SaveTransactionCodeCommand(Guid? Id, SaveTransactionCodeRequest Body) : IRequest<TransactionCodeDto>;

public sealed class TransactionCodeHandlers :
    IRequestHandler<ListTransactionCodesQuery, IReadOnlyList<TransactionCodeDto>>,
    IRequestHandler<SaveTransactionCodeCommand, TransactionCodeDto>
{
    private readonly ITransactionCodeService _s;
    public TransactionCodeHandlers(ITransactionCodeService s) => _s = s;

    public Task<IReadOnlyList<TransactionCodeDto>> Handle(ListTransactionCodesQuery r, CancellationToken ct) => _s.ListAsync(ct);
    public Task<TransactionCodeDto> Handle(SaveTransactionCodeCommand r, CancellationToken ct) => _s.SaveAsync(r.Id, r.Body, ct);
}

// ---- employees -------------------------------------------------------------------------------------------------
public record ListEmployeesQuery(EmployeeFilter Filter) : IRequest<PagedResult<EmployeeListItem>>;
public record EmployeeOptionsQuery : IRequest<EmployeeOptions>;
public record GetEmployeeQuery(Guid Id) : IRequest<EmployeeDto>;
public record CreateEmployeeCommand(EmployeeData Body) : IRequest<EmployeeDto>;
public record UpdateEmployeeCommand(Guid Id, EmployeeData Body) : IRequest<EmployeeDto>;
public record GetBankAccountsQuery(Guid EmployeeId) : IRequest<IReadOnlyList<BankAccountDto>>;
public record SaveBankAccountsCommand(Guid EmployeeId, IReadOnlyList<BankAccountDto> Body) : IRequest<IReadOnlyList<BankAccountDto>>;
public record GetDependantsQuery(Guid EmployeeId) : IRequest<IReadOnlyList<DependantDto>>;
public record SaveDependantsCommand(Guid EmployeeId, IReadOnlyList<DependantDto> Body) : IRequest<IReadOnlyList<DependantDto>>;
public record GetRecurringItemsQuery(Guid EmployeeId) : IRequest<IReadOnlyList<RecurringItemDto>>;
public record SaveRecurringItemCommand(Guid EmployeeId, Guid? ItemId, SaveRecurringItemRequest Body) : IRequest<IReadOnlyList<RecurringItemDto>>;
public record DeleteRecurringItemCommand(Guid EmployeeId, Guid ItemId) : IRequest<IReadOnlyList<RecurringItemDto>>;
public record EmployeeHistoryQuery(Guid EmployeeId) : IRequest<IReadOnlyList<EmployeeChangeDto>>;
public record ImportTemplateQuery : IRequest<byte[]>;
public record ImportEmployeesCommand(Stream File, bool CheckOnly, bool CreateMissingLookups) : IRequest<ImportResult>;

public sealed class EmployeeHandlers :
    IRequestHandler<ListEmployeesQuery, PagedResult<EmployeeListItem>>,
    IRequestHandler<EmployeeOptionsQuery, EmployeeOptions>,
    IRequestHandler<GetEmployeeQuery, EmployeeDto>,
    IRequestHandler<CreateEmployeeCommand, EmployeeDto>,
    IRequestHandler<UpdateEmployeeCommand, EmployeeDto>,
    IRequestHandler<GetBankAccountsQuery, IReadOnlyList<BankAccountDto>>,
    IRequestHandler<SaveBankAccountsCommand, IReadOnlyList<BankAccountDto>>,
    IRequestHandler<GetDependantsQuery, IReadOnlyList<DependantDto>>,
    IRequestHandler<SaveDependantsCommand, IReadOnlyList<DependantDto>>,
    IRequestHandler<GetRecurringItemsQuery, IReadOnlyList<RecurringItemDto>>,
    IRequestHandler<SaveRecurringItemCommand, IReadOnlyList<RecurringItemDto>>,
    IRequestHandler<DeleteRecurringItemCommand, IReadOnlyList<RecurringItemDto>>,
    IRequestHandler<EmployeeHistoryQuery, IReadOnlyList<EmployeeChangeDto>>
{
    private readonly IEmployeeService _s;
    public EmployeeHandlers(IEmployeeService s) => _s = s;

    public Task<PagedResult<EmployeeListItem>> Handle(ListEmployeesQuery r, CancellationToken ct) => _s.ListAsync(r.Filter, ct);
    public Task<EmployeeOptions> Handle(EmployeeOptionsQuery r, CancellationToken ct) => _s.OptionsAsync(ct);
    public Task<EmployeeDto> Handle(GetEmployeeQuery r, CancellationToken ct) => _s.GetAsync(r.Id, ct);
    public Task<EmployeeDto> Handle(CreateEmployeeCommand r, CancellationToken ct) => _s.CreateAsync(r.Body, ct);
    public Task<EmployeeDto> Handle(UpdateEmployeeCommand r, CancellationToken ct) => _s.UpdateAsync(r.Id, r.Body, ct);
    public Task<IReadOnlyList<BankAccountDto>> Handle(GetBankAccountsQuery r, CancellationToken ct) => _s.GetBankAccountsAsync(r.EmployeeId, ct);
    public Task<IReadOnlyList<BankAccountDto>> Handle(SaveBankAccountsCommand r, CancellationToken ct) => _s.SaveBankAccountsAsync(r.EmployeeId, r.Body, ct);
    public Task<IReadOnlyList<DependantDto>> Handle(GetDependantsQuery r, CancellationToken ct) => _s.GetDependantsAsync(r.EmployeeId, ct);
    public Task<IReadOnlyList<DependantDto>> Handle(SaveDependantsCommand r, CancellationToken ct) => _s.SaveDependantsAsync(r.EmployeeId, r.Body, ct);
    public Task<IReadOnlyList<RecurringItemDto>> Handle(GetRecurringItemsQuery r, CancellationToken ct) => _s.GetItemsAsync(r.EmployeeId, ct);
    public Task<IReadOnlyList<RecurringItemDto>> Handle(SaveRecurringItemCommand r, CancellationToken ct) => _s.SaveItemAsync(r.EmployeeId, r.ItemId, r.Body, ct);
    public Task<IReadOnlyList<RecurringItemDto>> Handle(DeleteRecurringItemCommand r, CancellationToken ct) => _s.DeleteItemAsync(r.EmployeeId, r.ItemId, ct);
    public Task<IReadOnlyList<EmployeeChangeDto>> Handle(EmployeeHistoryQuery r, CancellationToken ct) => _s.HistoryAsync(r.EmployeeId, ct);
}

public sealed class ImportHandlers :
    IRequestHandler<ImportTemplateQuery, byte[]>,
    IRequestHandler<ImportEmployeesCommand, ImportResult>
{
    private readonly IEmployeeImportService _s;
    public ImportHandlers(IEmployeeImportService s) => _s = s;

    public Task<byte[]> Handle(ImportTemplateQuery r, CancellationToken ct) => _s.TemplateAsync(ct);
    public Task<ImportResult> Handle(ImportEmployeesCommand r, CancellationToken ct) => _s.ImportAsync(r.File, r.CheckOnly, r.CreateMissingLookups, ct);
}
