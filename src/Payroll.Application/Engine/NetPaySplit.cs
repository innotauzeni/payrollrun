using Payroll.Domain.Entities;

namespace Payroll.Application.Engine;

public sealed record SplitRule<T>(T Account, SplitType Type, decimal Value);

public static class NetPaySplit
{
    /// <summary>
    /// Divides one currency's net pay: fixed amounts first, then percentages of the whole net, and what is left to the
    /// remainder account. Nobody gets more than is left, and the parts always add up to the net.
    /// </summary>
    public static IReadOnlyList<(T Account, decimal Amount)> Divide<T>(decimal net, IReadOnlyList<SplitRule<T>> rules)
    {
        if (net <= 0 || rules.Count == 0) return Array.Empty<(T, decimal)>();
        var result = new List<(T, decimal)>();
        var left = net;
        foreach (var rule in rules.Where(r => r.Type != SplitType.Remainder).OrderBy(r => r.Type == SplitType.Amount ? 0 : 1))
        {
            var wanted = rule.Type == SplitType.Amount ? rule.Value : PayCalculator.Round(net * rule.Value / 100);
            var amount = Math.Min(PayCalculator.Round(wanted), left);
            if (amount <= 0) continue;
            left -= amount;
            result.Add((rule.Account, amount));
        }
        if (left > 0) result.Add((rules.First(r => r.Type == SplitType.Remainder).Account, left));
        return result;
    }
}
