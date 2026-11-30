using Payroll.Domain.Entities;

namespace Payroll.Application.Engine;

public sealed record PeriodDates(int Number, DateOnly Start, DateOnly End);

/// <summary>The pay periods of a year. Pure: no database, no clock.</summary>
public static class PeriodCalendar
{
    /// <summary>
    /// Monthly: calendar months. Daily: each day. Weekly and fortnightly: blocks counted from the anchor date; a block
    /// belongs to the year in which it ends, so most years have 52 (or 26) periods and some have one more.
    /// </summary>
    public static IReadOnlyList<PeriodDates> For(PayFrequency frequency, int year, DateOnly? anchor)
    {
        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        switch (frequency)
        {
            case PayFrequency.Monthly:
                return Enumerable.Range(1, 12)
                    .Select(m => new PeriodDates(m, new DateOnly(year, m, 1), new DateOnly(year, m, DateTime.DaysInMonth(year, m)))).ToList();
            case PayFrequency.Daily:
                return Enumerable.Range(0, last.DayNumber - first.DayNumber + 1)
                    .Select(i => new PeriodDates(i + 1, first.AddDays(i), first.AddDays(i))).ToList();
            default:
                if (anchor == null) throw new ArgumentException("Weekly and fortnightly calendars need an anchor date.", nameof(anchor));
                var length = frequency == PayFrequency.Weekly ? 7 : 14;
                // days from 1 January to the first period end on or after it
                var anchorEnd = anchor.Value.DayNumber + length - 1;
                var offset = ((anchorEnd - first.DayNumber) % length + length) % length;
                var periods = new List<PeriodDates>();
                for (var end = first.AddDays(offset); end <= last; end = end.AddDays(length))
                    periods.Add(new PeriodDates(periods.Count + 1, end.AddDays(1 - length), end));
                return periods;
        }
    }
}
