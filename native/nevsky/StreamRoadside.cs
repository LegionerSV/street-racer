using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class StreamRoadside
{
    private const float CellSize = 24;
    private readonly Dictionary<Vector2I, List<Road>> cells = new();
    internal List<Road> Roads { get; } = [];

    internal readonly record struct Road(Vector3 A, Vector3 B, float HalfWidth, long Way, bool Bridge, bool Tunnel,
        bool WalkLeft, bool WalkRight, bool OpenCut = false)
    {
        internal Vector2 Line => Flat(B - A);
        internal Vector3 Nearest(Vector3 point) => A.Lerp(B, Mathf.Clamp(Flat(point - A).Dot(Line) / Line.LengthSquared(), 0, 1));
    }

    internal void Add(Road road)
    {
        if (road.Line.LengthSquared() < .01f) return;
        Roads.Add(road);
        var margin = Vector2.One * (road.HalfWidth + 18);
        var a = Flat(road.A); var b = Flat(road.B);
        var min = Key(a.Min(b) - margin); var max = Key(a.Max(b) + margin);
        for (var x = min.X; x <= max.X; x++)
        for (var z = min.Y; z <= max.Y; z++)
        {
            var key = new Vector2I(x, z);
            if (!cells.TryGetValue(key, out var roads)) cells[key] = roads = [];
            roads.Add(road);
        }
    }

    internal IReadOnlyList<Road> At(Vector3 point) => cells.TryGetValue(Key(Flat(point)), out var roads) ? roads : [];

    internal IEnumerable<Road> Around(Vector3 point, float distance)
    {
        var min = Key(Flat(point) - Vector2.One * distance);
        var max = Key(Flat(point) + Vector2.One * distance);
        var seen = new HashSet<Road>();
        for (var x = min.X; x <= max.X; x++)
        for (var z = min.Y; z <= max.Y; z++)
            if (cells.TryGetValue(new Vector2I(x, z), out var candidates))
                foreach (var road in candidates)
                    if (seen.Add(road)) yield return road;
    }

    internal bool Occupied(Vector3 point, float margin, long skip = 0)
    {
        foreach (var road in At(point))
        {
            if (road.Tunnel || road.Way == skip) continue;
            var nearest = road.Nearest(point);
            if (Math.Abs(nearest.Y - point.Y) < 2 && Flat(nearest - point).Length() < road.HalfWidth + margin) return true;
        }
        return false;
    }

    internal Vector3 SnapParkEdge(Vector3 point, Vector3 along)
    {
        var direction = Flat(along).Normalized();
        var closest = float.PositiveInfinity;
        var result = point;
        foreach (var road in At(point))
        {
            if (road.Bridge || road.Tunnel || Math.Abs(road.Line.Normalized().Dot(direction)) < .8f) continue;
            var relative = Flat(point - road.A);
            var t = relative.Dot(road.Line) / road.Line.LengthSquared();
            if (t < 0 || t > 1) continue;
            var projected = road.A.Lerp(road.B, t);
            var distance = Flat(point - projected).Length();
            if (distance > road.HalfWidth + 1.8f || distance >= closest) continue;
            var normal = new Vector2(road.Line.Y, -road.Line.X).Normalized();
            var left = normal.Dot(relative) > 0;
            var sidewalk = left ? road.WalkLeft : road.WalkRight;
            var offset = road.HalfWidth + (sidewalk ? 1.58f : .40f);
            var p = new Vector3(normal.X, 0, normal.Y) * (left ? offset : -offset);
            closest = distance;
            result = projected + p + Vector3.Up * (sidewalk ? .1f : 0);
        }
        return result;
    }

    internal float NearTunnelPortal(Vector3 point, float ground)
    {
        var height = ground;
        foreach (var road in At(point))
        {
            if (!road.Tunnel) continue;
            var nearest = road.Nearest(point);
            var depth = ground - nearest.Y;
            if (depth < .05f || !road.OpenCut && depth > 5.1f) continue;
            var across = Flat(point - nearest).Length();
            var edge = road.HalfWidth + .4f;
            if (across >= edge + 3.4f) continue;
            var low = Mathf.Lerp(nearest.Y - .22f, ground, Mathf.SmoothStep(edge, edge + 3.4f, across));
            height = Math.Min(height, low);
        }
        return height;
    }

    internal bool FacesWater(Vector3 bank, Vector3 shore, long way) =>
        !Around(bank.Lerp(shore, .5f), Flat(shore - bank).Length() / 2 + 2).Any(road => road.Way != way && !road.Tunnel &&
            Covered(bank, shore with { Y = bank.Y }, road, road.HalfWidth + .25f, 1.5f, out _, out _));

    internal IEnumerable<(Vector3 A, Vector3 B)> FreeSpans(Vector3 a, Vector3 b, long skip = 0, bool bridge = false,
        IReadOnlyList<StreamJunctions.Crossing>? crossings = null, float margin = .22f)
    {
        List<(float Start, float End)> spans = [(0, 1)];
        var delta = b - a;
        foreach (var road in At(a.Lerp(b, .5f)))
        {
            if (road.Tunnel || road.Way == skip) continue;
            var width = road.HalfWidth + (bridge && road.Bridge ? 1.55f : margin);
            if (Covered(a, b, road, width, road.Bridge && bridge ? 1.25f : .75f, out var lo, out var hi)) Cut(lo, hi);
            if (spans.Count == 0) yield break;
        }
        if (crossings != null)
            foreach (var crossing in crossings)
            {
                var bounds = new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(margin);
                if (!bounds.Intersects(crossing.Bounds)) continue;
                float lo = 0, hi = 1;
                var covered = Clip(a.Y - crossing.Height, delta.Y, -.75f, .75f, ref lo, ref hi);
                for (var i = 0; covered && i < crossing.Polygon.Length; i++)
                {
                    var start = crossing.Polygon[i];
                    var side = Flat(crossing.Polygon[(i + 1) % crossing.Polygon.Length] - start).Normalized();
                    covered = Clip(side.Cross(Flat(a - start)), side.Cross(Flat(delta)), -margin, float.PositiveInfinity, ref lo, ref hi);
                }
                if (covered) Cut(lo, hi);
                if (spans.Count == 0) yield break;
            }
        foreach (var span in spans)
            if ((span.End - span.Start) * Flat(delta).Length() > .25f)
                yield return (a + delta * span.Start, a + delta * span.End);

        void Cut(float lo, float hi)
        {
            var keep = new List<(float, float)>(spans.Count + 1);
            foreach (var (start, end) in spans)
            {
                if (hi <= start || lo >= end) keep.Add((start, end));
                else
                {
                    if (lo > start) keep.Add((start, lo));
                    if (hi < end) keep.Add((hi, end));
                }
            }
            spans = keep;
        }
    }

    private static bool Covered(Vector3 a, Vector3 b, Road road, float width, float tolerance, out float lo, out float hi)
    {
        var along = road.Line.Normalized();
        var side = new Vector2(along.Y, -along.X);
        var center = Flat(a - road.A);
        var delta = b - a;
        var flat = Flat(delta);
        var roadSlope = (road.B.Y - road.A.Y) / road.Line.Length();
        var difference = a.Y - road.A.Y - center.Dot(along) * roadSlope;
        lo = 0;
        hi = 1;
        return Clip(center.Dot(along), flat.Dot(along), -.18f, road.Line.Length() + .18f, ref lo, ref hi) &&
            Clip(center.Dot(side), flat.Dot(side), -width, width, ref lo, ref hi) &&
            Clip(difference, delta.Y - flat.Dot(along) * roadSlope, -tolerance, tolerance, ref lo, ref hi);
    }

    private static bool Clip(float position, float velocity, float min, float max, ref float lo, ref float hi)
    {
        if (Math.Abs(velocity) < .00001f) return position >= min && position <= max;
        var a = (min - position) / velocity; var b = (max - position) / velocity;
        lo = Math.Max(lo, Math.Min(a, b)); hi = Math.Min(hi, Math.Max(a, b));
        return lo < hi;
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
    private static Vector2I Key(Vector2 p) => new(Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Y / CellSize));
}
