using MediatR;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;

namespace Payroll.Application.Features;

public sealed record ShiftDto(Guid Id, string Code, string Name, TimeOnly Start, TimeOnly End, int BreakMinutes, int GraceMinutes, decimal PaidHours, bool IsActive);
public sealed record SaveShiftRequest(string Code, string Name, TimeOnly Start, TimeOnly End, int BreakMinutes, int GraceMinutes, bool IsActive);
/// <summary>Days run Monday to Sunday; null is a rest day.</summary>
public sealed record PatternDto(Guid Id, string Code, string Name, IReadOnlyList<Guid?> Days, bool IsActive);
public sealed record SavePatternRequest(string Code, string Name, IReadOnlyList<Guid?> Days, bool IsActive);
public sealed record AttendanceSettingsDto(int MinimumOvertimeMinutes, int RoundMinutes, bool CountEarlyArrival, Guid? OvertimeCodeId, Guid? PremiumCodeId);
public sealed record AttendanceSetupDto(IReadOnlyList<ShiftDto> Shifts, IReadOnlyList<PatternDto> Patterns, AttendanceSettingsDto Settings, IReadOnlyList<LookupOption> UnitCodes);

public sealed record AttendancePerson(Guid EmployeeId, string EmployeeNumber, string Name, bool Current, Guid? PatternId, string? PatternName, string? ClockCode);
public sealed record SavePersonRequest(Guid? PatternId, string? ClockCode);
public sealed record AssignPatternRequest(IReadOnlyList<Guid> EmployeeIds, Guid? PatternId);
/// <summary>Usual = remove the exception and follow the pattern again.</summary>
public sealed record SaveRosterDayRequest(Guid EmployeeId, DateOnly Date, Guid? ShiftId, bool Usual);
public sealed record RosterDayDto(Guid Id, Guid EmployeeId, string EmployeeName, DateOnly Date, Guid? ShiftId, string ShiftName);

public sealed record PunchDto(Guid Id, DateTime At, string? EnteredBy);
public sealed record SavePunchRequest(Guid EmployeeId, DateTime At);
public sealed record ClockImportResult(bool Imported, int Punches, int AlreadyThere, IReadOnlyList<string> UnknownCodes, DateOnly? From, DateOnly? To,
    IReadOnlyList<ImportError> Errors);

public sealed record DateRange(DateOnly From, DateOnly To);
public sealed record TimesheetDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, DateOnly Date, string? ShiftName, string Status,
    DateTime? FirstIn, DateTime? LastOut, decimal NormalHours, decimal OvertimeHours, decimal PremiumHours, int LateMinutes, string? Note,
    bool IsManual, bool IsApproved, string? ApprovedBy, Guid? RunId);
public sealed record SaveHoursRequest(decimal NormalHours, decimal OvertimeHours, decimal PremiumHours, string Note);
public sealed record CalculateResult(int Days, int Incomplete, int Kept);
public sealed record ApproveDaysRequest(DateOnly From, DateOnly To, IReadOnlyList<Guid>? Ids, bool Approve);
public sealed record ApproveDaysResult(int Changed, int Incomplete);

public sealed record SendRequest(Guid RunId, DateOnly From, DateOnly To, bool Apply);
/// <summary>Replaces says what was already entered in the run for the same items and would be overwritten.</summary>
public sealed record SendRow(Guid EmployeeId, string EmployeeNumber, string EmployeeName, decimal OvertimeHours, decimal PremiumHours, decimal Replaces, string? Problem);
public sealed record SendResult(bool Applied, IReadOnlyList<SendRow> Rows, int Unapproved);

public interface IAttendanceService
{
    Task<AttendanceSetupDto> SetupAsync(CancellationToken ct);
    Task<ShiftDto> SaveShiftAsync(Guid? id, SaveShiftRequest request, CancellationToken ct);
    Task DeleteShiftAsync(Guid id, CancellationToken ct);
    Task<PatternDto> SavePatternAsync(Guid? id, SavePatternRequest request, CancellationToken ct);
    Task DeletePatternAsync(Guid id, CancellationToken ct);
    Task<AttendanceSettingsDto> SaveSettingsAsync(AttendanceSettingsDto request, CancellationToken ct);

