using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>Shifts, clockings and timesheets, and their way into a payroll run.</summary>
public sealed class AttendanceService : IAttendanceService
{
    private const int MaxDays = 62;

    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public AttendanceService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, IAuditService audit)
    {
        _db = db; _company = company; _scope = scope; _audit = audit;
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private IQueryable<T> Of<T>() where T : class, ITenantOwned
    {
        var id = _company.Require();
        return _db.Set<T>().Where(x => x.ClientId == id);
    }

    private async Task SaveAsync(string action, string detail, CancellationToken ct)
    {
        _audit.Add(action, detail, _company.Require());
        await _db.SaveChangesAsync(ct);
    }

    private static void Check(DateOnly from, DateOnly to)
    {
        if (to < from || to.DayNumber - from.DayNumber >= MaxDays || from.Year < 2000 || to.Year > 2100)
            throw new AppException($"Choose a range of at most {MaxDays} days.");
    }

    // ---- shifts, patterns and settings -------------------------------------------------------------------------
    private static ShiftTimes Times(Shift s) => new(s.Start, s.End, s.BreakMinutes, s.GraceMinutes);

    private static ShiftDto ToDto(Shift s) => new(s.Id, s.Code, s.Name, s.Start, s.End, s.BreakMinutes, s.GraceMinutes,
        Math.Round(Times(s).PaidMinutes / 60m, 2), s.IsActive);

    private static PatternDto ToDto(WorkPattern p) => new(p.Id, p.Code, p.Name,
        new[] { p.Monday, p.Tuesday, p.Wednesday, p.Thursday, p.Friday, p.Saturday, p.Sunday }, p.IsActive);

    private async Task<AttendanceSettings> SettingsRowAsync(CancellationToken ct) =>
        await Of<AttendanceSettings>().FirstOrDefaultAsync(ct) ?? new AttendanceSettings { ClientId = _company.Require() };

    private static AttendanceSettingsDto ToDto(AttendanceSettings s) =>
        new(s.MinimumOvertimeMinutes, s.RoundMinutes, s.CountEarlyArrival, s.OvertimeCodeId, s.PremiumCodeId);

    public async Task<AttendanceSetupDto> SetupAsync(CancellationToken ct) => new(
        (await Of<Shift>().AsNoTracking().OrderBy(s => s.Code).ToListAsync(ct)).Select(ToDto).ToList(),
        (await Of<WorkPattern>().AsNoTracking().OrderBy(s => s.Code).ToListAsync(ct)).Select(ToDto).ToList(),
        ToDto(await SettingsRowAsync(ct)),
        await Of<TransactionCode>().AsNoTracking().Where(c => c.IsActive && c.Method == CalcMethod.RateTimesUnits && c.Type == CodeType.Earning)
            .OrderBy(c => c.Code).Select(c => new LookupOption(c.Id, c.Code + " — " + c.Name)).ToListAsync(ct));

    private async Task<T> CodedAsync<T>(Guid? id, string code, string name, bool active, string what, CancellationToken ct) where T : CodedItem, new()
    {
        T item;
        if (id == null) item = new T { ClientId = _company.Require() };
        else item = await Of<T>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound(what);
        var clean = Guard.Required(code, "Code", 20).ToUpperInvariant();
        if (await Of<T>().AnyAsync(x => x.Id != item.Id && x.Code == clean, ct)) throw AppException.Conflict($"The code {clean} is already used.");
        item.Code = clean;
        item.Name = Guard.Required(name, "Name", 200);
        item.IsActive = active;
        if (id == null) _db.Set<T>().Add(item);
        return item;
    }

    public async Task<ShiftDto> SaveShiftAsync(Guid? id, SaveShiftRequest r, CancellationToken ct)
    {
        if (r.Start == r.End) throw new AppException("The shift starts and ends at the same time.");
        if (r.BreakMinutes is < 0 or > 720 || new ShiftTimes(r.Start, r.End, r.BreakMinutes, 0).PaidMinutes <= 0)
            throw new AppException("The break must be shorter than the shift.");
        if (r.GraceMinutes is < 0 or > 120) throw new AppException("The late allowance is 0 to 120 minutes.");
        var shift = await CodedAsync<Shift>(id, r.Code, r.Name, r.IsActive, "Shift", ct);
        shift.Start = r.Start; shift.End = r.End; shift.BreakMinutes = r.BreakMinutes; shift.GraceMinutes = r.GraceMinutes;
        await SaveAsync("attendance.shift-saved", $"{shift.Code}: {shift.Start:HH:mm}-{shift.End:HH:mm}, break {shift.BreakMinutes}", ct);
        return ToDto(shift);
    }

    public async Task DeleteShiftAsync(Guid id, CancellationToken ct)
    {
        var shift = await Of<Shift>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Shift");
        if (await Of<WorkPattern>().AnyAsync(p => p.Monday == id || p.Tuesday == id || p.Wednesday == id || p.Thursday == id || p.Friday == id || p.Saturday == id || p.Sunday == id, ct)
            || await Of<RosterDay>().AnyAsync(d => d.ShiftId == id, ct))
            throw AppException.Conflict("This shift is used in a work pattern or the roster. Make it inactive instead.");
        _db.Remove(shift);
        await SaveAsync("attendance.shift-deleted", shift.Code, ct);
    }

    public async Task<PatternDto> SavePatternAsync(Guid? id, SavePatternRequest r, CancellationToken ct)
    {
        if (r.Days is not { Count: 7 }) throw new AppException("A pattern has seven days, Monday to Sunday.");
        var used = r.Days.OfType<Guid>().Distinct().ToList();
        if (await Of<Shift>().CountAsync(s => used.Contains(s.Id), ct) != used.Count) throw AppException.NotFound("Shift");
        var p = await CodedAsync<WorkPattern>(id, r.Code, r.Name, r.IsActive, "Work pattern", ct);
        (p.Monday, p.Tuesday, p.Wednesday, p.Thursday, p.Friday, p.Saturday, p.Sunday) = (r.Days[0], r.Days[1], r.Days[2], r.Days[3], r.Days[4], r.Days[5], r.Days[6]);
        await SaveAsync("attendance.pattern-saved", p.Code, ct);
        return ToDto(p);
    }

    public async Task DeletePatternAsync(Guid id, CancellationToken ct)
    {
        var pattern = await Of<WorkPattern>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Work pattern");
        if (await Of<AttendanceProfile>().AnyAsync(p => p.PatternId == id, ct)) throw AppException.Conflict("Employees follow this pattern. Move them first.");
        _db.Remove(pattern);
        await SaveAsync("attendance.pattern-deleted", pattern.Code, ct);
    }

    public async Task<AttendanceSettingsDto> SaveSettingsAsync(AttendanceSettingsDto r, CancellationToken ct)
    {
        if (r.MinimumOvertimeMinutes is < 0 or > 240) throw new AppException("The shortest overtime is 0 to 240 minutes.");
        if (r.RoundMinutes is < 1 or > 60) throw new AppException("The rounding step is 1 to 60 minutes.");
        foreach (var code in new[] { r.OvertimeCodeId, r.PremiumCodeId }.OfType<Guid>())
            if (!await Of<TransactionCode>().AnyAsync(c => c.Id == code && c.Method == CalcMethod.RateTimesUnits && c.Type == CodeType.Earning, ct))
                throw new AppException("Choose an earning that is paid per unit.");
        if (r.OvertimeCodeId != null && r.OvertimeCodeId == r.PremiumCodeId)
            throw new AppException("Use a different earning for rest-day hours, so each kind can have its own rate.");
        var row = await Of<AttendanceSettings>().FirstOrDefaultAsync(ct);
        if (row == null) _db.Add(row = new AttendanceSettings { ClientId = _company.Require() });
        row.MinimumOvertimeMinutes = r.MinimumOvertimeMinutes; row.RoundMinutes = r.RoundMinutes; row.CountEarlyArrival = r.CountEarlyArrival;
        row.OvertimeCodeId = r.OvertimeCodeId; row.PremiumCodeId = r.PremiumCodeId;
        await SaveAsync("attendance.settings-saved", $"overtime from {r.MinimumOvertimeMinutes} minutes, steps of {r.RoundMinutes}", ct);
        return ToDto(row);
    }

    // ---- who works what ----------------------------------------------------------------------------------------
    public async Task<IReadOnlyList<AttendancePerson>> PeopleAsync(CancellationToken ct)
    {
        var today = Today;
        var staff = await Of<Employee>().AsNoTracking().OrderBy(e => e.Surname).ThenBy(e => e.FirstName).ToListAsync(ct);
        var profiles = await Of<AttendanceProfile>().AsNoTracking().ToDictionaryAsync(p => p.EmployeeId, ct);
        var patterns = await Of<WorkPattern>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return staff.Select(e =>
        {
            var p = profiles.GetValueOrDefault(e.Id);
            return new AttendancePerson(e.Id, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", e.TerminationDate == null || e.TerminationDate >= today,
                p?.PatternId, p?.PatternId is { } id ? patterns.GetValueOrDefault(id) : null, p?.ClockCode);
        }).ToList();
    }

    private async Task<AttendanceProfile> ProfileAsync(Guid employee, CancellationToken ct)
    {
        var profile = await Of<AttendanceProfile>().FirstOrDefaultAsync(p => p.EmployeeId == employee, ct);
        if (profile == null) _db.Add(profile = new AttendanceProfile { ClientId = _company.Require(), EmployeeId = employee });
        return profile;
    }

    public async Task<AttendancePerson> SavePersonAsync(Guid employeeId, SavePersonRequest r, CancellationToken ct)
    {
        var e = await Of<Employee>().FirstOrDefaultAsync(x => x.Id == employeeId, ct) ?? throw AppException.NotFound("Employee");
        if (r.PatternId != null && !await Of<WorkPattern>().AnyAsync(p => p.Id == r.PatternId, ct)) throw AppException.NotFound("Work pattern");
        var code = Guard.Optional(r.ClockCode, "Clock number", 30);
        // two people can never answer to one number
        if (code != null && (await Of<AttendanceProfile>().AnyAsync(p => p.EmployeeId != employeeId && p.ClockCode == code, ct)
                             || await Of<Employee>().AnyAsync(x => x.Id != employeeId && x.EmployeeNumber == code, ct)))
            throw AppException.Conflict($"The clock number {code} already belongs to someone else.");
        var profile = await ProfileAsync(employeeId, ct);
        profile.PatternId = r.PatternId;
        profile.ClockCode = code;
        await SaveAsync("attendance.employee-saved", $"{e.EmployeeNumber}: clock number {code ?? "-"}", ct);
        return (await PeopleAsync(ct)).First(p => p.EmployeeId == employeeId);
    }

    public async Task<int> AssignAsync(AssignPatternRequest r, CancellationToken ct)
    {
        var ids = (r.EmployeeIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (ids.Count == 0) throw new AppException("Choose at least one employee.");
        if (r.PatternId != null && !await Of<WorkPattern>().AnyAsync(p => p.Id == r.PatternId, ct)) throw AppException.NotFound("Work pattern");
        if (await Of<Employee>().CountAsync(e => ids.Contains(e.Id), ct) != ids.Count) throw AppException.NotFound("Employee");
        var held = await Of<AttendanceProfile>().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, ct);
        foreach (var id in ids)
        {
            if (!held.TryGetValue(id, out var profile)) _db.Add(profile = new AttendanceProfile { ClientId = _company.Require(), EmployeeId = id });
            profile.PatternId = r.PatternId;
        }
        await SaveAsync("attendance.pattern-assigned", $"{ids.Count} employee(s)", ct);
        return ids.Count;
    }

    public async Task<IReadOnlyList<RosterDayDto>> RosterAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        Check(from, to);
        var days = await Of<RosterDay>().AsNoTracking().Where(d => d.Date >= from && d.Date <= to).ToListAsync(ct);
        var people = await Of<Employee>().AsNoTracking().ToDictionaryAsync(e => e.Id, e => $"{e.Surname}, {e.FirstName}", ct);
        var shifts = await Of<Shift>().AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return days.Select(d => new RosterDayDto(d.Id, d.EmployeeId, people.GetValueOrDefault(d.EmployeeId, ""), d.Date, d.ShiftId,
            d.ShiftId is { } s ? shifts.GetValueOrDefault(s, "") : "Rest day")).OrderBy(d => d.Date).ThenBy(d => d.EmployeeName).ToList();
    }

    public async Task SaveRosterDayAsync(SaveRosterDayRequest r, CancellationToken ct)
    {
        var e = await Of<Employee>().FirstOrDefaultAsync(x => x.Id == r.EmployeeId, ct) ?? throw AppException.NotFound("Employee");
        if (r.Date.Year is < 2000 or > 2100) throw new AppException("Enter the date.");
        if (!r.Usual && r.ShiftId != null && !await Of<Shift>().AnyAsync(s => s.Id == r.ShiftId, ct)) throw AppException.NotFound("Shift");
        var day = await Of<RosterDay>().FirstOrDefaultAsync(d => d.EmployeeId == r.EmployeeId && d.Date == r.Date, ct);
        if (r.Usual)
        {
            if (day != null) _db.Remove(day);
        }
        else
        {
            if (day == null) _db.Add(day = new RosterDay { ClientId = e.ClientId, EmployeeId = e.Id, Date = r.Date });
            day.ShiftId = r.ShiftId;
        }
        await SaveAsync("attendance.roster-changed", $"{e.EmployeeNumber} {r.Date:yyyy-MM-dd}", ct);
    }

    // ---- clockings ---------------------------------------------------------------------------------------------
    /// <summary>Everything needed to find an employee's shift and working-day window on any date of a range.</summary>
    private sealed class Plan
    {
        public required Dictionary<Guid, AttendanceProfile> Profiles { get; init; }
        public required Dictionary<Guid, WorkPattern> Patterns { get; init; }
        public required Dictionary<Guid, Shift> Shifts { get; init; }
        public required Dictionary<(Guid, DateOnly), Guid?> Exceptions { get; init; }

        public Shift? ShiftOf(Guid employee, DateOnly date)
        {
            if (!Exceptions.TryGetValue((employee, date), out var id))
                id = Profiles.GetValueOrDefault(employee)?.PatternId is { } p && Patterns.TryGetValue(p, out var pattern) ? pattern.On(date.DayOfWeek) : null;
            return id is { } shift ? Shifts.GetValueOrDefault(shift) : null;
        }

        private ShiftTimes? TimesOf(Guid employee, DateOnly date) => ShiftOf(employee, date) is { } s ? Times(s) : null;

        public (DateTime From, DateTime To) Window(Guid employee, DateOnly date) =>
            (AttendanceCalculator.DayStarts(date, TimesOf(employee, date), TimesOf(employee, date.AddDays(-1))),
             AttendanceCalculator.DayStarts(date.AddDays(1), TimesOf(employee, date.AddDays(1)), TimesOf(employee, date)));
    }

    private async Task<Plan> PlanAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var first = from.AddDays(-2);
        var last = to.AddDays(2);
        return new Plan
        {
            Profiles = await Of<AttendanceProfile>().AsNoTracking().ToDictionaryAsync(p => p.EmployeeId, ct),
            Patterns = await Of<WorkPattern>().AsNoTracking().ToDictionaryAsync(p => p.Id, ct),
            Shifts = await Of<Shift>().AsNoTracking().ToDictionaryAsync(p => p.Id, ct),
            Exceptions = await Of<RosterDay>().AsNoTracking().Where(d => d.Date >= first && d.Date <= last).ToDictionaryAsync(d => (d.EmployeeId, d.Date), d => d.ShiftId, ct),
        };
    }

    public async Task<IReadOnlyList<PunchDto>> PunchesAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        if (date.Year is < 2000 or > 2100) throw new AppException("Enter the date.");
        var (from, to) = (await PlanAsync(date, date, ct)).Window(employeeId, date);
        return await Of<ClockPunch>().AsNoTracking().Where(p => p.EmployeeId == employeeId && p.At >= from && p.At < to).OrderBy(p => p.At)
            .Select(p => new PunchDto(p.Id, p.At, p.EnteredBy)).ToListAsync(ct);
    }

    private static DateTime ToSecond(DateTime at) => new(at.Ticks - at.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);

    public async Task AddPunchAsync(SavePunchRequest r, CancellationToken ct)
    {
        var e = await Of<Employee>().FirstOrDefaultAsync(x => x.Id == r.EmployeeId, ct) ?? throw AppException.NotFound("Employee");
        var at = ToSecond(r.At);
        if (at.Year < 2000 || at > DateTime.UtcNow.AddDays(2)) throw new AppException("Enter a date and time that has passed.");
        if (await Of<ClockPunch>().AnyAsync(p => p.EmployeeId == e.Id && p.At == at, ct)) throw AppException.Conflict("That clocking is already there.");
        _db.Add(new ClockPunch { ClientId = e.ClientId, EmployeeId = e.Id, At = at, EnteredBy = _scope.UserName });
        await SaveAsync("attendance.clocking-added", $"{e.EmployeeNumber} {at:yyyy-MM-dd HH:mm}", ct);
    }

    public async Task DeletePunchAsync(Guid id, CancellationToken ct)
    {
        var punch = await Of<ClockPunch>().FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw AppException.NotFound("Clocking");
        var number = await Of<Employee>().Where(e => e.Id == punch.EmployeeId).Select(e => e.EmployeeNumber).FirstAsync(ct);
        _db.Remove(punch);
        await SaveAsync("attendance.clocking-removed", $"{number} {punch.At:yyyy-MM-dd HH:mm}", ct);
    }

    public async Task<ClockImportResult> ImportAsync(Stream file, string fileName, bool checkOnly, CancellationToken ct)
    {
        var company = _company.Require();
        var (rows, errors) = ClockFile.Read(file, fileName);
        var staff = await Of<Employee>().AsNoTracking().Select(e => new { e.Id, e.EmployeeNumber }).ToListAsync(ct);
        var codes = staff.ToDictionary(e => e.EmployeeNumber, e => e.Id, StringComparer.OrdinalIgnoreCase);
        // a clock number that was set wins over an employee number
        foreach (var p in await Of<AttendanceProfile>().AsNoTracking().Where(p => p.ClockCode != null).ToListAsync(ct)) codes[p.ClockCode!] = p.EmployeeId;

        var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<(Guid Employee, DateTime At)>();
        var repeated = 0;
        foreach (var row in rows)
        {
            if (!codes.TryGetValue(row.Code, out var id)) { unknown.Add(row.Code); continue; }
            if (!wanted.Add((id, ToSecond(row.At)))) repeated++;
        }
        if (wanted.Count > 0)
        {
            var from = wanted.Min(x => x.At);
            var to = wanted.Max(x => x.At);
            var there = await Of<ClockPunch>().AsNoTracking().Where(p => p.At >= from && p.At <= to).Select(p => new { p.EmployeeId, p.At }).ToListAsync(ct);
            foreach (var p in there) if (wanted.Remove((p.EmployeeId, p.At))) repeated++;
        }
        if (errors.Count == 0 && wanted.Count == 0 && repeated == 0)
            errors.Add(new ImportError("File", 1, "", unknown.Count > 0 ? "None of the numbers in the file belongs to an employee." : "The file has no clockings."));
        DateOnly? first = wanted.Count == 0 ? null : DateOnly.FromDateTime(wanted.Min(x => x.At));
        DateOnly? last = wanted.Count == 0 ? null : DateOnly.FromDateTime(wanted.Max(x => x.At));
        var result = new ClockImportResult(false, wanted.Count, repeated, unknown.Take(50).ToList(), first, last, errors);
        if (errors.Count > 0 || checkOnly) return result;

        _db.AddRange(wanted.Select(x => new ClockPunch { ClientId = company, EmployeeId = x.Employee, At = x.At }));
        await SaveAsync("attendance.imported", $"{wanted.Count} clockings, {first:yyyy-MM-dd} to {last:yyyy-MM-dd}", ct);
        return result with { Imported = true };
    }

    // ---- timesheets --------------------------------------------------------------------------------------------
    private sealed record Calculation(int Days, int Incomplete, int Kept);

    /// <summary>Works out the days from the clockings. Days a person changed, approved or sent to payroll are left alone.</summary>
    private async Task<Calculation> WorkOutAsync(DateOnly from, DateOnly to, Guid? only, CancellationToken ct)
    {
        var company = _company.Require();
        var plan = await PlanAsync(from, to, ct);
        var settings = await SettingsRowAsync(ct);
        var rules = new AttendanceRules(settings.MinimumOvertimeMinutes, settings.RoundMinutes, settings.CountEarlyArrival);
        var holidays = await Ledgers.HolidaysAsync(_db, company, ct);
        var ids = plan.Profiles.Values.Where(p => p.PatternId != null && (only == null || p.EmployeeId == only)).Select(p => p.EmployeeId).ToList();
        var staff = await Of<Employee>().AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync(ct);
        var low = from.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        var high = to.AddDays(3).ToDateTime(TimeOnly.MinValue);
        var punches = (await Of<ClockPunch>().AsNoTracking().Where(p => ids.Contains(p.EmployeeId) && p.At >= low && p.At < high).ToListAsync(ct))
            .ToLookup(p => p.EmployeeId, p => p.At);
        var leave = (await Of<LeaveEntry>().AsNoTracking()
            .Where(x => ids.Contains(x.EmployeeId) && x.Status == LeaveStatus.Approved && x.StartDate <= to && x.EndDate >= from).ToListAsync(ct)).ToLookup(x => x.EmployeeId);
        var held = await Of<TimesheetDay>().Where(d => ids.Contains(d.EmployeeId) && d.Date >= from && d.Date <= to).ToDictionaryAsync(d => (d.EmployeeId, d.Date), ct);

        int days = 0, incomplete = 0, kept = 0;
        foreach (var e in staff)
            for (var date = from; date <= to && date < Today; date = date.AddDays(1))
            {
                if (date < e.HireDate || date > e.TerminationDate) continue;
                if (held.TryGetValue((e.Id, date), out var day) && (day.IsManual || day.IsApproved || day.RunId != null)) { kept++; continue; }
                var shift = plan.ShiftOf(e.Id, date);
                var window = plan.Window(e.Id, date);
                var result = AttendanceCalculator.Calculate(date, shift == null ? null : Times(shift), holidays.Contains(date),
                    leave[e.Id].Any(x => x.StartDate <= date && x.EndDate >= date),
                    punches[e.Id].Where(at => at >= window.From && at < window.To), rules);
                if (day == null) _db.Add(day = new TimesheetDay { ClientId = company, EmployeeId = e.Id, Date = date });
                day.ShiftName = shift?.Name; day.Status = result.Status; day.FirstIn = result.FirstIn; day.LastOut = result.LastOut;
                day.NormalHours = result.NormalHours; day.OvertimeHours = result.OvertimeHours; day.PremiumHours = result.PremiumHours;
                day.LateMinutes = result.LateMinutes; day.Note = result.Note;
                days++;
                if (result.Status == DayStatus.Incomplete) incomplete++;
            }
        return new Calculation(days, incomplete, kept);
    }

    public async Task<CalculateResult> CalculateAsync(DateRange r, CancellationToken ct)
    {
        Check(r.From, r.To);
        var done = await WorkOutAsync(r.From, r.To, null, ct);
        if (done.Days + done.Kept == 0)
            throw new AppException("There is nothing to work out. Give employees a work pattern, and choose days before today.");
        await SaveAsync("attendance.calculated", $"{r.From:yyyy-MM-dd} to {r.To:yyyy-MM-dd}: {done.Days} days", ct);
        return new CalculateResult(done.Days, done.Incomplete, done.Kept);
    }

    private async Task<List<TimesheetDto>> DtosAsync(List<TimesheetDay> days, CancellationToken ct)
    {
        var people = await Of<Employee>().AsNoTracking().ToDictionaryAsync(e => e.Id, ct);
        return days.Select(d =>
        {
            var e = people[d.EmployeeId];
            return new TimesheetDto(d.Id, d.EmployeeId, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", d.Date, d.ShiftName, d.Status.ToString(), d.FirstIn, d.LastOut,
                d.NormalHours, d.OvertimeHours, d.PremiumHours, d.LateMinutes, d.Note, d.IsManual, d.IsApproved, d.ApprovedBy, d.RunId);
        }).OrderBy(d => d.EmployeeName).ThenBy(d => d.EmployeeNumber).ThenBy(d => d.Date).ToList();
    }

    public async Task<IReadOnlyList<TimesheetDto>> DaysAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken ct)
    {
        Check(from, to);
        return await DtosAsync(await Of<TimesheetDay>().AsNoTracking()
            .Where(d => d.Date >= from && d.Date <= to && (employeeId == null || d.EmployeeId == employeeId)).ToListAsync(ct), ct);
    }

    private async Task<TimesheetDay> OpenDayAsync(Guid id, CancellationToken ct)
    {
        var day = await Of<TimesheetDay>().FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw AppException.NotFound("Day");
        return day.RunId == null ? day : throw AppException.Conflict("These hours were sent to a payroll run. Take them back from the run first.");
    }

    public async Task<TimesheetDto> SaveHoursAsync(Guid id, SaveHoursRequest r, CancellationToken ct)
    {
        var day = await OpenDayAsync(id, ct);
        static bool Hours(decimal v) => v is >= 0 and <= 24 && decimal.Round(v, 2) == v;
        if (!Hours(r.NormalHours) || !Hours(r.OvertimeHours) || !Hours(r.PremiumHours) || r.NormalHours + r.OvertimeHours + r.PremiumHours > 24)
            throw new AppException("Hours are 0 to 24 in a day, with at most two decimals.");
        day.Note = Guard.Required(r.Note, "Reason", 300);
        var before = $"{day.NormalHours:0.##}/{day.OvertimeHours:0.##}/{day.PremiumHours:0.##}";
        day.NormalHours = r.NormalHours; day.OvertimeHours = r.OvertimeHours; day.PremiumHours = r.PremiumHours;
        day.Status = DayStatus.Worked; day.IsManual = true; day.IsApproved = false; day.ApprovedBy = null;
        await SaveAsync("attendance.hours-changed", $"{day.Date:yyyy-MM-dd}: {before} to {r.NormalHours:0.##}/{r.OvertimeHours:0.##}/{r.PremiumHours:0.##} ({day.Note})", ct);
        return (await DtosAsync(new List<TimesheetDay> { day }, ct))[0];
    }

    public async Task<TimesheetDto> ResetAsync(Guid id, CancellationToken ct)
    {
        var day = await OpenDayAsync(id, ct);
        if (!await Of<AttendanceProfile>().AnyAsync(p => p.EmployeeId == day.EmployeeId && p.PatternId != null, ct))
            throw new AppException("The employee has no work pattern, so the day cannot be worked out again.");
        day.IsManual = false; day.IsApproved = false; day.ApprovedBy = null;
        await _db.SaveChangesAsync(ct);
        await WorkOutAsync(day.Date, day.Date, day.EmployeeId, ct);
        await SaveAsync("attendance.day-recalculated", $"{day.Date:yyyy-MM-dd}", ct);
        return (await DtosAsync(new List<TimesheetDay> { day }, ct))[0];
    }

    public async Task<ApproveDaysResult> ApproveAsync(ApproveDaysRequest r, CancellationToken ct)
    {
        Check(r.From, r.To);
        var ids = r.Ids?.ToList();
        var days = await Of<TimesheetDay>().Where(d => d.Date >= r.From && d.Date <= r.To && d.RunId == null && (ids == null || ids.Contains(d.Id))).ToListAsync(ct);
        var changed = 0;
        foreach (var day in days.Where(d => d.IsApproved != r.Approve && (!r.Approve || d.Status != DayStatus.Incomplete)))
        {
            day.IsApproved = r.Approve;
            day.ApprovedBy = r.Approve ? _scope.UserName : null;
            changed++;
        }
        await SaveAsync(r.Approve ? "attendance.approved" : "attendance.unapproved", $"{r.From:yyyy-MM-dd} to {r.To:yyyy-MM-dd}: {changed} days", ct);
        return new ApproveDaysResult(changed, days.Count(d => d.Status == DayStatus.Incomplete));
    }

    // ---- into payroll ------------------------------------------------------------------------------------------
    private async Task<PayrollRun> DraftAsync(Guid runId, CancellationToken ct)
    {
        var run = await Of<PayrollRun>().FirstOrDefaultAsync(x => x.Id == runId, ct) ?? throw AppException.NotFound("Payroll run");
        return run.Status == RunStatus.Draft ? run : throw AppException.Conflict("Only a draft run can be changed.");
    }

    /// <summary>The run's units become the totals of the approved days, so sending twice never pays twice.</summary>
    public async Task<SendResult> SendAsync(SendRequest r, CancellationToken ct)
    {
        Check(r.From, r.To);
        var run = await DraftAsync(r.RunId, ct);
        var period = await Of<PayPeriod>().AsNoTracking().FirstAsync(p => p.Id == run.PayPeriodId, ct);
        var settings = await SettingsRowAsync(ct);
        var staff = await Of<Employee>().AsNoTracking().Where(e => e.PayGroupId == run.PayGroupId).ToDictionaryAsync(e => e.Id, ct);
        var members = staff.Keys.ToList();
        var candidates = await Of<TimesheetDay>()
            .Where(d => members.Contains(d.EmployeeId) && (d.RunId == run.Id || (d.RunId == null && d.Date >= r.From && d.Date <= r.To))).ToListAsync(ct);
        var unapproved = candidates.Count(d => !d.IsApproved && (d.Status == DayStatus.Incomplete || d.OvertimeHours + d.PremiumHours > 0));
        var ready = candidates.Where(d => d.IsApproved && d.OvertimeHours + d.PremiumHours > 0).GroupBy(d => d.EmployeeId).ToList();

        var codes = new[] { settings.OvertimeCodeId, settings.PremiumCodeId }.OfType<Guid>().ToList();
        var items = (await Of<RecurringItem>().AsNoTracking()
                .Where(i => codes.Contains(i.TransactionCodeId) && i.StartDate <= period.EndDate && (i.EndDate == null || i.EndDate >= period.StartDate)).ToListAsync(ct))
            .ToLookup(i => (i.EmployeeId, i.TransactionCodeId));
        var inputs = await Of<RunInput>().Where(x => x.RunId == run.Id).ToDictionaryAsync(x => x.RecurringItemId, ct);

        var rows = new List<SendRow>();
        var writes = new List<(Guid Item, decimal Units)>();
        var sent = new List<TimesheetDay>();
        foreach (var group in ready)
        {
            var e = staff[group.Key];
            var overtime = group.Sum(d => d.OvertimeHours);
            var premium = group.Sum(d => d.PremiumHours);
            string? problem = null;
            var mine = new List<(Guid Item, decimal Units)>();
            foreach (var (code, hours, what) in new[] { (settings.OvertimeCodeId, overtime, "overtime"), (settings.PremiumCodeId, premium, "rest-day") })
            {
                if (hours == 0) continue;
                if (code == null) { problem = $"Choose the earning for {what} hours under Settings."; break; }
                var found = items[(e.Id, code.Value)].ToList();
                if (found.Count != 1)
                {
                    problem = found.Count == 0 ? $"No {what} rate on this employee's pay for the period." : $"More than one {what} rate applies in the period.";
                    break;
                }
                mine.Add((found[0].Id, hours));
            }
            if (e.HireDate > period.EndDate || e.TerminationDate < period.StartDate) problem ??= "Not employed during the run's period.";
            rows.Add(new SendRow(e.Id, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", overtime, premium,
                mine.Sum(w => inputs.GetValueOrDefault(w.Item)?.Units ?? 0), problem));
            if (problem != null) continue;
            writes.AddRange(mine);
            sent.AddRange(group);
        }
        rows = rows.OrderBy(x => x.EmployeeName).ThenBy(x => x.EmployeeNumber).ToList();
        if (!r.Apply) return new SendResult(false, rows, unapproved);
        if (writes.Count == 0) throw new AppException("There are no approved hours that can go into this run.");

        foreach (var (item, units) in writes)
        {
            if (!inputs.TryGetValue(item, out var input)) _db.Add(input = new RunInput { ClientId = run.ClientId, RunId = run.Id, RecurringItemId = item });
            input.Units = units;
        }
        foreach (var day in sent) day.RunId = run.Id;
        run.CalculatedAt = null;
        run.Version++;
        await SaveAsync("attendance.sent-to-payroll", $"{period.Year}/{period.Number}: {rows.Count(x => x.Problem == null)} employee(s), {writes.Sum(w => w.Units):0.##} hours", ct);
        return new SendResult(true, rows, unapproved);
    }

    public async Task TakeBackAsync(Guid runId, CancellationToken ct)
    {
        var run = await DraftAsync(runId, ct);
        var days = await Of<TimesheetDay>().Where(d => d.RunId == runId).ToListAsync(ct);
        if (days.Count == 0) throw new AppException("No hours from timesheets are in this run.");
        var people = days.Select(d => d.EmployeeId).Distinct().ToList();
        var settings = await SettingsRowAsync(ct);
        var codes = new[] { settings.OvertimeCodeId, settings.PremiumCodeId }.OfType<Guid>().ToList();
        var items = await Of<RecurringItem>().Where(i => people.Contains(i.EmployeeId) && codes.Contains(i.TransactionCodeId)).Select(i => i.Id).ToListAsync(ct);
        _db.RemoveRange(await Of<RunInput>().Where(x => x.RunId == runId && items.Contains(x.RecurringItemId)).ToListAsync(ct));
        foreach (var day in days) day.RunId = null;
        run.CalculatedAt = null;
        run.Version++;
        await SaveAsync("attendance.taken-back", $"{days.Count} days", ct);
    }
}
