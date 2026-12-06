using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class NevaBridgeDriveCheck : Node3D
{
    private sealed record Bridge(string Name, double Lat, double Lon, int Radius, long[] First, long[] Second);
    private sealed record Drive(string Label, StationPath Path);
    private static readonly Bridge[] Bridges =
    [
        new("Александра Невского", 59.925753, 30.395821, 950, [143868613], [143874150, 317391534]),
        new("Литейный", 59.951794, 30.349469, 680, [305097475, 775822957, 173298370], [221309602, 325785114, 775822956]),
        new("Володарский", 59.877677, 30.453003, 730, [770630904, 23084534, 1232953576], [1232953579, 361733103, 53796630]),
        new("Дворцовый", 59.941192, 30.308088, 550, [362796524], [362796525]),
        new("Благовещенский", 59.934780, 30.289604, 650, [117802271], [117802278]),
        new("Троицкий", 59.948756, 30.327474, 800, [142545019], [142545020, 309915522]),
        new("Большеохтинский", 59.942659, 30.401209, 620, [396198511, 242442742], [242442740, 396198518]),
        new("Большой Обуховский", 59.854167, 30.493611, 1560, [1244744475, 31396432], [177042611, 104848871])
    ];

    private readonly Queue<Drive> drives = new();
    private MapTileCache? cache;
    private CityStream? stream;
    private PackedScene playerScene = null!;
    private Drive current = null!;
    private RivalDriver driver = null!;
    private PlayerCar? car;
    private Vector3 previous;
    private Vector3 spawnPoint;
    private ulong deadline;
    private double elapsed, unsupported, contactTime;
    private int failures, settled;
    private bool switching;

    public override void _Ready()
    {
        try
        {
            var city = CityData.Read();
            city.TileCache = cache = MapTileCache.OpenForGame(city.Center);
            playerScene = GD.Load<PackedScene>("res://assets/traffic/player.glb");
            var selected = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--bridge=", StringComparison.Ordinal))?[9..];
            var builder = new StreetMapBuilder(cache, city);
            foreach (var bridge in Bridges.Where(item => selected == null || item.Name == selected))
            {
                var middle = city.ToLocal(bridge.Lat, bridge.Lon);
                var (network, _) = builder.RoadNetwork(middle, bridge.Radius, CancellationToken.None);
                Enqueue(bridge.Name + " · направление 1", network, bridge.First);
                Enqueue(bridge.Name + " · направление 2", network, bridge.Second);
            }
            if (drives.Count == 0) throw new InvalidOperationException("В кэше нет маршрутов для контрольного проезда.");
            CallDeferred(nameof(NextDrive));
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            SetPhysicsProcess(false);
            GetTree().Quit(1);
        }
    }

    private void Enqueue(string label, RoadInfo[] roads, long[] ways)
    {
        var candidates = roads.Where(road => ways.Contains(road.Way)).ToDictionary(road => road.Id);
        var interior = candidates.Values.SelectMany(road => road.Next).Where(candidates.ContainsKey).ToHashSet();
        var paths = new List<StationPath>();
        foreach (var start in candidates.Values.Where(road => !interior.Contains(road.Id)))
        {
            var sequence = new List<Vector3>();
            var visited = new HashSet<string> { start.Id };
            var previousRoad = start;
            var previousPath = new TravelPath(start.Points);
            var lane = start.Offsets.Length / 2;
            AddLane(start, previousPath, lane);
            for (RoadInfo? link = Continue(start); link != null; link = Continue(link))
            {
                var path = new TravelPath(link.Points);
                lane = link.ContinuesTaper(previousRoad)
                    ? link.ContinuingLane(previousRoad, previousPath, path, lane) : link.Offsets.Length / 2;
                AddLane(link, path, lane);
                previousRoad = link;
                previousPath = path;
                visited.Add(link.Id);
            }
            paths.Add(new StationPath(sequence, 3));

            RoadInfo? Continue(RoadInfo road) => road.Next.Where(id => candidates.ContainsKey(id) && !visited.Contains(id))
                .Select(id => candidates[id]).MaxBy(item => item.Points.Length);

            void AddLane(RoadInfo road, TravelPath path, int index)
            {
                var first = sequence.Count == 0 ? 0 : Mathf.Min(6, path.Length / 3);
                for (var distance = first; distance < path.Length; distance += 3)
                    AddSample(distance);
                AddSample(path.Length);

                void AddSample(float distance)
                {
                    var (point, forward) = path.Sample(distance);
                    sequence.Add(point + forward.Cross(Vector3.Up) * road.LaneOffset(path, distance, index));
                }
            }
        }
        var route = paths.MaxBy(item => item.Length);
        if (route is not { Length: > 150 })
        {
            Fail($"{label}: нет связного пути через мост");
            return;
        }
        drives.Enqueue(new Drive(label, route));
    }

    private void NextDrive()
    {
        car?.QueueFree();
        stream?.QueueFree();
        car = null;
        stream = null;
        if (!drives.TryDequeue(out var drive))
        {
            GetTree().Quit(failures == 0 ? 0 : 1);
            return;
        }
        current = drive;
        var city = CityData.Read();
        city.TileCache = cache;
        AddChild(stream = new CityStream(city) { Radius = 2 });
        driver = new RivalDriver(drive.Path, 1, new RacerTraits(.90f, .40f, .85f), 8);
        elapsed = unsupported = contactTime = 0;
        settled = 0;
        deadline = Time.GetTicksMsec() + 130000;
        switching = false;
        GD.Print($"{drive.Label} · маршрут {drive.Path.Length:F0} м");
    }

    public override void _PhysicsProcess(double delta)
    {
        if (stream == null || switching) return;
        var station = driver.Distance;
        var (target, _) = driver.Sample(station);
        var (ahead, _) = driver.Sample(station + 220);
        stream.UpdateAround(car?.Position ?? target, ahead);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline ||
            elapsed > current.Path.Length / 5 + 15)
        {
            Finish(stream.ErrorMessage ?? $"проезд прерван на отметке {station:F0} м");
            return;
        }
        if (car == null)
        {
            if (!stream.IsReady(target) || !stream.RoadSearchReady(target) || ++settled < 8) return;
            using var ray = PhysicsRayQueryParameters3D.Create(target + Vector3.Up * 2, target - Vector3.Up * 4, 1);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
            if (hit.Count == 0)
            {
                Finish("стартовое полотно не найдено");
                return;
            }
            spawnPoint = (Vector3)hit["position"] + Vector3.Up * .88f;
            switching = true;
            CallDeferred(nameof(Spawn));
            return;
        }

        var (next, _) = driver.Sample(station + 95);
        var ready = stream.IsReady(next);
        if (ready || elapsed < .65) elapsed += delta;
        if (elapsed < .65) return;
        unsupported = car.Grounded ? 0 : unsupported + delta;
        contactTime = car.BodyContact ? contactTime + delta : 0;
        var jump = car.Position.DistanceTo(previous);
        var height = car.Position.Y - target.Y;
        if (jump > 4 || height < -1.5f || unsupported > .85 || contactTime > .29)
        {
            using var ray = PhysicsRayQueryParameters3D.Create(target + Vector3.Up * 2, target - Vector3.Up * 10, 1);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
            var pavement = hit.Count == 0 ? "нет покрытия" : $"{((Node)hit["collider"]).GetParent().Name} Y={((Vector3)hit["position"]).Y:F2}";
            Finish($"отметка {station:F0} м, машина {car.Position}, путь {target}, {pavement}, " +
                $"скачок {jump:F2} м, отклонение по высоте {height:F2} м, без опоры {unsupported:F2} с, " +
                $"контакт кузова {contactTime:F2} с ({ContactDescription()})");
            return;
        }
        if (station >= current.Path.Length - 8)
        {
            Finish();
            return;
        }
        previous = car.Position;
        if (!ready)
        {
            car.ComputerControls = new DriverControls(0, 0, 1);
            if (car.LinearVelocity.LengthSquared() < 1) car.Freeze = true;
            return;
        }
        car.Freeze = false;
        driver.Step(car, 0, 17, (float)delta);
    }

    private string ContactDescription() => string.Join(", ", car!.GetCollidingBodies().Select(body => body is CityObstacle obstacle
        ? $"{obstacle.Prop.Id} {obstacle.Position}" : body.GetPath().ToString()));

    private void Spawn()
    {
        car = new PlayerCar
        {
            Name = "BridgeTestCar", StreetMode = true, ComputerControls = default(DriverControls), ContactMonitor = true
        };
        car.AddChild(playerScene.Instantiate<Node3D>());
        AddChild(car);
        driver.Place(car, 0);
        var direction = driver.Sample(driver.Distance).Forward;
        car.StartExercise(spawnPoint, Mathf.Atan2(-direction.X, -direction.Z), 0);
        previous = car.Position;
        switching = false;
    }

    private void Finish(string? error = null)
    {
        if (error == null) GD.Print($"PASS {current.Label}: {driver.Distance - 8:F0} м на колёсах");
        else Fail($"{current.Label}: {error}");
        switching = true;
        CallDeferred(nameof(NextDrive));
    }

    private void Fail(string message)
    {
        failures++;
        GD.Print($"FAIL {message}");
    }

    public override void _ExitTree() => cache?.Dispose();
}
