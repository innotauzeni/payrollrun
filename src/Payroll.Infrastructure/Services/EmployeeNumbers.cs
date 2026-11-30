using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

internal static class EmployeeNumbers
{
    /// <summary>The next employee number nobody has yet. Call inside a transaction.</summary>
    public static async Task<string> NextAsync(PayrollDbContext db, Guid company, Func<string, bool> taken, CancellationToken ct)
    {
        if (await db.DocumentSequences.AsNoTracking().AnyAsync(s => s.ClientId == company && s.Type == DocumentTypes.Employee && !s.IsAutomatic, ct))
            throw new RuleException("EmployeeNumber", "EmployeeNumber is required.");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // numbers typed by hand earlier are stepped over
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var next = (await Numbering.IssueAsync(db, company, DocumentTypes.Employee, 1, today, ct))[0];
            if (!taken(next)) return next;
        }
        throw new RuleException("EmployeeNumber", "No free employee number was found. Raise the next number under Document numbering.");
    }
}
