using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Godot;

public partial class RoadStreamingRegressions : Node3D
{
    private const float SeamX = -3250;
    private const float SeamZ = 2590;
    private const long MarataNode = 9712335444;
    private const long MarataPortal = 7984385355;
    private MapTileCache cache = null!;
    private CityStream marataStream = null!, bridgeStream = null!;
    private Vector3 marata, bridge;
    private RoadInfo mainStreet = null!, ramp = null!;
    private RoadInfo tunnelApproach = null!, tunnel = null!;
    private (Vector3 West, Vector3 Mid, Vector3 East)[] bridgeSamples = [];
    private int failures, settled;
    private ulong deadline;

    public override void _Ready()
    {
        try { Prepare(); }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            SetPhysicsProcess(false);
            GetTree().Quit(1);
        }
    }

    private void Prepare()
    {
        var city = CityData.Read();
        var path = OS.GetCmdlineUserArgs().Single(arg => arg.StartsWith("--map-cache=", StringComparison.Ordinal))[12..];
        city.TileCache = cache = new MapTileCache(path, city.Center);
        var builder = new StreetMapBuilder(cache, city);
        CheckPavingOnJoinedRoad(city, builder);
        CheckLaneTaper(city, builder, 59.9425465, 30.3167755, 836341927, 548349398, 2507563567, dropsLeft: true);
        CheckLaneTaper(city, builder, 59.9394495, 30.3088099, 346532154, 346532155, 2452137139, sideStreet: true);
        marata = city.ToLocal(59.9211646, 30.3441599);
        bridge = city.ToLocal(59.9085244, 30.3183700);
        var roads = builder.RoadNetwork(marata, 300, CancellationToken.None).Roads;
        mainStreet = roads.Single(road => road.Way == 511116164 && road.To == MarataNode);
        ramp = roads.Single(road => road.Way == 1087321844 && road.From == MarataNode);
        tunnelApproach = roads.Single(road => road.Way == ramp.Way && road.From == ramp.To && road.To == MarataPortal);
        tunnel = roads.Single(road => road.Way == 856305813 && road.From == tunnelApproach.To);
        var mainExit = roads.Single(road => road.Way == mainStreet.Way && road.From == MarataNode);
        var delta = Math.Abs(mainStreet.Points[^1][1] - ramp.Points[0][1]);
        var existingHeight = cache.Terrain!.At(marata.X, marata.Z, road: true) - cache.Datum + .14f;
        Check(delta < .05f && mainStreet.Next.Contains(ramp.Id) && mainStreet.Next.Contains(mainExit.Id) &&
            Math.Abs(mainStreet.Points[^1][1] - existingHeight) < .35f,
            $"Марата: переход в проезд {mainStreet.Next.Contains(ramp.Id)}, перепад {delta:F2} м, " +
            $"отклонение основной дороги {mainStreet.Points[^1][1] - existingHeight:F2} м");

        var approaches = builder.RoadNetwork(bridge, 250, CancellationToken.None).Roads;
        bridgeSamples = Enumerable.Range(0, 68).Select(i =>
        {
            var station = bridge + Vector3.Forward * (i * .25f - 1.2f);
            var west = Closest(approaches, station, 309699011);
            var east = Closest(approaches, station, 139933521, 318767360);
            var across = (east.Point - west.Point) with { Y = 0 };
            var middle = (west.Point + east.Point) / 2 + across.Normalized() * (west.Width - east.Width) / 4;
            return (west.Point, middle, east.Point);
        }).ToArray();

        AddChild(marataStream = new CityStream(city) { Radius = 0 });
        AddChild(bridgeStream = new CityStream(city) { Radius = 0 });
        var fixturePath = ProjectSettings.GlobalizePath("user://road-seam-" + Guid.NewGuid().ToString("N") + ".srtmap");
        try
        {
            WriteTunnelFixture(fixturePath, city);
            using var fixture = new MapTileCache(fixturePath, city.Center);
            var tunnel = new StreetMapBuilder(fixture, city);
            var cellZ = Mathf.FloorToInt(-SeamZ / city.Size);
            var cellX = Mathf.FloorToInt(SeamX / city.Size);
            AddRoadCollision(tunnel.Build(new Vector2I(cellX - 1, cellZ), CancellationToken.None), 2);
            AddRoadCollision(tunnel.Build(new Vector2I(cellX, cellZ), CancellationToken.None), 4);
        }
        finally { File.Delete(fixturePath); }
        deadline = Time.GetTicksMsec() + 30000;
    }

    public override void _PhysicsProcess(double delta)
    {
        marataStream.UpdateAround(marata, marata);
        bridgeStream.UpdateAround(bridge, bridge);
        if (marataStream.ErrorMessage != null || bridgeStream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            Check(false, marataStream.ErrorMessage ?? bridgeStream.ErrorMessage ?? "Коллизии контрольных кварталов не загрузились");
            GetTree().Quit(1);
            return;
        }
        if (!marataStream.IsReady(marata) || !bridgeStream.IsReady(bridge) || ++settled < 12) return;

        var entry = CityData.Point(ramp.Points[0]);
        var justInside = CityData.Point(ramp.Points[1]);
        var entryGround = Ray(entry.Lerp(justInside, .4f), mainStreet.Points[^1][1] + .7f, mainStreet.Points[^1][1] - 8);
        var entryStep = Math.Abs(entryGround.Height - mainStreet.Points[^1][1]);
        Check(entryGround.Surface is "road" or "junction" && entryStep < .25f,
            $"Марата: физическое полотно на входе в проезд {entryGround.Surface}, перепад {entryStep:F2} м");

        var hits = bridgeSamples.Select(sample => Ray(sample.Mid, sample.Mid.Y + 1.5f, sample.Mid.Y - 1)).ToArray();
        var missing = hits.Select((hit, index) => (hit.Surface, index)).Where(hit => hit.Surface != "road").ToArray();
        Check(missing.Length == 0,
            $"Ново-Московский мост: {hits.Length - missing.Length}/{hits.Length} физических опор между направлениями" +
            (missing.Length == 0 ? "" : $", пропуски {string.Join(", ", missing.Select(hit => $"{hit.index}: {hit.Surface}"))}"));
        var lift = Vector3.Up * .55f;
        var blocked = bridgeSamples.Count(sample => Ray(sample.West + lift, sample.East + lift).Surface != "нет поверхности");
        Check(blocked == 0, $"Ново-Московский мост: препятствий между направлениями {blocked}");

        var beforePortal = CityData.Point(tunnelApproach.Points[^2]).Lerp(CityData.Point(tunnelApproach.Points[^1]), .5f);
        var afterPortal = CityData.Point(tunnel.Points[0]).Lerp(CityData.Point(tunnel.Points[1]), .5f);
        var tunnelLine = tunnel.Points.Select(CityData.Point).Prepend(beforePortal).ToArray();
        var cabin = Vector3.Up * 1.2f;
        var tunnelObstacles = tunnelLine.Zip(tunnelLine.Skip(1), (a, b) => Ray(a + cabin, b + cabin).Surface)
            .Where(surface => surface != "нет поверхности").ToArray();
        var portalStep = Math.Abs(tunnelApproach.Points[^1][1] - tunnel.Points[0][1]);
        var portalHits = new[] { beforePortal, afterPortal }.Select(point => Ray(point, point.Y + 1, point.Y - 1)).ToArray();
        Check(tunnelApproach.Next.Contains(tunnel.Id) && portalStep < .05f && portalHits.All(hit => hit.Surface == "road"),
            $"Марата: полотно по обе стороны портала {portalHits[0].Surface}/{portalHits[1].Surface}, стык {portalStep:F2} м");
        Check(tunnelObstacles.Length == 0, $"Марата: препятствий в проезде {tunnelObstacles.Length}" +
            (tunnelObstacles.Length == 0 ? "" : $" ({string.Join(", ", tunnelObstacles)})"));

        var left = Ray(new Vector3(SeamX - .02f, 0, SeamZ), 50, -30, 2);
        var right = Ray(new Vector3(SeamX + .02f, 0, SeamZ), 50, -30, 4);
        var step = Math.Abs(left.Height - right.Height);
        Check(float.IsFinite(step) && step < .025f,
            $"Тоннель из трёх OSM-путей: физические высоты на шве {left.Height:F3} и {right.Height:F3} м, перепад {step:F3} м");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    public override void _ExitTree() => cache?.Dispose();

    private void CheckPavingOnJoinedRoad(CityData city, StreetMapBuilder builder)
    {
        var target = city.ToLocal(59.9424597, 30.3163416);
        var key = new Vector2I(Mathf.FloorToInt(target.X / city.Size), Mathf.FloorToInt(-target.Z / city.Size));
        var surfaces = builder.Build(key, CancellationToken.None, withPalaceLook: true).Surfaces;
        var track = builder.RoadNetwork(target, 100, CancellationToken.None).Roads
            .Single(road => road.Way == 237296235 && road.From == 2455238906);
        var path = new TravelPath(track.Points);
        var samples = new[] { -.15f, 0, .15f }.SelectMany(x => new[] { -.15f, 0, .15f }
            .Select(z => target + new Vector3(x, 0, z))).ToArray();
        var paved = samples.Count(point => Covers(MapSurface.Road, point));
        var stray = samples.Count(HasSidewalk);
        var sidewalk = Enumerable.Range(13, 8).Any(distance =>
        {
            var (point, direction) = path.Sample(distance);
            return Enumerable.Range(41, 15).Any(offset =>
                HasSidewalk(point + direction.Cross(Vector3.Up) * (offset * .1f)));
        });
        Check(paved == samples.Length && stray == 0 && sidewalk,
            $"Дворцовая у Зимней канавки: асфальт в {paved}/{samples.Length} точках, плитка на стыке в {stray}, тротуар у берега {sidewalk}");

        bool HasSidewalk(Vector3 point) => Covers(MapSurface.Sidewalk, point) || Covers(MapSurface.PalaceSlabs, point);

        bool Covers(MapSurface kind, Vector3 point) => surfaces.TryGetValue(kind, out var surface) &&
            surface.Vertices.Chunk(3).Any(face => Geometry2D.IsPointInPolygon(new Vector2(point.X, point.Z),
                face.Select(vertex => new Vector2(vertex.X, vertex.Z)).ToArray()));
    }

    private void CheckLaneTaper(CityData city, StreetMapBuilder builder, double lat, double lon, long wide, long narrow, long node,
        bool dropsLeft = false, bool sideStreet = false)
    {
        var target = city.ToLocal(lat, lon);
        var roads = builder.RoadNetwork(target, 220, CancellationToken.None).Roads;
        var entry = roads.Single(road => road.Way == wide && road.To == node);
        var exit = roads.Single(road => road.Way == narrow && road.From == node);
        var path = new TravelPath(entry.Points);
        var exitPath = new TravelPath(exit.Points);
        var sections = new[] { -30f, -20f, -12f, -6f, -1f, 1f }.Select(distance =>
            distance < 0 ? path.Sample(path.Length + distance) : exitPath.Sample(distance)).ToArray();
        var triangles = sections.SelectMany(section => new[] { Cell(section.Point),
            Cell(section.Point + section.Forward.Cross(Vector3.Up) * 6) }).Distinct().ToDictionary(key => key, key =>
            builder.Build(key, CancellationToken.None).Surfaces[MapSurface.Road].Vertices.Chunk(3)
                .Select(face => face.Select(point => new Vector2(point.X, point.Z)).ToArray()).ToArray());
        var widths = sections.Select(section =>
        {
            var side = section.Forward.Cross(Vector3.Up);
            for (var step = 1; step <= 60; step++)
            {
                var point = section.Point + side * (.1f * step);
                if (!triangles[Cell(point)].Any(face => Geometry2D.IsPointInPolygon(new Vector2(point.X, point.Z), face)))
                    return .1f * (step - 1);
            }
            return 6;
        }).ToArray();
        Check(entry.Next.Contains(exit.Id) && widths[1] > widths[2] + .25f && widths[2] > widths[3] + .20f &&
            Math.Abs(widths[3] - exit.Width / 2) < .35f && (sideStreet || Math.Abs(widths[^2] - widths[^1]) < .3f),
            $"{entry.Name}: переход {entry.Lanes}→{exit.Lanes}, правый край в метрах: {string.Join(", ", widths.Select(w => $"{w:F2}"))}");

        var dropped = dropsLeft ? 0 : entry.Offsets.Length - 1;
        var adjacent = dropsLeft ? 1 : dropped - 1;
        var middle = path.Length - 12;
        var separation = Math.Abs(entry.LaneOffset(path, middle, dropped) - entry.LaneOffset(path, middle, adjacent));
        var matches = Enumerable.Range(0, entry.Offsets.Length).All(lane =>
        {
            var next = exit.ContinuingLane(entry, path, exitPath, lane);
            return Math.Abs(entry.LaneOffset(path, path.Length, lane) - exit.LaneOffset(exitPath, 0, next)) < .01f;
        });
        Check(matches && separation is > .2f and < 2.4f,
            $"{entry.Name}: траектории совпадают на стыке {matches}, между сливающимися полосами за 12 м осталось {separation:F2} м");

        Vector2I Cell(Vector3 point) => new(Mathf.FloorToInt(point.X / city.Size), Mathf.FloorToInt(-point.Z / city.Size));
    }

    private void WriteTunnelFixture(string path, CityData city)
    {
        var metersPerLongitude = 111320 * Math.Cos(city.Center.Lat * Math.PI / 180);
        var coordinates = new[] { -170, -30, 500, 880 }.Select(x => new Vector3(SeamX + x, 0, SeamZ)).ToArray();
        var nodes = coordinates.Select((point, index) => new
        {
            type = "node", id = index + 1, lat = city.Center.Lat - point.Z / 111320d,
            lon = city.Center.Lon + point.X / metersPerLongitude
        }).ToArray();
        var sources = coordinates.Select(cache.Source).ToArray();
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var version = new StreamWriter(archive.CreateEntry("version").Open()))
            version.Write("street-racer-source-1");
        for (var x = sources[0].X - 1; x <= sources[^1].X + 1; x++)
        for (var y = sources[0].Y - 1; y <= sources[0].Y + 1; y++)
        {
            var elements = nodes.Cast<object>().ToList();
            for (var i = 0; i < sources.Length - 1; i++)
                if (y == sources[0].Y && sources[i].X <= x && sources[i + 1].X >= x)
                    elements.Add(new { type = "way", id = 100 + i, nodes = new[] { i + 1, i + 2 },
                        tags = new { highway = "tertiary", tunnel = "yes" } });
            using var target = archive.CreateEntry($"15/{x}/{y}.tile.json.br").Open();
            using var compressed = new BrotliStream(target, CompressionLevel.Fastest);
            JsonSerializer.Serialize(compressed, new
            {
                schemaVersion = 1, z = 15, x, y, elements,
                elevation = new { width = 2, size = 625, values = new { encoding = "float32-le", data = new byte[16] } }
            });
        }
    }

    private void AddRoadCollision(StreamGeometry geometry, uint layer)
    {
        using var shape = new ConcavePolygonShape3D { BackfaceCollision = true };
        shape.SetFaces(geometry.Surfaces[MapSurface.Road].Vertices);
        var body = new StaticBody3D { CollisionLayer = layer, CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = shape });
        AddChild(body);
    }

    private (string Surface, float Height) Ray(Vector3 point, float from, float to, uint mask = 1) =>
        Ray(point with { Y = from }, point with { Y = to }, mask);

    private (string Surface, float Height) Ray(Vector3 from, Vector3 to, uint mask = 1)
    {
        using var query = PhysicsRayQueryParameters3D.Create(from, to, mask);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count == 0 ? ("нет поверхности", float.NaN) :
            (((Node)hit["collider"]).GetParent().Name, ((Vector3)hit["position"]).Y);
    }

    private static (Vector3 Point, float Width) Closest(RoadInfo[] roads, Vector3 target, params long[] ways)
    {
        var best = Vector3.Inf;
        var distance = float.PositiveInfinity;
        var width = 0f;
        foreach (var road in roads.Where(road => ways.Contains(road.Way)))
        for (var i = 1; i < road.Points.Length; i++)
        {
            var a = CityData.Point(road.Points[i - 1]);
            var b = CityData.Point(road.Points[i]);
            var line = new Vector2(b.X - a.X, b.Z - a.Z);
            if (line.LengthSquared() < .001f) continue;
            var offset = new Vector2(target.X - a.X, target.Z - a.Z);
            var t = Mathf.Clamp(offset.Dot(line) / line.LengthSquared(), 0, 1);
            var current = offset.DistanceSquaredTo(line * t);
            if (current >= distance) continue;
            distance = current;
            best = a.Lerp(b, t);
            width = road.Width;
        }
        return (best, width);
    }

    private void Check(bool success, string message)
    {
        if (!success) failures++;
        GD.Print($"{(success ? "PASS" : "FAIL")} {message}");
    }
}
