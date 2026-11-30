using MediatR;
using Payroll.Domain.Entities;

namespace Payroll.Application.Features;

// ---- what the employee sees ------------------------------------------------------------------------------------
public sealed record MyPayslipItem(Guid Id, int Year, int Number, DateOnly PayDate, IReadOnlyList<MoneyTotal> Totals)
{
    public string? Reference { get; init; }
}
public sealed record MyOverview(string EmployeeNumber, string Name, string? Department, string? JobTitle, DateOnly HireDate, MyPayslipItem? LatestPayslip,
    IReadOnlyList<LeaveBalanceDto> Leave, IReadOnlyList<LoanDto> Loans, int PendingRequests, int TeamLeaveWaiting);
public sealed record MyOptions(IReadOnlyList<LeaveTypeOption> LeaveTypes, IReadOnlyList<LookupOption> Banks, IReadOnlyList<string> Currencies);
public sealed record LeaveTypeOption(Guid Id, string Name, bool IsPaid);
public sealed record LookupOption(Guid Id, string Name);
public sealed record MyLeaveRequest(Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, string? Note);
public sealed record MyLeave(IReadOnlyList<LeaveDto> Mine, IReadOnlyList<LeaveDto> Team);

/// <summary>Only the fields of the request's kind are read.</summary>
public sealed record RequestDetails(
    decimal? Amount = null, string? Currency = null, int? Months = null, string? Reason = null,
    DateOnly? Date = null, decimal? Hours = null,
    string? Phone = null, string? Email = null, string? Address = null,
    PaymentMethod? Method = null, Guid? BankId = null, string? BranchCode = null, string? AccountName = null, string? AccountNumber = null);

public sealed record NewRequest(RequestKind Kind, RequestDetails Details);
public sealed record RequestDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, RequestKind Kind, string Summary,
    IReadOnlyList<string[]> Lines, RequestDetails Details, RequestStatus Status, DateTime CreatedAt, string? DecidedBy, string? DecisionNote)
{
    public string? Number { get; init; }
}
/// <summary>A loan needs the agreed terms; overtime needs the draft run and the per-unit item the hours go to.</summary>
public sealed record DecideRequest(bool Approve, string? Note, decimal? TotalToRepay = null, decimal? Instalment = null, DateOnly? FirstDeduction = null,
    Guid? RunId = null, Guid? RecurringItemId = null);

public interface ISelfService
{
    Task<MyOverview> OverviewAsync(CancellationToken ct);
    Task<MyOptions> OptionsAsync(CancellationToken ct);
    Task<IReadOnlyList<MyPayslipItem>> PayslipsAsync(CancellationToken ct);
    Task<PayslipDto> PayslipAsync(Guid id, CancellationToken ct);
    Task<FileResult> PayslipPdfAsync(Guid id, CancellationToken ct);
    Task<FileResult> TaxStatementAsync(int year, CancellationToken ct);
    Task<MyLeave> LeaveAsync(CancellationToken ct);
    Task<MyLeave> ApplyLeaveAsync(MyLeaveRequest request, CancellationToken ct);
    Task<MyLeave> CancelLeaveAsync(Guid id, CancellationToken ct);
    Task<MyLeave> DecideTeamLeaveAsync(Guid id, bool approve, CancellationToken ct);
    Task<IReadOnlyList<RequestDto>> RequestsAsync(CancellationToken ct);
    Task<IReadOnlyList<RequestDto>> CreateRequestAsync(NewRequest request, CancellationToken ct);
    Task<IReadOnlyList<RequestDto>> CancelRequestAsync(Guid id, CancellationToken ct);
}

// ---- what HR does ----------------------------------------------------------------------------------------------
public sealed record AccessDto(bool HasAccess, string? Email, string? UserName, bool IsActive, Guid? ManagerId);
public sealed record GrantAccessRequest(string Email, string? UserName, string? TemporaryPassword);
public sealed record UnitItem(Guid Id, string Name);

public interface IRequestService
{
    Task<IReadOnlyList<RequestDto>> ListAsync(CancellationToken ct);
    Task<IReadOnlyList<UnitItem>> UnitItemsAsync(Guid requestId, CancellationToken ct);
    Task<RequestDto> DecideAsync(Guid id, DecideRequest request, CancellationToken ct);
    Task<AccessDto> AccessAsync(Guid employeeId, CancellationToken ct);
    Task<AccessDto> GrantAsync(Guid employeeId, GrantAccessRequest request, CancellationToken ct);
    Task<AccessDto> RevokeAsync(Guid employeeId, CancellationToken ct);
    Task<AccessDto> SetManagerAsync(Guid employeeId, Guid? managerId, CancellationToken ct);
}

// ---- handlers --------------------------------------------------------------------------------------------------
public record MyOverviewQuery : IRequest<MyOverview>;
public record MyOptionsQuery : IRequest<MyOptions>;
public record MyPayslipsQuery : IRequest<IReadOnlyList<MyPayslipItem>>;
public record MyPayslipQuery(Guid Id) : IRequest<PayslipDto>;
public record MyPayslipPdfQuery(Guid Id) : IRequest<FileResult>;
public record MyTaxStatementQuery(int Year) : IRequest<FileResult>;
public record MyLeaveQuery : IRequest<MyLeave>;
public record ApplyLeaveCommand(MyLeaveRequest Body) : IRequest<MyLeave>;
public record CancelMyLeaveCommand(Guid Id) : IRequest<MyLeave>;
public record DecideTeamLeaveCommand(Guid Id, bool Approve) : IRequest<MyLeave>;
public record MyRequestsQuery : IRequest<IReadOnlyList<RequestDto>>;
public record CreateRequestCommand(NewRequest Body) : IRequest<IReadOnlyList<RequestDto>>;
public record CancelRequestCommand(Guid Id) : IRequest<IReadOnlyList<RequestDto>>;

