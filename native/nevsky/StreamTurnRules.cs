using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record NodeRestriction(long Via, long From, long To, bool Only, string Kind)
{
    internal bool Allows(long way) => Only ? way == To : way != To || Kind == "no_u_turn" && From == To;
}

internal sealed record StreamTurnRules(NodeRestriction[] Nodes, WayRestriction[] Ways)
{
    internal static StreamTurnRules Read(IEnumerable<MapRelation> input)
    {
        var nodes = new List<NodeRestriction>();
        var ways = new List<WayRestriction>();
        foreach (var relation in input)
        {
            if (relation.Tags.GetValueOrDefault("type") != "restriction") continue;
            var kind = relation.Tags.GetValueOrDefault("restriction:motorcar", relation.Tags.GetValueOrDefault("restriction", ""));
            if (kind.Length == 0 || (relation.Tags.GetValueOrDefault("except", "").Split(';', StringSplitOptions.TrimEntries)
                .Any(mode => mode is "motorcar" or "motor_vehicle" or "vehicle"))) continue;
            var from = relation.Members.Where(m => m.Role == "from" && m.Type == "way");
            var to = relation.Members.Where(m => m.Role == "to" && m.Type == "way");
            var via = relation.Members.FirstOrDefault(m => m.Role == "via" && m.Type == "node");
            var chain = relation.Members.Where(m => m.Role == "via" && m.Type == "way").Select(m => m.Ref).ToArray();
            var only = kind.StartsWith("only_", StringComparison.Ordinal);
            foreach (var entry in from)
            foreach (var exit in to)
            {
                if (via != null) nodes.Add(new NodeRestriction(via.Ref, entry.Ref, exit.Ref, only, kind));
                if (chain.Length != 0) ways.Add(new WayRestriction([entry.Ref, .. chain], exit.Ref, only));
            }
        }
        return new StreamTurnRules(nodes.ToArray(), ways.ToArray());
    }
}