    Task<IReadOnlyList<AttendancePerson>> PeopleAsync(CancellationToken ct);
    Task<AttendancePerson> SavePersonAsync(Guid employeeId, SavePersonRequest request, CancellationToken ct);
    Task<int> AssignAsync(AssignPatternRequest request, CancellationToken ct);
    Task<IReadOnlyList<RosterDayDto>> RosterAsync(DateOnly from, DateOnly to, CancellationToken ct);
    Task SaveRosterDayAsync(SaveRosterDayRequest request, CancellationToken ct);

    Task<IReadOnlyList<PunchDto>> PunchesAsync(Guid employeeId, DateOnly date, CancellationToken ct);
    Task AddPunchAsync(SavePunchRequest request, CancellationToken ct);
    Task DeletePunchAsync(Guid id, CancellationToken ct);
    Task<ClockImportResult> ImportAsync(Stream file, string fileName, bool checkOnly, CancellationToken ct);

    Task<CalculateResult> CalculateAsync(DateRange range, CancellationToken ct);
    Task<IReadOnlyList<TimesheetDto>> DaysAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken ct);
    Task<TimesheetDto> SaveHoursAsync(Guid id, SaveHoursRequest request, CancellationToken ct);
    Task<TimesheetDto> ResetAsync(Guid id, CancellationToken ct);
    Task<ApproveDaysResult> ApproveAsync(ApproveDaysRequest request, CancellationToken ct);
    Task<SendResult> SendAsync(SendRequest request, CancellationToken ct);
    Task TakeBackAsync(Guid runId, CancellationToken ct);
}

// ---- handlers --------------------------------------------------------------------------------------------------
public record AttendanceSetupQuery : IRequest<AttendanceSetupDto>;
public record SaveShiftCommand(Guid? Id, SaveShiftRequest Body) : IRequest<ShiftDto>;
public record DeleteShiftCommand(Guid Id) : IRequest;
public record SavePatternCommand(Guid? Id, SavePatternRequest Body) : IRequest<PatternDto>;
public record DeletePatternCommand(Guid Id) : IRequest;
public record SaveAttendanceSettingsCommand(AttendanceSettingsDto Body) : IRequest<AttendanceSettingsDto>;
public record AttendancePeopleQuery : IRequest<IReadOnlyList<AttendancePerson>>;
public record SaveAttendancePersonCommand(Guid EmployeeId, SavePersonRequest Body) : IRequest<AttendancePerson>;
public record AssignPatternCommand(AssignPatternRequest Body) : IRequest<int>;
public record RosterQuery(DateOnly From, DateOnly To) : IRequest<IReadOnlyList<RosterDayDto>>;
public record SaveRosterDayCommand(SaveRosterDayRequest Body) : IRequest;
public record PunchesQuery(Guid EmployeeId, DateOnly Date) : IRequest<IReadOnlyList<PunchDto>>;
public record AddPunchCommand(SavePunchRequest Body) : IRequest;
public record DeletePunchCommand(Guid Id) : IRequest;
public record ImportClockingsCommand(Stream File, string FileName, bool CheckOnly) : IRequest<ClockImportResult>;
public record CalculateDaysCommand(DateRange Body) : IRequest<CalculateResult>;
public record TimesheetQuery(DateOnly From, DateOnly To, Guid? EmployeeId) : IRequest<IReadOnlyList<TimesheetDto>>;
public record SaveHoursCommand(Guid Id, SaveHoursRequest Body) : IRequest<TimesheetDto>;
public record ResetDayCommand(Guid Id) : IRequest<TimesheetDto>;
public record ApproveDaysCommand(ApproveDaysRequest Body) : IRequest<ApproveDaysResult>;
public record SendHoursCommand(SendRequest Body) : IRequest<SendResult>;
public record TakeBackHoursCommand(Guid RunId) : IRequest;

