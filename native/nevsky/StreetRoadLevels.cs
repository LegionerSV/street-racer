using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

internal sealed partial class StreetMapBuilder
{
    internal const float TunnelClearance = 5.7f;
    internal const float TunnelWallOffset = .35f;
    internal const float TunnelCutOffset = .55f;

    private sealed class RoadLevels(IReadOnlyDictionary<long, NevaBridgeArt.RoadGrade> riverGrades)
    {
        private const float DeckDepth = .55f;
        private const float RoadClearance = 3.5f;
        private const float ApproachMetersPerDrop = 31.25f;
        internal const float ApproachReach = 320;
        private readonly Slopes raised = new();
        private readonly Slopes lowered = new();
        private readonly Dictionary<long, float> tunnelDepths = new();
        private readonly HashSet<long> tunnelPortals = [];
        private readonly Dictionary<(long Way, long Node), Vector3> portalNormals = new();
        private readonly Dictionary<(long Way, int Segment), List<Approach>> approaches = new();
        private readonly Dictionary<long, StructureSpan> spans = new();
        private readonly Dictionary<long, (float Station, float Offset)[]> bridgeApproaches = new();

        private readonly record struct Link(long To, float Length, RoadPlan Plan, int From, int End);
        private readonly record struct Approach(float Depth, float Reach, float Start, float End);
        private readonly record struct StructureSpan(float Start, float End, float Length, float Offset, bool Reverse);
        private readonly record struct CrossingSample(float UpperStation, float LowerStation, float Gap);
        private readonly record struct Crossing(RoadPlan Upper, RoadPlan Lower, float Clearance, bool PreferCut,
            CrossingSample[] Samples);
        private readonly record struct Correction(RoadPlan Road, float Station, float HalfWidth, float Lift);
        private readonly record struct FixedSpan(RoadPlan Road, float From, float To);

        internal float StructureHeight(RoadPlan road, float station)
        {
            var span = spans[road.Way.Id];
            var along = span.Offset + (span.Reverse ? road.Station[^1] - station : station);
            var height = Mathf.Lerp(span.Start, span.End, along / Math.Max(.05f, span.Length));
            if (!road.Bridge || span.Length < .05f) return height;
            var ramp = Math.Min(span.Length * .40f, 90);
            var rise = Math.Min(6.5f, ramp * .08f / 1.875f);
            var original = height + rise * Smoother(Math.Min(along, span.Length - along) / ramp);
            if (!riverGrades.TryGetValue(road.Way.Id, out var grade)) return original;
            var segment = SegmentAt(road, station);
            var length = road.Station[segment] - road.Station[segment - 1];
            var fraction = (station - road.Station[segment - 1]) / Math.Max(.05f, length);
            var point = road.Points[segment - 1].Lerp(road.Points[segment], Mathf.Clamp(fraction, 0, 1));
            return grade.Height(point, height, original);
        }

        internal float Lift(RoadPlan road, int segment, float fraction)
        {
            var station = Mathf.Lerp(road.Station[segment - 1], road.Station[segment], fraction);
            return LiftAt(road, segment, fraction, station);
        }

        private float LiftAt(RoadPlan road, int segment, float fraction, float station) =>
            raised.At(road, segment, station) - Drop(road, segment, fraction, station);

        private float LiftAt(RoadPlan road, float station)
        {
            var segment = SegmentAt(road, station);
            var fraction = (station - road.Station[segment - 1]) / Math.Max(.05f, road.Station[segment] - road.Station[segment - 1]);
            return LiftAt(road, segment, fraction, station);
        }

        internal bool OpenCut(RoadPlan road, int segment, float fraction)
        {
            if (road.Bridge || road.Tunnel) return false;
            var station = Mathf.Lerp(road.Station[segment - 1], road.Station[segment], fraction);
            return Drop(road, segment, fraction, station) - BridgeApproachOffset(road, station) > .10f;
        }

        internal bool NeedsDenseProfile(RoadPlan road, int segment) => raised.Covers(road, segment) || lowered.Covers(road, segment) ||
            bridgeApproaches.ContainsKey(road.Way.Id) ||
            approaches.ContainsKey((road.Way.Id, segment)) || riverGrades.ContainsKey(road.Way.Id);

