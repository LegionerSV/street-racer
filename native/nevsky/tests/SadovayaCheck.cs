using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class SadovayaCheck : Node3D
{
    private const long ArchWay = 173535861;
    private const long BankWay = 205423271;
    private CityStream stream = null!;
    private MapTileCache cache = null!;
    private Vector3 start, end, bank;
    private ulong began;
    private int failed, settled;
    private PlayerCar? testCar;
    private Vector3 driveStart, driveDirection;
    private float driveTarget;
    private int driveTick;

    public override void _Ready()
    {
        var city = CityData.Read();
        var arg = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--map-cache=", StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(arg?[12..]))
        {
            Check(false, "Укажите путь к кэшу Петербурга через --map-cache");
            GetTree().Quit(1);
            return;
        }
        city.TileCache = cache = new MapTileCache(arg[12..], city.Center);
        var center = city.ToLocal(59.71731, 30.39689);
        bank = city.ToLocal(59.71540, 30.40290);
        var builder = new StreetMapBuilder(cache, city);
        var network = builder.RoadNetwork(center, 850, CancellationToken.None).Roads;
        var arch = network.First(edge => edge.Way == ArchWay);
        start = CityData.Point(arch.Points[0]);
        end = CityData.Point(arch.Points[^1]);
        var moskovsky = city.ToLocal(59.90597, 30.31822);
        CheckLengths(network, builder.RoadNetwork(moskovsky, 850, CancellationToken.None).Roads);
        CheckCut();
        CheckLighting();
        CheckChannels();

        var key = new Vector2I(Mathf.FloorToInt(bank.X / city.Size), Mathf.FloorToInt(-bank.Z / city.Size));
        var block = builder.Build(key, CancellationToken.None);
        var roadHeights = block.Roads.Where(r => r.Way == BankWay).SelectMany(r => r.Points).Select(CityData.Point)
            .Where(p => new Vector2(p.X - bank.X, p.Z - bank.Z).Length() < 110).Select(p => p.Y).ToArray();
        var water = block.Surfaces[MapSurface.Water].Vertices
            .Where(p => new Vector2(p.X - bank.X, p.Z - bank.Z).Length() < 110).Select(p => p.Y).ToArray();
        var gap = roadHeights.Average() - water.Max();
        Check(gap is > -1 and < 5, $"Садовая у пруда: вода и полотно на местных отметках, разница {gap:F2} м");
        var fenceCount = block.Props.Count(p => p.Fence is "park" or "embankment" &&
            new Vector2(p.Point[0] - bank.X, p.Point[2] - bank.Z).LengthSquared() < 95 * 95);
        Check(fenceCount > 4, $"У зелёной стороны Садовой {fenceCount} секций ограждения рядом со снимком");

        stream = new CityStream(city) { Radius = 1 };
        AddChild(stream);
        began = Time.GetTicksMsec();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (testCar != null)
        {
            RunDrive();
            return;
        }
        var middle = (start + end) / 2;
        stream.UpdateAround(middle, bank);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() - began > 18000)
        {
            Check(false, stream.ErrorMessage ?? "Кварталы у Садовой не загрузились");
            GetTree().Quit(1);
            return;
        }
        if (!stream.IsReady(middle) || !stream.IsReady(bank) || ++settled < 20) return;
        var direction = end.DirectionTo(start);
        var side = direction.Cross(Vector3.Up).Normalized();
        foreach (var offset in new[] { -1.8f, 0f, 1.8f })
        {
            var a = start + direction * 4 + side * offset + Vector3.Up * 1.8f;
            var b = end - direction * 4 + side * offset + Vector3.Up * 1.8f;
            var hit = Surface(a, b);
            Check(hit.Name == "", $"Проезд под аркой, смещение {offset:+0.0;-0.0;0.0} м: {hit.Name} {hit.Point}");
        }
        var ceiling = Surface(middle + Vector3.Up * 2, middle + Vector3.Up * 24);
        var clearance = ceiling.Point.Y - middle.Y;
        Check(ceiling.Name == "building-passage" && Math.Abs(clearance - 5.5f) < .05f,
            $"Под аркой есть перекрытие с просветом {clearance:F2} м");
        var volume = Surface(middle + Vector3.Up * 5.7f, middle + Vector3.Up * 24);
        Check(volume.Name == "buildings" || volume.Name.StartsWith("facade-", StringComparison.Ordinal),
            $"Над перекрытием остаётся объём арки: {volume.Name}");

        var poles = stream.FindChildren("*", "StaticBody3D", true, false).OfType<CityObstacle>()
            .Where(p => p.Prop.Kind == "pole" && p.GlobalPosition.DistanceSquaredTo(bank with { Y = p.GlobalPosition.Y }) < 115 * 115)
            .Select(p => p.GlobalPosition).ToArray();
        var onRoad = poles.Count(p => Surface(p + Vector3.Up, p - Vector3.Up * 2).Name is "road" or "junction");
        Check(poles.Length > 1 && onRoad == 0, $"У пруда {poles.Length} фонарей, на проезжей части {onRoad}");
        driveDirection = start.DirectionTo(end);
        driveStart = start - driveDirection * 3 + side * 1.2f;
        driveTarget = start.DistanceTo(end) + 6;
        var floor = Surface(driveStart + Vector3.Up * 2, driveStart + Vector3.Down * 2);
        if (floor.Name is not ("road" or "junction"))
        {
            Check(false, $"Не найдена опора для старта у арки: {floor.Name}");
            GetTree().Quit(1);
            return;
        }
        driveStart.Y = floor.Point.Y + .85f;
        CallDeferred(nameof(SpawnCar));
    }

    private void SpawnCar()
    {
        foreach (var action in new[] { "accelerate", "brake", "left", "right", "handbrake", "boost" })
            if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        testCar = new PlayerCar { StreetMode = true };
        testCar.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(testCar);
        testCar.ResetPose(driveStart, Mathf.Atan2(-driveDirection.X, -driveDirection.Z));
    }

    private void RunDrive()
    {
        var car = testCar!;
        if (++driveTick <= 30) return;
        var speed = car.LinearVelocity.Dot(driveDirection);
        if (speed < 4.5f) Input.ActionPress("accelerate");
        else Input.ActionRelease("accelerate");
        var delta = car.Position - driveStart;
        var distance = delta.Dot(driveDirection);
        if (car.Grounded && !car.BodyContact && driveTick < 450 && distance < driveTarget) return;
        Input.ActionRelease("accelerate");
        Check(distance >= driveTarget && car.Grounded && !car.BodyContact,
            $"Машина проехала под аркой с опорой на колёса: {distance:F2} м");
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    public override void _ExitTree() => cache?.Dispose();

    private (string Name, Vector3 Point) Surface(Vector3 from, Vector3 to)
    {
        using var ray = PhysicsRayQueryParameters3D.Create(from, to, 1);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.TryGetValue("collider", out var item) && item.AsGodotObject() is Node node && node.GetParent() is { } parent
            ? (parent.Name, hit["position"].AsVector3()) : ("", Vector3.Inf);
    }

    private void CheckLengths(RoadInfo[] sadovaya, RoadInfo[] moskovsky)
    {
        Compare("Садовая улица", sadovaya, BankWay, [(59.7153024, 30.4032132), (59.7164596, 30.3995675)]);
        Compare("Садовая улица", sadovaya, 123459684, [(59.717297, 30.3969394), (59.7171835, 30.397297), (59.7170484, 30.3977197),
            (59.7168468, 30.3983561), (59.7164596, 30.3995675)]);
        Compare("Садовая улица", sadovaya, ArchWay, [(59.7173281, 30.3968411), (59.717297, 30.3969394)]);
        Compare("Московский проспект", moskovsky, 318767357,
            [(59.9082935, 30.3182021), (59.9080741, 30.3181884), (59.9071712, 30.3182427), (59.9070874, 30.3182465),
             (59.9062541, 30.3182934), (59.9061255, 30.318301), (59.9058846, 30.3183151), (59.9054198, 30.3183427),
             (59.9042922, 30.3184094), (59.9039847, 30.3184276), (59.9031057, 30.3184791)]);

        void Compare(string street, RoadInfo[] roads, long way, (double Lat, double Lon)[] coordinates)
        {
            var unique = roads.Where(edge => edge.Way == way).DistinctBy(edge => (Math.Min(edge.From, edge.To), Math.Max(edge.From, edge.To)));
            var modeled = unique.Sum(edge => edge.Points.Zip(edge.Points.Skip(1), (a, b) =>
                new Vector2(a[0] - b[0], a[2] - b[2]).Length()).Sum());
            var real = coordinates.Zip(coordinates.Skip(1), Distance).Sum();
            var change = 100 * (modeled - real) / real;
            Check(Math.Abs(change) < 1, $"{street}, way {way}: Godot {modeled:F2} м, OSM {real:F2} м, разница {change:F2}%");
        }

        static double Distance((double Lat, double Lon) a, (double Lat, double Lon) b)
        {
            const double radian = Math.PI / 180;
            var dLat = Math.Sin((a.Lat - b.Lat) * radian / 2);
            var dLon = Math.Sin((a.Lon - b.Lon) * radian / 2);
            var h = dLat * dLat + Math.Cos(a.Lat * radian) * Math.Cos(b.Lat * radian) * dLon * dLon;
            return 2 * 6371008.8 * Math.Asin(Math.Sqrt(h));
        }
    }

    private void CheckLighting()
    {
        Vector3[] points = [-Vector3.Forward * 2, -Vector3.Forward * 18, Vector3.Forward * 30,
            Vector3.Forward * 60, Vector3.Forward * 90, Vector3.Forward * 120];
        var selected = CityStream.SelectLamps(points, Vector3.Zero, Vector3.Forward, 4);
        var fallback = CityStream.SelectLamps(points, Vector3.Zero, Vector3.Zero, 2);
        Check(selected.Contains(Vector3.Forward * 90) && selected.Contains(Vector3.Forward * 30) &&
            fallback.Contains(-Vector3.Forward * 2) && CityStream.SelectLamps([], Vector3.Zero, Vector3.Forward, 4).Length == 0,
            "Фонари впереди попадают в пул освещения; без курса остаются ближайшие");
    }

    private void CheckCut()
    {
        var cuts = new StreamBuildingCuts();
        var area = new MapArea("part", 1, new(), [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)], []);
        cuts.AddPart(area, 3, 9, area.Bounds.Grow(.1f));
        var mesh = new MeshTriangles();
        cuts.Draw(mesh, [new(0, 3.1f, 0), new(4, 3.1f, 0), new(4, 8.9f, 0), new(0, 8.9f, 0)]);
        Check(mesh.Count == 0, "Совпадающая с секцией облицовка оболочки вырезана");
        cuts.Draw(mesh, [new(0, 1, 0), new(4, 1, 0), new(4, 2, 0), new(0, 2, 0)]);
        Check(mesh.Count == 6, "Стена под приподнятой секцией сохраняется");
        var passage = new StreamBuildingCuts();
        passage.AddPassage(new StreamBuildingCuts.Passage(new Vector3(0, 0, 0), new Vector3(0, 0, 8), 6.6f));
        var arch = new MeshTriangles();
        passage.Draw(arch, [new(-7, 0, 4), new(7, 0, 4), new(7, 10, 4), new(-7, 10, 4)]);
        Check(arch.Finish().Vertices.Chunk(3).All(face =>
            Math.Abs(face.Average(p => p.X)) > 3 || face.Average(p => p.Y) >= 5.5f),
            "Вырез по форме проезда сохраняет простенки и верхний объём");
    }

    private void CheckChannels()
    {
        var channel = new MapArea("water", 1, new(), [new(0, 0, 0), new(190, 0, 0), new(190, 0, 9), new(0, 0, 9)], []);
        var wide = new MapArea("water", 2, new(), [new(0, 0, 0), new(100, 0, 0), new(100, 0, 92), new(0, 0, 92)], []);
        Check(StreamWaterfront.IsUntypedChannel(channel) && !StreamWaterfront.IsUntypedChannel(wide) &&
            !StreamWaterfront.IsUntypedChannel(channel with { Tags = new() { ["water"] = "pond" } }),
            "Медиана применяется к узкому каналу без типа; явный пруд и широкая акватория сохраняют своё правило");
    }

    private void Check(bool ok, string message)
    {
        if (!ok) failed++;
        GD.Print((ok ? "PASS: " : "FAIL: ") + message);
    }
}
