namespace Payroll.Application.Engine;

public static class WorkingDays
{
    /// <summary>Monday to Friday between two dates inclusive, less the holidays.</summary>
    public static int Count(DateOnly from, DateOnly to, IReadOnlySet<DateOnly> holidays)
    {
        var days = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Contains(d)) days++;
        return days;
    }

    /// <summary>Whole months completed between two dates.</summary>
    public static int CompletedMonths(DateOnly from, DateOnly to)
    {
        if (to < from) return 0;
        // a month is complete on the day before the same date in the next month
        var end = to.AddDays(1);
        var months = (end.Year - from.Year) * 12 + end.Month - from.Month;
        if (from.AddMonths(months) > end) months--;
        return Math.Max(0, months);
    }
}