        internal float BridgeApproachOffset(RoadPlan road, float station)
        {
            if (!bridgeApproaches.TryGetValue(road.Way.Id, out var anchors)) return 0;
            for (var i = 1; i < anchors.Length; i++)
            {
                var (from, start) = anchors[i - 1];
                var (to, end) = anchors[i];
                if (station > to && i < anchors.Length - 1) continue;
                var fraction = (station - from) / Math.Max(.05f, to - from);
                return Mathf.Lerp(start, end, Smoother(fraction));
            }
            return 0;
        }

        internal float SurfaceHeight(RoadPlan road, float station, Vector3 point, float ground) =>
            riverGrades.TryGetValue(road.Way.Id, out var grade)
                ? grade.Height(point, ground, ground)
                : ground + BridgeApproachOffset(road, station);

        internal bool IsTunnelPortal(long node) => tunnelPortals.Contains(node);

        internal Vector3 PortalNormal(long way, long node, Vector3 normal) =>
            portalNormals.TryGetValue((way, node), out var shared) ? (shared.Dot(normal) < 0 ? -shared : shared) : normal;

        private float Drop(RoadPlan road, int segment, float fraction, float station)
        {
            var depth = tunnelDepths.GetValueOrDefault(road.Way.Id);
            if (approaches.TryGetValue((road.Way.Id, segment), out var entries))
                foreach (var (drop, reach, start, end) in entries)
                {
                    var length = road.Station[segment] - road.Station[segment - 1];
                    var distance = Math.Min(start + length * fraction, end + length * (1 - fraction));
                    depth = Math.Max(depth, drop * (1 - Smoother(distance / reach)));
                }
            return Math.Max(depth, lowered.At(road, segment, station));
        }

        private static float Ramp(float depth) => Math.Clamp(depth * ApproachMetersPerDrop, 100, ApproachReach);

        private sealed class Slopes
        {
            private readonly Dictionary<long, List<(float Station, float HalfWidth, float Lift, float Reach)>> local = new();
            private readonly Dictionary<long, List<(float Distance, float Lift, float Reach)>> connected = new();

            internal bool Covers(RoadPlan road, int segment) => local.ContainsKey(road.Way.Id) ||
                connected.ContainsKey(road.Way.Nodes[segment - 1]) || connected.ContainsKey(road.Way.Nodes[segment]);

            internal float At(RoadPlan road, int segment, float station)
            {
                var result = 0f;
                if (local.TryGetValue(road.Way.Id, out var values))
                    foreach (var (center, halfWidth, lift, reach) in values)
                        result = Math.Max(result, Fade(lift, reach, Math.Abs(station - center) - halfWidth));
                Add(road.Way.Nodes[segment - 1], station - road.Station[segment - 1]);
                Add(road.Way.Nodes[segment], road.Station[segment] - station);
                return result;

                void Add(long id, float offset)
                {
                    if (!connected.TryGetValue(id, out var sources)) return;
                    foreach (var (distance, lift, reach) in sources)
                        result = Math.Max(result, Fade(lift, reach, distance + offset));
                }
            }

