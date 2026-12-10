using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;

internal sealed record CityCenter(double Lat, double Lon);
internal sealed record District(string Id, string Name, double Lat, double Lon, float[] Start, string Edge);
internal sealed record CityChunk(int X, int Z);
internal sealed record RoadInfo(string Id, string Name, float Width, int Lanes, bool Estimated, float[] Offsets,
    float Speed, bool Bridge, bool Tunnel, float[][] Points, int Signal, string[] Next,
    long From = 0, long To = 0, long Way = 0, string? Category = null, bool Shared = false)
{
    private static readonly ConditionalWeakTable<RoadInfo, TravelPath> TrafficPaths = new();
    internal long TaperFrom { get; init; }
    internal long TaperTo { get; init; }
    internal bool Reverse { get; init; }
    internal bool BusStop { get; init; }
    internal StreetMapBuilder.LaneTurn[]? TurnLanes { get; init; }
    internal float[][]? LaneVariation { get; init; }
    internal float[]? PavementWidths { get; init; }
    internal Vector3? SignalSite { get; init; }
    internal Vector3? GantrySignalSite { get; init; }
    internal TravelPath TrafficPath => TrafficPaths.GetValue(this, static road => new TravelPath(road.Points));

    internal float NominalLaneOffset(int lane) => Offsets.Length > 0 ? Offsets[lane % Offsets.Length] : 0;

    internal float LaneOffset(TravelPath path, float distance, int lane)
    {
        return LaneVariation is { } variation ? path.Interpolate(variation[lane % Offsets.Length], distance) : NominalLaneOffset(lane);
    }

    internal float LaneSlope(TravelPath path, float distance, int lane)
    {
        if (LaneVariation == null) return 0;
        var start = Mathf.Max(0, distance - 1.25f);
        var end = Mathf.Min(path.Length, distance + 1.25f);
        return (LaneOffset(path, end, lane) - LaneOffset(path, start, lane)) / Math.Max(.001f, end - start);
    }

    internal int ContinuingLane(RoadInfo previous, TravelPath previousPath, TravelPath path, int lane)
    {
        if (!ContinuesTaper(previous) || Offsets.Length == 0) return lane;
        var offset = previous.LaneOffset(previousPath, previousPath.Length, lane);
        var nearest = 0;
        for (var i = 1; i < Offsets.Length; i++)
            if (Math.Abs(LaneOffset(path, 0, i) - offset) < Math.Abs(LaneOffset(path, 0, nearest) - offset)) nearest = i;
        return nearest;
    }

    internal bool ContinuesTaper(RoadInfo previous) => Way != previous.Way &&
        (previous.TaperTo != 0 && previous.TaperTo == Way || TaperFrom != 0 && TaperFrom == previous.Way);
}
internal sealed record RaceInfo(string Id, string Kind, string Title, int Laps, float Length, float[][] Points, string[] Edges)
{
    internal RaceGateSite[]? GateSites { get; init; }
}
internal sealed partial record CityData(CityCenter Center, int Size, District[] Districts, CityChunk[] Chunks,
    RoadInfo[] Roads, RaceInfo[] Routes, float[][] Drive, float[][][] Water)
{
    internal const string BasePath = "res://assets/city/";
    internal RaceInfo[] StreamedRaces { get; set; } = [];
    internal IEnumerable<RaceInfo> AvailableRaces => CoveredRoutes.Concat(StreamedRaces);

    internal static CityData Read()
    {
        using var file = Godot.FileAccess.Open(BasePath + "city.json", Godot.FileAccess.ModeFlags.Read);
        if (file == null) throw new InvalidDataException("Файл района отсутствует.");
        var data = JsonSerializer.Deserialize<CityData>(file.GetAsText(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (data is not { Size: > 0, Districts.Length: > 0, Chunks.Length: > 0, Roads.Length: > 0 })
            throw new InvalidDataException("Пакет района повреждён.");
        data.IndexCuratedRouteCells();
        return data;
    }

    private Vector2I Key(Vector3 p) => new(Mathf.FloorToInt(p.X / Size), Mathf.FloorToInt(-p.Z / Size));

    internal IEnumerable<float[][]> NearbyFootprints(Vector3 p)
    {
        var center = Key(p);
        foreach (var (key, block) in generated)
            if (key.DistanceSquaredTo(center) <= 6)
                foreach (var polygon in block.Buildings) yield return polygon;
    }

    internal IEnumerable<RoadInfo> Near(Vector3 p, int radius)
    {
        var center = Key(p);
        var ids = new HashSet<string>();
        for (int x = -radius; x <= radius; x++)
        for (int z = -radius; z <= radius; z++)
        {
            var cell = center + new Vector2I(x, z);
            if (generated.TryGetValue(cell, out var block))
            {
                foreach (var road in block.Roads) if (ids.Add(road.Id)) yield return road;
            }
        }
    }

    internal static Vector3 Point(float[] p) => new(p[0], p[1], p[2]);
    internal Vector3 ToLocal(double lat, double lon) => new(
        (float)((lon - Center.Lon) * 111320 * Math.Cos(Center.Lat * Math.PI / 180)),
        0, (float)((Center.Lat - lat) * 111320));

    internal Vector3 RaceMarker(RaceInfo race)
    {
        var start = Point(race.Points[0]);
        if (!AvailableRaces.Any(other => other.Kind != race.Kind && Point(other.Points[0]).DistanceSquaredTo(start) < 1))
            return start;
        return start + (Point(race.Points[1]) - start).Normalized() * (race.Kind == "circuit" ? 8 : -8);
    }

    internal bool TryRoadPose(Vector3 position, float yaw, out float[] pose, out RoadInfo? road,
        bool forSpawn = false, bool alignSpawn = false, Func<Vector3, bool>? eligible = null)
    {
        var best = float.PositiveInfinity;
        var point = Vector3.Zero;
        var forward = Vector3.Forward;
        road = null;
        foreach (var item in Near(position, 1))
        for (var i = 1; i < item.Points.Length; i++)
        {
            var a = Point(item.Points[i - 1]);
            var b = Point(item.Points[i]);
            var ab = b - a;
            if (ab.LengthSquared() < .001f) continue;
            var p = a.Lerp(b, Mathf.Clamp((position - a).Dot(ab) / ab.LengthSquared(), 0, 1));
            var direction = new Vector3(ab.X, 0, ab.Z).Normalized();
            var angle = Mathf.Atan2(-direction.X, -direction.Z);
            var distance = forSpawn
                ? new Vector2(p.X - position.X, p.Z - position.Z).LengthSquared()
                : p.DistanceSquaredTo(position);
            if (forSpawn)
            {
                var entry = Point(item.Points[0]);
                var exit = Point(item.Points[^1]);
                var veryShort = entry.DistanceSquaredTo(exit) < 12 * 12;
                if (veryShort) distance += 90;
                if (item.Category == "service") distance += 120;
                if (item.Name == "Безымянная улица") distance += 100;
                if (item.Bridge || item.Tunnel) distance += 25;
                if (alignSpawn) distance += Mathf.Abs(Mathf.AngleDifference(yaw, angle)) * 28;
            }
            else distance += Mathf.Abs(Mathf.AngleDifference(yaw, angle)) * 3;
            if (distance >= best) continue;
            var lane = p + direction.Cross(Vector3.Up) * item.Offsets.LastOrDefault() + Vector3.Up * .88f;
            if (eligible != null && !eligible(lane)) continue;
            best = distance;
            (point, forward, road) = (lane, direction, item);
        }
        if (road == null) { pose = []; return false; }
        pose = [point.X, point.Y, point.Z, Mathf.Atan2(-forward.X, -forward.Z)];
        return true;
    }
}
