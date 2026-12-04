using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

internal sealed partial class StreetMapBuilder
{
    private sealed class RoadLevels
    {
        private const float DeckDepth = .55f;
        private const float RoadClearance = 3.5f;
        private readonly Slopes raised = new();
        private readonly Slopes lowered = new();

        internal float Lift(RoadPlan road, float station) => raised.At(road, station) - lowered.At(road, station);
        internal bool Covered(RoadPlan road) => lowered.Corrections.ContainsKey(road.Way.Id);

        private sealed class Slopes
        {
            internal Dictionary<long, List<(float Station, float HalfWidth, float Lift)>> Corrections { get; } = new();
            private readonly Dictionary<long, float> ends = new();

            internal void Add(RoadPlan road, float station, float halfWidth, float lift)
            {
                if (!Corrections.TryGetValue(road.Way.Id, out var values)) Corrections[road.Way.Id] = values = [];
                values.Add((station, halfWidth, lift));
                AddEnd(road.Way.Nodes[0], Fade(lift, station - halfWidth));
                AddEnd(road.Way.Nodes[^1], Fade(lift, road.Station[^1] - station - halfWidth));
            }

            private void AddEnd(long node, float lift) => ends[node] = Math.Max(lift, ends.GetValueOrDefault(node));

            internal float At(RoadPlan road, float station)
            {
                var result = Math.Max(Fade(ends.GetValueOrDefault(road.Way.Nodes[0]), station),
                    Fade(ends.GetValueOrDefault(road.Way.Nodes[^1]), road.Station[^1] - station));
                if (Corrections.TryGetValue(road.Way.Id, out var values))
                    foreach (var cut in values)
                        result = Math.Max(result, Fade(cut.Lift, Math.Abs(station - cut.Station) - cut.HalfWidth));
                return result;
            }

            private static float Fade(float lift, float distance) => lift * (1 - Smoother(distance / Math.Max(35, lift * 25)));
        }

        internal static RoadLevels Find(StreetMapBuilder builder, IEnumerable<RoadPlan> roads, Func<float, float, float> terrain)
        {
            var plans = roads.ToDictionary(road => road.Way.Id);
            var bridges = plans.Values.Where(road => road.Bridge && road.Way.Tag("bridge") != "movable").ToArray();
            var result = new RoadLevels();
            if (bridges.Length == 0) return result;
            var links = new Dictionary<long, List<(long To, float Length, RoadPlan Plan)>>();
            foreach (var road in plans.Values)
            for (var i = 1; i < road.Points.Length; i++)
            {
                var from = road.Way.Nodes[i - 1];
                var to = road.Way.Nodes[i];
                var length = road.Station[i] - road.Station[i - 1];
                if (!links.TryGetValue(from, out var fromLinks)) links[from] = fromLinks = [];
                if (!links.TryGetValue(to, out var toLinks)) links[to] = toLinks = [];
                fromLinks.Add((to, length, road));
                toLinks.Add((from, length, road));
            }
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
                    var mesh = builder.Profile(road, segment, terrain);
                    for (var i = 1; i < mesh.Length; i++)
                        index.Add(new StreamRoadside.Road(mesh[i - 1], mesh[i], road.Lanes.Width / 2, road.Way.Id,
                            road.Bridge, road.Tunnel, false, false));
                }
            }
            foreach (var bridge in bridges)
            for (var segment = 1; segment < bridge.Points.Length; segment++)
            {
                var length = bridge.Station[segment] - bridge.Station[segment - 1];
                if (length < .8f) continue;
                var mesh = builder.Profile(bridge, segment, terrain);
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
                        var minStation = float.PositiveInfinity;
                        var maxStation = float.NegativeInfinity;
                        var deficit = 0f;
                        var maxHeight = lowerPlan.Way.Tag("covered") == "yes" ? Number(lowerPlan.Way.Tag("maxheight"), 0) : 0;
                        var lowerHere = !lower.Bridge && !lower.Tunnel && maxHeight >= 2;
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
                            if (!lower.Bridge && !lower.Tunnel && atBridgeEnd && atLowerEnd) continue;
                            if (lowerHere) station = StationAt(lowerPlan, q);
                            minStation = Math.Min(minStation, station);
                            maxStation = Math.Max(maxStation, station);
                            var clearance = lowerHere ? Math.Clamp(maxHeight, RoadClearance, 6.5f) : RoadClearance;
                            deficit = Math.Max(deficit, q.Y - p.Y + DeckDepth + clearance + .18f);
                        }
                        if (deficit > .04f)
                            (lowerHere ? result.lowered : result.raised).Add(lowerHere ? lowerPlan : bridge,
                                (minStation + maxStation) / 2, (maxStation - minStation) / 2 + 1, deficit);
                    }
                }
            }
            return result;
        }

        private static float Layer(RoadPlan plan) => float.TryParse(plan.Way.Tag("layer"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var value) && float.IsFinite(value) ? value : plan.Bridge ? 1 : plan.Tunnel ? -1 : 0;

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
