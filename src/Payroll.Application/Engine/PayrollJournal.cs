using Payroll.Domain.Entities;

namespace Payroll.Application.Engine;

public sealed record JournalSource(string Code, CodeType Type, string Currency, string? CostCentre, decimal Amount);
public sealed record Accounts(string? Debit, string? Credit);
public sealed record JournalLine(string Account, string? CostCentre, string Description, string Currency, decimal Debit, decimal Credit);
/// <summary>Missing lists the accounts still to be set; the journal is complete only when it is empty.</summary>
public sealed record Journal(IReadOnlyList<JournalLine> Lines, IReadOnlyList<string> Missing);

/// <summary>
/// Turns payslip amounts into a balanced journal:
/// earnings are debited to expense and credited to net pay; deductions move from net pay to what is owed;
/// employer contributions are an expense and a debt. Benefits are not cash and are left out.
/// </summary>
public static class PayrollJournal
{
    public const string NetPay = "NETPAY";

    public static Journal Build(IEnumerable<JournalSource> sources, IReadOnlyDictionary<string, Accounts> accounts)
    {
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var postings = new List<JournalLine>();

        string Account(string code, bool debit)
        {
            var found = accounts.TryGetValue(code, out var a) ? debit ? a.Debit : a.Credit : null;
            if (!string.IsNullOrWhiteSpace(found)) return found;
            var side = code == NetPay ? "account" : debit ? "expense account" : "amount owed account";
            missing.Add($"{code}: {side}");
            return $"?{code}";
        }

        var net = new Dictionary<string, decimal>();
        foreach (var s in sources.Where(s => s.Amount != 0 && s.Type != CodeType.Benefit))
        {
            if (s.Type is CodeType.Earning or CodeType.EmployerContribution)
                postings.Add(new JournalLine(Account(s.Code, debit: true), s.CostCentre, s.Code, s.Currency, s.Amount, 0));
            if (s.Type is CodeType.Deduction or CodeType.EmployerContribution)
                postings.Add(new JournalLine(Account(s.Code, debit: false), null, s.Code, s.Currency, 0, s.Amount));
            if (s.Type == CodeType.Earning) net[s.Currency] = net.GetValueOrDefault(s.Currency) + s.Amount;
            if (s.Type == CodeType.Deduction) net[s.Currency] = net.GetValueOrDefault(s.Currency) - s.Amount;
        }
        foreach (var (currency, amount) in net.Where(n => n.Value != 0))
            postings.Add(new JournalLine(Account(NetPay, debit: false), null, "Net pay", currency, amount < 0 ? -amount : 0, amount > 0 ? amount : 0));

        postings = postings.Select(p => p.Debit < 0 ? p with { Debit = 0, Credit = -p.Debit } : p.Credit < 0 ? p with { Credit = 0, Debit = -p.Credit } : p).ToList();
        var lines = postings
            .GroupBy(p => (p.Currency, p.Account, p.CostCentre, p.Description, IsDebit: p.Debit != 0))
            .Select(g => new JournalLine(g.Key.Account, g.Key.CostCentre, g.Key.Description, g.Key.Currency, g.Sum(x => x.Debit), g.Sum(x => x.Credit)))
            .OrderBy(l => l.Currency, StringComparer.Ordinal).ThenByDescending(l => l.Debit != 0).ThenBy(l => l.Account, StringComparer.Ordinal)
            .ThenBy(l => l.CostCentre, StringComparer.Ordinal).ThenBy(l => l.Description, StringComparer.Ordinal).ToList();
        return new Journal(lines, missing.ToList());
    }
}
