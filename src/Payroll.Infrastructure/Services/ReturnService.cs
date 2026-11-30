using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Payroll.Infrastructure.Services;

public static class CsvText
{
    /// <summary>A CSV cell. Text a spreadsheet would run as a formula is neutralised.</summary>
    public static string Cell(string? value, bool text = true)
    {
        var v = value ?? "";
        if (text && v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }

    public static byte[] Bytes(StringBuilder text) => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
}

/// <summary>Figures for statutory returns, taken only from approved and closed payroll, by pay date.</summary>
public sealed class ReturnService : IReturnService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ISecretProtector _protector;
    private readonly IAuditService _audit;

    public ReturnService(PayrollDbContext db, ICompanyContext company, ISecretProtector protector, IAuditService audit)
    {
        _db = db; _company = company; _protector = protector; _audit = audit;
    }

    private static readonly string[] TextFields = { "employeeNumber", "employeeName", "nationalId", "taxNumber", "nssaNumber" };

    private static readonly Dictionary<string, string> Headings = new()
    {
        ["employeeNumber"] = "Employee number", ["employeeName"] = "Employee name", ["nationalId"] = "National ID", ["taxNumber"] = "Tax number",
        ["nssaNumber"] = "NSSA number", ["payslips"] = "Payslips", ["gross"] = "Gross pay", ["benefits"] = "Benefits", ["taxable"] = "Taxable income",
        ["paye"] = "PAYE", ["aids"] = "AIDS levy", ["totalTax"] = "Total tax", ["insurable"] = "Insurable earnings", ["nssaEmployee"] = "NSSA employee",
        ["nssaEmployer"] = "NSSA employer", ["nssaTotal"] = "NSSA total", ["apwcs"] = "Accident insurance", ["levyBase"] = "Wage bill",
        ["zimdef"] = "ZIMDEF", ["sdl"] = "Standards levy",
    };

    private static string[] Fields(ReturnKind kind) => TextFields.Concat(kind switch
    {
        ReturnKind.Paye => new[] { "gross", "benefits", "taxable", "paye", "aids", "totalTax" },
        ReturnKind.Nssa => new[] { "insurable", "nssaEmployee", "nssaEmployer", "nssaTotal", "apwcs" },
        ReturnKind.Levies => new[] { "levyBase", "zimdef", "sdl" },
        _ => new[] { "payslips", "gross", "benefits", "taxable", "nssaEmployee", "paye", "aids", "totalTax" },
    }).ToArray();

    private static string Title(ReturnKind kind) => kind switch
    {
        ReturnKind.Paye => "PAYE monthly schedule", ReturnKind.Nssa => "NSSA monthly schedule", ReturnKind.Levies => "ZIMDEF and standards levy schedule",
        _ => "Annual employee earnings and tax",
    };

    private static List<ReturnColumn> Standard(ReturnKind kind) => Fields(kind).Select(f => new ReturnColumn(f, Headings[f])).ToList();

    private static void Known(ReturnKind kind)
    {
        if (!Enum.IsDefined(kind)) throw AppException.NotFound("Return");
    }

    // ---- layouts -------------------------------------------------------------------------------------------------
    private async Task<List<ReturnColumn>> ColumnsAsync(ReturnKind kind, CancellationToken ct)
    {
        var company = _company.Require();
        var saved = await _db.ReturnLayouts.AsNoTracking().FirstOrDefaultAsync(l => l.ClientId == company && l.Kind == kind, ct);
        var columns = saved == null ? null : JsonSerializer.Deserialize<List<ReturnColumn>>(saved.ColumnsJson);
        return columns is { Count: > 0 } ? columns : Standard(kind);
    }

    public async Task<LayoutDto> LayoutAsync(ReturnKind kind, CancellationToken ct)
    {
        Known(kind);
        return new LayoutDto(await ColumnsAsync(kind, ct), Standard(kind));
    }

