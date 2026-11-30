using MediatR;
using Payroll.Domain.Entities;

namespace Payroll.Application.Features;

public sealed record PickerEmployee(Guid Id, string EmployeeNumber, string Name, Guid PayGroupId, bool Current);

// ---- loans -----------------------------------------------------------------------------------------------------
public sealed record LoanDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, string Name, string Currency, decimal Principal,
    decimal TotalToRepay, decimal Instalment, DateOnly IssuedOn, DateOnly FirstDeduction, LoanStatus Status, bool DeductInFull, decimal Repaid, decimal Balance)
{
    public string? Number { get; init; }
}
public sealed record SaveLoanRequest(Guid EmployeeId, string Name, string Currency, decimal Principal, decimal TotalToRepay, decimal Instalment,
    DateOnly IssuedOn, DateOnly FirstDeduction, LoanStatus Status);
public sealed record LoanEntryDto(DateOnly Date, string Description, decimal Amount, decimal Balance);
public sealed record LoanPaymentRequest(DateOnly PaidOn, decimal Amount, string? Note);

public interface ILoanService
{
    Task<IReadOnlyList<LoanDto>> ListAsync(CancellationToken ct);
    Task<LoanDto> SaveAsync(Guid? id, SaveLoanRequest request, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<LoanEntryDto>> StatementAsync(Guid id, CancellationToken ct);
    Task<LoanDto> PayAsync(Guid id, LoanPaymentRequest request, CancellationToken ct);
}

// ---- leave -----------------------------------------------------------------------------------------------------
public sealed record LeaveTypeDto(Guid Id, string Code, string Name, decimal DaysPerYear, bool IsPaid, bool AllowNegative, DateOnly? AccrueFrom, bool IsActive);
public sealed record SaveLeaveTypeRequest(string Code, string Name, decimal DaysPerYear, bool IsPaid, bool AllowNegative, DateOnly? AccrueFrom, bool IsActive);
public sealed record HolidayDto(Guid Id, DateOnly Date, string Name);
public sealed record SaveHolidayRequest(DateOnly Date, string Name);
public sealed record LeaveDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid LeaveTypeId, string LeaveType, bool IsPaid,
    DateOnly StartDate, DateOnly EndDate, decimal Days, LeaveStatus Status, string? Note, string? RecordedBy, string? DecidedBy)
{
    public string? Number { get; init; }
}
public sealed record SaveLeaveRequest(Guid EmployeeId, Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, string? Note);
public sealed record LeaveBalanceDto(Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid LeaveTypeId, string LeaveType,
    decimal Earned, decimal Adjusted, decimal Taken, decimal Pending, decimal Balance);
public sealed record SaveAdjustmentRequest(Guid EmployeeId, Guid LeaveTypeId, DateOnly Date, decimal Days, string Reason);

public interface ILeaveService
{
    Task<IReadOnlyList<LeaveTypeDto>> TypesAsync(CancellationToken ct);
    Task<LeaveTypeDto> SaveTypeAsync(Guid? id, SaveLeaveTypeRequest request, CancellationToken ct);
    Task DeleteTypeAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<HolidayDto>> HolidaysAsync(CancellationToken ct);
    Task<HolidayDto> SaveHolidayAsync(Guid? id, SaveHolidayRequest request, CancellationToken ct);
    Task DeleteHolidayAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<LeaveDto>> ListAsync(CancellationToken ct);
    Task<LeaveDto> SaveAsync(Guid? id, SaveLeaveRequest request, CancellationToken ct);
    Task<LeaveDto> DecideAsync(Guid id, LeaveStatus status, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<LeaveBalanceDto>> BalancesAsync(DateOnly asAt, Guid? employeeId, CancellationToken ct);
    Task AdjustAsync(SaveAdjustmentRequest request, CancellationToken ct);
}

// ---- one-off pay, increases, ending employment, gross-up -------------------------------------------------------
public sealed record AdjustmentDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid TransactionCodeId, string Code, string CodeName,
    CodeType Type, string Currency, decimal Amount, string? Note);
public sealed record SaveRunAdjustmentRequest(Guid EmployeeId, Guid TransactionCodeId, string Currency, decimal Amount, string? Note);

