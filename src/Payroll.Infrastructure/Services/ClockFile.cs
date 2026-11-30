using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Payroll.Application.Abstractions;

namespace Payroll.Infrastructure.Services;

public sealed record Clocking(int Line, string Code, DateTime At);

/// <summary>
/// Reads a clocking machine's export: Excel, CSV or tab-separated text. Columns are found by their headings; a file
/// without headings has the person's number first and the date and time next.
/// </summary>
public static class ClockFile
{
    private const int MaxRows = 100_000;
    private const int MaxErrors = 200;

    private static readonly string[] CodeNames =
        { "employeenumber", "employeeno", "empno", "enno", "acno", "userid", "pin", "badge", "badgenumber", "clockcode", "personid", "employeeid", "user", "id", "no" };
    private static readonly string[] BothNames = { "datetime", "timestamp", "checktime", "punchtime", "clocktime", "dateandtime" };

    // slashed dates are read day first, as written in Zimbabwe
    private static readonly string[] Formats =
    {
        "yyyy-MM-dd H:mm:ss", "yyyy-MM-dd H:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy/MM/dd H:mm:ss", "yyyy/MM/dd H:mm", "d/M/yyyy H:mm:ss", "d/M/yyyy H:mm",
        "d/M/yyyy h:mm:ss tt", "d/M/yyyy h:mm tt", "d-M-yyyy H:mm:ss", "d-M-yyyy H:mm", "yyyy-MM-dd h:mm:ss tt", "yyyy-MM-dd h:mm tt",
    };

    public static (List<Clocking> Rows, List<ImportError> Errors) Read(Stream file, string fileName)
    {
        var lines = fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? Excel(file) : Text(file);
        var rows = new List<Clocking>();
        var errors = new List<ImportError>();
        if (lines.Count == 0) return (rows, errors);

        static string Plain(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z]", "");
        var head = lines[0].Cells.Select(Plain).ToList();
        int Find(IEnumerable<string> names) => names.Select(n => head.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        var code = Find(CodeNames);
        int both = Find(BothNames), date = head.IndexOf("date"), time = head.IndexOf("time");
        var start = 1;
        if (code < 0)
        {
            // no headings: a first line that already reads as a clocking
            if (lines[0].Cells.Count < 2 || head.Any(h => h is "date" or "time" or "name"))
                return (rows, new List<ImportError> { new("File", lines[0].Number, "", "The column with the employee or clock number was not found.") });
            code = 0; start = 0; both = -1;
            if (When(lines[0].Cells[1]) != null) both = 1;
            else { date = 1; time = 2; }
        }
        else if (both < 0 && date < 0) both = time;   // one column called Time that holds both
        if (both < 0 && (date < 0 || time < 0))
            return (rows, new List<ImportError> { new("File", lines[0].Number, "", "The date and time columns were not found.") });

        var latest = DateTime.UtcNow.AddDays(2);
        foreach (var (number, cells) in lines.Skip(start))
        {
            if (errors.Count >= MaxErrors) break;
            string Cell(int i) => i >= 0 && i < cells.Count ? cells[i].Trim() : "";
            var who = Cell(code);
            var text = both >= 0 ? Cell(both)
                // a separate date may carry an empty time of day, and a separate time an empty date
                : Cell(date).Split(' ', 'T')[0] + " " + Regex.Replace(Cell(time), @"^\d{4}-\d{2}-\d{2}[ T]", "");
            if (who.Length == 0 && text.Trim().Length == 0) continue;
            if (who.Length == 0) { errors.Add(new ImportError("File", number, "Number", "The employee or clock number is missing.")); continue; }
            var at = When(text);
            if (at == null) { errors.Add(new ImportError("File", number, "Date and time", $"'{text.Trim()}' is not a date and time. Use yyyy-MM-dd HH:mm.")); continue; }
            if (at.Value.Year < 2000 || at > latest) { errors.Add(new ImportError("File", number, "Date and time", $"{at:yyyy-MM-dd HH:mm} is not a believable time. Check the machine's clock.")); continue; }
            rows.Add(new Clocking(number, who, at.Value));
        }
        return (rows, errors);
    }

    private static DateTime? When(string text) =>
        DateTime.TryParseExact(text.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowInnerWhite, out var at) ? at : null;

    private static List<(int Number, List<string> Cells)> Text(Stream file)
    {
        using var reader = new StreamReader(file, Encoding.UTF8, true);
        var content = reader.ReadToEnd();
        if (content.Contains('\0')) throw new AppException("Upload a CSV, text or .xlsx file.");
        var all = content.Split('\n');
        if (all.Length > MaxRows + 1) throw new AppException($"The file has more than {MaxRows:N0} lines. Split it.");
        var first = all.FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        var separator = first.Contains('\t') ? '\t' : first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
        var lines = new List<(int, List<string>)>();
        for (var i = 0; i < all.Length; i++)
        {
            if (all[i].Trim().Length == 0) continue;
            var cells = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;
            foreach (var c in all[i].TrimEnd('\r'))
            {
                if (c == '"') quoted = !quoted;
                else if (c == separator && !quoted) { cells.Add(cell.ToString().Trim()); cell.Clear(); }
                else cell.Append(c);
            }
            cells.Add(cell.ToString().Trim());
            lines.Add((i + 1, cells));
        }
        return lines;
    }

    private static List<(int Number, List<string> Cells)> Excel(Stream file)
    {
        try
        {
            using var book = new XLWorkbook(file);
            var sheet = book.Worksheets.First();
            var last = sheet.LastRowUsed()?.RowNumber() ?? 0;
            if (last > MaxRows + 1) throw new AppException($"The sheet has more than {MaxRows:N0} rows. Split it.");
            var width = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
            if (width > 100) throw new AppException("The sheet has too many columns.");
            var lines = new List<(int, List<string>)>();
            for (var r = 1; r <= last; r++)
            {
                var cells = new List<string>();
                for (var c = 1; c <= width; c++)
                {
                    var cell = sheet.Cell(r, c);
                    if (cell.HasFormula) throw new AppException($"Row {r} holds a formula. Paste the values.");
                    var v = cell.Value;
                    cells.Add(v.Type switch
                    {
                        // Excel keeps times with a fraction of a second to spare, so round to the second
                        XLDataType.DateTime => v.GetDateTime().AddMilliseconds(500).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                        XLDataType.TimeSpan => v.GetTimeSpan().Add(TimeSpan.FromMilliseconds(500)).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
                        XLDataType.Number => v.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture),
                        XLDataType.Blank => "",
                        _ => v.ToString(CultureInfo.InvariantCulture).Trim(),
                    });
                }
                if (cells.Any(x => x.Length > 0)) lines.Add((r, cells));
            }
            return lines;
        }
        catch (AppException) { throw; }
        catch (Exception) { throw new AppException("The file could not be read. Upload a CSV, text or .xlsx file."); }
    }
}