    public async Task<LayoutDto> SaveLayoutAsync(ReturnKind kind, IReadOnlyList<ReturnColumn> columns, CancellationToken ct)
    {
        Known(kind);
        var company = _company.Require();
        if (columns.Count > 60) throw new AppException("At most sixty columns.");
        var fields = Fields(kind);
        // an empty field is a blank column the authority's template may require
        if (columns.Any(c => !string.IsNullOrEmpty(c.Field) && !fields.Contains(c.Field))) throw new AppException("Unknown column.");
        var clean = columns.Select(c => new ReturnColumn(c.Field ?? "", Guard.Required(c.Header, "Column heading", 100))).ToList();
        var row = await _db.ReturnLayouts.FirstOrDefaultAsync(l => l.ClientId == company && l.Kind == kind, ct);
        if (row == null) _db.ReturnLayouts.Add(row = new ReturnLayout { ClientId = company, Kind = kind });
        row.ColumnsJson = JsonSerializer.Serialize(clean);
        _audit.Add("return.columns-saved", $"{kind}: {clean.Count}", company);
        await _db.SaveChangesAsync(ct);
        return await LayoutAsync(kind, ct);
    }

    // ---- figures -------------------------------------------------------------------------------------------------
    private sealed record Person(Guid EmployeeId, Dictionary<string, string> Text, Dictionary<string, decimal> Money);

    private async Task<(List<Person> People, string? Currency, List<string> Currencies, List<string> Warnings)> LoadAsync(ReturnQuery q, Guid? only, CancellationToken ct)
    {
        Known(q.Kind);
        var company = _company.Require();
        if (q.Year is < 2000 or > 2100) throw new AppException("Choose a year between 2000 and 2100.");
        var annual = q.Kind == ReturnKind.Annual;
        if (!annual && q.Month is < 1 or > 12) throw new AppException("Choose a month.");
        var from = new DateOnly(q.Year, annual ? 1 : q.Month, 1);
        var to = annual ? new DateOnly(q.Year, 12, 31) : from.AddMonths(1).AddDays(-1);

        var runs = await (from r in _db.PayrollRuns.AsNoTracking()
                          join p in _db.PayPeriods on r.PayPeriodId equals p.Id
                          where r.ClientId == company && p.PayDate >= @from && p.PayDate <= to
                          select new { r.Id, r.Status, p.PayDate }).ToListAsync(ct);
        var warnings = new List<string>();
        var waiting = runs.Count(r => r.Status is RunStatus.Draft or RunStatus.Submitted);
        if (waiting > 0) warnings.Add($"{waiting} payroll run(s) in this period are not approved and are left out.");
        var released = runs.Where(r => r.Status is RunStatus.Approved or RunStatus.Closed).ToDictionary(r => r.Id, r => r.PayDate);
        var ids = released.Keys.ToList();

        var slips = await _db.Payslips.AsNoTracking().Include(s => s.Totals).Include(s => s.Lines).AsSplitQuery()
            .Where(s => s.ClientId == company && ids.Contains(s.RunId) && (only == null || s.EmployeeId == only)).ToListAsync(ct);
        // pay brought over from an earlier system belongs to the year's totals, not to any month
        var opening = !annual ? new List<OpeningFigure>() : await _db.OpeningFigures.AsNoTracking()
            .Where(o => o.ClientId == company && o.Year == q.Year && (only == null || o.EmployeeId == only)).ToListAsync(ct);
        if (slips.Count == 0 && opening.Count == 0) warnings.Add("There is no approved payroll in this period.");
        if (opening.Count > 0) warnings.Add($"Figures brought forward are included for {opening.Select(o => o.EmployeeId).Distinct().Count()} employee(s).");
        var currencies = slips.SelectMany(s => s.Totals.Select(t => t.Currency)).Concat(opening.Select(o => o.Currency)).Distinct().OrderBy(c => c == "USD" ? 0 : 1).ThenBy(c => c).ToList();
        var currency = string.IsNullOrWhiteSpace(q.Currency) ? currencies.FirstOrDefault() : q.Currency.Trim().ToUpperInvariant();

        var employeeIds = slips.Select(s => s.EmployeeId).Distinct().ToList();
        var everyone = employeeIds.Union(opening.Select(o => o.EmployeeId)).ToList();
        var records = await _db.Employees.AsNoTracking().Where(e => e.ClientId == company && everyone.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);

        var people = new List<Person>();
        var paid = slips.Where(s => s.Totals.Any(t => t.Currency == currency)).ToLookup(s => s.EmployeeId);
        var brought = opening.Where(o => o.Currency == currency).ToLookup(o => o.EmployeeId);
        foreach (var id in paid.Select(g => g.Key).Union(brought.Select(g => g.Key)))
        {
            var group = paid[id].ToList();
            var latest = group.MaxBy(s => released[s.RunId]);
            var record = records[id];
            var totals = group.SelectMany(s => s.Totals).Where(t => t.Currency == currency).ToList();
            var lines = group.SelectMany(s => s.Lines).Where(l => l.Currency == currency).ToList();
            decimal Line(string code) => lines.Where(l => l.Code == code).Sum(l => l.Amount);
            var money = new Dictionary<string, decimal>
            {
                ["payslips"] = group.Count, ["gross"] = totals.Sum(t => t.Earnings), ["benefits"] = totals.Sum(t => t.Benefits),
                ["taxable"] = totals.Sum(t => t.TaxableIncome), ["paye"] = Line("PAYE"), ["aids"] = Line("AIDS"), ["totalTax"] = Line("PAYE") + Line("AIDS"),
                ["insurable"] = totals.Sum(t => t.InsurableEarnings), ["nssaEmployee"] = Line("NSSA"), ["nssaEmployer"] = Line("NSSA-ER"),
                ["nssaTotal"] = Line("NSSA") + Line("NSSA-ER"), ["apwcs"] = Line("APWCS"), ["levyBase"] = totals.Sum(t => t.LevyBase),
                ["zimdef"] = Line("ZIMDEF"), ["sdl"] = Line("SDL"),
            };
            foreach (var o in brought[id])
            {
                money["gross"] += o.Gross; money["benefits"] += o.Benefits; money["taxable"] += o.Taxable; money["nssaEmployee"] += o.NssaEmployee;
                money["paye"] += o.Paye; money["aids"] += o.AidsLevy; money["totalTax"] += o.Paye + o.AidsLevy;
            }
            var protectedId = record.NationalIdProtected;
            people.Add(new Person(id, new Dictionary<string, string>
            {
                ["employeeNumber"] = latest?.EmployeeNumber ?? record.EmployeeNumber, ["employeeName"] = latest?.EmployeeName ?? $"{record.Surname}, {record.FirstName}",
                ["taxNumber"] = (latest == null ? record.TaxNumber : latest.TaxNumber) ?? "", ["nssaNumber"] = (latest == null ? record.NssaNumber : latest.NssaNumber) ?? "", ["nationalId"] = protectedId == null ? "" : _protector.Unprotect(protectedId),
            }, money));
        }
        people = people.OrderBy(p => p.Text["employeeName"]).ThenBy(p => p.Text["employeeNumber"]).ToList();

        var needed = q.Kind == ReturnKind.Nssa ? "nssaNumber" : "taxNumber";
        var without = q.Kind == ReturnKind.Levies ? 0 : people.Count(p => p.Text[needed].Length == 0);
        if (without > 0) warnings.Add($"{without} employee(s) have no {Headings[needed].ToLowerInvariant()}.");
        return (people, currency, currencies, warnings);
    }

