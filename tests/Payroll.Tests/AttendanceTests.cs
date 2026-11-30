using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Payroll.Application.Engine;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Services;

namespace Payroll.Tests;

public class AttendanceTests
{
    private static readonly DateOnly Monday = new(2026, 1, 5);
    private static readonly ShiftTimes Day = new(new TimeOnly(8, 0), new TimeOnly(17, 0), 60, 10);
    private static readonly ShiftTimes Night = new(new TimeOnly(22, 0), new TimeOnly(6, 0), 30, 0);
    private static readonly AttendanceRules Rules = new(30, 15, false);

    private static DateTime At(string time, int plusDays = 0) => Monday.AddDays(plusDays).ToDateTime(TimeOnly.Parse(time));

    private static DayResult Work(ShiftTimes? shift, params DateTime[] clockings) => AttendanceCalculator.Calculate(Monday, shift, false, false, clockings, Rules);

    [Fact]
    public void Overtime_lateness_and_breaks_follow_the_shift()
    {
        // 07:30 to 19:10 with no break clocked: early time ignored, an hour's break, 2h10 beyond counts as 2h
        var long_ = Work(Day, At("07:30"), At("19:10"));
        Assert.Equal((DayStatus.Worked, 8m, 2m, 0m, 0), (long_.Status, long_.NormalHours, long_.OvertimeHours, long_.PremiumHours, long_.LateMinutes));
        // clocked out for the break: nothing more is taken off; 20 minutes over is under the minimum
        var split = Work(Day, At("08:00"), At("12:00"), At("13:00"), At("17:20"));
        Assert.Equal((8m, 0m), (split.NormalHours, split.OvertimeHours));
        var late = Work(Day, At("08:45"), At("17:00"));
        Assert.Equal((7.25m, 45), (late.NormalHours, late.LateMinutes));
        Assert.Equal(0, Work(Day, At("08:09"), At("17:00")).LateMinutes);
        // the same clocking made twice counts once
        Assert.Equal(DayStatus.Worked, Work(Day, At("08:00"), At("08:01"), At("17:00")).Status);
        var counted = AttendanceCalculator.Calculate(Monday, Day, false, false, new[] { At("06:00"), At("17:00") }, Rules with { CountEarlyArrival = true });
        Assert.Equal(2m, counted.OvertimeHours);
    }

    [Fact]
    public void Missing_clockings_rest_days_holidays_and_night_shifts()
    {
        Assert.Equal(DayStatus.Incomplete, Work(Day, At("08:00")).Status);
        Assert.Equal(DayStatus.Absent, Work(Day).Status);
        Assert.Equal(DayStatus.RestDay, Work(null).Status);
        Assert.Equal(DayStatus.Leave, AttendanceCalculator.Calculate(Monday, Day, false, true, Array.Empty<DateTime>(), Rules).Status);
        Assert.Equal(DayStatus.Holiday, AttendanceCalculator.Calculate(Monday, Day, true, false, Array.Empty<DateTime>(), Rules).Status);
        Assert.Equal(4.5m, Work(null, At("09:00"), At("13:40")).PremiumHours);
        var holiday = AttendanceCalculator.Calculate(Monday, Day, true, false, new[] { At("08:00"), At("17:00") }, Rules);
        Assert.Equal((9m, 0m, 0m), (holiday.PremiumHours, holiday.NormalHours, holiday.OvertimeHours));

        var night = Work(Night, At("21:55"), At("07:00", 1));
        Assert.Equal((7.5m, 1m), (night.NormalHours, night.OvertimeHours));
        // the morning clock-out belongs to the evening before, even when a rest day follows
        var nextStarts = AttendanceCalculator.DayStarts(Monday.AddDays(1), null, Night);
        Assert.Equal(At("10:00", 1), nextStarts);
        Assert.True(AttendanceCalculator.DayStarts(Monday, Night, null) <= At("21:55"));
        Assert.True(At("07:00", 1) < AttendanceCalculator.DayStarts(Monday.AddDays(1), Night, Night));
    }

