using Payroll.Application.Engine;
using Payroll.Domain.Entities;

namespace Payroll.Tests;

public class PeriodCalendarTests
{
    [Fact]
    public void Monthly_periods_cover_a_leap_year()
    {
        var periods = PeriodCalendar.For(PayFrequency.Monthly, 2028, null);
        Assert.Equal(12, periods.Count);
        Assert.Equal(new DateOnly(2028, 2, 29), periods[1].End);
        Assert.Equal(new DateOnly(2028, 12, 31), periods[11].End);
    }

    [Theory]
    [InlineData(PayFrequency.Weekly, 7, 2027, "2026-01-05")]
    [InlineData(PayFrequency.Weekly, 7, 2027, "2030-06-12")]
    [InlineData(PayFrequency.Fortnightly, 14, 2027, "2027-01-01")]
    [InlineData(PayFrequency.Fortnightly, 14, 2028, "2026-11-30")]
    public void Weekly_periods_follow_the_anchor_without_gaps(PayFrequency frequency, int days, int year, string anchorText)
    {
        var anchor = DateOnly.Parse(anchorText);
        var periods = PeriodCalendar.For(frequency, year, anchor);
        var next = PeriodCalendar.For(frequency, year + 1, anchor);

        Assert.All(periods, p => Assert.Equal(days - 1, p.End.DayNumber - p.Start.DayNumber));
        Assert.All(periods, p => Assert.Equal(0, (p.Start.DayNumber - anchor.DayNumber) % days));
        Assert.All(periods, p => Assert.Equal(year, p.End.Year));
        Assert.True(periods[0].End < new DateOnly(year, 1, 1).AddDays(days));
        for (var i = 1; i < periods.Count; i++) Assert.Equal(periods[i - 1].End.AddDays(1), periods[i].Start);
        Assert.Equal(periods[^1].End.AddDays(1), next[0].Start);
        Assert.Equal(Enumerable.Range(1, periods.Count), periods.Select(p => p.Number));
    }

    [Fact]
    public void Daily_periods_are_one_per_day() => Assert.Equal(365, PeriodCalendar.For(PayFrequency.Daily, 2027, null).Count);
}
