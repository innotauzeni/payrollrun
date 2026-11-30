using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;

namespace Payroll.Infrastructure.Persistence;

/// <summary>
/// Hands out numbers. The count is raised by one statement, which holds the row until the surrounding transaction ends:
/// two people cannot be given the same number, and a record that is not saved gives its number back.
/// Call it inside a transaction, and save the context afterwards.
/// </summary>
public static class Numbering
{
    public static string Format(DocumentSequence s, long number, DateOnly date)
    {
        string Fill(string text) => text.Replace("{YYYY}", date.Year.ToString("0000")).Replace("{YY}", (date.Year % 100).ToString("00"))
            .Replace("{MM}", date.Month.ToString("00"));
        return Fill(s.Prefix) + number.ToString().PadLeft(s.Padding, '0') + Fill(s.Suffix);
    }

    public static DocumentSequence New(Guid owner, DocumentTypes.Default d) => new()
    {
        ClientId = owner, Type = d.Type, Prefix = d.Prefix, Padding = d.Padding, ResetsYearly = d.ResetsYearly, Year = DateTime.UtcNow.Year,
    };

    public static async Task<IReadOnlyList<string>> IssueAsync(PayrollDbContext db, Guid owner, string type, int count, DateOnly date, CancellationToken ct)
    {
        if (count <= 0) return Array.Empty<string>();
        var found = db.DocumentSequences.Local.FirstOrDefault(s => s.ClientId == owner && s.Type == type && db.Entry(s).State == EntityState.Added)
            ?? await db.DocumentSequences.AsNoTracking().FirstOrDefaultAsync(s => s.ClientId == owner && s.Type == type, ct);
        long last;
        if (found == null)
        {
            // a company from before numbering existed: its row is saved along with the first record
            found = New(owner, DocumentTypes.Find(type) ?? throw new AppException($"There is no numbering for {type}."));
            found.Year = date.Year;
            found.LastNumber = last = count;
            db.DocumentSequences.Add(found);
        }
        else if (db.Entry(found).State == EntityState.Added) last = found.LastNumber += count;
        else
        {
            var id = found.Id;
            var year = date.Year;
            if (found.ResetsYearly)
                await db.DocumentSequences.Where(s => s.Id == id && s.Year < year)
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastNumber, 0L).SetProperty(s => s.Year, year), ct);
            await db.DocumentSequences.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastNumber, s => s.LastNumber + count), ct);
            found = await db.DocumentSequences.AsNoTracking().FirstAsync(s => s.Id == id, ct);
            last = found.LastNumber;
        }
        return Enumerable.Range(0, count).Select(i => Format(found, last - count + 1 + i, date)).ToList();
    }
}