    private static string Format(string field, decimal value) => value.ToString(field == "payslips" ? "0" : "0.00", CultureInfo.InvariantCulture);

    private async Task<ReturnDto> BuildAsync(ReturnQuery q, CancellationToken ct)
    {
        var (people, currency, currencies, warnings) = await LoadAsync(q, null, ct);
        var columns = await ColumnsAsync(q.Kind, ct);
        var rows = people.Select(p => new ReturnRow(p.EmployeeId, columns.Select(c =>
            p.Text.TryGetValue(c.Field, out var text) ? text : p.Money.TryGetValue(c.Field, out var value) ? Format(c.Field, value) : "").ToList())).ToList();
        var totals = columns.Select(c => people.Count > 0 && people[0].Money.ContainsKey(c.Field) ? Format(c.Field, people.Sum(p => p.Money[c.Field])) : "").ToList();
        var period = q.Kind == ReturnKind.Annual ? q.Year.ToString() : $"{q.Year}-{q.Month:00}";
        return new ReturnDto($"{Title(q.Kind)} {period}", currency, currencies, columns, rows, totals, warnings);
    }

    public Task<ReturnDto> GetAsync(ReturnQuery q, CancellationToken ct) => BuildAsync(q, ct);

    public async Task<FileResult> CsvAsync(ReturnQuery q, CancellationToken ct)
    {
        var data = await BuildAsync(q, ct);
        if (data.Rows.Count == 0) throw new AppException("There is nothing to download for this period.");
        var text = new StringBuilder();
        text.AppendJoin(',', data.Columns.Select(c => CsvText.Cell(c.Header))).Append("\r\n");
        foreach (var row in data.Rows)
            text.AppendJoin(',', row.Cells.Select((cell, i) => CsvText.Cell(cell, TextFields.Contains(data.Columns[i].Field)))).Append("\r\n");
        _audit.Add("return.downloaded", $"{data.Title} {data.Currency}: {data.Rows.Count} employees", _company.Require());
        await _db.SaveChangesAsync(ct);
        var period = q.Kind == ReturnKind.Annual ? q.Year.ToString() : $"{q.Year}-{q.Month:00}";
        return new FileResult(CsvText.Bytes(text), "text/csv", $"{q.Kind.ToString().ToLowerInvariant()}-{data.Currency}-{period}.csv");
    }