public enum IncreaseMode { Percent, NewAmount }
/// <summary>For one employee, or everyone current in a pay group. RunId adds the backpay to that draft run.</summary>
public sealed record IncreaseRequest(Guid? EmployeeId, Guid? PayGroupId, string Currency, IncreaseMode Mode, decimal Value, DateOnly EffectiveDate, Guid? RunId);
public sealed record IncreaseRow(Guid EmployeeId, string EmployeeNumber, string EmployeeName, decimal? OldAmount, decimal? NewAmount, decimal Backpay, string? Skipped);

public sealed record FinalPayLeave(Guid LeaveTypeId, string LeaveType, decimal Days);
public sealed record FinalPayAmount(string Currency, decimal Basic, decimal DailyRate);
public sealed record FinalPayLoan(string Name, string Currency, decimal Balance);
public sealed record FinalPayDto(int WorkingDaysInMonth, IReadOnlyList<FinalPayLeave> Leave, IReadOnlyList<FinalPayAmount> Basic, IReadOnlyList<FinalPayLoan> Loans);
/// <summary>LeaveTypeId with EncashDays pays those days out in RunId; SettleLoans takes loan balances from the next pay.</summary>
public sealed record EndEmploymentRequest(DateOnly Date, string Reason, Guid? RunId, Guid? LeaveTypeId, decimal EncashDays, bool SettleLoans);

public sealed record GrossUpRequest(Guid PayPeriodId, string Currency, decimal TargetNet);
public sealed record GrossUpDto(decimal Basic, decimal Net);

public interface IPayChangeService
{
    Task<IReadOnlyList<PickerEmployee>> EmployeesAsync(CancellationToken ct);
    Task<IReadOnlyList<AdjustmentDto>> AdjustmentsAsync(Guid runId, CancellationToken ct);
    Task<IReadOnlyList<AdjustmentDto>> AddAdjustmentAsync(Guid runId, SaveRunAdjustmentRequest request, CancellationToken ct);
    Task<IReadOnlyList<AdjustmentDto>> RemoveAdjustmentAsync(Guid runId, Guid id, CancellationToken ct);
    Task<IReadOnlyList<IncreaseRow>> IncreaseAsync(IncreaseRequest request, bool apply, CancellationToken ct);
    Task<FinalPayDto> FinalPayAsync(Guid employeeId, DateOnly date, CancellationToken ct);
    Task EndEmploymentAsync(Guid employeeId, EndEmploymentRequest request, CancellationToken ct);
    Task<GrossUpDto> GrossUpAsync(Guid employeeId, GrossUpRequest request, CancellationToken ct);
}

// ---- handlers --------------------------------------------------------------------------------------------------
public record LoansQuery : IRequest<IReadOnlyList<LoanDto>>;
public record SaveLoanCommand(Guid? Id, SaveLoanRequest Body) : IRequest<LoanDto>;
public record DeleteLoanCommand(Guid Id) : IRequest<Unit>;
public record LoanStatementQuery(Guid Id) : IRequest<IReadOnlyList<LoanEntryDto>>;
public record PayLoanCommand(Guid Id, LoanPaymentRequest Body) : IRequest<LoanDto>;

public sealed class LoanHandlers :
    IRequestHandler<LoansQuery, IReadOnlyList<LoanDto>>,
    IRequestHandler<SaveLoanCommand, LoanDto>,
    IRequestHandler<DeleteLoanCommand, Unit>,
    IRequestHandler<LoanStatementQuery, IReadOnlyList<LoanEntryDto>>,
    IRequestHandler<PayLoanCommand, LoanDto>
{
    private readonly ILoanService _s;
    public LoanHandlers(ILoanService s) => _s = s;

    public Task<IReadOnlyList<LoanDto>> Handle(LoansQuery r, CancellationToken ct) => _s.ListAsync(ct);
    public Task<LoanDto> Handle(SaveLoanCommand r, CancellationToken ct) => _s.SaveAsync(r.Id, r.Body, ct);
    public async Task<Unit> Handle(DeleteLoanCommand r, CancellationToken ct) { await _s.DeleteAsync(r.Id, ct); return Unit.Value; }
    public Task<IReadOnlyList<LoanEntryDto>> Handle(LoanStatementQuery r, CancellationToken ct) => _s.StatementAsync(r.Id, ct);
    public Task<LoanDto> Handle(PayLoanCommand r, CancellationToken ct) => _s.PayAsync(r.Id, r.Body, ct);
}

