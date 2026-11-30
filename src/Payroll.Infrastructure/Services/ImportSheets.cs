using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Payroll.Application.Abstractions;

namespace Payroll.Infrastructure.Services;

/// <summary>One filled row of an import sheet, read strictly.</summary>
internal sealed class SheetRow
{
    public required string Sheet { get; init; }
    public required int Number { get; init; }
    public required Dictionary<string, XLCellValue> Cells { get; init; }

    public string? Text(string column)
    {
        if (!Cells.TryGetValue(column, out var v) || v.IsBlank) return null;
        var text = v.Type switch
        {
            XLDataType.Number => v.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture),
            XLDataType.DateTime => v.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            XLDataType.Error => throw new RuleException(column, "The cell holds an Excel error."),
            _ => v.ToString(CultureInfo.InvariantCulture),
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    public DateOnly? Date(string column)
    {
        if (Cells.TryGetValue(column, out var v))
        {
            if (v.Type == XLDataType.DateTime) return DateOnly.FromDateTime(v.GetDateTime());
            // a date typed into a number-formatted cell arrives as Excel's day count
            if (v.Type == XLDataType.Number && v.GetNumber() is > 1 and < 80000) return DateOnly.FromDateTime(DateTime.FromOADate(v.GetNumber()));
        }
        var text = Text(column);
        if (text == null) return null;
        return DateOnly.TryParseExact(text, new[] { "yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "d/M/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new RuleException(column, $"'{text}' is not a date. Use yyyy-MM-dd.");
    }

    public decimal? Amount(string column)
    {
        if (Cells.TryGetValue(column, out var v) && v.Type == XLDataType.Number) return decimal.Round((decimal)v.GetNumber(), 4);
        var text = Text(column);
        if (text == null) return null;
        // commas are accepted only as thousands separators, so "1250,50" is refused instead of read as 125050
        return Regex.IsMatch(text, @"^(\d+|\d{1,3}(,\d{3})+)(\.\d+)?$")
               && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
            ? n : throw new RuleException(column, $"'{text}' is not a number.");
    }

    public T Choice<T>(string column, T otherwise) where T : struct, Enum
    {
        var text = Text(column);
        if (text == null) return otherwise;
        return Enum.GetNames<T>().Contains(text, StringComparer.OrdinalIgnoreCase)
            ? Enum.Parse<T>(text, true) : throw new RuleException(column, $"Use one of: {string.Join(", ", Enum.GetNames<T>())}.");
    }
}

internal static class Sheets
{
    private const int MaxRows = 5000;

    public static void Header(IXLWorksheet sheet, string[] columns)
    {
        for (var i = 0; i < columns.Length; i++)
        {
            sheet.Column(i + 1).Style.NumberFormat.Format = "@";   // text: account numbers keep their leading zeros
            sheet.Column(i + 1).Width = Math.Max(14, columns[i].Length + 4);
            sheet.Cell(1, i + 1).SetValue(columns[i]);
        }
        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
    }

    public static List<SheetRow> Read(IXLWorkbook book, string name, IReadOnlyCollection<string> known, IReadOnlyCollection<string> required, List<ImportError> errors)
    {
        if (!book.TryGetWorksheet(name, out var sheet)) return new List<SheetRow>();
        var last = sheet.LastRowUsed()?.RowNumber() ?? 0;
        if (last > MaxRows + 1) throw new AppException($"The {name} sheet has more than {MaxRows} rows. Split the file.");

        var columns = new Dictionary<int, string>();
        foreach (var cell in sheet.Row(1).CellsUsed())
        {
            var text = cell.GetString().Trim();
            var match = known.FirstOrDefault(k => k.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (match == null) errors.Add(new ImportError(name, 1, text, "Unknown column. Use the template's headings."));
            else if (columns.ContainsValue(match)) errors.Add(new ImportError(name, 1, text, "This column appears twice."));
            else columns[cell.Address.ColumnNumber] = match;
        }
        foreach (var missing in required.Where(r => !columns.ContainsValue(r))) errors.Add(new ImportError(name, 1, missing, "This column is missing."));
        if (errors.Count > 0) return new List<SheetRow>();

        var rows = new List<SheetRow>();
        for (var number = 2; number <= last; number++)
        {
            var cells = new Dictionary<string, XLCellValue>();
            var formula = false;
            foreach (var (index, column) in columns)
            {
                var cell = sheet.Cell(number, index);
                if (cell.HasFormula) { errors.Add(new ImportError(name, number, column, "Formulas are not accepted. Paste the values.")); formula = true; continue; }
                if (!cell.Value.IsBlank) cells[column] = cell.Value;
            }
            if (!formula && cells.Count > 0) rows.Add(new SheetRow { Sheet = name, Number = number, Cells = cells });
        }
        return rows;
    }
}
