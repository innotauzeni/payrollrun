using Microsoft.AspNetCore.Mvc;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Application.Security;

namespace Payroll.Api.Controllers;

[Route("api/v1/attendance")]
[HasPermission(Perm.AttendanceView)]
public sealed class AttendanceController : ApiController
{
    private const int MaxUpload = 5 * 1024 * 1024;

    private async Task<IActionResult> Done(MediatR.IRequest command, CancellationToken ct) { await Mediator.Send(command, ct); return NoContent(); }

    [HttpGet("setup")] public Task<AttendanceSetupDto> Setup(CancellationToken ct) => Mediator.Send(new AttendanceSetupQuery(), ct);
    [HttpPost("shifts"), HasPermission(Perm.AttendanceManage)] public Task<ShiftDto> AddShift(SaveShiftRequest body, CancellationToken ct) => Mediator.Send(new SaveShiftCommand(null, body), ct);
    [HttpPut("shifts/{id:guid}"), HasPermission(Perm.AttendanceManage)] public Task<ShiftDto> SaveShift(Guid id, SaveShiftRequest body, CancellationToken ct) => Mediator.Send(new SaveShiftCommand(id, body), ct);
    [HttpDelete("shifts/{id:guid}"), HasPermission(Perm.AttendanceManage)] public Task<IActionResult> DeleteShift(Guid id, CancellationToken ct) => Done(new DeleteShiftCommand(id), ct);
    [HttpPost("patterns"), HasPermission(Perm.AttendanceManage)] public Task<PatternDto> AddPattern(SavePatternRequest body, CancellationToken ct) => Mediator.Send(new SavePatternCommand(null, body), ct);
    [HttpPut("patterns/{id:guid}"), HasPermission(Perm.AttendanceManage)] public Task<PatternDto> SavePattern(Guid id, SavePatternRequest body, CancellationToken ct) => Mediator.Send(new SavePatternCommand(id, body), ct);
    [HttpDelete("patterns/{id:guid}"), HasPermission(Perm.AttendanceManage)] public Task<IActionResult> DeletePattern(Guid id, CancellationToken ct) => Done(new DeletePatternCommand(id), ct);
    [HttpPut("settings"), HasPermission(Perm.AttendanceManage)] public Task<AttendanceSettingsDto> Settings(AttendanceSettingsDto body, CancellationToken ct) => Mediator.Send(new SaveAttendanceSettingsCommand(body), ct);

    [HttpGet("people")] public Task<IReadOnlyList<AttendancePerson>> People(CancellationToken ct) => Mediator.Send(new AttendancePeopleQuery(), ct);
    [HttpPut("people/{employeeId:guid}"), HasPermission(Perm.AttendanceManage)] public Task<AttendancePerson> Person(Guid employeeId, SavePersonRequest body, CancellationToken ct) => Mediator.Send(new SaveAttendancePersonCommand(employeeId, body), ct);
    [HttpPost("people/pattern"), HasPermission(Perm.AttendanceManage)] public Task<int> Assign(AssignPatternRequest body, CancellationToken ct) => Mediator.Send(new AssignPatternCommand(body), ct);
    [HttpGet("roster")] public Task<IReadOnlyList<RosterDayDto>> Roster(DateOnly from, DateOnly to, CancellationToken ct) => Mediator.Send(new RosterQuery(from, to), ct);
    [HttpPut("roster"), HasPermission(Perm.AttendanceManage)] public Task<IActionResult> SaveRoster(SaveRosterDayRequest body, CancellationToken ct) => Done(new SaveRosterDayCommand(body), ct);

    [HttpGet("punches")] public Task<IReadOnlyList<PunchDto>> Punches(Guid employeeId, DateOnly date, CancellationToken ct) => Mediator.Send(new PunchesQuery(employeeId, date), ct);
    [HttpPost("punches"), HasPermission(Perm.AttendanceManage)] public Task<IActionResult> AddPunch(SavePunchRequest body, CancellationToken ct) => Done(new AddPunchCommand(body), ct);
    [HttpDelete("punches/{id:guid}"), HasPermission(Perm.AttendanceManage)] public Task<IActionResult> DeletePunch(Guid id, CancellationToken ct) => Done(new DeletePunchCommand(id), ct);

    [HttpPost("import"), HasPermission(Perm.AttendanceManage)]
    [RequestSizeLimit(MaxUpload + 64 * 1024)]
    public async Task<ClockImportResult> Import(IFormFile file, CancellationToken ct, [FromQuery] bool checkOnly = true)
    {
        if (file.Length is 0 or > MaxUpload) throw new AppException("Upload a CSV, text or .xlsx file of at most 5 MB.");
        await using var stream = file.OpenReadStream();
        return await Mediator.Send(new ImportClockingsCommand(stream, file.FileName, checkOnly), ct);
    }

    [HttpPost("calculate"), HasPermission(Perm.AttendanceManage)] public Task<CalculateResult> Calculate(DateRange body, CancellationToken ct) => Mediator.Send(new CalculateDaysCommand(body), ct);
    [HttpGet("days")] public Task<IReadOnlyList<TimesheetDto>> Days(DateOnly from, DateOnly to, CancellationToken ct, Guid? employeeId = null) => Mediator.Send(new TimesheetQuery(from, to, employeeId), ct);
    [HttpPut("days/{id:guid}"), HasPermission(Perm.AttendanceManage)] public Task<TimesheetDto> Hours(Guid id, SaveHoursRequest body, CancellationToken ct) => Mediator.Send(new SaveHoursCommand(id, body), ct);
    [HttpPost("days/{id:guid}/reset"), HasPermission(Perm.AttendanceManage)] public Task<TimesheetDto> Reset(Guid id, CancellationToken ct) => Mediator.Send(new ResetDayCommand(id), ct);
    [HttpPost("approve"), HasPermission(Perm.AttendanceManage)] public Task<ApproveDaysResult> Approve(ApproveDaysRequest body, CancellationToken ct) => Mediator.Send(new ApproveDaysCommand(body), ct);

    /// <summary>Hours become pay inputs, so sending them also needs the right to prepare payroll.</summary>
    [HttpPost("send"), HasPermission(Perm.AttendanceManage), HasPermission(Perm.PayrollRun)]
    public Task<SendResult> Send(SendRequest body, CancellationToken ct) => Mediator.Send(new SendHoursCommand(body), ct);
    [HttpPost("take-back/{runId:guid}"), HasPermission(Perm.AttendanceManage), HasPermission(Perm.PayrollRun)]
    public Task<IActionResult> TakeBack(Guid runId, CancellationToken ct) => Done(new TakeBackHoursCommand(runId), ct);
}
