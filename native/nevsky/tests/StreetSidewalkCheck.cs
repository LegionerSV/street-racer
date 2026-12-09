using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Godot;

public partial class StreetSidewalkCheck : Node
{
    public override void _Ready()
    {
        var fixture = ProjectSettings.GlobalizePath("user://sidewalk-check.srtmap");
        var city = CityData.Read();
        var passed = true;
        try
        {
            WriteFixture(fixture, city.Center);
            using var cache = new MapTileCache(fixture, city.Center);
            var builder = new StreetMapBuilder(cache, city);
            var west = builder.Build(new Vector2I(-1, 0), CancellationToken.None);
            var east = builder.Build(Vector2I.Zero, CancellationToken.None);
            Check(Covers(west, MapSurface.PavingSlab, -11, -93) && Covers(east, MapSurface.PavingSlab, 11, -93),
                "Тротуар из слоя OSM пересекает границу кварталов");
            Check(Covers(east, MapSurface.PavingSlab, 11, -94.5f) && !Covers(east, MapSurface.PavingSlab, 11, -90.5f),
                "Границы мощения соответствуют ширине OSM");
            Check(!Covers(east, MapSurface.PavingSlab, 24, -100),
                "Отдельный пешеходный полигон срезается по проезжей части");
            Check(Covers(east, MapSurface.Sidewalk, 11, -105) && !Covers(east, MapSurface.PavingSlab, 11, -105),
                "Участок с тротуаром по тегу дороги остаётся без второго слоя поверх");
            Check(Covers(east, MapSurface.PavingSlab, 11, -121),
                "Отдельная линия в исходном тайле тоже отрисовывается");
            Check(!Covers(east, MapSurface.BridgeSidewalkSlab, 11, -132),
                "Непривязанный мостовой тротуар не опускается на землю");
            var left = HeightAt(west, MapSurface.PavingSlab, -.02f, -93);
            var right = HeightAt(east, MapSurface.PavingSlab, .02f, -93);
            Check(float.IsFinite(left) && float.IsFinite(right) && Mathf.Abs(left - right) < .02f,
                "Высота отдельного тротуара непрерывна на стыке кварталов");
        }
        finally { File.Delete(fixture); }
        var args = OS.GetCmdlineUserArgs();
        var updated = args.FirstOrDefault(arg => arg.StartsWith("--map-cache=", StringComparison.Ordinal));
        var previous = args.FirstOrDefault(arg => arg.StartsWith("--old-map-cache=", StringComparison.Ordinal));
        if (updated != null)
        {
            using var cache = new MapTileCache(updated[12..], city.Center);
            var sample = city.ToLocal(59.937429, 30.357);
            var cell = new Vector2I(Mathf.FloorToInt(sample.X / city.Size), Mathf.FloorToInt(-sample.Z / city.Size));
            var geometry = new StreetMapBuilder(cache, city).Build(cell, CancellationToken.None);
            var surface = geometry.Surfaces.GetValueOrDefault(MapSurface.Paved);
            Check(Covers(geometry, MapSurface.Paved, sample.X, sample.Z) && surface?.Colors is { } colors &&
                surface.Vertices.Zip(colors).Any(pair =>
                    new Vector2(pair.First.X - sample.X, pair.First.Z - sample.Z).Length() < 2.5f &&
                    pair.Second == new Color("#777d80")),
                "Ковенский переулок: отдельное асфальтовое покрытие получает серый цвет");
        }
        if (updated != null && previous != null)
            CheckRealMap(city, updated[12..], previous[16..], Check);
        GetTree().Quit(passed ? 0 : 1);

        void Check(bool success, string message)
        {
            passed &= success;
            GD.Print((success ? "PASS: " : "FAIL: ") + message);
        }
    }