public record LeaveTypesQuery : IRequest<IReadOnlyList<LeaveTypeDto>>;
public record SaveLeaveTypeCommand(Guid? Id, SaveLeaveTypeRequest Body) : IRequest<LeaveTypeDto>;
public record DeleteLeaveTypeCommand(Guid Id) : IRequest<Unit>;
public record HolidaysQuery : IRequest<IReadOnlyList<HolidayDto>>;
public record SaveHolidayCommand(Guid? Id, SaveHolidayRequest Body) : IRequest<HolidayDto>;
public record DeleteHolidayCommand(Guid Id) : IRequest<Unit>;
public record LeaveListQuery : IRequest<IReadOnlyList<LeaveDto>>;
public record SaveLeaveCommand(Guid? Id, SaveLeaveRequest Body) : IRequest<LeaveDto>;
public record DecideLeaveCommand(Guid Id, LeaveStatus Status) : IRequest<LeaveDto>;
public record DeleteLeaveCommand(Guid Id) : IRequest<Unit>;
public record LeaveBalancesQuery(DateOnly AsAt, Guid? EmployeeId) : IRequest<IReadOnlyList<LeaveBalanceDto>>;
public record AdjustLeaveCommand(SaveAdjustmentRequest Body) : IRequest<Unit>;

public sealed class LeaveHandlers :
    IRequestHandler<LeaveTypesQuery, IReadOnlyList<LeaveTypeDto>>,
    IRequestHandler<SaveLeaveTypeCommand, LeaveTypeDto>,
    IRequestHandler<DeleteLeaveTypeCommand, Unit>,
    IRequestHandler<HolidaysQuery, IReadOnlyList<HolidayDto>>,
    IRequestHandler<SaveHolidayCommand, HolidayDto>,
    IRequestHandler<DeleteHolidayCommand, Unit>,
    IRequestHandler<LeaveListQuery, IReadOnlyList<LeaveDto>>,
    IRequestHandler<SaveLeaveCommand, LeaveDto>,
    IRequestHandler<DecideLeaveCommand, LeaveDto>,
    IRequestHandler<DeleteLeaveCommand, Unit>,
    IRequestHandler<LeaveBalancesQuery, IReadOnlyList<LeaveBalanceDto>>,
    IRequestHandler<AdjustLeaveCommand, Unit>
{
    private readonly ILeaveService _s;
    public LeaveHandlers(ILeaveService s) => _s = s;

    public Task<IReadOnlyList<LeaveTypeDto>> Handle(LeaveTypesQuery r, CancellationToken ct) => _s.TypesAsync(ct);
    public Task<LeaveTypeDto> Handle(SaveLeaveTypeCommand r, CancellationToken ct) => _s.SaveTypeAsync(r.Id, r.Body, ct);
    public async Task<Unit> Handle(DeleteLeaveTypeCommand r, CancellationToken ct) { await _s.DeleteTypeAsync(r.Id, ct); return Unit.Value; }
    public Task<IReadOnlyList<HolidayDto>> Handle(HolidaysQuery r, CancellationToken ct) => _s.HolidaysAsync(ct);
    public Task<HolidayDto> Handle(SaveHolidayCommand r, CancellationToken ct) => _s.SaveHolidayAsync(r.Id, r.Body, ct);
    public async Task<Unit> Handle(DeleteHolidayCommand r, CancellationToken ct) { await _s.DeleteHolidayAsync(r.Id, ct); return Unit.Value; }
    public Task<IReadOnlyList<LeaveDto>> Handle(LeaveListQuery r, CancellationToken ct) => _s.ListAsync(ct);
    public Task<LeaveDto> Handle(SaveLeaveCommand r, CancellationToken ct) => _s.SaveAsync(r.Id, r.Body, ct);
    public Task<LeaveDto> Handle(DecideLeaveCommand r, CancellationToken ct) => _s.DecideAsync(r.Id, r.Status, ct);
    public async Task<Unit> Handle(DeleteLeaveCommand r, CancellationToken ct) { await _s.DeleteAsync(r.Id, ct); return Unit.Value; }
    public Task<IReadOnlyList<LeaveBalanceDto>> Handle(LeaveBalancesQuery r, CancellationToken ct) => _s.BalancesAsync(r.AsAt, r.EmployeeId, ct);
    public async Task<Unit> Handle(AdjustLeaveCommand r, CancellationToken ct) { await _s.AdjustAsync(r.Body, ct); return Unit.Value; }
}

