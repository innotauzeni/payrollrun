using System.Globalization;
using Payroll.Domain.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Payroll.Infrastructure.Services;

public sealed record PayslipHeading(string Company, string? Address, string? TaxNumber, string PayGroup, DateOnly Start, DateOnly End, DateOnly PayDate,
    string? Message, string Colour);

/// <summary>One A4 page per payslip.</summary>
public static class PayslipPdf
{
    static PayslipPdf() => QuestPDF.Settings.License = LicenseType.Community;

    private static string Money(decimal v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static byte[] Render(PayslipHeading heading, IReadOnlyList<Payslip> slips) => Document.Create(document =>
    {
        foreach (var slip in slips)
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(t => t.FontSize(9.5f));

                page.Header().Column(column =>
                {
                    column.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(heading.Company).FontSize(16).Bold().FontColor(heading.Colour);
                            if (heading.Address != null) c.Item().Text(heading.Address);
                            if (heading.TaxNumber != null) c.Item().Text($"Tax number: {heading.TaxNumber}");
                        });
                        row.ConstantItem(180).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text("PAYSLIP").FontSize(14).Bold();
                            c.Item().AlignRight().Text($"{heading.Start:yyyy-MM-dd} to {heading.End:yyyy-MM-dd}");
                            c.Item().AlignRight().Text($"Pay date: {heading.PayDate:yyyy-MM-dd}");
                        });
                    });
                    column.Item().PaddingTop(8).LineHorizontal(2).LineColor(heading.Colour);
                });

                page.Content().PaddingTop(10).Column(column =>
                {
                    column.Spacing(12);
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c => { c.ConstantColumn(80); c.RelativeColumn(); c.ConstantColumn(80); c.RelativeColumn(); });
                        void Pair(string label, string? value)
                        {
                            table.Cell().PaddingVertical(1).Text(label).FontColor(Colors.Grey.Darken1);
                            table.Cell().PaddingVertical(1).Text(value ?? "-");
                        }
                        Pair("Employee", slip.EmployeeName); Pair("Number", slip.EmployeeNumber);
                        Pair("Department", slip.Department); Pair("Job title", slip.JobTitle);
                        Pair("Tax number", slip.TaxNumber); Pair("NSSA number", slip.NssaNumber);
                        Pair("Pay group", heading.PayGroup); Pair(slip.Number == null ? "" : "Payslip", slip.Number ?? "");
                    });

                    foreach (var total in slip.Totals.OrderBy(t => t.Currency))
                    {
                        var lines = slip.Lines.Where(l => l.Currency == total.Currency).OrderBy(l => l.Position).ToList();
                        column.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c => { c.RelativeColumn(); c.ConstantColumn(110); });
                            table.Cell().ColumnSpan(2).Background(heading.Colour).Padding(4).Text(total.Currency).Bold().FontColor(Colors.White);
                            foreach (var (type, title) in new[]
                                     {
                                         (CodeType.Earning, "Earnings"), (CodeType.Benefit, "Benefits (taxed, not paid out)"),
                                         (CodeType.Deduction, "Deductions"), (CodeType.EmployerContribution, "Paid by the employer"),
                                     })
                            {
                                var group = lines.Where(l => l.Type == type).ToList();
                                if (group.Count == 0) continue;
                                table.Cell().ColumnSpan(2).PaddingTop(5).PaddingHorizontal(4).Text(title).Bold();
                                foreach (var line in group)
                                {
                                    table.Cell().PaddingHorizontal(4).PaddingVertical(1).Text(line.Name);
                                    table.Cell().PaddingHorizontal(4).PaddingVertical(1).AlignRight().Text(Money(line.Amount));
                                }
                            }
                            table.Cell().ColumnSpan(2).PaddingTop(4).LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
                            table.Cell().Padding(4).Text($"Gross {Money(total.Earnings)}   Deductions {Money(total.Deductions)}   Taxable {Money(total.TaxableIncome)}");
                            table.Cell().Padding(4).AlignRight().Text($"NET {Money(total.NetPay)}").FontSize(12).Bold();
                        });
                    }
                    if (heading.Message != null) column.Item().Text(heading.Message).Italic();
                });

                page.Footer().AlignCenter().Text("Confidential").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
    }).GeneratePdf();
}
