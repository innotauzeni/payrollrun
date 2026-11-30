using MediatR;
using Payroll.Application.Abstractions;

namespace Payroll.Application.Features;

// ---- figures brought forward -------------------------------------------------------------------------------------
public sealed record OpeningDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, int Year, int ThroughMonth, string Currency,
    decimal Gross, decimal Benefits, decimal Taxable, decimal NssaEmployee, decimal Paye, decimal AidsLevy, decimal BonusExempt, decimal PensionDeducted);
public sealed record SaveOpeningRequest(Guid EmployeeId, int Year, int ThroughMonth, string Currency, decimal Gross, decimal Benefits, decimal Taxable,
    decimal NssaEmployee, decimal Paye, decimal AidsLevy, decimal BonusExempt, decimal PensionDeducted);
public sealed record OpeningImportResult(bool Imported, int PayRows, int LeaveBalances, int Loans, IReadOnlyList<ImportError> Errors);

public interface IMigrationService
{
    Task<IReadOnlyList<OpeningDto>> ListAsync(int year, CancellationToken ct);
    Task<OpeningDto> SaveAsync(Guid? id, SaveOpeningRequest request, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
    Task<byte[]> TemplateAsync(CancellationToken ct);
    Task<OpeningImportResult> ImportAsync(Stream file, bool checkOnly, CancellationToken ct);
}

// ---- plans, subscriptions and sign-up ----------------------------------------------------------------------------
public sealed record PlanDto(Guid Id, string Name, string? Description, string Currency, decimal MonthlyFee, decimal FeePerEmployee, int? MaxEmployees,
    bool IsPublic, bool IsActive, int Companies);
public sealed record SavePlanRequest(string Name, string? Description, string Currency, decimal MonthlyFee, decimal FeePerEmployee, int? MaxEmployees,
    bool IsPublic, bool IsActive);
public sealed record PlatformSettingsDto(bool SignUpEnabled, int TrialDays, int GraceDays);
public sealed record InvoiceDto(Guid Id, Guid ClientId, string CompanyName, string Number, string PlanName, DateOnly PeriodStart, DateOnly PeriodEnd,
    int Employees, string Currency, decimal Amount, string Status, DateTime CreatedAt, DateTime? PaidAt, string? PaymentMethod, string? PaymentReference, bool PaymentStarted);
/// <summary>State is None, Free, Trial, Active, Grace or Lapsed.</summary>
public sealed record SubscriptionDto(Guid ClientId, string CompanyName, Guid? PlanId, string? PlanName, string State, DateOnly? TrialEndsOn, DateOnly? PaidThrough,
    DateOnly? CoveredUntil, int Employees, int? MaxEmployees, string? Currency, decimal MonthlyCharge);
public sealed record BillingDto(SubscriptionDto Subscription, IReadOnlyList<InvoiceDto> Invoices, bool OnlinePayment);
public sealed record SaveSubscriptionRequest(Guid? PlanId, DateOnly? TrialEndsOn, DateOnly? PaidThrough);
public sealed record MarkPaidRequest(string Method, string? Reference);
public sealed record PaymentStart(string? RedirectUrl, InvoiceDto Invoice);

public sealed record PublicPlan(Guid Id, string Name, string? Description, string Currency, decimal MonthlyFee, decimal FeePerEmployee, int? MaxEmployees);
public sealed record SignUpOptions(bool Enabled, int TrialDays, IReadOnlyList<PublicPlan> Plans);
public sealed record SignUpRequest(string CompanyName, string Name, string Surname, string Email, string? Phone, string Password, Guid PlanId);

public interface IBillingService
{
    // operator
    Task<IReadOnlyList<PlanDto>> PlansAsync(CancellationToken ct);
    Task<PlanDto> SavePlanAsync(Guid? id, SavePlanRequest request, CancellationToken ct);
    Task DeletePlanAsync(Guid id, CancellationToken ct);
    Task<PlatformSettingsDto> SettingsAsync(CancellationToken ct);
    Task<PlatformSettingsDto> SaveSettingsAsync(PlatformSettingsDto request, CancellationToken ct);
    Task<IReadOnlyList<SubscriptionDto>> SubscriptionsAsync(CancellationToken ct);
    Task<SubscriptionDto> SaveSubscriptionAsync(Guid clientId, SaveSubscriptionRequest request, CancellationToken ct);
    Task<IReadOnlyList<InvoiceDto>> InvoicesAsync(CancellationToken ct);
    Task<InvoiceDto> MarkPaidAsync(Guid id, MarkPaidRequest request, CancellationToken ct);
    Task<InvoiceDto> VoidAsync(Guid id, CancellationToken ct);
    // the company
    Task<BillingDto> MineAsync(CancellationToken ct);
    Task<InvoiceDto> RaiseAsync(CancellationToken ct);
    Task<PaymentStart> PayAsync(Guid id, CancellationToken ct);
    Task<InvoiceDto> CheckAsync(Guid id, CancellationToken ct);
    // anyone
    Task<bool> GatewayResultAsync(IReadOnlyList<KeyValuePair<string, string>> fields, CancellationToken ct);
    Task<SignUpOptions> SignUpOptionsAsync(CancellationToken ct);
    Task SignUpAsync(SignUpRequest request, CancellationToken ct);
}

/// <summary>What a company's plan allows.</summary>
public interface IPlanGate
{
    Task EnsureCanStartPayrollAsync(Guid company, CancellationToken ct);
    Task EnsureRoomForAsync(Guid company, int adding, CancellationToken ct);
}

// ---- online payment ------------------------------------------------------------------------------------------------
public sealed record GatewayStart(bool Ok, string? RedirectUrl, string? PollUrl, string? Error);
public sealed record GatewayStatus(string Status, string? Reference, string? GatewayReference, decimal Amount)
{
    public bool IsPaid => Status.Equals("Paid", StringComparison.OrdinalIgnoreCase) || Status.Equals("Awaiting Delivery", StringComparison.OrdinalIgnoreCase)
        || Status.Equals("Delivered", StringComparison.OrdinalIgnoreCase);
}

public interface IPaymentGateway
{
    bool IsConfigured { get; }
    Task<GatewayStart> StartAsync(string reference, decimal amount, string email, string description, CancellationToken ct);
    Task<GatewayStatus?> PollAsync(string pollUrl, CancellationToken ct);
    /// <summary>A message posted to us; null when its signature is wrong.</summary>
    GatewayStatus? Read(IReadOnlyList<KeyValuePair<string, string>> fields);
}

// ---- working in several companies --------------------------------------------------------------------------------
public sealed record CompanyChoice(Guid Id, string Name);

public interface ICompanyAccessService
{
    Task<IReadOnlyList<Guid>> GetAsync(string userId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> SetAsync(string userId, IReadOnlyList<Guid> companies, CancellationToken ct);
}

// ---- handlers --------------------------------------------------------------------------------------------------
public record OpeningListQuery(int Year) : IRequest<IReadOnlyList<OpeningDto>>;
public record SaveOpeningCommand(Guid? Id, SaveOpeningRequest Body) : IRequest<OpeningDto>;
public record DeleteOpeningCommand(Guid Id) : IRequest;
public record OpeningTemplateQuery : IRequest<byte[]>;
public record ImportOpeningCommand(Stream File, bool CheckOnly) : IRequest<OpeningImportResult>;

public sealed class MigrationHandlers :
    IRequestHandler<OpeningListQuery, IReadOnlyList<OpeningDto>>,
    IRequestHandler<SaveOpeningCommand, OpeningDto>,
    IRequestHandler<DeleteOpeningCommand>,
    IRequestHandler<OpeningTemplateQuery, byte[]>,
    IRequestHandler<ImportOpeningCommand, OpeningImportResult>
{
    private readonly IMigrationService _s;
    public MigrationHandlers(IMigrationService s) => _s = s;

    public Task<IReadOnlyList<OpeningDto>> Handle(OpeningListQuery r, CancellationToken ct) => _s.ListAsync(r.Year, ct);
    public Task<OpeningDto> Handle(SaveOpeningCommand r, CancellationToken ct) => _s.SaveAsync(r.Id, r.Body, ct);
    public Task Handle(DeleteOpeningCommand r, CancellationToken ct) => _s.DeleteAsync(r.Id, ct);
    public Task<byte[]> Handle(OpeningTemplateQuery r, CancellationToken ct) => _s.TemplateAsync(ct);
    public Task<OpeningImportResult> Handle(ImportOpeningCommand r, CancellationToken ct) => _s.ImportAsync(r.File, r.CheckOnly, ct);
}

public record PlansQuery : IRequest<IReadOnlyList<PlanDto>>;
public record SavePlanCommand(Guid? Id, SavePlanRequest Body) : IRequest<PlanDto>;
public record DeletePlanCommand(Guid Id) : IRequest;
public record PlatformSettingsQuery : IRequest<PlatformSettingsDto>;
public record SavePlatformSettingsCommand(PlatformSettingsDto Body) : IRequest<PlatformSettingsDto>;
public record SubscriptionsQuery : IRequest<IReadOnlyList<SubscriptionDto>>;
public record SaveSubscriptionCommand(Guid ClientId, SaveSubscriptionRequest Body) : IRequest<SubscriptionDto>;
public record InvoicesQuery : IRequest<IReadOnlyList<InvoiceDto>>;
public record MarkPaidCommand(Guid Id, MarkPaidRequest Body) : IRequest<InvoiceDto>;
public record VoidInvoiceCommand(Guid Id) : IRequest<InvoiceDto>;
public record MyBillingQuery : IRequest<BillingDto>;
public record RaiseInvoiceCommand : IRequest<InvoiceDto>;
public record PayInvoiceCommand(Guid Id) : IRequest<PaymentStart>;
public record CheckInvoiceCommand(Guid Id) : IRequest<InvoiceDto>;
public record GatewayResultCommand(IReadOnlyList<KeyValuePair<string, string>> Fields) : IRequest<bool>;
public record SignUpOptionsQuery : IRequest<SignUpOptions>;
public record SignUpCommand(SignUpRequest Body) : IRequest;
public record CompanyAccessQuery(string UserId) : IRequest<IReadOnlyList<Guid>>;
public record SetCompanyAccessCommand(string UserId, IReadOnlyList<Guid> Companies) : IRequest<IReadOnlyList<Guid>>;

public sealed class BillingHandlers :
    IRequestHandler<PlansQuery, IReadOnlyList<PlanDto>>,
    IRequestHandler<SavePlanCommand, PlanDto>,
    IRequestHandler<DeletePlanCommand>,
    IRequestHandler<PlatformSettingsQuery, PlatformSettingsDto>,
    IRequestHandler<SavePlatformSettingsCommand, PlatformSettingsDto>,
    IRequestHandler<SubscriptionsQuery, IReadOnlyList<SubscriptionDto>>,
    IRequestHandler<SaveSubscriptionCommand, SubscriptionDto>,
    IRequestHandler<InvoicesQuery, IReadOnlyList<InvoiceDto>>,
    IRequestHandler<MarkPaidCommand, InvoiceDto>,
    IRequestHandler<VoidInvoiceCommand, InvoiceDto>,
    IRequestHandler<MyBillingQuery, BillingDto>,
    IRequestHandler<RaiseInvoiceCommand, InvoiceDto>,
    IRequestHandler<PayInvoiceCommand, PaymentStart>,
    IRequestHandler<CheckInvoiceCommand, InvoiceDto>,
    IRequestHandler<GatewayResultCommand, bool>,
    IRequestHandler<SignUpOptionsQuery, SignUpOptions>,
    IRequestHandler<SignUpCommand>,
    IRequestHandler<CompanyAccessQuery, IReadOnlyList<Guid>>,
    IRequestHandler<SetCompanyAccessCommand, IReadOnlyList<Guid>>
{
    private readonly IBillingService _s;
    private readonly ICompanyAccessService _access;
    public BillingHandlers(IBillingService s, ICompanyAccessService access) { _s = s; _access = access; }

    public Task<IReadOnlyList<PlanDto>> Handle(PlansQuery r, CancellationToken ct) => _s.PlansAsync(ct);
    public Task<PlanDto> Handle(SavePlanCommand r, CancellationToken ct) => _s.SavePlanAsync(r.Id, r.Body, ct);
    public Task Handle(DeletePlanCommand r, CancellationToken ct) => _s.DeletePlanAsync(r.Id, ct);
    public Task<PlatformSettingsDto> Handle(PlatformSettingsQuery r, CancellationToken ct) => _s.SettingsAsync(ct);
    public Task<PlatformSettingsDto> Handle(SavePlatformSettingsCommand r, CancellationToken ct) => _s.SaveSettingsAsync(r.Body, ct);
    public Task<IReadOnlyList<SubscriptionDto>> Handle(SubscriptionsQuery r, CancellationToken ct) => _s.SubscriptionsAsync(ct);
    public Task<SubscriptionDto> Handle(SaveSubscriptionCommand r, CancellationToken ct) => _s.SaveSubscriptionAsync(r.ClientId, r.Body, ct);
    public Task<IReadOnlyList<InvoiceDto>> Handle(InvoicesQuery r, CancellationToken ct) => _s.InvoicesAsync(ct);
    public Task<InvoiceDto> Handle(MarkPaidCommand r, CancellationToken ct) => _s.MarkPaidAsync(r.Id, r.Body, ct);
    public Task<InvoiceDto> Handle(VoidInvoiceCommand r, CancellationToken ct) => _s.VoidAsync(r.Id, ct);
    public Task<BillingDto> Handle(MyBillingQuery r, CancellationToken ct) => _s.MineAsync(ct);
    public Task<InvoiceDto> Handle(RaiseInvoiceCommand r, CancellationToken ct) => _s.RaiseAsync(ct);
    public Task<PaymentStart> Handle(PayInvoiceCommand r, CancellationToken ct) => _s.PayAsync(r.Id, ct);
    public Task<InvoiceDto> Handle(CheckInvoiceCommand r, CancellationToken ct) => _s.CheckAsync(r.Id, ct);
    public Task<bool> Handle(GatewayResultCommand r, CancellationToken ct) => _s.GatewayResultAsync(r.Fields, ct);
    public Task<SignUpOptions> Handle(SignUpOptionsQuery r, CancellationToken ct) => _s.SignUpOptionsAsync(ct);
    public Task Handle(SignUpCommand r, CancellationToken ct) => _s.SignUpAsync(r.Body, ct);
    public Task<IReadOnlyList<Guid>> Handle(CompanyAccessQuery r, CancellationToken ct) => _access.GetAsync(r.UserId, ct);
    public Task<IReadOnlyList<Guid>> Handle(SetCompanyAccessCommand r, CancellationToken ct) => _access.SetAsync(r.UserId, r.Companies, ct);
}