public record PickerQuery : IRequest<IReadOnlyList<PickerEmployee>>;
public record AdjustmentsQuery(Guid RunId) : IRequest<IReadOnlyList<AdjustmentDto>>;
public record AddAdjustmentCommand(Guid RunId, SaveRunAdjustmentRequest Body) : IRequest<IReadOnlyList<AdjustmentDto>>;
public record RemoveAdjustmentCommand(Guid RunId, Guid Id) : IRequest<IReadOnlyList<AdjustmentDto>>;
public record IncreaseCommand(IncreaseRequest Body, bool Apply) : IRequest<IReadOnlyList<IncreaseRow>>;
public record FinalPayQuery(Guid EmployeeId, DateOnly Date) : IRequest<FinalPayDto>;
public record EndEmploymentCommand(Guid EmployeeId, EndEmploymentRequest Body) : IRequest<Unit>;
public record GrossUpCommand(Guid EmployeeId, GrossUpRequest Body) : IRequest<GrossUpDto>;

public sealed class PayChangeHandlers :
    IRequestHandler<PickerQuery, IReadOnlyList<PickerEmployee>>,
    IRequestHandler<AdjustmentsQuery, IReadOnlyList<AdjustmentDto>>,
    IRequestHandler<AddAdjustmentCommand, IReadOnlyList<AdjustmentDto>>,
    IRequestHandler<RemoveAdjustmentCommand, IReadOnlyList<AdjustmentDto>>,
    IRequestHandler<IncreaseCommand, IReadOnlyList<IncreaseRow>>,
    IRequestHandler<FinalPayQuery, FinalPayDto>,
    IRequestHandler<EndEmploymentCommand, Unit>,
    IRequestHandler<GrossUpCommand, GrossUpDto>
{
    private readonly IPayChangeService _s;
    public PayChangeHandlers(IPayChangeService s) => _s = s;

    public Task<IReadOnlyList<PickerEmployee>> Handle(PickerQuery r, CancellationToken ct) => _s.EmployeesAsync(ct);
    public Task<IReadOnlyList<AdjustmentDto>> Handle(AdjustmentsQuery r, CancellationToken ct) => _s.AdjustmentsAsync(r.RunId, ct);
    public Task<IReadOnlyList<AdjustmentDto>> Handle(AddAdjustmentCommand r, CancellationToken ct) => _s.AddAdjustmentAsync(r.RunId, r.Body, ct);
    public Task<IReadOnlyList<AdjustmentDto>> Handle(RemoveAdjustmentCommand r, CancellationToken ct) => _s.RemoveAdjustmentAsync(r.RunId, r.Id, ct);
    public Task<IReadOnlyList<IncreaseRow>> Handle(IncreaseCommand r, CancellationToken ct) => _s.IncreaseAsync(r.Body, r.Apply, ct);
    public Task<FinalPayDto> Handle(FinalPayQuery r, CancellationToken ct) => _s.FinalPayAsync(r.EmployeeId, r.Date, ct);
    public async Task<Unit> Handle(EndEmploymentCommand r, CancellationToken ct) { await _s.EndEmploymentAsync(r.EmployeeId, r.Body, ct); return Unit.Value; }
    public Task<GrossUpDto> Handle(GrossUpCommand r, CancellationToken ct) => _s.GrossUpAsync(r.EmployeeId, r.Body, ct);
}