            internal void Apply(IReadOnlyList<Correction> corrections, Dictionary<long, List<Link>> links,
                IReadOnlySet<long> fixedNodes, IEnumerable<FixedSpan> fixedSpans)
            {
                if (corrections.Count == 0) return;
                var fixedDistances = DistanceToFixedGeometry(links, fixedNodes, fixedSpans,
                    corrections.Max(item => Reach(item.Lift) + item.HalfWidth));
                foreach (var (road, station, originalHalfWidth, lift) in corrections)
                {
                    var end = SegmentAt(road, station);
                    var limit = Math.Min(DistanceToFixed(end - 1), DistanceToFixed(end));
                    var halfWidth = Math.Min(originalHalfWidth, limit * .5f);
                    var reach = Math.Min(Reach(lift), limit - halfWidth);
                    if (reach < .001f) continue;
                    if (!local.TryGetValue(road.Way.Id, out var values)) local[road.Way.Id] = values = [];
                    values.Add((station, halfWidth, lift, reach));

                    var queue = new PriorityQueue<long, float>();
                    Seed(end - 1);
                    Seed(end);
                    while (queue.TryDequeue(out var node, out var distance))
                    {
                        if (!connected.TryGetValue(node, out var sources)) connected[node] = sources = [];
                        if (sources.Any(source => source.Distance <= distance && source.Lift >= lift && source.Reach >= reach)) continue;
                        sources.RemoveAll(source => source.Distance >= distance && source.Lift <= lift && source.Reach <= reach);
                        sources.Add((distance, lift, reach));
                        foreach (var link in links[node])
                        {
                            var next = distance + link.Length;
                            if (next < reach && !fixedNodes.Contains(link.To)) queue.Enqueue(link.To, next);
                        }
                    }

                    float DistanceToFixed(int i) => Math.Abs(station - road.Station[i]) +
                        fixedDistances.GetValueOrDefault(road.Way.Nodes[i], float.PositiveInfinity);

                    void Seed(int i)
                    {
                        var distance = Math.Abs(station - road.Station[i]) - halfWidth;
                        if (distance < reach && !fixedNodes.Contains(road.Way.Nodes[i])) queue.Enqueue(road.Way.Nodes[i], distance);
                    }
                }
            }

            private static Dictionary<long, float> DistanceToFixedGeometry(Dictionary<long, List<Link>> links,
                IReadOnlySet<long> fixedNodes, IEnumerable<FixedSpan> fixedSpans, float reach)
            {
                var distances = new Dictionary<long, float>();
                var queue = new PriorityQueue<long, float>();
                foreach (var node in fixedNodes) Seed(node, 0);
                foreach (var (road, from, to) in fixedSpans)
                {
                    var end = SegmentAt(road, to);
                    for (var i = SegmentAt(road, from) - 1; i <= end; i++)
                    {
                        var station = road.Station[i];
                        Seed(road.Way.Nodes[i], Math.Max(0, Math.Max(from - station, station - to)));
                    }
                }
                while (queue.TryDequeue(out var node, out var distance))
                {
                    if (distance > distances[node]) continue;
                    foreach (var link in links[node])
                        Seed(link.To, distance + link.Length);
                }
                return distances;

                void Seed(long node, float distance)
                {
                    if (distance >= reach || distance >= distances.GetValueOrDefault(node, float.PositiveInfinity)) return;
                    distances[node] = distance;
                    queue.Enqueue(node, distance);
                }
            }

            private static float Reach(float lift) => Math.Max(35, lift * 25);
            private static float Fade(float lift, float reach, float distance) => lift * (1 - Smoother(distance / reach));
        }