    private static void CheckRealMap(CityData city, string updated, string previous, Action<bool, string> check)
    {
        using var oldCache = new MapTileCache(previous, city.Center);
        using var newCache = new MapTileCache(updated, city.Center);
        var oldBuilder = new StreetMapBuilder(oldCache, city);
        var newBuilder = new StreetMapBuilder(newCache, city);
        foreach (var (name, id, lat, lon, surface) in new[]
        {
            ("Невский", 146869764L, 59.9352572, 30.3284151, MapSurface.PavingSlab),
            ("Приморский район", 153597812L, 60.00835245, 30.2578717, MapSurface.Paved),
            ("Московский район", 134204955L, 59.8534748, 30.3208898, MapSurface.PavingSlab)
        })
        {
            var focus = city.ToLocal(lat, lon);
            var cell = new Vector2I(Mathf.FloorToInt(focus.X / city.Size), Mathf.FloorToInt(-focus.Z / city.Size));
            var tile = newCache.Source(focus);
            var way = newCache.Read(tile).Sidewalks.FirstOrDefault(walk => walk.Id == id);
            if (way == null)
            {
                check(false, $"{name}: отсутствует OSM {id}");
                continue;
            }
            var before = oldBuilder.Build(cell, CancellationToken.None);
            var after = newBuilder.Build(cell, CancellationToken.None);
            var bounds = new Rect2(cell.X * city.Size, -(cell.Y + 1) * city.Size, city.Size, city.Size).Grow(-.01f);
            var gained = 0;
            foreach (var (a, b) in way.Points.Zip(way.Points.Skip(1)))
            {
                var span = Mathf.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / 3));
                for (var i = 0; i < span; i++)
                {
                    var p = a.Lerp(b, (i + .5f) / span);
                    if (bounds.HasPoint(new Vector2(p.X, p.Z)) && Covers(after, surface, p.X, p.Z) &&
                        !Covers(before, surface, p.X, p.Z)) gained++;
                }
            }
            check(gained > 0, $"{name}: OSM {id}, {gained} точек нового покрытия вдоль исходной линии");
        }
        var overpass = new Vector3(3101.3772f, 0, 1063.3567f);
        var bridgeCell = new Vector2I(Mathf.FloorToInt(overpass.X / city.Size), Mathf.FloorToInt(-overpass.Z / city.Size));
        var bridge = newBuilder.Build(bridgeCell, CancellationToken.None);
        var walkHeight = HeightAt(bridge, MapSurface.BridgeSidewalkPaved, overpass.X, overpass.Z);
        var support = bridge.Roads.Where(road => road.Bridge).SelectMany(road => road.Points.Zip(road.Points.Skip(1))
            .Select(pair => (A: CityData.Point(pair.First), B: CityData.Point(pair.Second), road.Width)))
            .Any(span =>
            {
                var axis = (span.B - span.A) with { Y = 0 };
                if (axis.LengthSquared() < .001f) return false;
                var t = Mathf.Clamp(((overpass - span.A) with { Y = 0 }).Dot(axis) / axis.LengthSquared(), 0, 1);
                var point = span.A.Lerp(span.B, t);
                return (point with { Y = 0 }).DistanceTo(overpass) < span.Width / 2 + 4 &&
                       Mathf.Abs(walkHeight - point.Y - .10f) < .20f;
            });
        check(float.IsFinite(walkHeight) && support && !Covers(bridge, MapSurface.Paved, overpass.X, overpass.Z),
            "Синопская набережная: мощение OSM 1424478419 лежит на верхнем настиле");
    }

    private static bool Covers(StreamGeometry geometry, MapSurface surface, float x, float z) =>
        float.IsFinite(HeightAt(geometry, surface, x, z));

    private static float HeightAt(StreamGeometry geometry, MapSurface surface, float x, float z)
    {
        if (!geometry.Surfaces.TryGetValue(surface, out var mesh)) return float.NaN;
        var indices = mesh.Indices ?? Enumerable.Range(0, mesh.Vertices.Length).ToArray();
        var point = new Vector2(x, z);
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = mesh.Vertices[indices[i]];
            var b = mesh.Vertices[indices[i + 1]];
            var c = mesh.Vertices[indices[i + 2]];
            var edge = new Vector2(b.X - a.X, b.Z - a.Z);
            var other = new Vector2(c.X - a.X, c.Z - a.Z);
            var offset = point - new Vector2(a.X, a.Z);
            var divisor = edge.Cross(other);
            if (Mathf.Abs(divisor) < .000001f) continue;
            var u = offset.Cross(other) / divisor;
            var v = edge.Cross(offset) / divisor;
            if (u >= -.0001f && v >= -.0001f && u + v <= 1.0001f)
                return a.Y + (b.Y - a.Y) * u + (c.Y - a.Y) * v;
        }
        return float.NaN;
    }

    private static void WriteFixture(string path, CityCenter center)
    {
        using var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        using (var version = new StreamWriter(archive.CreateEntry("version").Open()))
            version.Write("street-racer-source-1");
        var factor = 111320 * Math.Cos(center.Lat * Math.PI / 180);
        double[] Geo(double x, double z) => [center.Lat - z / 111320, center.Lon + x / factor];
        object Node(long id, double x, double z)
        {
            var point = Geo(x, z);
            return new { type = "node", id, lat = point[0], lon = point[1] };
        }
        var elements = new object[]
        {
            Node(1, -60, -100), Node(2, 60, -100), Node(3, -20, -121), Node(4, 20, -121),
            new { type = "way", id = 100, nodes = new[] { 1, 2 }, tags = new Dictionary<string, string>
                { ["highway"] = "residential", ["width"] = "8", ["sidewalk:left"] = "yes", ["sidewalk:right"] = "separate" } },
            new { type = "way", id = 101, nodes = new[] { 3, 4 }, tags = new Dictionary<string, string>
                { ["highway"] = "footway", ["footway"] = "sidewalk", ["surface"] = "paving_stones" } }
        };
        object Walk(int id, double ax, double az, double bx, double bz, string width, bool bridge = false) =>
            new { id, points = new[] { Geo(ax, az), Geo(bx, bz) }, tags = new Dictionary<string, string>
                { ["surface"] = "paving_stones", ["width"] = width, ["bridge"] = bridge ? "yes" : "no" } };
        var sidewalks = new[]
        {
            Walk(201, -40, -93, 40, -93, "4 m"), Walk(202, 24, -111, 24, -88, "1.5"),
            Walk(203, 0, -105, 20, -105, "1.5"), Walk(204, 0, -132, 20, -132, "2", bridge: true)
        };
        var tile = TileId.At(center.Lat, center.Lon);
        for (var x = tile.X - 1; x <= tile.X + 1; x++)
        for (var y = tile.Y - 1; y <= tile.Y + 1; y++)
        {
            using (var target = archive.CreateEntry($"15/{x}/{y}.tile.json.br").Open())
            using (var compressed = new BrotliStream(target, CompressionLevel.Fastest))
                JsonSerializer.Serialize(compressed, new
                {
                    schemaVersion = 1, z = 15, x, y, elements,
                    elevation = new { width = 2, size = 625, values = new { encoding = "float32-le", data = new byte[16] } }
                });
            using var walks = archive.CreateEntry($"sidewalks/15/{x}/{y}.json").Open();
            JsonSerializer.Serialize(walks, sidewalks);
        }
    }
}