    private static (List<Clocking> Rows, int Errors) Read(string text, string name = "clock.csv")
    {
        var (rows, errors) = ClockFile.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)), name);
        return (rows, errors.Count);
    }

    [Fact]
    public void Common_clock_exports_are_read()
    {
        var wanted = new DateTime(2026, 2, 3, 7, 58, 0);
        foreach (var text in new[]
        {
            "EmployeeNumber,DateTime\nE1,2026-02-03 07:58\n",
            "AC-No.;Name;Time\nE1;Rudo;03/02/2026 07:58\n",
            "User ID,Date,Time\n\"E1\",03/02/2026,07:58:00\n",
            "  E1\t2026-02-03 07:58:00\t1\t0\r\n",
        })
        {
            var (rows, errors) = Read(text);
            Assert.Equal(0, errors);
            Assert.Equal(("E1", wanted), (Assert.Single(rows).Code, rows[0].At));
        }
        Assert.Equal(1, Read("EmployeeNumber,DateTime\nE1,yesterday\n").Errors);
        Assert.Equal(1, Read("EmployeeNumber,DateTime\nE1,1999-01-01 08:00\n").Errors);
        Assert.Equal(1, Read("Name,Time\nRudo,08:00\n").Errors);
    }

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task Is(HttpStatusCode expected, Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(expected == response.StatusCode, $"expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static MultipartFormDataContent Csv(string text)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new MultipartFormDataContent { { content, "file", "clock.csv" } };
    }

    [Fact]
    public async Task Clock_data_becomes_overtime_on_the_payslip_and_is_never_paid_twice()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var shift = Id(await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/shifts", new { code = "DAY", name = "Day", start = "08:00:00", end = "17:00:00", breakMinutes = 60, graceMinutes = 10, isActive = true })));
        var pattern = Id(await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/patterns", new { code = "WEEK", name = "Week", days = new Guid?[] { shift, shift, shift, shift, shift, null, null }, isActive = true })));
        await Is(HttpStatusCode.Conflict, w.Officer.DeleteAsync($"/api/v1/attendance/shifts/{shift}"));
        await Ok(w.Officer.PutAsJsonAsync($"/api/v1/attendance/people/{w.Employee}", new { patternId = pattern, clockCode = "77" }));
        var codes = (await Ok(w.Officer.GetAsync("/api/v1/attendance/setup"))).GetProperty("unitCodes");
        var overtimeCode = Id(codes.EnumerateArray().Single(c => c.GetProperty("name").GetString()!.StartsWith("OT ")));
        await Ok(w.Officer.PutAsJsonAsync("/api/v1/attendance/settings", new { minimumOvertimeMinutes = 30, roundMinutes = 15, countEarlyArrival = false, overtimeCodeId = overtimeCode }));

        // Mon 5 Jan: 2h overtime. Tue: one clocking missing. Sat 10 Jan: 4h on a rest day. 999 is nobody.
        const string file = "AC-No,Time\n77,2026-01-05 07:55\n77,2026-01-05 19:00\n77,2026-01-06 08:00\n77,2026-01-10 08:00\n77,2026-01-10 12:00\n999,2026-01-05 08:00\n";
        var checkedOnly = await Ok(w.Officer.PostAsync("/api/v1/attendance/import", Csv(file)));
        Assert.Equal((false, 5), (checkedOnly.GetProperty("imported").GetBoolean(), checkedOnly.GetProperty("punches").GetInt32()));
        Assert.Equal("999", checkedOnly.GetProperty("unknownCodes")[0].GetString());
        Assert.True((await Ok(w.Officer.PostAsync("/api/v1/attendance/import?checkOnly=false", Csv(file)))).GetProperty("imported").GetBoolean());
        Assert.Equal(5, (await Ok(w.Officer.PostAsync("/api/v1/attendance/import?checkOnly=false", Csv(file)))).GetProperty("alreadyThere").GetInt32());

        var range = new { from = "2026-01-01", to = "2026-01-31" };
        Assert.Equal(1, (await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/calculate", range))).GetProperty("incomplete").GetInt32());
        async Task<JsonElement> DayAsync(string date) => (await Ok(w.Officer.GetAsync("/api/v1/attendance/days?from=2026-01-01&to=2026-01-31")))
            .EnumerateArray().Single(d => d.GetProperty("date").GetString() == date);
        Assert.Equal(2m, (await DayAsync("2026-01-05")).GetProperty("overtimeHours").GetDecimal());
        Assert.Equal(4m, (await DayAsync("2026-01-10")).GetProperty("premiumHours").GetDecimal());

        // fixing the missing clocking and working the days out again keeps nothing stale
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/punches", new { employeeId = w.Employee, at = "2026-01-06T18:00:00" }));
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/calculate", range));
        Assert.Equal(1m, (await DayAsync("2026-01-06")).GetProperty("overtimeHours").GetDecimal());
        var approved = await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/approve", new { range.from, range.to, approve = true }));
        Assert.Equal(0, approved.GetProperty("incomplete").GetInt32());

        var run = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[0])))).GetProperty("run"));
        object Send(bool apply) => new { runId = run, range.from, range.to, apply };
        // the rest-day hours have no rate yet, so the whole employee waits
        var blocked = (await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/send", Send(false)))).GetProperty("rows")[0];
        Assert.Contains("rest-day", blocked.GetProperty("problem").GetString());
        await Is(HttpStatusCode.BadRequest, w.Officer.PostAsJsonAsync("/api/v1/attendance/send", Send(true)));

        var premiumCode = Id(await Ok(w.Admin.PostAsJsonAsync("/api/v1/transaction-codes", new { code = "OT2", name = "Rest day work", type = "Earning", method = "RateTimesUnits", taxable = true, isActive = true })));
        await Ok(w.Admin.PostAsJsonAsync($"/api/v1/employees/{w.Employee}/items", new { transactionCodeId = premiumCode, currency = "USD", rate = 20, startDate = "2026-01-01" }));
        await Ok(w.Officer.PutAsJsonAsync("/api/v1/attendance/settings", new { minimumOvertimeMinutes = 30, roundMinutes = 15, countEarlyArrival = false, overtimeCodeId = overtimeCode, premiumCodeId = premiumCode }));
        await Is(HttpStatusCode.Forbidden, w.Approver.PostAsJsonAsync("/api/v1/attendance/send", Send(true)));
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/send", Send(true)));
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/send", Send(true)));   // again: the same totals, not double

        var slip = (await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/calculate", null))).GetProperty("payslips")[0];
        var lines = (await Ok(w.Officer.GetAsync($"/api/v1/payroll-runs/{run}/payslips/{Id(slip)}"))).GetProperty("lines").EnumerateArray().ToList();
        decimal Line(string code) => lines.Single(l => l.GetProperty("code").GetString() == code).GetProperty("amount").GetDecimal();
        Assert.Equal((30m, 80m), (Line("OT"), Line("OT2")));

        var monday = Id(await DayAsync("2026-01-05"));
        object typed = new { normalHours = 8, overtimeHours = 5, premiumHours = 0, note = "Agreed with supervisor" };
        await Is(HttpStatusCode.Conflict, w.Officer.PutAsJsonAsync($"/api/v1/attendance/days/{monday}", typed));
        await Ok(w.Officer.PostAsync($"/api/v1/attendance/take-back/{run}", null));
        Assert.All((await Ok(w.Officer.GetAsync($"/api/v1/payroll-runs/{run}/units"))).EnumerateArray(), u => Assert.Equal(JsonValueKind.Null, u.GetProperty("units").ValueKind));
        await Ok(w.Officer.PutAsJsonAsync($"/api/v1/attendance/days/{monday}", typed));
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/calculate", range));
        Assert.Equal(5m, (await DayAsync("2026-01-05")).GetProperty("overtimeHours").GetDecimal());   // typed hours survive
        Assert.Equal(2m, (await Ok(w.Officer.PostAsync($"/api/v1/attendance/days/{monday}/reset", null))).GetProperty("overtimeHours").GetDecimal());

        // deleting a draft run frees its days
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/approve", new { range.from, range.to, approve = true }));
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/attendance/send", Send(true)));
        await Ok(w.Officer.DeleteAsync($"/api/v1/payroll-runs/{run}"));
        Assert.Equal(JsonValueKind.Null, (await DayAsync("2026-01-05")).GetProperty("runId").ValueKind);

        // another company sees none of it
        var other = await app.CompanyAsync(w.Platform, "Beta");
        Assert.Empty((await Ok(other.Admin.GetAsync("/api/v1/attendance/days?from=2026-01-01&to=2026-01-31"))).EnumerateArray());
        Assert.Empty((await Ok(other.Admin.GetAsync($"/api/v1/attendance/punches?employeeId={w.Employee}&date=2026-01-05"))).EnumerateArray());
        await Is(HttpStatusCode.NotFound, other.Admin.PutAsJsonAsync($"/api/v1/attendance/days/{monday}", typed));
    }
}