        internal static RoadLevels Find(IEnumerable<RoadPlan> roads, Func<float, float, float> terrain,
            IReadOnlyDictionary<long, NevaBridgeArt.RoadGrade> riverGrades)
        {
            var plans = roads.ToDictionary(road => road.Way.Id);
            var bridges = plans.Values.Where(road => road.Bridge).OrderBy(Layer).ThenBy(road => road.Way.Id).ToArray();
            var result = new RoadLevels(riverGrades);
            var links = new Dictionary<long, List<Link>>();
            foreach (var road in plans.Values)
            for (var i = 1; i < road.Points.Length; i++)
            {
                var from = road.Way.Nodes[i - 1];
                var to = road.Way.Nodes[i];
                var length = road.Station[i] - road.Station[i - 1];
                if (!links.TryGetValue(from, out var fromLinks)) links[from] = fromLinks = [];
                if (!links.TryGetValue(to, out var toLinks)) links[to] = toLinks = [];
                if (length < .05f) continue;
                fromLinks.Add(new Link(to, length, road, i - 1, i));
                toLinks.Add(new Link(from, length, road, i, i - 1));
            }
            result.JoinStructureProfiles(plans.Values, links, terrain);
            result.FitTunnels(plans.Values, links, terrain);
            if (bridges.Length == 0) return result;
            result.FitBridgeApproaches(plans.Values, links, terrain);
            var connections = new Dictionary<(long Upper, long Lower), (Vector3 A, Vector3 B)[]>();
            (Vector3 A, Vector3 B)[] Connections(RoadPlan upper, RoadPlan lower, float radius)
            {
                var pair = (upper.Way.Id, lower.Way.Id);
                if (connections.TryGetValue(pair, out var known)) return known;
                var result = new List<(Vector3 A, Vector3 B)>();
                foreach (var i in new[] { 0, upper.Points.Length - 1 })
                {
                    var source = upper.Way.Nodes[i];
                    var visited = new Dictionary<long, float> { [source] = 0 };
                    var queue = new PriorityQueue<long, float>();
                    queue.Enqueue(source, 0);
                    while (queue.TryDequeue(out var node, out var distance))
                    {
                        if (distance > visited[node]) continue;
                        foreach (var link in links[node])
                        {
                            if (link.Plan == upper || link.Plan == lower || link.Plan.Bridge || link.Plan.Tunnel) continue;
                            var next = distance + link.Length;
                            if (next > radius || next >= visited.GetValueOrDefault(link.To, float.PositiveInfinity)) continue;
                            visited[link.To] = next;
                            queue.Enqueue(link.To, next);
                        }
                    }
                    foreach (var j in new[] { 0, lower.Points.Length - 1 })
                        if (visited.ContainsKey(lower.Way.Nodes[j])) result.Add((upper.Points[i], lower.Points[j]));
                }
                return connections[pair] = result.ToArray();
            }
            var index = new StreamRoadside();
            var bridgeBounds = bridges.Select(road => road.Points.Skip(1).Aggregate(
                new Rect2(Flat(road.Points[0]), Vector2.Zero), (box, p) => box.Expand(Flat(p))).Grow(32)).ToArray();
            foreach (var road in plans.Values)
            {
                for (var segment = 1; segment < road.Points.Length; segment++)
                {
                    if (road.Station[segment] - road.Station[segment - 1] < .8f) continue;
                    var bounds = new Rect2(Flat(road.Points[segment - 1]), Vector2.Zero)
                        .Expand(Flat(road.Points[segment])).Grow(road.Lanes.Width / 2);
                    if (!bridgeBounds.Any(candidate => bounds.Intersects(candidate))) continue;
                    var mesh = Profile(road, segment, terrain, result, corrected: false);
                    for (var i = 1; i < mesh.Length; i++)
                        index.Add(new StreamRoadside.Road(mesh[i - 1], mesh[i], road.Lanes.Width / 2, road.Way.Id,
                            road.Bridge, road.Tunnel, false, false));
                }
            }
            var clearances = new List<Crossing>();
            foreach (var bridge in bridges)
            for (var segment = 1; segment < bridge.Points.Length; segment++)
            {
                var length = bridge.Station[segment] - bridge.Station[segment - 1];
                if (length < .8f) continue;
                var mesh = Profile(bridge, segment, terrain, result, corrected: false);
                for (var i = 1; i < mesh.Length; i++)
                {
                    var a = mesh[i - 1]; var b = mesh[i];
                    foreach (var lower in index.At((a + b) / 2))
                    {
                        var lowerPlan = plans[lower.Way];
                        if (Layer(lowerPlan) >= Layer(bridge)) continue;
                        var overlap = Overlap(a, b, bridge.Lanes.Width / 2 + 1.55f, lower);
                        if (overlap.Count < 3) continue;
                        var joinRadius = Math.Min(40, bridge.Lanes.Width + lowerPlan.Lanes.Width + 4.4f);
                        var nearbyJoins = Connections(bridge, lowerPlan, joinRadius);
                        var line = Flat(b - a);
                        var maxHeight = Number(lowerPlan.Way.Tag("maxheight"), 0);
                        var lowerHere = !lower.Bridge && !lower.Tunnel && maxHeight >= 2;
                        var samples = new List<CrossingSample>(overlap.Count);
                        foreach (var point in overlap)
                        {
                            var t = Math.Clamp(Flat(point - a).Dot(line) / line.LengthSquared(), 0, 1);
                            var p = a.Lerp(b, t);
                            var q = lower.Nearest(point);
                            if (nearbyJoins.Any(join => Flat(p - join.A).LengthSquared() <= joinRadius * joinRadius &&
                                Flat(q - join.B).LengthSquared() <= joinRadius * joinRadius)) continue;
                            var station = bridge.Station[segment - 1] + length * (i - 1 + t) / (mesh.Length - 1);
                            var atBridgeEnd = Math.Min(station, bridge.Station[^1] - station) < Math.Min(12, bridge.Station[^1] * .35f);
                            var atLowerEnd = Math.Min(Flat(q - lowerPlan.Points[0]).LengthSquared(),
                                Flat(q - lowerPlan.Points[^1]).LengthSquared()) < 16 * 16;
                            if (!lowerHere && !lower.Bridge && !lower.Tunnel && atBridgeEnd && atLowerEnd) continue;
                            samples.Add(new CrossingSample(station, StationAt(lowerPlan, q), p.Y - q.Y));
                        }
                        if (samples.Count == 0) continue;
                        var clearance = lowerHere ? Math.Clamp(maxHeight, RoadClearance, 6.5f) : RoadClearance;
                        clearances.Add(new Crossing(bridge, lowerPlan, DeckDepth + clearance + .18f, lowerHere, samples.ToArray()));
                    }
                }
            }
            result.FitClearances(clearances, bridges, plans.Values, links);
            return result;
        }

