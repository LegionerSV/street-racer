using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record CityCenter(double Lat, double Lon);
internal sealed record District(string Id, string Name, double Lat, double Lon, float[] Start, string Edge);
internal sealed record CityChunk(int X, int Z, string File, bool Solid = true);
internal sealed record RoadInfo(string Id, string Name, float Width, int Lanes, bool Estimated, float[] Offsets,
    float Speed, bool Bridge, bool Tunnel, float[][] Points, int Signal, string[] Next,
    long From = 0, long To = 0, long Way = 0, string? Category = null, bool Shared = false);
internal sealed record RaceInfo(string Id, string Kind, string Title, int Laps, float Length, float[][] Points, string[] Edges);
internal sealed partial record CityData(CityCenter Center, int Size, District[] Districts, CityChunk[] Chunks,
    RoadInfo[] Roads, RaceInfo[] Routes, float[][] Drive, float[][][] Water, WayRestriction[]? WayRestrictions = null)
{
    internal const string BasePath = "res://assets/city/";
    internal CityDetails Details { get; private set; } = new([], []);
    internal RaceInfo[] StreamedRaces { get; set; } = [];
    internal IEnumerable<RaceInfo> AvailableRaces => Routes.Concat(StreamedRaces);

    internal static CityData Read()
    {
        using var file = Godot.FileAccess.Open(BasePath + "city.json", Godot.FileAccess.ModeFlags.Read);
        if (file == null) throw new InvalidDataException("Файл района отсутствует.");
        var data = JsonSerializer.Deserialize<CityData>(file.GetAsText(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (data is not { Size: > 0, Districts.Length: > 0, Chunks.Length: > 0, Roads.Length: > 0 })
            throw new InvalidDataException("Пакет района повреждён.");
        data.IndexRoads();
        data.IndexOriginalBounds();
        data.Details = CityDetails.Read(BasePath);
        if (data.Chunks.Length != data.Details.Blocks.Length)
            throw new InvalidDataException("Геометрия и объекты района из разных сборок.");
        data.IndexFootprints();
        return data;
    }

    private readonly Dictionary<Vector2I, List<RoadInfo>> spatial = new();
    private readonly Dictionary<Vector2I, List<float[][]>> footprints = new();
    private Vector2I Key(Vector3 p) => new(Mathf.FloorToInt(p.X / Size), Mathf.FloorToInt(-p.Z / Size));

    private void IndexRoads()
    {
        foreach (var road in Roads)
        {
            var keys = road.Points.Select(p => Key(Point(p))).ToArray();
            for (int x = keys.Min(k => k.X); x <= keys.Max(k => k.X); x++)
            for (int z = keys.Min(k => k.Y); z <= keys.Max(k => k.Y); z++)
            {
                var key = new Vector2I(x, z);
                if (!spatial.TryGetValue(key, out var bucket)) spatial[key] = bucket = [];
                bucket.Add(road);
            }
        }
    }

    private void IndexFootprints()
    {
        foreach (var polygon in Details.Structures ?? [])
        {
            var cell = Key(Point(polygon[0]));
            if (!footprints.TryGetValue(cell, out var items)) footprints[cell] = items = [];
            items.Add(polygon);
        }
    }

    internal IEnumerable<float[][]> NearbyFootprints(Vector3 p)
    {
        var center = Key(p);
        for (int x = -2; x <= 2; x++)
        for (int z = -2; z <= 2; z++)
            if (footprints.TryGetValue(center + new Vector2I(x, z), out var items))
                foreach (var polygon in items) yield return polygon;
        foreach (var (key, block) in generated)
            if (key.DistanceSquaredTo(center) <= 6)
                foreach (var polygon in block.Buildings) yield return polygon;
    }

    internal IEnumerable<RoadInfo> Near(Vector3 p, int radius)
    {
        var center = Key(p);
        var roads = new HashSet<RoadInfo>();
        var ids = new HashSet<string>();
        for (int x = -radius; x <= radius; x++)
        for (int z = -radius; z <= radius; z++)
        {
            var cell = center + new Vector2I(x, z);
            if (generated.TryGetValue(cell, out var block))
            {
                foreach (var road in block.Roads) if (ids.Add(road.Id)) yield return road;
            }
            else if (HasOriginalCell(cell) && spatial.TryGetValue(cell, out var bucket))
            {
                foreach (var road in bucket) if (roads.Add(road)) yield return road;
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

    internal float[] RoadPose(Vector3 position, float yaw, out RoadInfo road, bool forSpawn = false, bool alignSpawn = false)
    {
        var best = float.PositiveInfinity;
        var point = Vector3.Zero;
        var forward = Vector3.Forward;
        road = Roads[0];
        foreach (var item in Near(position, 1).DefaultIfEmpty(Roads[0]))
        for (var i = 1; i < item.Points.Length; i++)
        {
            var a = Point(item.Points[i - 1]);
            var b = Point(item.Points[i]);
            var ab = b - a;
            if (ab.LengthSquared() < .001f) continue;
            var p = a.Lerp(b, Mathf.Clamp((position - a).Dot(ab) / ab.LengthSquared(), 0, 1));
            var direction = new Vector3(ab.X, 0, ab.Z).Normalized();
            var angle = Mathf.Atan2(-direction.X, -direction.Z);
            var distance = forSpawn && TileCache != null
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
            best = distance;
            (point, forward, road) = (p, direction, item);
        }
        var pose = point + forward.Cross(Vector3.Up) * road.Offsets.LastOrDefault() + Vector3.Up * .88f;
        return [pose.X, pose.Y, pose.Z, Mathf.Atan2(-forward.X, -forward.Z)];
    }
}
