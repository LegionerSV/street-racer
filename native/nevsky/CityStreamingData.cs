using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial record CityData
{
    private sealed record GeneratedBlock(RoadInfo[] Roads, float[][][] Buildings, float[][][] Water, float[][][] Parks,
        StreamTurnRules TurnRules, RailTrack[] Rails);
    private readonly Dictionary<Vector2I, GeneratedBlock> generated = new();
    private readonly Dictionary<string, (RoadInfo Road, int Uses)> generatedRoads = new();
    internal MapTileCache? TileCache { get; set; }
    private Rect2 originalBounds;
    private HashSet<Vector2I> originalCells = new();
    internal int NetworkVersion { get; private set; }
    internal IEnumerable<WayRestriction> ActiveWayRestrictions => (WayRestrictions ?? []).Concat(generated.Values.SelectMany(b => b.TurnRules.Ways))
        .DistinctBy(rule => (rule.Target, rule.Only, string.Join(',', rule.Chain)));
    internal IEnumerable<RailTrack> GeneratedRailTracks => generated.Values.SelectMany(b => b.Rails).DistinctBy(track => track.Id);

    private void IndexOriginalBounds()
    {
        originalCells = Chunks.Select(chunk => new Vector2I(chunk.X, chunk.Z)).ToHashSet();
        originalBounds = new Rect2(Chunks.Min(c => c.X) * Size, -(Chunks.Max(c => c.Z) + 1) * Size,
            (Chunks.Max(c => c.X) - Chunks.Min(c => c.X) + 1) * Size,
            (Chunks.Max(c => c.Z) - Chunks.Min(c => c.Z) + 1) * Size);
    }

    internal bool HasOriginalCell(Vector2I key) => originalCells.Contains(key);

    internal bool NearOriginalMap(Vector3 p, float distance = 0) =>
        originalBounds.Grow(distance).HasPoint(new Vector2(p.X, p.Z));

    internal bool HasCoverage(Vector3 point)
    {
        if (NearOriginalMap(point)) return true;
        return HasSourceCell(Key(point));
    }

    internal bool HasSourceCell(Vector2I key)
    {
        var center = new Vector3((key.X + .5f) * Size, 0, -(key.Y + .5f) * Size);
        return TileCache?.Contains(TileCache.Source(center)) == true;
    }

    internal float BlendRoadHeight(long way, Vector3 point, float height)
    {
        var cell = Key(point);
        var closest = 80 * 80f;
        var target = height;
        for (int x = -1; x <= 1; x++)
        for (int z = -1; z <= 1; z++)
        {
            if (!spatial.TryGetValue(cell + new Vector2I(x, z), out var bucket)) continue;
            foreach (var road in bucket)
            {
                if (way != road.Way) continue;
                for (int i = 1; i < road.Points.Length; i++)
                {
                    var a = Point(road.Points[i - 1]);
                    var b = Point(road.Points[i]);
                    var d = new Vector2(b.X - a.X, b.Z - a.Z);
                    if (d.LengthSquared() < .001f) continue;
                    var t = Mathf.Clamp(new Vector2(point.X - a.X, point.Z - a.Z).Dot(d) / d.LengthSquared(), 0, 1);
                    var p = a.Lerp(b, t);
                    var dd = new Vector2(point.X - p.X, point.Z - p.Z).LengthSquared();
                    if (dd >= closest) continue;
                    closest = dd;
                    target = p.Y;
                }
            }
        }
        var bdist = new Vector2(point.X - Mathf.Clamp(point.X, originalBounds.Position.X, originalBounds.End.X),
            point.Z - Mathf.Clamp(point.Z, originalBounds.Position.Y, originalBounds.End.Y)).Length();
        return Mathf.Lerp(target, height, Mathf.SmoothStep(0, 80, bdist));
    }

    internal void AddGenerated(Vector2I cell, StreamGeometry block)
    {
        if (!generated.TryAdd(cell, new GeneratedBlock(block.Roads, block.Buildings, block.Water, block.Parks, block.TurnRules, block.Rails))) return;
        NetworkVersion++;
        foreach (var road in block.Roads)
            generatedRoads[road.Id] = generatedRoads.TryGetValue(road.Id, out var old)
                ? (old.Road, old.Uses + 1) : (road, 1);
    }

    internal void RemoveGenerated(Vector2I cell)
    {
        if (!generated.Remove(cell, out var block)) return;
        NetworkVersion++;
        foreach (var road in block.Roads)
        {
            if (!generatedRoads.TryGetValue(road.Id, out var old)) continue;
            if (old.Uses == 1) generatedRoads.Remove(road.Id);
            else generatedRoads[road.Id] = (old.Road, old.Uses - 1);
        }
    }

    internal RoadInfo? GeneratedRoad(string id) => generatedRoads.TryGetValue(id, out var found) ? found.Road : null;
    internal IEnumerable<float[][]> NearbyGeneratedWater(Vector3 p) =>
        generated.Where(pair => pair.Key.DistanceSquaredTo(Key(p)) <= 4).SelectMany(pair => pair.Value.Water);

    internal IEnumerable<float[][]> NearbyGeneratedParks(Vector3 p) =>
        generated.Where(pair => pair.Key.DistanceSquaredTo(Key(p)) <= 4).SelectMany(pair => pair.Value.Parks);
}
