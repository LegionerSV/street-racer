using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record WayRestriction(long[] Chain, long Target, bool Only);

internal sealed class TrafficTurns
{
    private readonly Dictionary<long, WayRestriction[]> byWay;
    private readonly int historyLimit;

    internal TrafficTurns(WayRestriction[] rules)
    {
        byWay = rules.SelectMany(rule => rule.Chain.Distinct().Select(way => (way, rule)))
            .GroupBy(entry => entry.way).ToDictionary(group => group.Key, group => group.Select(entry => entry.rule).ToArray());
        historyLimit = rules.Select(rule => rule.Chain.Length).DefaultIfEmpty().Max();
    }

    internal void Enter(List<long> history, long way)
    {
        if (historyLimit == 0 || (history.Count > 0 && history[^1] == way)) return;
        while (history.Count >= historyLimit) history.RemoveAt(0);
        history.Add(way);
    }

    internal bool Allows(IReadOnlyList<long> history, long from, long to)
    {
        if (!byWay.TryGetValue(from, out var rules)) return true;
        foreach (var rule in rules)
        for (int count = 1; count <= Math.Min(history.Count, rule.Chain.Length); count++)
        {
            if (!Matches(count, rule.Chain)) continue;
            var next = count < rule.Chain.Length ? rule.Chain[count] : rule.Target;
            if (rule.Only && to != from && to != next) return false;
            if (!rule.Only && count == rule.Chain.Length && to == rule.Target) return false;
        }
        return true;

        bool Matches(int count, long[] chain)
        {
            for (int i = 0; i < count; i++)
                if (history[history.Count - count + i] != chain[i]) return false;
            return true;
        }
    }
}
