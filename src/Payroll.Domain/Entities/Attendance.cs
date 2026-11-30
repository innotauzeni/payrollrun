namespace Payroll.Domain.Entities;

/// <summary>Planned working hours. An end at or before the start means the shift finishes the next day.</summary>
public class Shift : CodedItem
{
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public int BreakMinutes { get; set; }
    /// <summary>Arriving this much after the start is not counted as late.</summary>
    public int GraceMinutes { get; set; }
}

/// <summary>The usual week: which shift each weekday has. No shift = rest day.</summary>
public class WorkPattern : CodedItem
{
    public Guid? Monday { get; set; }
    public Guid? Tuesday { get; set; }
    public Guid? Wednesday { get; set; }
    public Guid? Thursday { get; set; }
    public Guid? Friday { get; set; }
    public Guid? Saturday { get; set; }
    public Guid? Sunday { get; set; }

    public Guid? On(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => Monday, DayOfWeek.Tuesday => Tuesday, DayOfWeek.Wednesday => Wednesday, DayOfWeek.Thursday => Thursday,
        DayOfWeek.Friday => Friday, DayOfWeek.Saturday => Saturday, _ => Sunday,
    };
}

/// <summary>How one employee's attendance is read.</summary>
public class AttendanceProfile : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid? PatternId { get; set; }
    /// <summary>The number the clocking machine knows the person by, when it is not the employee number.</summary>
    public string? ClockCode { get; set; }
}

/// <summary>One day that differs from the usual week.</summary>
public class RosterDay : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Null = rest day.</summary>
    public Guid? ShiftId { get; set; }
}

/// <summary>One clocking, in the company's local time.</summary>
public class ClockPunch : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTime At { get; set; }
    /// <summary>Who typed it in; null when it came from a file.</summary>
    public string? EnteredBy { get; set; }
}

public enum DayStatus { Worked, Absent, Incomplete, RestDay, Holiday, Leave }

/// <summary>What one employee did on one day. Approved hours can be sent to a payroll run.</summary>
public class TimesheetDay : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public string? ShiftName { get; set; }
    public DayStatus Status { get; set; }
    public DateTime? FirstIn { get; set; }
    public DateTime? LastOut { get; set; }
    public decimal NormalHours { get; set; }
    /// <summary>Beyond the shift on a working day.</summary>
    public decimal OvertimeHours { get; set; }
    /// <summary>Worked on a rest day or public holiday.</summary>
    public decimal PremiumHours { get; set; }
    public int LateMinutes { get; set; }
    public string? Note { get; set; }
    /// <summary>Hours typed by a person; recalculating leaves them alone.</summary>
    public bool IsManual { get; set; }
    public bool IsApproved { get; set; }
    public string? ApprovedBy { get; set; }
    /// <summary>The payroll run the hours were sent to.</summary>
    public Guid? RunId { get; set; }
}

public class AttendanceSettings : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    /// <summary>Less than this after a shift is not overtime.</summary>
    public int MinimumOvertimeMinutes { get; set; } = 30;
    /// <summary>Overtime is counted down to whole steps of this length.</summary>
    public int RoundMinutes { get; set; } = 15;
    public bool CountEarlyArrival { get; set; }
    /// <summary>The per-unit earnings the two kinds of hours are paid through.</summary>
    public Guid? OvertimeCodeId { get; set; }
    public Guid? PremiumCodeId { get; set; }
}
