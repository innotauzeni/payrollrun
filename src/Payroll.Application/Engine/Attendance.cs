using Payroll.Domain.Entities;

namespace Payroll.Application.Engine;

public sealed record ShiftTimes(TimeOnly Start, TimeOnly End, int BreakMinutes, int GraceMinutes)
{
    public DateTime StartOn(DateOnly date) => date.ToDateTime(Start);
    public DateTime EndOn(DateOnly date) => date.ToDateTime(End).AddDays(End <= Start ? 1 : 0);
    public int PaidMinutes => Math.Max(0, (int)(EndOn(default(DateOnly).AddDays(1)) - StartOn(default(DateOnly).AddDays(1))).TotalMinutes - BreakMinutes);
}

public sealed record AttendanceRules(int MinimumOvertimeMinutes, int RoundMinutes, bool CountEarlyArrival);

public sealed record DayResult(DayStatus Status, DateTime? FirstIn, DateTime? LastOut, decimal NormalHours, decimal OvertimeHours, decimal PremiumHours,
    int LateMinutes, string? Note);

/// <summary>Turns clockings into hours. Pure: the same inputs always give the same day.</summary>
public static class AttendanceCalculator
{
    /// <summary>Clockings closer together than this are one clocking made twice.</summary>
    private const int DoubleSeconds = 120;
    private static readonly TimeSpan Early = TimeSpan.FromHours(4);

    /// <summary>
    /// The moment a working day begins. Each clocking belongs to the day whose window holds it, so a night shift's
    /// morning clock-out stays with the evening it started.
    /// </summary>
    public static DateTime DayStarts(DateOnly date, ShiftTimes? shift, ShiftTimes? previous)
    {
        var previousEnd = previous?.EndOn(date.AddDays(-1));
        if (shift == null)
        {
            var usual = date.ToDateTime(new TimeOnly(4, 0));
            return previousEnd is { } e && e + Early > usual ? e + Early : usual;
        }
        var start = shift.StartOn(date);
        return previousEnd is { } end && end > start - Early ? end + (start - end) / 2 : start - Early;
    }

    private static decimal Hours(double minutes) => Math.Round((decimal)minutes / 60m, 2, MidpointRounding.AwayFromZero);

    public static DayResult Calculate(DateOnly date, ShiftTimes? shift, bool holiday, bool onLeave, IEnumerable<DateTime> clockings, AttendanceRules rules)
    {
        var punches = new List<DateTime>();
        foreach (var at in clockings.OrderBy(x => x))
            if (punches.Count == 0 || (at - punches[^1]).TotalSeconds >= DoubleSeconds) punches.Add(at);

        if (punches.Count == 0)
        {
            var status = onLeave ? DayStatus.Leave : holiday ? DayStatus.Holiday : shift == null ? DayStatus.RestDay : DayStatus.Absent;
            return new DayResult(status, null, null, 0, 0, 0, 0, null);
        }
        if (punches.Count % 2 != 0)
            return new DayResult(DayStatus.Incomplete, punches[0], punches.Count > 1 ? punches[^1] : null, 0, 0, 0, 0,
                $"{punches.Count} clocking(s): one is missing.");

        var note = onLeave ? "Clocked while on leave." : null;
        var premium = holiday || shift == null;
        var late = 0;
        var pairs = new List<(DateTime In, DateTime Out)>();
        for (var i = 0; i < punches.Count; i += 2) pairs.Add((punches[i], punches[i + 1]));
        if (!premium)
        {
            var start = shift!.StartOn(date);
            var after = (int)(punches[0] - start).TotalMinutes;
            if (after > shift.GraceMinutes) late = after;
            if (!rules.CountEarlyArrival)
                pairs = pairs.Select(p => (In: p.In < start ? start : p.In, p.Out)).Where(p => p.Out > p.In).ToList();
        }
        var worked = pairs.Sum(p => (p.Out - p.In).TotalMinutes);
        // someone who did not clock out for the break still had it
        if (!premium && pairs.Count == 1 && worked > shift!.PaidMinutes / 2.0 + shift.BreakMinutes) worked -= shift.BreakMinutes;

        int Counted(double minutes)
        {
            var whole = (int)Math.Floor(minutes);
            return rules.RoundMinutes > 1 ? whole / rules.RoundMinutes * rules.RoundMinutes : whole;
        }

        if (premium)
            return new DayResult(DayStatus.Worked, punches[0], punches[^1], 0, 0, Hours(Counted(worked)), 0,
                holiday ? "Worked on a public holiday." : note ?? "Worked on a rest day.");

        var planned = shift!.PaidMinutes;
        var extra = worked - planned;
        var overtime = extra >= Math.Max(rules.MinimumOvertimeMinutes, 1) ? Counted(extra) : 0;
        return new DayResult(DayStatus.Worked, punches[0], punches[^1], Hours(Math.Min(worked, planned)), Hours(overtime), 0, late,
            note ?? (extra < 0 ? $"{Hours(-extra):0.##} hour(s) short." : null));
    }
}