        private void FitClearances(List<Crossing> crossings, RoadPlan[] bridges, IEnumerable<RoadPlan> plans,
            Dictionary<long, List<Link>> links)
        {
            var tunnelNodes = plans.Where(road => road.Tunnel).SelectMany(road => road.Way.Nodes).ToHashSet();
            var fixedForCuts = tunnelNodes.Concat(bridges.SelectMany(road => road.Way.Nodes)).ToHashSet();
            var cuts = new List<Correction>();
            foreach (var crossing in crossings.Where(crossing => crossing.PreferCut && NeedsCorrection(crossing)))
            {
                var drop = crossing.Samples.Max(sample => crossing.Clearance - sample.Gap);
                cuts.Add(Adjustment(crossing.Lower, crossing.Samples.Select(sample => sample.LowerStation), drop));
            }
            lowered.Apply(cuts, links, fixedForCuts, []);

            foreach (var level in crossings.GroupBy(crossing => Layer(crossing.Upper)).OrderBy(group => group.Key))
            {
                var lifts = new List<Correction>();
                foreach (var crossing in level.Where(NeedsCorrection))
                {
                    var lift = crossing.Samples.Max(sample =>
                        crossing.Clearance - sample.Gap + LiftAt(crossing.Lower, sample.LowerStation));
                    lifts.Add(Adjustment(crossing.Upper, crossing.Samples.Select(sample => sample.UpperStation), lift));
                }
                if (lifts.Count == 0) continue;
                var fixedUnderpasses = crossings.Where(crossing => Layer(crossing.Upper) <= level.Key)
                    .Select(crossing => new FixedSpan(crossing.Lower, crossing.Samples.Min(sample => sample.LowerStation),
                        crossing.Samples.Max(sample => sample.LowerStation)));
                var fixedForLifts = tunnelNodes.Concat(bridges.Where(road => Layer(road) < level.Key)
                    .SelectMany(road => road.Way.Nodes)).ToHashSet();
                raised.Apply(lifts, links, fixedForLifts, fixedUnderpasses);
            }

            bool NeedsCorrection(Crossing crossing) => crossing.Samples.Any(sample => sample.Gap +
                LiftAt(crossing.Upper, sample.UpperStation) - LiftAt(crossing.Lower, sample.LowerStation) < crossing.Clearance - .04f);

            static Correction Adjustment(RoadPlan road, IEnumerable<float> stations, float lift)
            {
                var extent = stations.ToArray();
                var start = extent.Min();
                var end = extent.Max();
                return new Correction(road, (start + end) / 2, (end - start) / 2 + 1, lift);
            }
        }

