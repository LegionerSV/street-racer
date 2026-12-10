using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

internal static class StreamRoutes
{
    private const float MinLength = 2000;
    private sealed record Edge(RoadInfo Road, Vector3[] Points, float Length);
    private sealed record SearchStep(Edge Edge, float Distance, long[] History, SearchStep? Previous);

    internal static RaceInfo[] Create(RoadInfo[] roads, WayRestriction[] rules, Vector3 center, Func<Vector3, bool> covered,
        CancellationToken token)
    {
        var edges = roads.Where(r => r.Category is not ("service" or "living_street" or "track") && r.Points.Length >= 2)
            .Select(r => new Edge(r, r.Points.Select(CityData.Point).ToArray(), new TravelPath(r.Points).Length))
            .Where(e => Usable(e, covered)).ToDictionary(e => e.Road.Id);
        var candidates = edges.Values.Where(e => !e.Road.Bridge && !e.Road.Tunnel && Flat(e.Points[0] - center).LengthSquared() < 300 * 300)
            .OrderBy(e => Flat(e.Points[0] - center).LengthSquared()).ThenBy(e => e.Road.Id, StringComparer.Ordinal)
            .DistinctBy(e => (e.Road.Way, e.Road.From)).Take(6);
        var turns = new TrafficTurns(rules);
        RaceInfo? sprint = null, circuit = null;
        foreach (var first in candidates)
        {
            token.ThrowIfCancellationRequested();
            var reachable = Search(first, 4600, [], null, null);
            var targets = reachable.Values.Where(step => step.Distance >= MinLength - 20)
                .OrderBy(step => Math.Abs(step.Distance - 2500)).ThenBy(step => step.Edge.Road.Id, StringComparer.Ordinal)
                .DistinctBy(step => (Mathf.FloorToInt(step.Edge.Points[^1].X / 300), Mathf.FloorToInt(step.Edge.Points[^1].Z / 300)))
                .Take(14);
            foreach (var target in targets)
            {
                token.ThrowIfCancellationRequested();
                var path = Path(target);
                sprint ??= MakeRoute(path, false);
                if (circuit == null)
                {
                    var forbidden = path.SelectMany(e => new[] { (e.Road.From, e.Road.To), (e.Road.To, e.Road.From) }).ToHashSet();
                    var visited = path.Skip(1).Select(e => e.Road.From).ToHashSet();
                    var back = Search(target.Edge, 4000, target.History, forbidden, visited, first);
                    if (back.TryGetValue(first.Road.From, out var last))
                        circuit = MakeRoute(path.Concat(Path(last).Skip(1)).ToArray(), true);
                }
                if (sprint != null && circuit != null) return [sprint, circuit];
            }
        }
        return new[] { sprint, circuit }.OfType<RaceInfo>().ToArray();

        Dictionary<long, SearchStep> Search(Edge start, float limit, long[] previousWays,
            HashSet<(long, long)>? excluded, HashSet<long>? visited, Edge? closedAt = null)
        {
            var queue = new PriorityQueue<SearchStep, (float Distance, int Order)>();
            var costs = new Dictionary<(string Road, string History), float>();
            var destinations = new Dictionary<long, SearchStep>();
            var nextOrder = 0;
            Insert(start, start.Length, previousWays, null);
            while (queue.TryDequeue(out var step, out _))
            {
                if (nextOrder % 64 == 0) token.ThrowIfCancellationRequested();
                if (step.Distance > costs[Key(step)]) continue;
                var road = step.Edge.Road;
                if (closedAt != null && road.To == closedAt.Road.From && step.Previous != null)
                {
                    if (road.Next.Contains(closedAt.Road.Id) && turns.Allows(step.History, road.Way, closedAt.Road.Way))
                    {
                        destinations[road.To] = step;
                        return destinations;
                    }
                    continue;
                }
                destinations.TryAdd(road.To, step);
                foreach (var id in road.Next)
                {
                    if (!edges.TryGetValue(id, out var other) || other.Road.To == start.Road.From && closedAt == null ||
                        excluded?.Contains((other.Road.From, other.Road.To)) == true || visited?.Contains(other.Road.To) == true ||
                        !turns.Allows(step.History, road.Way, other.Road.Way)) continue;
                    var distance = step.Distance + other.Length;
                    if (distance <= limit) Insert(other, distance, step.History, step);
                }
            }
            return destinations;

            void Insert(Edge edge, float distance, long[] previous, SearchStep? prior)
            {
                var history = previous.ToList();
                turns.Enter(history, edge.Road.Way);
                var step = new SearchStep(edge, distance, history.ToArray(), prior);
                var key = Key(step);
                if (costs.TryGetValue(key, out var best) && best <= distance) return;
                costs[key] = distance;
                queue.Enqueue(step, (distance, nextOrder++));
            }
        }

        static (string, string) Key(SearchStep value) => (value.Edge.Road.Id, string.Join(',', value.History));
    }

