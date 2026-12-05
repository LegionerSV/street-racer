using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class StreamWaterfront
{
    internal static bool IsRiver(MapArea area) => area.Tag("water") is "river" or "canal" || area.Tag("waterway") is "riverbank" or "canal";

    internal static bool SeparatesLand(Vector2 point, Vector2 along, IReadOnlyList<MapArea> water)
    {
        var across = new Vector2(-along.Y, along.X).Normalized() * .22f;
        var left = point + across;
        var right = point - across;
        return water.Any(area => area.Contains(new Vector3(left.X, 0, left.Y))) !=
            water.Any(area => area.Contains(new Vector3(right.X, 0, right.Y)));
    }

    internal static bool IsUntypedChannel(MapArea area)
    {
        if (area.Tag("water") != "" || area.Tag("waterway") != "" || area.Holes.Length != 0) return false;
        var length = area.Bounds.Size.Length();
        if (length < 80) return false;
        var origin = Flat(area.Outer[0]);
        var twiceArea = 0f;
        for (var i = 1; i < area.Outer.Length - 1; i++)
            twiceArea += (Flat(area.Outer[i]) - origin).Cross(Flat(area.Outer[i + 1]) - origin);
        var meanWidth = Math.Abs(twiceArea) / (2 * length);
        return meanWidth > .5f && meanWidth <= Math.Min(18, length / 6);
    }

    internal static List<Rect2> ContourCells(MapArea area, Rect2 block, float step)
    {
        var spans = new List<Rect2>();
        foreach (var ring in area.Holes.Prepend(area.Outer))
        for (var i = 0; i < ring.Length; i++)
        {
            var a = Flat(ring[i]);
            var b = Flat(ring[(i + 1) % ring.Length]);
            if (!new Rect2(a, Vector2.Zero).Expand(b).Grow(.02f).Intersects(block)) continue;
            foreach (var (p, q) in Spans(a, b, step))
            {
                var extent = new Rect2(p, Vector2.Zero).Expand(q).Grow(.02f);
                if (extent.Intersects(block)) spans.Add(extent);
            }
        }
        return spans;
    }

    internal static void Add(MapArea area, Func<Vector3, float> waterLevel, Rect2 block, float step, StreamRoadside roads,
        Func<Vector3, float> terrain, MeshTriangles mesh, Action<Vector2, Vector2>? markShore = null,
        Func<Vector2, MeshTriangles>? finish = null, IReadOnlyList<MapArea>? water = null)
    {
        var near = new Dictionary<Vector2, bool>();
        foreach (var ring in area.Holes.Prepend(area.Outer))
        for (var i = 0; i < ring.Length; i++)
        {
            var a = Flat(ring[i]);
            var b = Flat(ring[(i + 1) % ring.Length]);
            if (a.DistanceSquaredTo(b) < .0001f || !new Rect2(a, Vector2.Zero).Expand(b).Grow(.01f).Intersects(block)) continue;
            foreach (var (p, q) in Spans(a, b, step))
            {
                var middle = (p + q) / 2;
                if (!block.HasPoint(middle) || water != null && !SeparatesLand(middle, q - p, water) ||
                    !HasRoad(p) || !HasRoad(q)) continue;
                var start = new Vector3(p.X, 0, p.Y);
                var end = new Vector3(q.X, 0, q.Y);
                var topStart = terrain(start);
                var topEnd = terrain(end);
                var levelStart = waterLevel(start);
                var levelEnd = waterLevel(end);
                if (!float.IsFinite(topStart) || !float.IsFinite(topEnd) ||
                    !float.IsFinite(levelStart) || !float.IsFinite(levelEnd) ||
                    topStart <= levelStart && topEnd <= levelEnd) continue;
                var wall = finish?.Invoke(middle) ?? mesh;
                wall.Paint(new Color("#9b8d82"));
                var span = end - start;
                wall.ClipPolygon([start with { Y = levelStart - 3 }, end with { Y = levelEnd - 3 },
                    end with { Y = Math.Max(levelEnd, topEnd) }, start with { Y = Math.Max(levelStart, topStart) }],
                    block, top: false, texture: point =>
                    {
                        var t = (point - start).Dot(span) / span.LengthSquared();
                        var water = Mathf.Lerp(levelStart, levelEnd, t);
                        return new Vector2(Mathf.Lerp(topStart, topEnd, t) - water, point.Y - water);
                    });
                markShore?.Invoke(p, q);
            }
        }

        bool HasRoad(Vector2 point)
        {
            if (near.TryGetValue(point, out var result)) return result;
            var position = new Vector3(point.X, 0, point.Y);
            const float reach = 60;
            result = roads.Around(position, reach).Any(road => !road.Bridge && !road.Tunnel &&
                Flat(road.Nearest(position) - position).LengthSquared() < reach * reach);
            near.Add(point, result);
            return result;
        }
    }

    internal static IEnumerable<(Vector2 A, Vector2 B)> Spans(Vector2 a, Vector2 b, float step)
    {
        var cuts = new SortedSet<float> { 0, 1 };
        AddCuts(a.X, b.X);
        AddCuts(a.Y, b.Y);
        AddCuts(a.X - a.Y, b.X - b.Y);
        var from = a;
        foreach (var t in cuts.Skip(1))
        {
            var to = a.Lerp(b, t);
            if (from.DistanceSquaredTo(to) > .000001f) yield return (from, to);
            from = to;
        }

        void AddCuts(float from, float to)
        {
            if (Math.Abs(to - from) < .001f) return;
            for (var row = Mathf.CeilToInt(Math.Min(from, to) / step); row <= Mathf.FloorToInt(Math.Max(from, to) / step); row++)
            {
                var t = (row * step - from) / (to - from);
                if (t > 0 && t < 1) cuts.Add(t);
            }
        }
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}

internal sealed class StreamShoreTerrain(Rect2 block, float step, IReadOnlyList<MapArea> water)
{
    private const float ShelfWidth = 6;
    private const float DeepBed = 2.45f;
    private sealed record WaterSlice(Vector3[] Polygon, Func<Vector3, float> Level);
    private readonly Dictionary<Vector2I, List<WaterSlice>> masks = new();
    private readonly Dictionary<Vector2I, List<(Vector2 A, Vector2 Edge)>> shores = new();
    internal bool Cuts(Vector2I cell) => masks.ContainsKey(cell);

    internal void Add(MapArea area, Func<Vector3, float> level, List<Rect2> spans)
    {
        var vicinity = block.Grow(ShelfWidth + .02f);
        foreach (var ring in area.Holes.Prepend(area.Outer))
        for (var i = 0; i < ring.Length; i++)
        {
            var start = Flat(ring[i]);
            var end = Flat(ring[(i + 1) % ring.Length]);
            var edge = end - start;
            var extent = new Rect2(start, Vector2.Zero).Expand(end).Grow(.02f);
            if (edge.LengthSquared() < .000001f || !extent.Intersects(vicinity)) continue;
            foreach (var (a, b) in StreamWaterfront.Spans(start, end, step))
            {
                if (!StreamWaterfront.SeparatesLand((a + b) / 2, b - a, water)) continue;
                var nearby = new Rect2(a, Vector2.Zero).Expand(b).Grow(ShelfWidth + .02f);
                foreach (var cell in Cells(nearby))
                {
                    if (!shores.TryGetValue(cell, out var edges)) shores[cell] = edges = [];
                    edges.Add((a, b - a));
                }
            }
        }
        if (spans.Count == 0) return;
        var touched = spans.SelectMany(Cells).ToHashSet();
        foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, block))
        {
            var extent = new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Expand(Flat(c)).Expand(Flat(d));
            var slice = new WaterSlice([a, b, c, d], level);
            foreach (var cell in Cells(extent).Where(touched.Contains))
            {
                if (!masks.TryGetValue(cell, out var row)) masks[cell] = row = [];
                row.Add(slice);
            }
        }
    }

    internal float BedHeight(Vector3 point, float ground, float level)
    {
        var p = Flat(point);
        var grid = (p - block.Position) / step;
        var limit = block.Size / step;
        var cell = new Vector2I(Math.Clamp(Mathf.FloorToInt(grid.X), 0, (int)limit.X - 1),
            Math.Clamp(Mathf.FloorToInt(grid.Y), 0, (int)limit.Y - 1));
        var squared = ShelfWidth * ShelfWidth;
        if (shores.TryGetValue(cell, out var edges))
        {
            foreach (var (a, edge) in edges)
            {
                var d = p - a;
                var fraction = Math.Clamp(d.Dot(edge) / edge.LengthSquared(), 0, 1);
                squared = Math.Min(squared, (d - edge * fraction).LengthSquared());
            }
        }
        var depth = Mathf.Lerp(.11f, DeepBed, Mathf.Sqrt(squared) / ShelfWidth);
        return Math.Min(ground, level - depth);
    }

    internal void AddCell(MeshTriangles mesh, Vector2I cell, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        StreamRoadside? roadside = null)
    {
        if (!masks.TryGetValue(cell, out var slices))
        {
            DrawTriangle(a, b, c);
            DrawTriangle(a, c, d);
            return;
        }
        Cut([a, b, c]);
        Cut([a, c, d]);

        void Cut(List<Vector3> triangle)
        {
            List<List<Vector3>> dry = [triangle];
            foreach (var slice in slices)
            {
                var outside = new List<List<Vector3>>();
                foreach (var piece in dry)
                {
                    var wet = StreamMeshClip.Convex(piece, slice.Polygon, outside);
                    if (wet.Count < 3) continue;
                    Draw(wet, p => p with { Y = BedHeight(p, p.Y, slice.Level(p)) });
                }
                dry = outside;
                if (dry.Count == 0) break;
            }
            foreach (var piece in dry) Draw(piece, p => p);
        }

        void Draw(List<Vector3> polygon, Func<Vector3, Vector3> transform)
        {
            for (var i = 2; i < polygon.Count; i++)
                DrawTriangle(transform(polygon[0]), transform(polygon[i - 1]), transform(polygon[i]));
        }

        void DrawTriangle(Vector3 start, Vector3 middle, Vector3 end)
        {
            if (roadside == null) mesh.Add(start, middle, end, true);
            else roadside.AddTerrain(mesh, start, middle, end);
        }
    }

    private IEnumerable<Vector2I> Cells(Rect2 extent)
    {
        var min = (extent.Position - block.Position) / step;
        var max = (extent.End - block.Position) / step;
        var limit = block.Size / step;
        for (var z = Math.Max(0, Mathf.FloorToInt(min.Y)); z <= Math.Min(limit.Y - 1, Mathf.FloorToInt(max.Y)); z++)
        for (var x = Math.Max(0, Mathf.FloorToInt(min.X)); x <= Math.Min(limit.X - 1, Mathf.FloorToInt(max.X)); x++)
            yield return new Vector2I(x, z);
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