    // ---- certificates ---------------------------------------------------------------------------------------------
    public async Task<FileResult> CertificatesAsync(int year, Guid? employeeId, CancellationToken ct)
    {
        var company = _company.Require();
        var (_, _, currencies, _) = await LoadAsync(new ReturnQuery(ReturnKind.Annual, year, 0, null), employeeId, ct);
        var pages = new Dictionary<Guid, List<(string Currency, Person Person)>>();
        foreach (var currency in currencies)
            foreach (var person in (await LoadAsync(new ReturnQuery(ReturnKind.Annual, year, 0, currency), employeeId, ct)).People)
            {
                if (!pages.TryGetValue(person.EmployeeId, out var list)) pages[person.EmployeeId] = list = new();
                list.Add((currency, person));
            }
        if (pages.Count == 0) throw new AppException($"There is no approved payroll for {year}.");

        var client = await _db.Clients.AsNoTracking().FirstAsync(c => c.Id == company, ct);
        var settings = await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(s => s.ClientId == company, ct);
        var colour = (await GeneralSettingsService.ResolveAsync(_db, company, ct)).PrimaryColor ?? "#0f766e";
        QuestPDF.Settings.License = LicenseType.Community;
        var bytes = Document.Create(document =>
        {
            foreach (var entry in pages.Values.OrderBy(v => v[0].Person.Text["employeeName"]))
                document.Page(page =>
                {
                    var who = entry[0].Person.Text;
                    page.Size(PageSizes.A4);
                    page.Margin(40);
                    page.DefaultTextStyle(t => t.FontSize(10));
                    page.Header().Column(c =>
                    {
                        c.Item().Text(client.TradingName ?? client.Name).FontSize(16).Bold().FontColor(colour);
                        if (client.Address != null) c.Item().Text(client.Address);
                        if (settings?.TaxNumber != null) c.Item().Text($"Employer tax number: {settings.TaxNumber}");
                        c.Item().PaddingTop(10).Text($"Statement of earnings and tax deducted, {year}").FontSize(13).Bold();
                        c.Item().PaddingTop(6).LineHorizontal(2).LineColor(colour);
                    });
                    page.Content().PaddingTop(14).Column(c =>
                    {
                        c.Spacing(14);
                        c.Item().Text($"{who["employeeName"]}  ·  Employee number {who["employeeNumber"]}\nNational ID: {(who["nationalId"].Length > 0 ? who["nationalId"] : "-")}\nTax number: {(who["taxNumber"].Length > 0 ? who["taxNumber"] : "-")}");
                        foreach (var (currency, person) in entry)
                            c.Item().Table(table =>
                            {
                                table.ColumnsDefinition(d => { d.RelativeColumn(); d.ConstantColumn(130); });
                                table.Cell().ColumnSpan(2).Background(colour).Padding(4).Text(currency).Bold().FontColor(Colors.White);
                                foreach (var field in new[] { "payslips", "gross", "benefits", "taxable", "nssaEmployee", "paye", "aids", "totalTax" })
                                {
                                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(Headings[field]);
                                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight()
                                        .Text(person.Money[field].ToString(field == "payslips" ? "0" : "#,##0.00", CultureInfo.InvariantCulture));
                                }
                            });
                        c.Item().PaddingTop(30).Text("Signed for the employer: ______________________        Date: ______________");
                    });
                    page.Footer().AlignCenter().Text("Prepared from payroll records. This is not an official ZIMRA form. Confidential.").FontSize(8).FontColor(Colors.Grey.Darken1);
                });
        }).GeneratePdf();
        _audit.Add("return.certificates-downloaded", $"{year}: {pages.Count} employee(s)", company);
        await _db.SaveChangesAsync(ct);
        return new FileResult(bytes, "application/pdf", $"tax-statement-{year}{(employeeId == null ? "" : "-employee")}.pdf");
    }
}