    private static Edge[] Path(SearchStep last)
    {
        var route = new List<Edge>();
        for (SearchStep? step = last; step != null; step = step.Previous) route.Add(step.Edge);
        route.Reverse();
        return route.ToArray();
    }

    private static bool Usable(Edge edge, Func<Vector3, bool> covered)
    {
        var points = edge.Points;
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i];
            if (!p.IsFinite() || !covered(p)) return false;
            if (i == 0) continue;
            var delta = p - points[i - 1];
            if (Math.Abs(delta.Y) > .38f * Math.Max(1, Flat(delta).Length())) return false;
        }
        return true;
    }

    private static RaceInfo? MakeRoute(Edge[] path, bool circuit)
    {
        var first = path[0].Road;
        var nodes = new HashSet<long> { first.From };
        for (var i = 0; i < path.Length; i++)
            if (!nodes.Add(path[i].Road.To) && !(circuit && i == path.Length - 1 && path[i].Road.To == first.From)) return null;
        var raw = path.SelectMany((edge, i) => edge.Points.Skip(i == 0 ? 0 : 1)).ToArray();
        if (raw.Length < 2) return null;
        var points = new List<Vector3> { raw[0] };
        for (var i = 1; i < raw.Length - 1; i++)
        {
            var u = Flat(raw[i] - raw[i - 1]); var v = Flat(raw[i + 1] - raw[i]);
            if (Flat(raw[i] - points[^1]).LengthSquared() > 65 * 65 || Math.Abs(u.Normalized().Cross(v.Normalized())) > .1f)
                points.Add(raw[i]);
        }
        points.Add(raw[^1]);
        var length = 0f;
        for (var i = 1; i < points.Count; i++) length += points[i].DistanceTo(points[i - 1]);
        if (length < MinLength || circuit && (Flat(points[0] - points[^1]).LengthSquared() > .01f || RingArea(points) < length * length * .005f))
            return null;
        if (Intersects(points, circuit)) return null;
        var kind = circuit ? "circuit" : "sprint";
        uint hash = 2166136261;
        foreach (var edge in path)
            foreach (var c in $"{edge.Road.Way}/{edge.Road.From}/{edge.Road.To};") hash = unchecked((hash ^ c) * 16777619);
        var digits = "0123456789abcdefghijklmnopqrstuvwxyz";
        var shortId = "";
        do { shortId = digits[(int)(hash % 36)] + shortId; hash /= 36; } while (hash > 0);
        var route = new RaceInfo($"{kind}-{first.Way}-{first.From}-{first.To}-{shortId}", kind,
            circuit ? "Ночной круг" : "Через район", circuit ? 3 : 1, length,
            points.Select(StreetMapBuilder.ArrayPoint).ToArray(), path.Select(e => e.Road.Id).ToArray());
        var travel = new TravelPath(route.Points);
        var gates = RaceGateSite.Along(route, travel, RaceTurn.Along(travel, route), path.Select(edge => edge.Road));
        return route with { GateSites = gates };
    }

    private static float RingArea(List<Vector3> points)
    {
        var origin = points[0];
        var area = 0f;
        for (var i = 1; i < points.Count; i++) area += Flat(points[i - 1] - origin).Cross(Flat(points[i] - origin));
        return Math.Abs(area) * .5f;
    }

    private static bool Intersects(List<Vector3> points, bool circuit)
    {
        for (var i = 1; i < points.Count; i++)
        for (var j = i + 2; j < points.Count; j++)
        {
            if (circuit && i == 1 && j == points.Count - 1) continue;
            var a = points[i - 1]; var b = points[i]; var c = points[j - 1]; var d = points[j];
            var u = Flat(b - a); var v = Flat(d - c);
            var offset = Flat(c - a);
            var cross = u.Cross(v);
            if (Math.Abs(cross) <= .000001f) continue;
            var t = offset.Cross(v) / cross; var s = offset.Cross(u) / cross;
            if (t is >= -.000001f and <= 1.000001f && s is >= -.000001f and <= 1.000001f &&
                Math.Abs(Mathf.Lerp(a.Y, b.Y, t) - Mathf.Lerp(c.Y, d.Y, s)) < 4) return true;
        }
        return false;
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