        private void FitBridgeApproaches(IEnumerable<RoadPlan> plans, Dictionary<long, List<Link>> links, Func<float, float, float> terrain)
        {
            var bridgesAtNode = new Dictionary<long, float>();
            foreach (var (node, options) in links)
            {
                if (!options.Any(link => !link.Plan.Bridge && !link.Plan.Tunnel)) continue;
                foreach (var link in options.Where(link => link.Plan.Bridge || riverGrades.ContainsKey(link.Plan.Way.Id)))
                {
                    var road = link.Plan;
                    var point = road.Points[link.From];
                    var ground = terrain(point.X, point.Z);
                    var offset = (road.Bridge ? StructureHeight(road, road.Station[link.From]) :
                        riverGrades[road.Way.Id].Height(point, ground, ground)) - ground;
                    bridgesAtNode[node] = Math.Max(offset, bridgesAtNode.GetValueOrDefault(node, float.NegativeInfinity));
                }
            }

            foreach (var road in plans.Where(road => !road.Bridge && !road.Tunnel &&
                road.Way.Nodes.Any(node => Math.Abs(bridgesAtNode.GetValueOrDefault(node)) > .01f)))
            {
                var anchors = new List<(float Station, float Offset)>();
                for (var i = 0; i < road.Points.Length; i++)
                {
                    var node = road.Way.Nodes[i];
                    if (i == 0 || i == road.Points.Length - 1 || links[node].Any(link => link.Plan != road))
                        anchors.Add((road.Station[i], bridgesAtNode.GetValueOrDefault(node)));
                }
                bridgeApproaches.Add(road.Way.Id, anchors.ToArray());
            }
        }

        private void JoinStructureProfiles(IEnumerable<RoadPlan> plans, Dictionary<long, List<Link>> links,
            Func<float, float, float> terrain)
        {
            var structures = plans.Where(road => road.Bridge || road.Tunnel).OrderBy(road => road.Way.Id).ToArray();
            var visited = new HashSet<long>();
            foreach (var road in structures)
            {
                var first = road.Way.Nodes[0];
                var last = road.Way.Nodes[^1];
                if (Next(road, first) == null) AddChain(road, first);
                else if (Next(road, last) == null) AddChain(road, last);
            }
            foreach (var road in structures) AddChain(road, road.Way.Nodes[0]);

            RoadPlan? Next(RoadPlan road, long node)
            {
                var connections = links[node];
                if (connections.Count != 2) return null;
                var other = connections[0].Plan == road ? connections[1].Plan : connections[0].Plan;
                return other != road && other.Tunnel == road.Tunnel && other.Bridge == road.Bridge &&
                    Layer(other) == Layer(road) && (other.Way.Nodes[0] == node || other.Way.Nodes[^1] == node) ? other : null;
            }

            void AddChain(RoadPlan seed, long node)
            {
                var chain = new List<(RoadPlan Road, float Offset, bool Reverse)>();
                var start = seed.Points[seed.Way.Nodes[0] == node ? 0 : ^1];
                var end = start;
                var length = 0f;
                for (RoadPlan? road = seed; road != null && visited.Add(road.Way.Id); road = Next(road, node))
                {
                    var reverse = road.Way.Nodes[0] != node;
                    chain.Add((road, length, reverse));
                    length += road.Station[^1];
                    node = road.Way.Nodes[reverse ? 0 : ^1];
                    end = road.Points[reverse ? 0 : ^1];
                }
                var startHeight = terrain(start.X, start.Z);
                var endHeight = terrain(end.X, end.Z);
                foreach (var (road, offset, reverse) in chain)
                    spans[road.Way.Id] = new StructureSpan(startHeight, endHeight, length, offset, reverse);
            }
        }

