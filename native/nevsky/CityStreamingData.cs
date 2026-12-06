using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial record CityData
{
    private sealed record GeneratedBlock(RoadInfo[] Roads, float[][][] Buildings, float[][][] Water, float[][][] Parks,
        StreamTurnRules TurnRules, RailTrack[] Rails);
    private readonly Dictionary<Vector2I, GeneratedBlock> generated = new();
    private readonly Dictionary<string, (RoadInfo Road, int Uses)> generatedRoads = new();
    private readonly Dictionary<long, HashSet<string>> generatedStarts = new();
    private ILookup<(long Via, long From), NodeRestriction>? activeNodeTurns;
    private MapTileCache? tileCache;
    internal MapTileCache? TileCache
    {
        get => tileCache;
        set
        {
            tileCache = value;
            CoveredRoutes = value == null ? [] : Routes.Where(HasRouteCoverage).ToArray();
        }
    }

    internal RaceInfo[] CoveredRoutes { get; private set; } = [];
    private HashSet<Vector2I> curatedRouteCells = new();
    internal int NetworkVersion { get; private set; }
    internal IEnumerable<WayRestriction> ActiveWayRestrictions => generated.Values.SelectMany(b => b.TurnRules.Ways)
        .DistinctBy(rule => (rule.Target, rule.Only, string.Join(',', rule.Chain)));
    internal IEnumerable<RailTrack> GeneratedRailTracks => generated.Values.SelectMany(b => b.Rails).DistinctBy(track => track.Id);

    private void IndexCuratedRouteCells() =>
        curatedRouteCells = Chunks.Select(chunk => new Vector2I(chunk.X, chunk.Z)).ToHashSet();

    internal bool HasCuratedRouteCell(Vector2I key) => CoveredRoutes.Length != 0 && curatedRouteCells.Contains(key);

    internal bool HasCoverage(Vector3 point) => HasSourceCell(Key(point));

    internal bool HasRouteCoverage(RaceInfo route) => RouteFits(route.Points.Select(Point).ToArray(), Size, HasSourceCell);

    internal static bool RouteFits(Vector3[] points, int size, Func<Vector2I, bool> covered)
    {
        if (points.Length < 2 || points.Any(p => !p.IsFinite())) return false;
        var cell = Cell(points[0]);
        if (!covered(cell)) return false;
        for (var i = 1; i < points.Length; i++)
        {
            var end = Cell(points[i]);
            if (cell == end) continue;
            var start = new Vector2(points[i - 1].X, -points[i - 1].Z) / size;
            var delta = new Vector2(points[i].X, -points[i].Z) / size - start;
            var dx = Math.Sign(end.X - cell.X);
            var dz = Math.Sign(end.Y - cell.Y);
            while (cell != end)
            {
                var x = cell.X == end.X ? float.PositiveInfinity : (cell.X + (dx > 0 ? 1 : 0) - start.X) / delta.X;
                var z = cell.Y == end.Y ? float.PositiveInfinity : (cell.Y + (dz > 0 ? 1 : 0) - start.Y) / delta.Y;
                cell += new Vector2I(x <= z ? dx : 0, z <= x ? dz : 0);
                if (!covered(cell)) return false;
            }
        }
        return true;

        Vector2I Cell(Vector3 p) => new(Mathf.FloorToInt(p.X / size), Mathf.FloorToInt(-p.Z / size));
    }

    internal bool HasSourceCell(Vector2I key)
    {
        var center = new Vector3((key.X + .5f) * Size, 0, -(key.Y + .5f) * Size);
        return TileCache?.Contains(TileCache.Source(center)) == true;
    }

    internal void AddGenerated(Vector2I cell, StreamGeometry block)
    {
        if (!generated.TryAdd(cell, new GeneratedBlock(block.Roads, block.Buildings, block.Water, block.Parks, block.TurnRules, block.Rails))) return;
        NetworkVersion++;
        activeNodeTurns = null;
        foreach (var road in block.Roads)
        {
            if (!generatedStarts.TryGetValue(road.From, out var starts)) generatedStarts[road.From] = starts = [];
            starts.Add(road.Id);
            generatedRoads[road.Id] = generatedRoads.TryGetValue(road.Id, out var old)
                ? (old.Road, old.Uses + 1) : (road, 1);
        }
    }

    internal void RemoveGenerated(Vector2I cell)
    {
        if (!generated.Remove(cell, out var block)) return;
        NetworkVersion++;
        activeNodeTurns = null;
        foreach (var road in block.Roads)
        {
            if (!generatedRoads.TryGetValue(road.Id, out var old)) continue;
            if (old.Uses == 1)
            {
                generatedRoads.Remove(road.Id);
                var starts = generatedStarts[road.From];
                starts.Remove(road.Id);
                if (starts.Count == 0) generatedStarts.Remove(road.From);
            }
            else generatedRoads[road.Id] = (old.Road, old.Uses - 1);
        }
    }

    internal RoadInfo? GeneratedRoad(string id) => generatedRoads.TryGetValue(id, out var found) ? found.Road : null;

    internal IEnumerable<RoadInfo> TrafficContinuations(RoadInfo road)
    {
        if (road.To == 0 || !generatedStarts.TryGetValue(road.To, out var starts)) yield break;
        foreach (var id in starts)
        {
            var next = generatedRoads[id].Road;
            if (TrafficConnects(road, next)) yield return next;
        }
    }

    internal bool TrafficConnects(RoadInfo road, RoadInfo next)
    {
        activeNodeTurns ??= generated.Values.SelectMany(block => block.TurnRules.Nodes).ToLookup(rule => (rule.Via, rule.From));
        return road.To != 0 && road.To == next.From && road.From != next.To &&
            Math.Abs(road.Points[^1][1] - next.Points[0][1]) < .55f &&
            activeNodeTurns[(road.To, road.Way)].All(rule => rule.Allows(next.Way));
    }
    internal IEnumerable<float[][]> NearbyGeneratedWater(Vector3 p) =>
        generated.Where(pair => pair.Key.DistanceSquaredTo(Key(p)) <= 4).SelectMany(pair => pair.Value.Water);

    internal IEnumerable<float[][]> NearbyGeneratedParks(Vector3 p) =>
        generated.Where(pair => pair.Key.DistanceSquaredTo(Key(p)) <= 4).SelectMany(pair => pair.Value.Parks);
}
