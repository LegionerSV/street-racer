using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Godot;

internal sealed class CityMapOverview
{
    internal sealed record Feature(int Kind, Vector2[] Points, Rect2 Bounds);
    internal sealed record Area(int Kind, MapArea Shape);
    internal sealed record Fill(Rect2 Bounds, Vector2[] Vertices, int[] Indices);
    private sealed record Data(int[][] Outlines, int[][] Lines, int[][]? Coverage = null);
    private readonly List<Feature> broad = [];
    private readonly Dictionary<Vector2I, List<Feature>> nearby = new();
    private readonly Vector2[] fogFrame = [];
    private Fill[] fogFringe = [];
    private float fogScale;
    private const int CellSize = 2000;
    internal Vector2[][] Outlines { get; }
    internal Vector2[][] Coverage { get; }
    internal Fill? Fog { get; }
    internal Fill[] Water { get; }

    private CityMapOverview(Data data, MapTileCache cache)
    {
        Outlines = DecodeRings(data.Outlines);
        Coverage = data.Coverage == null ? Outlines : DecodeRings(data.Coverage);
        if (Coverage.Length > 0)
        {
            var border = cache.Bounds.Grow(100000);
            fogFrame = [border.Position, new Vector2(border.End.X, border.Position.Y), border.End,
                new Vector2(border.Position.X, border.End.Y)];
            Fog = FogFill(Coverage);
        }
        Water = cache.Hydrography.Sea.Concat(cache.Hydrography.Rivers).Concat(ReadOverviewWater()).Select(MakeFill).ToArray();
        foreach (var raw in data.Lines)
        {
            if (raw is not [>= 0 and <= 2, _, _, _, _, ..]) continue;
            var points = Decode(raw, 1);
            var bounds = new Rect2(points[0], Vector2.Zero);
            foreach (var p in points) bounds = bounds.Expand(p);
            var feature = new Feature(raw[0], points, bounds.Grow(1));
            if (feature.Kind != 1) broad.Add(feature);
            var min = Key(bounds.Position);
            var max = Key(bounds.End);
            for (int x = min.X; x <= max.X; x++)
            for (int y = min.Y; y <= max.Y; y++)
            {
                var cell = new Vector2I(x, y);
                if (!nearby.TryGetValue(cell, out var bin)) nearby[cell] = bin = [];
                bin.Add(feature);
            }
        }
    }

    internal Fill[] FogFringe(Rect2 view, float scale)
    {
        const float reach = 25;
        var vicinity = view.Grow(reach / scale);
        if (fogFrame.Length == 0 || Outlines.Length == 0 || !Coverage.Any(ring => NearEdge(ring, vicinity))) return [];
        if (Mathf.IsEqualApprox(scale, fogScale)) return fogFringe;
        fogScale = scale;
        var exteriorWinding = Geometry2D.IsPolygonClockwise(Outlines[0]);
        var rings = Coverage.Select(ring => (Screen: ring.Select(point => point * scale).ToArray(),
            Exterior: Geometry2D.IsPolygonClockwise(ring) == exteriorWinding)).ToArray();
        fogFringe = new[] { reach, 19f, 14f, 10f, 6f, 3f }.Select(width =>
            FogFill(rings.SelectMany(ring => Geometry2D.OffsetPolygon(ring.Screen, ring.Exterior ? -width : width,
                    Geometry2D.PolyJoinType.Round))
                .Select(ring => ring.Select(point => point / scale).ToArray()).ToArray())).ToArray();
        return fogFringe;
    }

    private static bool NearEdge(Vector2[] ring, Rect2 view)
    {
        for (var i = 0; i < ring.Length; i++)
            if (new Rect2(ring[i], Vector2.Zero).Expand(ring[(i + 1) % ring.Length]).Intersects(view, includeBorders: true))
                return true;
        return false;
    }

    private Fill FogFill(Vector2[][] contours) =>
        MakeFill(new MapArea("coverage", 0, [], World(fogFrame), contours.Select(World).ToArray()));

