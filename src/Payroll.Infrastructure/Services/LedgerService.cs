using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

public sealed class LedgerService : ILedgerService
{
    private static readonly (string Code, string Name, CodeType Type)[] Statutory =
    {
        ("LOAN", "Loan repayments", CodeType.Deduction), ("UNPAID", "Unpaid leave", CodeType.Earning), ("PAYE", "PAYE", CodeType.Deduction), ("AIDS", "AIDS levy", CodeType.Deduction), ("NSSA", "NSSA pension (employee)", CodeType.Deduction),
        ("NSSA-ER", "NSSA pension (employer)", CodeType.EmployerContribution), ("APWCS", "Accident insurance (employer)", CodeType.EmployerContribution),
        ("ZIMDEF", "ZIMDEF levy (employer)", CodeType.EmployerContribution), ("SDL", "Standards development levy (employer)", CodeType.EmployerContribution),
    };

    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public LedgerService(PayrollDbContext db, ICompanyContext company, IAuditService audit) { _db = db; _company = company; _audit = audit; }

    /// <summary>Every code that can reach a journal, with its accounts. A code's own ledger account is the default.</summary>
    public async Task<IReadOnlyList<LedgerCodeDto>> MappingsAsync(CancellationToken ct)
    {
        var company = _company.Require();
        var saved = await _db.GlMappings.AsNoTracking().Where(m => m.ClientId == company).ToDictionaryAsync(m => m.Code, ct);
        var codes = await _db.TransactionCodes.AsNoTracking().Where(c => c.ClientId == company && c.Type != CodeType.Benefit).ToListAsync(ct);

        LedgerCodeDto Row(string code, string name, string type, bool debit, bool credit, string? fallback)
        {
            var m = saved.GetValueOrDefault(code);
            return new LedgerCodeDto(code, name, type, debit ? m?.DebitAccount ?? fallback : null,
                credit ? m?.CreditAccount ?? (debit ? null : fallback) : null, debit, credit);
        }
        var rows = new List<LedgerCodeDto> { Row(PayrollJournal.NetPay, "Net pay owed to employees", "Control", false, true, null) };
        rows.AddRange(codes.OrderBy(c => c.Type).ThenBy(c => c.Code).Select(c => Row(c.Code, c.Name, c.Type.ToString(),
            c.Type is CodeType.Earning or CodeType.EmployerContribution, c.Type is CodeType.Deduction or CodeType.EmployerContribution, c.GlAccount)));
        // unpaid leave reduces an expense, so it takes an expense account
        rows.AddRange(Statutory.Select(s => Row(s.Code, s.Name, s.Type.ToString(), s.Type is CodeType.EmployerContribution or CodeType.Earning,
            s.Type != CodeType.Earning, null)));
        return rows;
    }

    public async Task<LedgerCodeDto> SaveMappingAsync(string code, SaveMappingRequest r, CancellationToken ct)
    {
        var company = _company.Require();
        var row = (await MappingsAsync(ct)).FirstOrDefault(m => m.Code == code) ?? throw AppException.NotFound("Code");
        var mapping = await _db.GlMappings.FirstOrDefaultAsync(m => m.ClientId == company && m.Code == row.Code, ct);
        if (mapping == null) _db.GlMappings.Add(mapping = new GlMapping { ClientId = company, Code = row.Code });
        mapping.DebitAccount = row.NeedsDebit ? Guard.Optional(r.DebitAccount, "Expense account", 50) : null;
        mapping.CreditAccount = row.NeedsCredit ? Guard.Optional(r.CreditAccount, "Account", 50) : null;
        _audit.Add("ledger.mapping-saved", $"{row.Code}: debit {mapping.DebitAccount}, credit {mapping.CreditAccount}", company);
        await _db.SaveChangesAsync(ct);
        return (await MappingsAsync(ct)).First(m => m.Code == code);
    }

    private async Task<(Journal Journal, PayrollRun Run, PayPeriod Period)> BuildAsync(Guid runId, CancellationToken ct)
    {
        var company = _company.Require();
        var run = await _db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId && r.ClientId == company, ct)
            ?? throw AppException.NotFound("Payroll run");
        if (run.Status is not (RunStatus.Approved or RunStatus.Closed)) throw new AppException("The journal is available once the run is approved.");
        var period = await _db.PayPeriods.AsNoTracking().FirstAsync(p => p.Id == run.PayPeriodId, ct);
        var lines = await (from l in _db.PayslipLines.AsNoTracking()
                           join s in _db.Payslips on l.PayslipId equals s.Id
                           where l.ClientId == company && s.RunId == runId
                           select new { l.Code, l.Type, l.Currency, l.Amount, s.CostCentre }).ToListAsync(ct);
        var accounts = (await MappingsAsync(ct)).ToDictionary(m => m.Code, m => new Accounts(m.DebitAccount, m.CreditAccount));
        return (PayrollJournal.Build(lines.Select(l => new JournalSource(l.Code, l.Type, l.Currency, l.CostCentre, l.Amount)), accounts), run, period);
    }

    public async Task<Journal> JournalAsync(Guid runId, CancellationToken ct) => (await BuildAsync(runId, ct)).Journal;

    public async Task<FileResult> JournalCsvAsync(Guid runId, CancellationToken ct)
    {
        var (journal, run, period) = await BuildAsync(runId, ct);
        if (journal.Missing.Count > 0) throw new AppException($"Set the ledger accounts first: {string.Join("; ", journal.Missing.Take(6))}.");
        var text = new StringBuilder("Date,Reference,Account,CostCentre,Description,Currency,Debit,Credit\r\n");
        string Money(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        var reference = $"PAY-{period.Year}-{period.Number:00}";
        foreach (var l in journal.Lines)
            text.AppendJoin(',', period.PayDate.ToString("yyyy-MM-dd"), reference, CsvText.Cell(l.Account), CsvText.Cell(l.CostCentre), CsvText.Cell(l.Description),
                l.Currency, Money(l.Debit), Money(l.Credit)).Append("\r\n");
        _audit.Add("ledger.journal-downloaded", reference, run.ClientId);
        await _db.SaveChangesAsync(ct);
        return new FileResult(CsvText.Bytes(text), "text/csv", $"journal-{period.Year}-{period.Number}.csv");
    }
}