        private void FitTunnels(IEnumerable<RoadPlan> plans,
            Dictionary<long, List<Link>> links, Func<float, float, float> terrain)
        {
            var seen = new HashSet<long>();
            foreach (var start in plans.Where(plan => plan.Tunnel).OrderBy(plan => plan.Way.Id))
            {
                if (!seen.Add(start.Way.Id)) continue;
                var group = new List<RoadPlan> { start };
                var depth = 0f;
                for (var member = 0; member < group.Count; member++)
                {
                    var road = group[member];
                    for (var i = 1; i < road.Points.Length; i++)
                    {
                        foreach (var point in Profile(road, i, terrain, this, corrected: false))
                            depth = Math.Max(depth, point.Y + 6.5f - terrain(point.X, point.Z));
                    }
                    foreach (var node in road.Way.Nodes)
                    foreach (var link in links[node])
                        if (link.Plan.Tunnel && Layer(link.Plan) == Layer(start) && seen.Add(link.Plan.Way.Id))
                            group.Add(link.Plan);
                }

                var members = group.Select(road => road.Way.Id).ToHashSet();
                var minor = group.All(IsAccessRoad);
                var approachesByPortal = new List<(Dictionary<long, float> Distance, float Limit, float Layer)>();
                foreach (var road in group)
                {
                    foreach (var (node, adjacent) in new[] { (0, 1), (road.Points.Length - 1, road.Points.Length - 2) })
                    {
                        var portal = road.Way.Nodes[node];
                        if (links[portal].Count(link => members.Contains(link.Plan.Way.Id)) != 1) continue;
                        if (FindPortalExit(road, portal, road.Points[adjacent], links[portal]) is not { } exit) continue;
                        var layer = Layer(exit.Plan);
                        var (distance, limit) = ApproachDistances(portal, layer, Ramp(depth), minor, links);
                        approachesByPortal.Add((distance, limit, layer));
                    }
                }
                foreach (var approach in approachesByPortal)
                    depth = Math.Min(depth, approach.Limit / ApproachMetersPerDrop);
                foreach (var road in group) tunnelDepths[road.Way.Id] = depth;
                foreach (var (distance, limit, layer) in approachesByPortal)
                    AddApproach(distance, depth, Math.Min(Ramp(depth), limit), layer, links);
            }
        }

        private Link? FindPortalExit(RoadPlan tunnel, long portal, Vector3 previous, List<Link> options)
        {
            Link? exit = null;
            var score = float.NegativeInfinity;
            foreach (var option in options)
            {
                if (option.Plan.Bridge || option.Plan.Tunnel) continue;
                var point = option.Plan.Points[option.From];
                var alignment = Flat(option.Plan.Points[option.End] - point).Normalized().Dot(Flat(point - previous).Normalized());
                var name = tunnel.Way.Tag("name");
                if (name.Length > 0 && option.Plan.Way.Tag("name") == name) alignment += .5f;
                if (alignment < score || alignment == score && exit is { } current &&
                    (option.Plan.Way.Id, option.To).CompareTo((current.Plan.Way.Id, current.To)) >= 0) continue;
                exit = option;
                score = alignment;
            }
            if (exit is not { } link) return null;
            tunnelPortals.Add(portal);
            var start = link.Plan.Points[link.From];
            var entrance = Lateral(previous, start);
            var shared = entrance;
            var direction = Flat(link.Plan.Points[link.End] - start).Normalized();
            if (direction.Dot(Flat(start - previous).Normalized()) >= .35f)
            {
                shared = (entrance + Lateral(start, link.Plan.Points[link.End])).Normalized();
                shared /= Math.Max(.7f, shared.Dot(entrance));
                portalNormals[(link.Plan.Way.Id, portal)] = shared;
            }
            portalNormals[(tunnel.Way.Id, portal)] = shared;
            return link;
        }