    internal static CityMapOverview? Read(MapTileCache cache)
    {
        using var file = FileAccess.Open(CityData.BasePath + "overview.json", FileAccess.ModeFlags.Read);
        if (file == null) return null;
        try
        {
            var data = JsonSerializer.Deserialize<Data>(file.GetAsText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return data is { Outlines: not null, Lines: not null } ? new CityMapOverview(data, cache) : null;
        }
        catch (JsonException e)
        {
            GD.PushWarning("Не удалось прочитать обзорную карту. " + e.Message);
            return null;
        }
    }

    private static Vector2[][] DecodeRings(int[][] raw) => raw.Where(a => a.Length >= 6)
        .Select(a => Decode(a, 0)).Select(a => a[0] == a[^1] ? a[..^1] : a).Where(a => a.Length >= 3).ToArray();

    private static Vector3[] World(Vector2[] ring) => ring.Select(p => new Vector3(p.X, 0, p.Y)).ToArray();

    private static IEnumerable<MapArea> ReadOverviewWater()
    {
        using var file = FileAccess.Open("res://assets/water/overview-water.json", FileAccess.ModeFlags.Read);
        if (file == null) return [];
        try
        {
            return (JsonSerializer.Deserialize<int[][][]>(file.GetAsText()) ?? [])
                .Where(polygon => polygon is [{ Length: >= 6 }, ..])
                .Select(polygon => DecodeRings(polygon))
                .Where(rings => rings.Length > 0)
                .Select((rings, index) => new MapArea($"overview-water/{index}", index, [], World(rings[0]),
                    rings.Skip(1).Select(World).ToArray())).ToArray();
        }
        catch (JsonException error)
        {
            GD.PushWarning("Не удалось прочитать воду обзорной карты. " + error.Message);
            return [];
        }
    }

    private static Fill MakeFill(MapArea area)
    {
        if (area.Holes.Length == 0)
        {
            var polygon = area.Outer.Select(Flat).ToArray();
            return new Fill(area.Bounds, polygon, Geometry2D.TriangulatePolygon(polygon));
        }
        var points = new List<Vector2>();
        var indices = new List<int>();
        foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, area.Bounds))
        {
            var start = points.Count;
            points.AddRange([Flat(a), Flat(b), Flat(c), Flat(d)]);
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
        }
        return new Fill(area.Bounds, points.ToArray(), indices.ToArray());

        static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
    }

    internal static Area[] ReadDetails(MapTileCache cache, TileId first, TileId last, CancellationToken token,
        System.Action<Area[]> publish)
    {
        var points = new Dictionary<long, MapPoint>();
        var ways = new Dictionary<long, MapWay>();
        var relations = new Dictionary<long, MapRelation>();
        for (var x = first.X; x <= last.X; x++)
        {
            for (var y = first.Y; y <= last.Y; y++)
            {
                token.ThrowIfCancellationRequested();
                var id = new TileId(x, y);
                if (!cache.Contains(id)) continue;
                var tile = cache.Read(id);
                foreach (var (node, point) in tile.Points) points.TryAdd(node, point);
                foreach (var way in tile.Ways) ways.TryAdd(way.Id, way);
                foreach (var relation in tile.Relations) relations.TryAdd(relation.Id, relation);
            }
            if (x != last.X && x == first.X + (last.X - first.X) / 2 && ways.Count > 0) publish(Shapes());
        }
        return Shapes();

        Area[] Shapes()
        {
            var result = new List<Area>();
            foreach (var shape in MapAreas.Read(points, ways, relations.Values))
            {
                token.ThrowIfCancellationRequested();
                if (StreetMapBuilder.IsWater(shape)) result.Add(new Area(0, shape));
                else if (StreetMapBuilder.IsGreen(shape)) result.Add(new Area(1, shape));
                else if (shape.Tag("building") is not ("" or "no")) result.Add(new Area(2, shape));
            }
            return result.OrderBy(area => area.Kind).ToArray();
        }
    }

    internal IEnumerable<Feature> Visible(Rect2 area, bool minor)
    {
        if (!minor)
        {
            foreach (var item in broad)
                if (item.Bounds.Intersects(area)) yield return item;
            yield break;
        }
        var min = Key(area.Position);
        var max = Key(area.End);
        var seen = new HashSet<Feature>();
        for (int x = min.X; x <= max.X; x++)
        for (int y = min.Y; y <= max.Y; y++)
            if (nearby.TryGetValue(new Vector2I(x, y), out var bin))
                foreach (var item in bin)
                    if (item.Bounds.Intersects(area) && seen.Add(item)) yield return item;
    }

    private static Vector2[] Decode(int[] xy, int offset)
    {
        var vertices = new Vector2[(xy.Length - offset) / 2];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vector2(xy[offset + i * 2], xy[offset + i * 2 + 1]);
        return vertices;
    }

    private static Vector2I Key(Vector2 p) => new(Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Y / CellSize));
}