public sealed class SelfServiceHandlers :
    IRequestHandler<MyOverviewQuery, MyOverview>,
    IRequestHandler<MyOptionsQuery, MyOptions>,
    IRequestHandler<MyPayslipsQuery, IReadOnlyList<MyPayslipItem>>,
    IRequestHandler<MyPayslipQuery, PayslipDto>,
    IRequestHandler<MyPayslipPdfQuery, FileResult>,
    IRequestHandler<MyTaxStatementQuery, FileResult>,
    IRequestHandler<MyLeaveQuery, MyLeave>,
    IRequestHandler<ApplyLeaveCommand, MyLeave>,
    IRequestHandler<CancelMyLeaveCommand, MyLeave>,
    IRequestHandler<DecideTeamLeaveCommand, MyLeave>,
    IRequestHandler<MyRequestsQuery, IReadOnlyList<RequestDto>>,
    IRequestHandler<CreateRequestCommand, IReadOnlyList<RequestDto>>,
    IRequestHandler<CancelRequestCommand, IReadOnlyList<RequestDto>>
{
    private readonly ISelfService _s;
    public SelfServiceHandlers(ISelfService s) => _s = s;

    public Task<MyOverview> Handle(MyOverviewQuery r, CancellationToken ct) => _s.OverviewAsync(ct);
    public Task<MyOptions> Handle(MyOptionsQuery r, CancellationToken ct) => _s.OptionsAsync(ct);
    public Task<IReadOnlyList<MyPayslipItem>> Handle(MyPayslipsQuery r, CancellationToken ct) => _s.PayslipsAsync(ct);
    public Task<PayslipDto> Handle(MyPayslipQuery r, CancellationToken ct) => _s.PayslipAsync(r.Id, ct);
    public Task<FileResult> Handle(MyPayslipPdfQuery r, CancellationToken ct) => _s.PayslipPdfAsync(r.Id, ct);
    public Task<FileResult> Handle(MyTaxStatementQuery r, CancellationToken ct) => _s.TaxStatementAsync(r.Year, ct);
    public Task<MyLeave> Handle(MyLeaveQuery r, CancellationToken ct) => _s.LeaveAsync(ct);
    public Task<MyLeave> Handle(ApplyLeaveCommand r, CancellationToken ct) => _s.ApplyLeaveAsync(r.Body, ct);
    public Task<MyLeave> Handle(CancelMyLeaveCommand r, CancellationToken ct) => _s.CancelLeaveAsync(r.Id, ct);
    public Task<MyLeave> Handle(DecideTeamLeaveCommand r, CancellationToken ct) => _s.DecideTeamLeaveAsync(r.Id, r.Approve, ct);
    public Task<IReadOnlyList<RequestDto>> Handle(MyRequestsQuery r, CancellationToken ct) => _s.RequestsAsync(ct);
    public Task<IReadOnlyList<RequestDto>> Handle(CreateRequestCommand r, CancellationToken ct) => _s.CreateRequestAsync(r.Body, ct);
    public Task<IReadOnlyList<RequestDto>> Handle(CancelRequestCommand r, CancellationToken ct) => _s.CancelRequestAsync(r.Id, ct);
}

public record StaffRequestsQuery : IRequest<IReadOnlyList<RequestDto>>;
public record RequestUnitItemsQuery(Guid Id) : IRequest<IReadOnlyList<UnitItem>>;
public record DecideRequestCommand(Guid Id, DecideRequest Body) : IRequest<RequestDto>;
public record AccessQuery(Guid EmployeeId) : IRequest<AccessDto>;
public record GrantAccessCommand(Guid EmployeeId, GrantAccessRequest Body) : IRequest<AccessDto>;
public record RevokeAccessCommand(Guid EmployeeId) : IRequest<AccessDto>;
public record SetManagerCommand(Guid EmployeeId, Guid? ManagerId) : IRequest<AccessDto>;

public sealed class RequestHandlers :
    IRequestHandler<StaffRequestsQuery, IReadOnlyList<RequestDto>>,
    IRequestHandler<RequestUnitItemsQuery, IReadOnlyList<UnitItem>>,
    IRequestHandler<DecideRequestCommand, RequestDto>,
    IRequestHandler<AccessQuery, AccessDto>,
    IRequestHandler<GrantAccessCommand, AccessDto>,
    IRequestHandler<RevokeAccessCommand, AccessDto>,
    IRequestHandler<SetManagerCommand, AccessDto>
{
    private readonly IRequestService _s;
    public RequestHandlers(IRequestService s) => _s = s;

    public Task<IReadOnlyList<RequestDto>> Handle(StaffRequestsQuery r, CancellationToken ct) => _s.ListAsync(ct);
    public Task<IReadOnlyList<UnitItem>> Handle(RequestUnitItemsQuery r, CancellationToken ct) => _s.UnitItemsAsync(r.Id, ct);
    public Task<RequestDto> Handle(DecideRequestCommand r, CancellationToken ct) => _s.DecideAsync(r.Id, r.Body, ct);
    public Task<AccessDto> Handle(AccessQuery r, CancellationToken ct) => _s.AccessAsync(r.EmployeeId, ct);
    public Task<AccessDto> Handle(GrantAccessCommand r, CancellationToken ct) => _s.GrantAsync(r.EmployeeId, r.Body, ct);
    public Task<AccessDto> Handle(RevokeAccessCommand r, CancellationToken ct) => _s.RevokeAsync(r.EmployeeId, ct);
    public Task<AccessDto> Handle(SetManagerCommand r, CancellationToken ct) => _s.SetManagerAsync(r.EmployeeId, r.ManagerId, ct);
}
