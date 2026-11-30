using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>A company's numbering; the platform operator with no company chosen sees the platform's own.</summary>
public sealed class NumberingService : INumberingService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public NumberingService(PayrollDbContext db, ICallerScope scope, ICompanyContext company, IAuditService audit)
    {
        _db = db; _scope = scope; _company = company; _audit = audit;
    }

    /// <summary>Whose numbering is meant: Guid.Empty is the platform.</summary>
    private Guid Owner()
    {
        try { return _company.Require(); }
        catch (AppException ex) when (ex.Status == 400 && _scope.IsUnrestricted) { return Guid.Empty; }
    }

    private static IReadOnlyList<DocumentTypes.Default> Kinds(Guid owner) =>
        owner == Guid.Empty ? new[] { DocumentTypes.PlatformInvoice } : DocumentTypes.Company;

    private static SequenceDto ToDto(DocumentSequence s, DocumentTypes.Default d)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var next = s.ResetsYearly && s.Year < today.Year ? 1 : s.LastNumber + 1;
        return new SequenceDto(d.Type, d.Label, s.Prefix, s.Suffix, s.Padding, next, s.IsAutomatic, s.ResetsYearly, Numbering.Format(s, next, today),
            d.Type == DocumentTypes.Employee);
    }

    public async Task<IReadOnlyList<SequenceDto>> ListAsync(CancellationToken ct)
    {
        var owner = Owner();
        var rows = await _db.DocumentSequences.AsNoTracking().Where(s => s.ClientId == owner).ToDictionaryAsync(s => s.Type, ct);
        return Kinds(owner).Select(d => ToDto(rows.GetValueOrDefault(d.Type) ?? Numbering.New(owner, d), d)).ToList();
    }

    public async Task<SequenceDto> SaveAsync(string type, SaveSequenceRequest r, CancellationToken ct)
    {
        var owner = Owner();
        var kind = Kinds(owner).FirstOrDefault(d => d.Type == type) ?? throw AppException.NotFound("Numbering");
        var prefix = (r.Prefix ?? "").Trim();
        var suffix = (r.Suffix ?? "").Trim();
        foreach (var part in new[] { prefix, suffix })
        {
            var plain = part.Replace("{YYYY}", "").Replace("{YY}", "").Replace("{MM}", "");
            if (part.Length > 20 || !Regex.IsMatch(plain, @"^[A-Za-z0-9 ./_-]*\z"))
                throw new AppException("A prefix or suffix has at most 20 letters, digits, spaces, dots, slashes or dashes, and {YYYY}, {YY} or {MM}.");
        }
        // a spreadsheet would run text starting like this as a formula
        if (prefix.StartsWith('-')) throw new AppException("A prefix cannot start with a dash.");
        if (r.Padding is < 1 or > 12) throw new AppException("Padding is 1 to 12 digits.");
        if (r.NextNumber is < 1 or > 999_999_999_999) throw new AppException("The next number is 1 or more.");
        if (r.ResetsYearly && !(prefix + suffix).Contains("{YY")) throw new AppException("A count that restarts each year needs {YYYY} or {YY}, or numbers would repeat.");
        var row = await _db.DocumentSequences.FirstOrDefaultAsync(s => s.ClientId == owner && s.Type == type, ct);
        if (row == null) _db.DocumentSequences.Add(row = Numbering.New(owner, kind));
        var year = DateTime.UtcNow.Year;
        var restarted = row.ResetsYearly && row.Year < year;
        var sameSeries = prefix == row.Prefix && suffix == row.Suffix;
        if (sameSeries && !restarted && r.NextNumber <= row.LastNumber)
            throw new AppException($"{row.LastNumber} has been used, so the next number is at least {row.LastNumber + 1}. Change the prefix to start again.");
        row.Prefix = prefix; row.Suffix = suffix; row.Padding = r.Padding; row.LastNumber = r.NextNumber - 1; row.ResetsYearly = r.ResetsYearly;
        row.Year = year; row.IsAutomatic = type != DocumentTypes.Employee || r.Automatic;
        _audit.Add("numbering.saved", $"{kind.Label}: {Numbering.Format(row, r.NextNumber, DateOnly.FromDateTime(DateTime.UtcNow))} next", owner == Guid.Empty ? null : owner);
        await _db.SaveChangesAsync(ct);
        return ToDto(row, kind);
    }
}
