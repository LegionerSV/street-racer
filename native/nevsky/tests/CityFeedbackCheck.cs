using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class CityFeedbackCheck : Node3D
{
    private readonly Dictionary<Vector2I, StreamGeometry> blocks = new();
    private CityData city = null!;
    private StreetMapBuilder builder = null!;
    private MapTileCache cache = null!;
    private CityStream stream = null!;
    private Vector3 trafficPoint, trafficHeading;
    private PlayerCar? car;
    private RivalDriver? gateDriver;
    private MovementStage stage;
    private Vector3 previous;
    private float unsupported;
    private (Vector3 From, Vector3 To)[] sinopLanes = [];
    private Vector3 sinopCenter;
    private int settled;
    private ulong deadline;
    private int failures;
    private enum MovementStage { Traffic, LoadGates, SpawnCar, Drive, Sinop }

    public override void _Ready()
    {
        city = CityData.Read();
        city.TileCache = cache = MapTileCache.OpenForGame(city.Center);
        builder = new StreetMapBuilder(cache, city);
        CheckTunnel();
        CheckNevskyApproach();
        CheckTramways();
        CheckTunnelRims();
        CheckLiteynyApproach();
        CheckQuay();
        CheckLamps();
        AddChild(stream = new CityStream(city) { Radius = 2 });
        deadline = Time.GetTicksMsec() + 45000;
    }

    private void CheckTunnel()
    {
        var center = city.ToLocal(59.9155800, 30.3508200);
        var roads = builder.RoadNetwork(center, 480, CancellationToken.None).Roads;
        CheckRoads(roads, [549589774, 549589775, 549589776, 549589777, 138833022]);
        sinopCenter = city.ToLocal(59.92443, 30.39086);
        var sinopRoads = builder.RoadNetwork(sinopCenter, 350, CancellationToken.None).Roads;
        long[] sinopWays = [1282039801, 1282039802, 495749960, 199661960];
        CheckRoads(sinopRoads, sinopWays);
        sinopLanes = sinopRoads.Where(road => sinopWays.Contains(road.Way)).SelectMany(LaneRays).ToArray();
        var entry = roads.Where(road => road.Way == 549589776).MinBy(road =>
            CityData.Point(road.Points[0]).DistanceSquaredTo(center))!;
        var path = new TravelPath(entry.Points);
        var (point, heading) = path.Sample(path.Length * .4f);
        trafficPoint = point + heading.Cross(Vector3.Up) * entry.NominalLaneOffset(0);
        trafficHeading = heading;

        static IEnumerable<(Vector3 From, Vector3 To)> LaneRays(RoadInfo road)
        {
            var path = new TravelPath(road.Points);
            for (float distance = 1; distance < path.Length - 1; distance += 3)
            {
                var (a, forward) = path.Sample(distance);
                var (b, next) = path.Sample(Math.Min(path.Length - .25f, distance + 3));
                for (var lane = 0; lane < road.Offsets.Length; lane++)
                {
                    var offset = road.NominalLaneOffset(lane);
                    foreach (var side in new[] { -.65f, .65f })
                        yield return (a + forward.Cross(Vector3.Up) * (offset + side) + Vector3.Up,
                            b + next.Cross(Vector3.Up) * (offset + side) + Vector3.Up);
                }
            }
        }
    }

    private void CheckRoads(RoadInfo[] roads, long[] ways)
    {
        foreach (var way in ways)
        {
            var samples = roads.Where(road => road.Way == way).SelectMany(Lanes).ToArray();
            var gap = samples.Select(p => Math.Abs(p.Y - RoadHeight(p))).DefaultIfEmpty(float.PositiveInfinity).Max();
            Check(gap < .35f, $"Подъезды и тоннели, путь {way}: расхождение направляющей с покрытием {gap:F2} м");
        }

        static IEnumerable<Vector3> Lanes(RoadInfo road)
        {
            var path = new TravelPath(road.Points);
            for (float distance = 3; distance < path.Length - 3; distance += 7)
            {
                var (point, direction) = path.Sample(distance);
                for (var lane = 0; lane < road.Offsets.Length; lane++)
                    yield return point + direction.Cross(Vector3.Up) * road.LaneOffset(path, distance, lane);
            }
        }
    }

    private void CheckNevskyApproach()
    {
        var center = city.ToLocal(59.9246550, 30.3902900);
        var roads = builder.RoadNetwork(center, 480, CancellationToken.None).Roads;
        var rising = roads.Single(road => road.Way == 1424478414);
        var descending = roads.Single(road => road.Way == 1424478418);
        var a = new TravelPath(rising.Points);
        var b = new TravelPath(descending.Points);
        foreach (var position in new[] { .54f, .72f, .90f })
        {
            var first = a.Sample(a.Length * position).Point;
            var second = b.Sample(b.Length * (1 - position)).Point;
            var middle = (first + second) / 2;
            var surface = RoadHeight(middle);
            Check(Math.Abs(surface - middle.Y) < .40f, $"Подъезд к мосту Александра Невского: середина {middle}, полотно {surface:F2}");
        }
    }

    private void CheckTramways()
    {
        CheckRails("Ново-Каменный мост", city.ToLocal(59.915265, 30.350627));
        CheckRails("Троицкий мост", city.ToLocal(59.948756, 30.327474));
        var entrance = city.ToLocal(59.94646, 30.32941);
        var blocks = new[] { entrance, entrance + Vector3.Back * 14, entrance + Vector3.Forward * 14 }
            .Select(GeometryAt).Distinct().ToArray();
        var heads = blocks.SelectMany(block => block.Surfaces.GetValueOrDefault(MapSurface.Rail)?.Vertices ?? [])
            .Where(p => Horizontal(p - entrance).LengthSquared() < 18 * 18).ToArray();
        var walls = blocks.SelectMany(block => block.Props).Where(prop => prop.Fence == "embankment" &&
            Horizontal(CityData.Point(prop.Point) - entrance).LengthSquared() < 24 * 24);
        var intersections = walls.Count(wall => heads.Any(p => WallCoversRail(wall, p)));
        Check(heads.Length > 0 && intersections == 0,
            $"Южный въезд на Троицкий мост: {heads.Length} вершин рельсов, парапетов поперёк пути {intersections}");

        void CheckRails(string label, Vector3 center)
        {
            var rail = GeometryAt(center).Surfaces.GetValueOrDefault(MapSurface.Rail);
            var nearby = rail?.Vertices.Where(point => Horizontal(point - center).LengthSquared() < 12 * 12).ToArray() ?? [];
            var supported = nearby.Count(point => Math.Abs(point.Y - RoadHeight(point) - .028f) < .24f);
            Check(nearby.Length >= 36 && supported == nearby.Length,
                $"{label}: {supported}/{nearby.Length} точек трамвайных рельсов на общем настиле");
        }

        static bool WallCoversRail(StreetProp wall, Vector3 point)
        {
            var delta = point - CityData.Point(wall.Point);
            var axis = new Vector3(Mathf.Sin(wall.Heading), 0, Mathf.Cos(wall.Heading));
            return Math.Abs(delta.Y) < .75f && Math.Abs(delta.Dot(axis)) < wall.Length / 2 &&
                Math.Abs(delta.Dot(axis.Cross(Vector3.Up))) < (wall.Width > 0 ? wall.Width : .60f) / 2 + .12f;
        }
    }

    private void CheckTunnelRims()
    {
        var ligovsky = city.ToLocal(59.915265, 30.350627);
        var guards = GeometryAt(ligovsky).Props.Count(prop => prop.Id.StartsWith("tunnel-cut/", StringComparison.Ordinal));
        Check(guards > 0, $"Лиговский у Обводного: {guards} секций ограждения по краям спусков");
        var liteyny = city.ToLocal(59.95017, 30.34940);
        var nearby = new[] { liteyny, liteyny + Vector3.Left * 140, liteyny + Vector3.Right * 140 }.Select(GeometryAt)
            .Distinct().SelectMany(block => block.Props)
            .Where(prop => prop.Id.StartsWith("tunnel-cut/", StringComparison.Ordinal) &&
                Horizontal(CityData.Point(prop.Point) - liteyny).LengthSquared() < 220 * 220).ToArray();
        Check(nearby.Length > 0 && nearby.All(prop => prop.Fence == "bridge" && prop.GraniteParapet &&
            prop.Height >= 1 && prop.Width >= .5f),
            $"Воскресенская набережная у Литейного моста: {nearby.Length} секций гранитного парапета у открытой выемки");
    }

    private void CheckLiteynyApproach()
    {
        var anchor = city.ToLocal(59.94991, 30.34905);
        var roads = builder.RoadNetwork(anchor, 200, CancellationToken.None).Roads;
        var tunnel = roads.Single(road => road.Way == 551694473);
        var approach = roads.Single(road => road.Way == 240691032 && road.To == tunnel.From);
        var entryPath = approach.TrafficPath;
        var tunnelPath = tunnel.TrafficPath;
        var sections = new[] { -15f, -10f, -6f, -3f, -1f, 1f, 3f };
        var onPavement = sections.Count(distance =>
        {
            var (point, heading) = distance < 0 ? entryPath.Sample(entryPath.Length + distance) : tunnelPath.Sample(distance);
            var right = heading.Cross(Vector3.Up) * 2.85f;
            return Math.Abs(point.Y - RoadHeight(point + right)) < .35f;
        });
        Check(approach.Next.Contains(tunnel.Id) && approach.Offsets.Length == 1 && approach.Width >= 6.7f && onPavement == sections.Length,
            $"Литейный мост: ширина подхода {approach.Width:F2} м · боковая часть полотна в {onPavement}/{sections.Length} сечениях у портала");
    }

    private void CheckQuay()
    {
        var center = city.ToLocal(59.941755, 30.397720);
        var roads = builder.RoadNetwork(center, 220, CancellationToken.None).Roads;
        var first = roads.First(road => road.Way == 23093979);
        var east = roads.Where(road => road.Way == 240315782).Select(road => new TravelPath(road.Points)).ToArray();
        var west = new TravelPath(first.Points);
        var supported = 0;
        var checkedSections = 0;
        for (var distance = 62f; distance < west.Length - 6; distance += 5)
        {
            var (point, _) = west.Sample(distance);
            var other = east.SelectMany(path => Enumerable.Range(0, 60).Select(i => path.Sample(path.Length * i / 59).Point))
                .MinBy(candidate => Horizontal(candidate - point).LengthSquared());
            if (Math.Abs(other.Y - point.Y) > .4f) continue;
            var middle = (point + other) / 2;
            checkedSections++;
            if (Math.Abs(RoadHeight(middle) - middle.Y) < .28f) supported++;
        }
        Check(checkedSections > 0 && supported == checkedSections,
            $"Синопская, общий участок: покрытие в {supported}/{checkedSections} центральных сечений");
        var fences = GeometryAt(center).Props.Where(prop => prop.Fence == "embankment" &&
            Horizontal(CityData.Point(prop.Point) - center).LengthSquared() < 85 * 85).ToArray();
        Check(fences.Any(prop => prop.Id.StartsWith("sinop-bank/", StringComparison.Ordinal)) &&
            !fences.Any(prop => prop.Id.StartsWith("bank/", StringComparison.Ordinal)),
            $"Синопская: {fences.Length} прибрежных секций, без второго парапета у проезжей части");
    }

    private void CheckLamps()
    {
        var center = city.ToLocal(59.919660, 30.397150);
        var props = new[] { center, center + Vector3.Left * 120, center + Vector3.Forward * 100 }
            .Select(GeometryAt).Distinct().SelectMany(block => block.Props).Where(prop => prop.Kind == "pole");
        var lamps = props.Select(prop => CityData.Point(prop.Point))
            .Where(point => Horizontal(point - center).LengthSquared() < 170 * 170).ToArray();
        var intrusions = lamps.Count(point =>
        {
            var probe = point + Vector3.Up * 2.8f;
            var height = RoadHeight(probe);
            return height >= point.Y - .08f && height < point.Y + CityDecoration.LampHeight - .08f;
        });
        Check(lamps.Length > 0 && intrusions == 0,
            $"Эстакада у Шлиссельбургского моста: {lamps.Length} фонарей, пересечений полотна {intrusions}");
    }

    public override void _PhysicsProcess(double delta)
    {
        if (stage == MovementStage.Sinop)
        {
            CheckSinopPassage();
            return;
        }
        if (stage != MovementStage.Traffic)
        {
            CheckGateDrive((float)delta);
            return;
        }
        stream.UpdateAround(trafficPoint, trafficPoint);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            Check(false, stream.ErrorMessage ?? "Подъезд к тоннелю у Лиговского не загрузился");
            GetTree().Quit(1);
            return;
        }
        if (!stream.IsReady(trafficPoint) || ++settled < 8) return;
        var vehicle = NativeFleet.Instance.Create(1, true);
        AddChild(vehicle);
        var highGuide = trafficPoint + Vector3.Up * 1.15f;
        vehicle.Follow(highGuide, trafficHeading, 8, true, trafficPoint + Vector3.Up * 90, 0);
        var virtualPosition = vehicle.Position;
        Check(vehicle.Visible && vehicle.Freeze && virtualPosition.Y > trafficPoint.Y + vehicle.Spec.RideHeight + 1,
            "Трафик: виртуальная машина находится выше коллизионного покрытия на тестовой отметке");
        vehicle.Follow(highGuide, trafficHeading, 8, true, trafficPoint, (float)delta);
        Check(vehicle.Visible && !vehicle.Freeze && Math.Abs(vehicle.Position.Y - trafficPoint.Y - vehicle.Spec.RideHeight) < .2f,
            $"Трафик у портала: машина включается на покрытии, ошибка высоты {vehicle.Position.Y - trafficPoint.Y - vehicle.Spec.RideHeight:F2} м");
        vehicle.QueueFree();
        stream.QueueFree();
        stage = MovementStage.LoadGates;
        CallDeferred(nameof(LoadGates));
    }

    private void LoadGates()
    {
        var access = FortressWallsArt.AccessPoints(city, (x, z) => cache.Terrain!.At(x, z, road: true) - cache.Datum);
        var path = new StationPath(access.Reverse(), 2.6f);
        gateDriver = new RivalDriver(path, 1, new RacerTraits(.9f, .4f, .85f), 5);
        settled = 0;
        deadline = Time.GetTicksMsec() + 55000;
        AddChild(stream = new CityStream(city) { Radius = 2 });
    }

    private void CheckGateDrive(float delta)
    {
        if (gateDriver == null || stage == MovementStage.SpawnCar) return;
        var (point, _) = gateDriver.Sample(gateDriver.Distance);
        var (ahead, _) = gateDriver.Sample(gateDriver.Distance + 80);
        stream.UpdateAround(car?.Position ?? point, ahead);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            var detail = "";
            if (car != null)
            {
                var axis = gateDriver.Sample(gateDriver.Distance).Forward;
                var space = GetWorld3D().DirectSpaceState;
                var origin = car.Position + Vector3.Up * .18f;
                using var ray = PhysicsRayQueryParameters3D.Create(origin, origin + axis * 10, 1);
                var hit = space.IntersectRay(ray);
                var surface = hit.Count == 0 ? "нет препятствия по оси" :
                    $"{((Node)hit["collider"]).GetParent().Name} в {hit["position"]}";
                detail = $", машина {car.Position}, скорость {car.LinearVelocity.Length():F2} м/с, {surface}";
            }
            Finish(false, stream.ErrorMessage ?? $"Петропавловская крепость: проезд прерван на отметке {gateDriver.Distance:F1} м{detail}");
            return;
        }
        if (stage == MovementStage.LoadGates)
        {
            if (!stream.IsReady(point) || !stream.IsReady(ahead) || ++settled < 8) return;
            stage = MovementStage.SpawnCar;
            CallDeferred(nameof(SpawnGateCar));
            return;
        }
        if (car == null) return;
        if (++settled <= 40) return;
        unsupported = car.Grounded ? 0 : unsupported + delta;
        if (settled > 41 && previous.DistanceTo(car.Position) > 3.5f || unsupported > .85f || car.Position.Y < point.Y - 1.4f)
        {
            Finish(false, $"Петропавловская крепость: потеря опоры или сброс на отметке {gateDriver.Distance:F1} м, " +
                $"машина {car.Position}, направляющая {point}");
            return;
        }
        if (gateDriver.Sample(gateDriver.Distance + 7).Point.DistanceTo(point) < .2f)
        {
            Check(true, $"Петропавловская крепость: {gateDriver.Distance - 5:F0} м через мост и двое ворот");
            car.QueueFree();
            stream.QueueFree();
            stage = MovementStage.Sinop;
            CallDeferred(nameof(LoadSinop));
            return;
        }
        previous = car.Position;
        gateDriver.Step(car, 0, stream.IsReady(ahead) ? 13 : 4, delta);
    }


    private void SpawnGateCar()
    {
        car = new PlayerCar { Name = "FortressTestCar", StreetMode = true, ComputerControls = default(DriverControls) };
        car.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(car);
        gateDriver!.Place(car, 0);
        previous = car.Position;
        settled = 0;
        stage = MovementStage.Drive;
    }

    private void LoadSinop()
    {
        settled = 0;
        deadline = Time.GetTicksMsec() + 45000;
        AddChild(stream = new CityStream(city) { Radius = 2 });
    }

    private void CheckSinopPassage()
    {
        stream.UpdateAround(sinopCenter, sinopCenter);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            Finish(false, stream.ErrorMessage ?? "Синопская: коллизии подпорной стены не загрузились");
            return;
        }
        if (sinopLanes.Any(ray => !stream.IsReady(ray.From) || !stream.IsReady(ray.To)) || ++settled < 8) return;
        var space = GetWorld3D().DirectSpaceState;
        var blocked = 0;
        foreach (var (from, to) in sinopLanes)
        {
            using var ray = PhysicsRayQueryParameters3D.Create(from, to, 1);
            if (space.IntersectRay(ray).Count > 0) blocked++;
        }
        Finish(sinopLanes.Length > 0 && blocked == 0,
            $"Синопская под мостом Александра Невского: {sinopLanes.Length} лучей по полосам, препятствий {blocked}");
    }

    private void Finish(bool pass, string message)
    {
        Check(pass, message);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetPhysicsProcess(false);
    }

    private StreamGeometry GeometryAt(Vector3 sample)
    {
        var size = city.Size;
        var cell = new Vector2I(Mathf.FloorToInt(sample.X / size), Mathf.FloorToInt(-sample.Z / size));
        if (!blocks.TryGetValue(cell, out var block))
            blocks.Add(cell, block = builder.Build(cell, CancellationToken.None));
        return block;
    }

    private float RoadHeight(Vector3 sample)
    {
        var block = GeometryAt(sample);
        var highestMatch = float.PositiveInfinity;
        foreach (var surface in new[] { MapSurface.Road, MapSurface.Junction })
        {
            if (!block.Surfaces.TryGetValue(surface, out var data)) continue;
            for (var i = 0; i + 2 < data.Vertices.Length; i += 3)
            {
                var a = data.Vertices[i];
                var b = data.Vertices[i + 1];
                var c = data.Vertices[i + 2];
                var ab = Horizontal(b - a);
                var ac = Horizontal(c - a);
                var ap = Horizontal(sample - a);
                var area = ab.Cross(ac);
                if (Math.Abs(area) < .000001f) continue;
                var u = ap.Cross(ac) / area;
                var v = ab.Cross(ap) / area;
                if (u < -.001f || v < -.001f || u + v > 1.001f) continue;
                var height = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
                if (Math.Abs(sample.Y - height) < Math.Abs(sample.Y - highestMatch)) highestMatch = height;
            }
        }
        return highestMatch;
    }

    private static Vector2 Horizontal(Vector3 p) => new(p.X, p.Z);

    public override void _ExitTree() => cache?.Dispose();

    private void Check(bool success, string message)
    {
        GD.Print($"{(success ? "PASS" : "FAIL")} {message}");
        if (!success) failures++;
    }
}