public sealed class AttendanceHandlers :
    IRequestHandler<AttendanceSetupQuery, AttendanceSetupDto>,
    IRequestHandler<SaveShiftCommand, ShiftDto>,
    IRequestHandler<DeleteShiftCommand>,
    IRequestHandler<SavePatternCommand, PatternDto>,
    IRequestHandler<DeletePatternCommand>,
    IRequestHandler<SaveAttendanceSettingsCommand, AttendanceSettingsDto>,
    IRequestHandler<AttendancePeopleQuery, IReadOnlyList<AttendancePerson>>,
    IRequestHandler<SaveAttendancePersonCommand, AttendancePerson>,
    IRequestHandler<AssignPatternCommand, int>,
    IRequestHandler<RosterQuery, IReadOnlyList<RosterDayDto>>,
    IRequestHandler<SaveRosterDayCommand>,
    IRequestHandler<PunchesQuery, IReadOnlyList<PunchDto>>,
    IRequestHandler<AddPunchCommand>,
    IRequestHandler<DeletePunchCommand>,
    IRequestHandler<ImportClockingsCommand, ClockImportResult>,
    IRequestHandler<CalculateDaysCommand, CalculateResult>,
    IRequestHandler<TimesheetQuery, IReadOnlyList<TimesheetDto>>,
    IRequestHandler<SaveHoursCommand, TimesheetDto>,
    IRequestHandler<ResetDayCommand, TimesheetDto>,
    IRequestHandler<ApproveDaysCommand, ApproveDaysResult>,
    IRequestHandler<SendHoursCommand, SendResult>,
    IRequestHandler<TakeBackHoursCommand>
{
    private readonly IAttendanceService _s;
    public AttendanceHandlers(IAttendanceService s) => _s = s;

    public Task<AttendanceSetupDto> Handle(AttendanceSetupQuery r, CancellationToken ct) => _s.SetupAsync(ct);
    public Task<ShiftDto> Handle(SaveShiftCommand r, CancellationToken ct) => _s.SaveShiftAsync(r.Id, r.Body, ct);
    public Task Handle(DeleteShiftCommand r, CancellationToken ct) => _s.DeleteShiftAsync(r.Id, ct);
    public Task<PatternDto> Handle(SavePatternCommand r, CancellationToken ct) => _s.SavePatternAsync(r.Id, r.Body, ct);
    public Task Handle(DeletePatternCommand r, CancellationToken ct) => _s.DeletePatternAsync(r.Id, ct);
    public Task<AttendanceSettingsDto> Handle(SaveAttendanceSettingsCommand r, CancellationToken ct) => _s.SaveSettingsAsync(r.Body, ct);
    public Task<IReadOnlyList<AttendancePerson>> Handle(AttendancePeopleQuery r, CancellationToken ct) => _s.PeopleAsync(ct);
    public Task<AttendancePerson> Handle(SaveAttendancePersonCommand r, CancellationToken ct) => _s.SavePersonAsync(r.EmployeeId, r.Body, ct);
    public Task<int> Handle(AssignPatternCommand r, CancellationToken ct) => _s.AssignAsync(r.Body, ct);
    public Task<IReadOnlyList<RosterDayDto>> Handle(RosterQuery r, CancellationToken ct) => _s.RosterAsync(r.From, r.To, ct);
    public Task Handle(SaveRosterDayCommand r, CancellationToken ct) => _s.SaveRosterDayAsync(r.Body, ct);
    public Task<IReadOnlyList<PunchDto>> Handle(PunchesQuery r, CancellationToken ct) => _s.PunchesAsync(r.EmployeeId, r.Date, ct);
    public Task Handle(AddPunchCommand r, CancellationToken ct) => _s.AddPunchAsync(r.Body, ct);
    public Task Handle(DeletePunchCommand r, CancellationToken ct) => _s.DeletePunchAsync(r.Id, ct);
    public Task<ClockImportResult> Handle(ImportClockingsCommand r, CancellationToken ct) => _s.ImportAsync(r.File, r.FileName, r.CheckOnly, ct);
    public Task<CalculateResult> Handle(CalculateDaysCommand r, CancellationToken ct) => _s.CalculateAsync(r.Body, ct);
    public Task<IReadOnlyList<TimesheetDto>> Handle(TimesheetQuery r, CancellationToken ct) => _s.DaysAsync(r.From, r.To, r.EmployeeId, ct);
    public Task<TimesheetDto> Handle(SaveHoursCommand r, CancellationToken ct) => _s.SaveHoursAsync(r.Id, r.Body, ct);
    public Task<TimesheetDto> Handle(ResetDayCommand r, CancellationToken ct) => _s.ResetAsync(r.Id, ct);
    public Task<ApproveDaysResult> Handle(ApproveDaysCommand r, CancellationToken ct) => _s.ApproveAsync(r.Body, ct);
    public Task<SendResult> Handle(SendHoursCommand r, CancellationToken ct) => _s.SendAsync(r.Body, ct);
    public Task Handle(TakeBackHoursCommand r, CancellationToken ct) => _s.TakeBackAsync(r.RunId, ct);
}