        private static (Dictionary<long, float> Distance, float Limit) ApproachDistances(long portal, float layer, float reach,
            bool minor, Dictionary<long, List<Link>> links)
        {
            var distances = new Dictionary<long, float> { [portal] = 0 };
            var limit = float.PositiveInfinity;
            var queue = new PriorityQueue<long, float>();
            queue.Enqueue(portal, 0);
            while (queue.TryDequeue(out var node, out var distance))
            {
                if (distance > distances[node] || distance >= reach) continue;
                var outgoing = links[node];
                if (minor && outgoing.Any(link => IsSurfaceLink(link, layer) && !IsAccessRoad(link.Plan)))
                {
                    limit = Math.Min(limit, distance);
                    continue;
                }
                foreach (var link in outgoing)
                {
                    if (!IsSurfaceLink(link, layer)) continue;
                    var next = distance + link.Length;
                    if (next >= reach || next >= distances.GetValueOrDefault(link.To, float.PositiveInfinity)) continue;
                    distances[link.To] = next;
                    queue.Enqueue(link.To, next);
                }
            }
            return (distances, limit);
        }

        private void AddApproach(Dictionary<long, float> distances, float depth, float reach, float layer,
            Dictionary<long, List<Link>> links)
        {
            if (depth <= 0 || reach <= 0) return;
            var visited = new HashSet<(long Way, int Segment)>();
            foreach (var (node, distance) in distances)
            {
                if (distance >= reach) continue;
                foreach (var link in links[node])
                {
                    if (!IsSurfaceLink(link, layer)) continue;
                    var segment = (link.Plan.Way.Id, Math.Max(link.From, link.End));
                    if (!visited.Add(segment)) continue;
                    var other = distances.GetValueOrDefault(link.To, float.PositiveInfinity);
                    if (!approaches.TryGetValue(segment, out var values)) approaches[segment] = values = [];
                    values.Add(link.From < link.End ? new Approach(depth, reach, distance, other) : new Approach(depth, reach, other, distance));
                }
            }
        }

        private static bool IsSurfaceLink(Link link, float layer) => !link.Plan.Bridge && !link.Plan.Tunnel && Layer(link.Plan) == layer;

        private static bool IsAccessRoad(RoadPlan road) => road.Way.Tag("highway") is "service" or "track";

        private static float Layer(RoadPlan plan) => float.TryParse(plan.Way.Tag("layer"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var value) && float.IsFinite(value) ? value : plan.Bridge ? 1 : plan.Tunnel ? -1 : 0;

        private static int SegmentAt(RoadPlan road, float station)
        {
            var end = Array.BinarySearch(road.Station, station);
            return Math.Clamp(end < 0 ? ~end : end, 1, road.Station.Length - 1);
        }

        private static float StationAt(RoadPlan plan, Vector3 point)
        {
            var nearest = float.PositiveInfinity;
            var result = 0f;
            for (var i = 1; i < plan.Points.Length; i++)
            {
                var line = Flat(plan.Points[i] - plan.Points[i - 1]);
                if (line.LengthSquared() < .01f) continue;
                var offset = Flat(point - plan.Points[i - 1]);
                var t = Math.Clamp(offset.Dot(line) / line.LengthSquared(), 0, 1);
                var distance = offset.DistanceSquaredTo(line * t);
                if (distance >= nearest) continue;
                nearest = distance;
                result = Mathf.Lerp(plan.Station[i - 1], plan.Station[i], t);
            }
            return result;
        }

        private static List<Vector3> Overlap(Vector3 a, Vector3 b, float halfWidth, StreamRoadside.Road lower)
        {
            var line = Flat(b - a);
            var along = lower.Line.Normalized();
            if (Math.Abs(along.Dot(line.Normalized())) > .985f && !lower.Tunnel) return [];
            var side = new Vector2(along.Y, -along.X);
            var offset = new Vector3(line.Y, 0, -line.X).Normalized() * halfWidth;
            List<Vector3> polygon = [a + offset, b + offset, b - offset, a - offset];
            var discard = new List<List<Vector3>>();
            polygon = StreamMeshClip.Keep(polygon, p => Flat(p - lower.A).Dot(along), discard);
            polygon = StreamMeshClip.Keep(polygon, p => Flat(lower.B - p).Dot(along), discard);
            polygon = StreamMeshClip.Keep(polygon, p => lower.HalfWidth + Flat(p - lower.A).Dot(side), discard);
            return StreamMeshClip.Keep(polygon, p => lower.HalfWidth - Flat(p - lower.A).Dot(side), discard);
        }
    }
}
