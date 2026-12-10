using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;

public partial class StreetGame
{
    private sealed record ProbeLane(float Station, float[] Offsets);
    private sealed record ProbeRoute(StationPath Path, List<ProbeLane> Lanes);
    private TrafficDriveCheck? trafficDriveCheck;
    private bool measureTrafficRender, measureSplit, measureSeparated, measureAt200, measureClearDirection, measureFixedSpeed;

    internal static (bool Basic, bool ExitFills) CheckJunctionClearance()
    {
        var game = new StreetGame { seconds = 5 };
        try
        {
            var north = Road("север", 2, 3, Vector3.Zero, Vector3.Forward * 40);
            var south = Road("юг", 1, 2, Vector3.Back * 30, Vector3.Zero, signal: 0);
            var east = Road("восток", 7, 8, Vector3.Zero, Vector3.Right * 40);
            var west = Road("запад", 6, 7, Vector3.Left * 30, Vector3.Zero);
            var first = Driver(south, north, 0);
            var parallel = Driver(south, north, 1);
            var crossing = Driver(west, east, 0);
            var waiting = Driver(north, north, 0);
            waiting.Point = Vector3.Forward * 7;
            waiting.Forward = Vector3.Forward;
            waiting.Observed = new TrafficMotion(waiting.Point, waiting.Forward, 0);

            var red = TrafficFlow.StopAtSignal(first.Travel, first.Path.Length, first.Road.Signal, 25);
            var waitsOnRed = Limit(first, red) == null && game.junctions.Count == 0;
            var far = Limit(first, float.PositiveInfinity, 24) == null && game.junctions.Count == 0;
            game.trafficBins[TrafficCell(waiting.Point)] = [waiting];
            var full = Limit(first) == "нет места за перекрёстком" && game.junctions.Count == 0;
            var freeLane = Limit(parallel) == null && game.junctions[2].Count == 1;
            game.trafficBins.Clear();
            var movesTogether = Limit(first) == null && game.junctions[2].Count == 2;
            game.seconds = 20;
            first.Travel = first.Path.Length - 3;
            game.PruneJunctionPasses();
            var clearsOnRed = float.IsPositiveInfinity(game.JunctionSignalLimit(first)) &&
                float.IsFinite(game.JunctionSignalLimit(parallel)) && game.junctions[2].Count == 1;
            var yieldsOnCrossing = Limit(crossing) == "занят перекрёсток";
            first.DistanceDriven = parallel.DistanceDriven = 100;
            game.PruneJunctionPasses();
            var released = game.junctions.Count == 0 && Limit(crossing) == null && game.junctions[7].Count == 1;
            game.seconds = 23;
            game.PruneJunctionPasses();
            var expired = game.junctions.Count == 0;
            game.seconds = 24;
            var claimed = Limit(crossing) == null && game.junctions[7].Count == 1;
            crossing.Travel = crossing.Path.Length - 3;
            game.traffic.Add(crossing);
            game.RemoveTrafficDriverAt(0);
            game.PruneJunctionPasses();
            var removed = game.traffic.Count == 0 && game.junctions.Count == 0;

            var taper = south with { Offsets = [-5, -2] };
            var taperExit = north with { Offsets = [-2, 2], TaperFrom = taper.Way };
            var taperDriver = Driver(taper, taperExit, 1);
            waiting.Road = taperExit;
            waiting.Point = Vector3.Left * 2 + Vector3.Forward * 7;
            waiting.Observed = new TrafficMotion(waiting.Point, waiting.Forward, 0);
            game.trafficBins[TrafficCell(waiting.Point)] = [waiting];
            var waitsForItsLane = Limit(taperDriver) == "нет места за перекрёстком";
            var basic = waitsOnRed && far && full && freeLane && movesTogether && clearsOnRed && yieldsOnCrossing &&
                released && expired && claimed && removed && waitsForItsLane;

            game.trafficBins.Clear();
            var queued = Driver(south, north, 0);
            var commitsOnEmpty = Limit(queued) == null && game.junctions[2].Count == 1;

            waiting.Road = north;
            waiting.Point = Vector3.Forward * 7;
            waiting.Observed = new TrafficMotion(waiting.Point, Vector3.Forward, 0);
            game.trafficBins[TrafficCell(waiting.Point)] = [waiting];
            var waitsBeforeLine = Limit(queued) == "нет места за перекрёстком" && game.junctions.Count == 0;

            game.trafficBins.Clear();
            var retries = Limit(queued) == null && game.junctions[2].Count == 1;
            queued.Travel = queued.Path.Length - 3;
            game.trafficBins[TrafficCell(waiting.Point)] = [waiting];
            var keepsCrossing = Limit(queued, remaining: 3) == null && game.junctions[2].Count == 1;
            return (basic, commitsOnEmpty && waitsBeforeLine && retries && keepsCrossing);

            string? Limit(Driver driver, float stop = float.PositiveInfinity, float remaining = 8) =>
                game.JunctionLimit(driver, float.PositiveInfinity, float.PositiveInfinity, remaining, stop,
                    new TrafficMotion(Vector3.Back * 50, Vector3.Forward, 0));
        }
        finally { game.Free(); }

        static RoadInfo Road(string id, long from, long to, Vector3 a, Vector3 b, int signal = -1) =>
            new(id, id, 8, 2, false, [0, 3.8f], 13, false, false,
                [[a.X, a.Y, a.Z], [b.X, b.Y, b.Z]], signal, [], from, to, from, "primary");

        static Driver Driver(RoadInfo road, RoadInfo next, int lane)
        {
            var path = road.TrafficPath;
            var offset = road.Offsets[lane];
            return new Driver
            {
                Appearance = NativeFleet.Instance.Pick(11, true), Road = road, Path = path, Next = next,
                Travel = path.Length - 8, Lane = lane, Offset = offset, LaneChange = new TrafficLaneChange(offset),
                Guide = new StationPath(road.Points.Concat(next.Points.Skip(1)).Select(CityData.Point).ToArray(), 6)
            };
        }
    }

    internal static bool CheckTrafficGraph()
    {
        var map = new CityData(new CityCenter(0, 0), 250, [], [], [], [], [], []);
        var upstream = Road("подход", 1, 2, 10, [0, 0, 0], [0, 0, -20]);
        var downstream = Road("выезд", 2, 3, 20, [0, 0, -20], [0, 0, -40]);
        var elevated = Road("эстакада", 2, 4, 30, [0, 5, -20], [0, 5, -40]);
        var restricted = Road("поворот", 2, 5, 40, [0, 0, -20], [15, 0, -20]);
        var left = Road("левый выезд", 2, 6, 50, [0, 0, -20], [-15, 0, -20]);
        var right = Road("правый выезд", 2, 7, 60, [0, 0, -20], [20, 0, -20]);
        var game = new StreetGame { city = map, trafficTurns = new TrafficTurns([]) };
        var driver = new Driver { Road = upstream, Path = upstream.TrafficPath, LaneChange = new TrafficLaneChange(0),
            Appearance = NativeFleet.Instance.Pick(10, true) };
        try
        {
            map.AddGenerated(Vector2I.Zero, Block([upstream], [new NodeRestriction(2, 10, 40, false, "no_left_turn")]));
            game.EnsureGuide(driver);
            var before = driver.Next == null && driver.JunctionSize == 0;
            map.AddGenerated(Vector2I.Right, Block([downstream, elevated, restricted], []));
            map.AddGenerated(Vector2I.Down, Block([downstream], []));
            map.RemoveGenerated(Vector2I.Right);
            game.EnsureGuide(driver);
            var partial = driver.Next?.Id == downstream.Id && driver.JunctionSize == 1;
            map.AddGenerated(Vector2I.Right, Block([downstream, elevated, restricted, left, right], []));
            game.EnsureGuide(driver);
            var complete = driver.Next?.Id == downstream.Id && driver.JunctionSize == 3;
            map.RemoveGenerated(Vector2I.Right);
            game.EnsureGuide(driver);
            var unloading = driver.Next?.Id == downstream.Id && driver.JunctionSize == 1;
            map.RemoveGenerated(Vector2I.Down);
            game.EnsureGuide(driver);
            return before && partial && complete && unloading && driver.Next?.Id == downstream.Id && driver.JunctionSize == 0;
        }
        finally { game.Free(); }

        static RoadInfo Road(string id, long from, long to, long way, float[] start, float[] end) =>
            new(id, id, 3.4f, 1, false, [0], 24, false, false, [start, end], -1, [], from, to, way);

        static StreamGeometry Block(RoadInfo[] roads, NodeRestriction[] rules) =>
            new(new(), roads, [], [], [], [], [], new StreamTurnRules(rules, []), []);
    }

    internal static (int Courtyard, bool RightLane, bool LeftLane) CheckTrafficApproach()
    {
        var map = new CityData(new CityCenter(0, 0), 250, [], [], [], [], [], []);
        var road = new RoadInfo("улица", "Улица", 10.2f, 3, false, [-3.4f, 0, 3.4f], 14, false, false,
            [[0, 0, 100], [0, 0, 0]], -1, [], 1, 2, 10, "primary");
        var straight = Exit("прямо", 3, 0, -40, "primary");
        var right = Exit("направо", 4, 25, 0, "residential");
        var left = Exit("налево", 5, -25, 0, "residential");
        var courtyard = Exit("двор", 6, 25, 0, "service");
        var game = new StreetGame { city = map, trafficTurns = new TrafficTurns([]) };
        try
        {
            map.AddGenerated(Vector2I.Zero, Block([road, straight, courtyard]));
            var count = Enumerable.Range(1, 4000).Count(id => Pick(id, 10, 2) == courtyard);
            map.RemoveGenerated(Vector2I.Zero);
            map.AddGenerated(Vector2I.Zero, Block([road, straight, right, left]));
            var late = Enumerable.Range(1, 100).Select(id => (Left: Pick(id, 88, 0),
                Center: Pick(id, 88, 1), Right: Pick(id, 88, 2))).ToArray();
            return (count,
                late.All(x => x.Left != right && x.Center == straight) && late.Any(x => x.Right == right),
                late.All(x => x.Right != left && x.Center == straight) && late.Any(x => x.Left == left));
        }
        finally { game.Free(); }

        RoadInfo? Pick(int id, float station, int lane) => game.SelectContinuation(new Driver
        {
            Id = id, Road = road, Path = road.TrafficPath, Travel = station, Lane = lane, Speed = 12,
            LaneChange = new TrafficLaneChange(road.Offsets[lane]), Appearance = NativeFleet.Instance.Pick(id, true)
        })?.Road;

        RoadInfo Exit(string id, long node, float x, float z, string category) => new(id, id, 3.4f, 1, false,
            [0], 12, false, false, [[0, 0, 0], [x, 0, z]], -1, [], 2, node, node * 10, category);

        static StreamGeometry Block(RoadInfo[] roads) => new(new(), roads, [], [], [], [], [], new StreamTurnRules([], []), []);
    }

    internal static bool CheckMandatoryTurn(bool left, bool shortSegment = false)
    {
        var map = new CityData(new CityCenter(0, 0), 250, [], [], [], [], [], []);
        var road = new RoadInfo("подход", "", 10.2f, 3, false, [-3.4f, 0, 3.4f], 13, false, false,
            [[0, 0, 45], [0, 0, shortSegment ? 4 : 0]], -1, [shortSegment ? "короткий сегмент" : "выезд"], 1, 2, 1, "primary");
        var connector = road with
        {
            Id = "короткий сегмент", From = 2, To = 4, Next = ["выезд"], Points = [[0, 0, 4], [0, 0, 0]]
        };
        var exit = new RoadInfo("выезд", "", 3.4f, 1, false, [0], 10, false, false,
            [[0, 0, 0], [left ? -30 : 30, 0, 0]], -1, [], shortSegment ? 4 : 2, 3, 2, "residential");
        var lane = left ? 2 : 0;
        var target = left ? 0 : 2;
        var appearance = NativeFleet.Instance.Pick(11, true);
        var game = new StreetGame { city = map, trafficTurns = new TrafficTurns([]) };
        var driver = new Driver { Appearance = appearance, Road = road, Path = road.TrafficPath,
            Lane = lane, LaneChange = new TrafficLaneChange(road.Offsets[lane]), Travel = 35 };
        try
        {
            map.AddGenerated(Vector2I.Zero, Block(shortSegment ? [road, connector, exit] : left ? [road] : [road, exit]));
            if (!left)
            {
                var spawned = new Driver { Appearance = appearance, Road = road, Path = road.TrafficPath,
                    Lane = lane, LaneChange = new TrafficLaneChange(road.Offsets[lane]), Travel = 35 };
                if (!game.PrepareSpawnLane(spawned) || spawned.Lane != target ||
                    spawned.LaneChange.Sample().Offset != road.Offsets[target])
                {
                    GD.Print($"Начальная полоса {spawned.Lane}, ожидается {target}.");
                    return false;
                }
            }
            for (int tick = 0; tick < 1800; tick++)
            {
                if (left && tick == 120) map.AddGenerated(Vector2I.Right, Block([exit]));
                game.seconds = tick / 60f;
                game.EnsureGuide(driver);
                var stop = driver.Next == null ? driver.Travel : float.PositiveInfinity;
                game.PrepareTrafficApproach(driver, tick % 10 == 0, (_, _) => tick >= 120, _ => tick >= 180, ref stop,
                    out var reverseTo, out var speedLimit);
                var desired = Mathf.Min(speedLimit, Mathf.Min(6, Mathf.Sqrt(8 * Mathf.Max(0, stop - driver.Travel - 1))));
                var wasMoving = driver.Speed;
                driver.Speed = Mathf.MoveToward(driver.Speed, desired, 3f / 60);
                var step = TrafficAdvance(driver, 1f / 60, wasMoving, reverseTo);
                AdvanceTraffic(driver, step, stop);
                if (tick < 180 && driver.Travel != 35)
                {
                    GD.Print($"Машина начала движение до освобождения проезда: {tick}, {driver.Travel:F2} м.");
                    return false;
                }
                if (tick < 120 && driver.LaneChange.Sample().Offset != road.Offsets[lane]) return false;
                if (driver.Travel < driver.Path.Length || driver.Next == null) continue;
                if (driver.Next == exit)
                {
                    if (driver.Exit?.AllowsLane(target) != true || driver.Lane != target ||
                        Mathf.Abs(driver.LaneChange.Sample().Offset - road.Offsets[target]) >= .02f) return false;
                    game.CrossTrafficEdge(driver, exit);
                    return driver.Road == exit;
                }
                game.CrossTrafficEdge(driver, driver.Next);
            }
            GD.Print($"Поворот {(left ? "налево" : "направо")}: {driver.Travel:F2} м, полоса {driver.Lane}, " +
                $"поперечное положение {driver.LaneChange.Sample().Offset:F3}, до перестроения {driver.LaneChange.Remaining:F3} м.");
            return false;
        }
        finally { game.Free(); }

        static StreamGeometry Block(RoadInfo[] roads) => new(new(), roads, [], [], [], [], [], new StreamTurnRules([], []), []);
    }

    internal static bool CheckBusStop()
    {
        var road = new RoadInfo("остановка", "Улица", 7, 2, false, [-1.75f, 1.75f], 13, false, false,
            [[0, 0, 50], [0, 0, 0]], -1, [], 1, 2, 1, "primary") { BusStop = true };
        var driver = new Driver { Appearance = NativeFleet.Bus, Road = road, Path = road.TrafficPath,
            Lane = 1, LaneChange = new TrafficLaneChange(1.75f), Travel = 30, Speed = 7 };
        var approaches = BusStopLimit(driver, 10) == 49 && driver.BusDeparture == 0;
        driver.LaneChange = new TrafficLaneChange(-1.75f);
        var passesOnInnerLane = float.IsPositiveInfinity(BusStopLimit(driver, 10));
        driver.LaneChange = new TrafficLaneChange(1.75f);
        driver.Travel = 48;
        driver.Speed = 0;
        var dwells = BusStopLimit(driver, 11) == 49 && BusStopLimit(driver, 15.9f) == 49;
        var departs = float.IsPositiveInfinity(BusStopLimit(driver, 16)) && float.IsPositiveInfinity(BusStopLimit(driver, 17));
        driver.DistanceDriven = 60;
        driver.Road = road with { BusStop = false };
        var noStop = float.IsPositiveInfinity(BusStopLimit(driver, 18));
        driver.Road = road;
        driver.Exit = new TrafficExit(road, StreetMapBuilder.LaneTurn.Left, 1);
        var incompatible = float.IsPositiveInfinity(BusStopLimit(driver, 18));
        return approaches && passesOnInnerLane && dwells && departs && noStop && incompatible;
    }

    private bool BeginTrafficDriveCheck()
    {
        var args = OS.GetCmdlineUserArgs();
        if (!args.Contains("--port-check=traffic-drive")) return false;
        var output = args.FirstOrDefault(arg => arg.StartsWith("--traffic-report=", StringComparison.Ordinal))?[17..];
        var log = FileAccess.Open(output ?? "user://traffic-drive.jsonl", FileAccess.ModeFlags.Write)
            ?? throw new InvalidOperationException("Не удалось открыть журнал проезда.");
        var map = city!;
        var cityDrive = args.Contains("--traffic-city");
        var anchor = cityDrive ? map.ToLocal(59.93633, 30.32094) : map.ToLocal(59.8536055, 30.4877705);
        var roads = new StreetMapBuilder(map.TileCache!, map).RoadNetwork(anchor, cityDrive ? 1300 : 6800, CancellationToken.None).Roads;
        var covered = roads.Where(road => (cityDrive || road.Category == "motorway") && road.Offsets.Length > 0 &&
                CityData.RouteFits(road.Points.Select(CityData.Point).ToArray(), map.Size, map.HasSourceCell))
            .ToDictionary(road => road.Id);
        var paths = cityDrive ? CityPaths() : covered.Values.OrderBy(road => CityData.Point(road.Points[0]).DistanceSquaredTo(anchor))
            .Take(64).Select(first => Trace(first)).OrderByDescending(path => path.Path.Length).ToArray();
        if (paths.Length == 0 || paths[0].Path.Length < (cityDrive ? 450 : 7000))
            throw new InvalidOperationException($"В кэше нет полного контрольного маршрута. Доступно {paths.FirstOrDefault()?.Path.Length ?? 0:F0} м.");
        var duration = cityDrive ? 110f : 120f;
        var durationArg = args.FirstOrDefault(arg => arg.StartsWith("--traffic-duration=", StringComparison.Ordinal));
        if (durationArg != null && float.TryParse(durationArg.AsSpan(19), CultureInfo.InvariantCulture, out var value))
            duration = Math.Clamp(value, 3, 120);
        var quickStart = args.Contains("--traffic-roll-in");
        measureTrafficRender = args.Contains("--traffic-perf");
        measureSplit = args.Contains("--traffic-perf-split");
        measureSeparated = args.Contains("--traffic-perf-separated");
        measureAt200 = measureTrafficRender && !cityDrive && args.Contains("--traffic-perf-200");
        measureClearDirection = measureAt200 && args.Contains("--traffic-clear-direction");
        measureFixedSpeed = measureClearDirection && args.Contains("--traffic-fixed-speed");
        var course = paths[0];
        var startStation = measureClearDirection ? StraightStart(course.Path) : 12;
        trafficDriveCheck = new TrafficDriveCheck(course, log, duration,
            args.FirstOrDefault(arg => arg.StartsWith("--traffic-capture=", StringComparison.Ordinal))?[18..],
            quickStart, cityDrive, startStation);
        weather = measureTrafficRender ? 3 : 0;
        if (measureTrafficRender)
        {
            hour = 23;
            GetWindow().ContentScaleSize = new Vector2I(1920, 1080);
            GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
            GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        }
        density = args.Contains("--traffic-rush") || cityDrive ? 2 : 1;
        quality = args.Contains("--traffic-mobile") ? 3 : 0;
        var (start, direction) = course.Path.Sample(startStation);
        trafficDriveCheck.Write("route", new { name = cityDrive ? "Невский — канал Грибоедова" : "КАД",
            meters = course.Path.Length, startX = start.X, startZ = start.Z, startStation, duration, quality, density, quickStart,
            clearDirection = measureClearDirection, fixedSpeedKmh = measureFixedSpeed ? 200 : 0 });
        BeginAt([start.X, start.Y + .88f, start.Z, Mathf.Atan2(-direction.X, -direction.Z)]);
        return true;

        static float StraightStart(StationPath path)
        {
            const int window = 1150;
            var best = float.PositiveInfinity;
            var start = 12f;
            for (float from = 100; from + window + 320 < path.Length; from += 35)
            {
                var worst = 0f;
                var total = 0f;
                for (var offset = 0; offset < window; offset += 10)
                {
                    var at = from + offset;
                    var before = path.Sample(at - 12);
                    var middle = path.Sample(at);
                    var after = path.Sample(at + 12);
                    var curve = before.Forward.AngleTo(after.Forward);
                    var rise = Math.Abs(after.Point.Y + before.Point.Y - 2 * middle.Point.Y) * .1f;
                    var score = curve + rise;
                    total += score;
                    worst = Math.Max(worst, score);
                }
                var penalty = worst + total / 40;
                if (penalty >= best) continue;
                best = penalty;
                start = from;
            }
            return start;
        }

        ProbeRoute[] CityPaths()
        {
            var canal = map.ToLocal(59.93493, 30.3290);
            var choices = covered.Values.Where(road => road.Name == "Невский проспект" &&
                CityData.Point(road.Points[0]).X < canal.X - 240 && road.Points[^1][0] > road.Points[0][0])
                .OrderBy(road => CityData.Point(road.Points[0]).DistanceSquaredTo(anchor)).Take(16);
            foreach (var first in choices)
            {
                var open = new Queue<RoadInfo>();
                var previous = new Dictionary<string, string?> { [first.Id] = null };
                open.Enqueue(first);
                while (open.TryDequeue(out var current))
                {
                    if (OnCanal(current))
                    {
                        var reverse = new List<string> { current.Id };
                        for (var link = previous[current.Id]; link != null; link = previous[link]) reverse.Add(link);
                        reverse.Reverse();
                        var selected = reverse.Zip(reverse.Skip(1)).ToDictionary(pair => pair.First, pair => pair.Second);
                        var beforeTurn = covered[reverse[^2]].TrafficPath;
                        var fromDirection = beforeTurn.Sample(beforeTurn.Length).Forward;
                        var turnRight = current.TrafficPath.Sample(0).Forward.Dot(fromDirection.Cross(Vector3.Up)) > 0;
                        var path = Trace(first, selected, turnRight);
                        if (path.Path.Length >= 450) return [path];
                    }
                    foreach (var id in current.Next.Where(covered.ContainsKey))
                    {
                        var next = covered[id];
                        if (next.Name != "Невский проспект" && !OnCanal(next) &&
                            CityData.Point(next.Points[0]).DistanceSquaredTo(canal) > 85 * 85) continue;
                        if (previous.TryAdd(id, current.Id)) open.Enqueue(next);
                    }
                }
            }
            return [];
        }

        static bool OnCanal(RoadInfo road) => road.Name.Contains("канала Грибоедова", StringComparison.OrdinalIgnoreCase);

        ProbeRoute Trace(RoadInfo first, Dictionary<string, string>? selected = null, bool keepRight = false)
        {
            var points = new List<Vector3>();
            var lanes = new List<ProbeLane>();
            var distance = 0f;
            var visited = new HashSet<string>();
            RoadInfo? edge = first;
            while (edge != null && visited.Add(edge.Id))
            {
                var path = new TravelPath(edge.Points);
                var lane = keepRight ? edge.Offsets.Length - 1 : 0;
                var (origin, heading) = path.Sample(0);
                var firstPoint = origin + heading.Cross(Vector3.Up) * edge.LaneOffset(path, 0, lane);
                var at = distance + (points.Count == 0 ? 0 : points[^1].DistanceTo(firstPoint));
                var offsets = edge.Offsets.Select(offset => offset - edge.Offsets[lane]);
                lanes.Add(new ProbeLane(at, (keepRight ? offsets.Reverse() : offsets).ToArray()));
                var next = selected != null && selected.TryGetValue(edge.Id, out var planned) ? covered[planned] :
                    edge.Next.Where(covered.ContainsKey).Select(id => covered[id])
                    .Where(next => !visited.Contains(next.Id) && (!cityDrive || OnCanal(next)))
                    .OrderByDescending(next => (next.Way == edge.Way ? 2 : 0) +
                        (next.Name == edge.Name ? .5f : 0) + path.Sample(path.Length).Forward.Dot(
                            (CityData.Point(next.Points[1]) - CityData.Point(next.Points[0])).Normalized()))
                    .FirstOrDefault();
                for (float station = 0; station < path.Length; station += 4)
                    AddPoint(path, station, edge, lane);
                if (next == null) AddPoint(path, path.Length, edge, lane);
                edge = cityDrive && distance > 930 ? null : next;
            }
            return new ProbeRoute(new StationPath(points, cityDrive ? 7 : 5), lanes);

            void AddPoint(TravelPath path, float station, RoadInfo road, int lane)
            {
                var (point, heading) = path.Sample(station);
                var next = point + heading.Cross(Vector3.Up) * road.LaneOffset(path, station, lane);
                if (points.Count != 0) distance += points[^1].DistanceTo(next);
                points.Add(next);
            }
        }
    }

    private sealed class TrafficDriveCheck(ProbeRoute course, FileAccess log, float duration, string? capture, bool rollIn,
        bool cityDrive, float startStation)
    {
        private readonly List<double> frames = [];
        private readonly List<double> trafficSteps = [];
        private readonly HashSet<int> seen = [];
        private readonly HashSet<int> stopped = [];
        private readonly TrafficLaneChange laneChange = new(0);
        private readonly float[] clearAhead = new float[12], clearBehind = new float[12], leaderSpeed = new float[12];
        private readonly float initialStation = startStation;
        private float station = startStation, driveTime, timed, throttleTime, speedSum, topSpeed, heldTime;
        private float nextReport, originalStation, measureAt = -1;
        private int samples, captures, followingCount, opposingCount;
        private int turns, wrongLaneTurns, courtyardEntries, streetTransitions, visibleBuses;
        private readonly HashSet<int> seenBuses = [];
        private long previousFrame;
        private bool done;
        private bool canalReached;
        private float canalStation = float.PositiveInfinity;
        private int laneSection, lane;
        private float decisionAt, nextImageAt = 18, runPeak;
        private float blockedFor, reversingFor, rejoinFor;
        private int escapeSide;
        private readonly List<double> gpu = [];
        private int readinessSamples, incompleteAhead;
        private int highSpeedSamples, incompleteAt200, incompleteCorridor300;
        private float highSpeedTime, highSpeedDistance, currentHighSpeedStreak, longestHighSpeedStreak;

        internal void Frame(StreetGame game)
        {
            if (measureAt < 0 || done) return;
            var now = Stopwatch.GetTimestamp();
            if (previousFrame != 0) frames.Add(Stopwatch.GetElapsedTime(previousFrame, now).TotalMilliseconds);
            previousFrame = now;
            if (game.measureTrafficRender)
            {
                var elapsed = RenderingServer.ViewportGetMeasuredRenderTimeGpu(game.GetViewport().GetViewportRid());
                if (elapsed > 0) gpu.Add(elapsed);
            }
        }

        internal void TrafficStep(long start)
        {
            if (measureAt >= 0 && !done) trafficSteps.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        internal void Crossing(Driver driver, TrafficExit exit)
        {
            if (measureAt < 0 || done) return;
            if (!TrafficRouting.IsAccess(driver.Road) && driver.Road.Way != exit.Road.Way)
            {
                streetTransitions++;
                if (TrafficRouting.IsAccess(exit.Road)) courtyardEntries++;
            }
            if (exit.Turn == StreetMapBuilder.LaneTurn.Through) return;
            turns++;
            var offset = driver.LaneChange.Sample().Offset;
            var lane = TrafficRouting.NearestLane(driver.Road, TrafficRouting.AllLanes(driver.Road), offset);
            if (exit.AllowsLane(lane) && Mathf.Abs(driver.Road.Offsets[lane] - offset) < .35f) return;
            wrongLaneTurns++;
            Write("wrong-lane-turn", new { driver.Id, from = driver.Road.Id, into = exit.Road.Id, lane, offset, allowed = exit.Lanes });
        }

        internal void Tick(StreetGame game, float dt)
        {
            if (done || game.car is not { } car) return;
            var route = course.Path;
            if (game.measureClearDirection && driveTime == 0 &&
                !game.stream!.IsReflectionAreaReady(route.Sample(initialStation + 190).Point, 35)) return;
            if (rollIn && previousFrame == 0 && driveTime == 0 && !game.streamHolding)
                car.LinearVelocity = route.Sample(station).Forward * (200 / 3.6f);
            var velocity = car.LinearVelocity with { Y = 0 };
            var speed = velocity.Length();
            var position = car.Position;
            var from = Mathf.Max(0, station - 8);
            var to = Mathf.Min(route.Length, station + 10 + speed * .3f);
            var best = float.PositiveInfinity;
            var oldStation = station;
            for (float at = from; at <= to; at += .75f)
            {
                var distance = (route.Sample(at).Point - position).LengthSquared();
                if (distance >= best) continue;
                best = distance;
                station = at;
            }
            if (game.measureFixedSpeed && !game.streamHolding)
            {
                var ahead = (route.Sample(station + 12).Point - position) with { Y = 0 };
                velocity = ahead.Normalized() * (200 / 3.6f);
                car.LinearVelocity = velocity with { Y = car.LinearVelocity.Y };
                speed = velocity.Length();
            }
            if (game.streamHolding) heldTime += dt;
            else driveTime += dt;
            runPeak = Mathf.Max(runPeak, speed);
            laneChange.Advance(Mathf.Max(0, station - oldStation));
            if (driveTime <= .2f && measureAt < 0 && captures == 0) _ = Capture(game, "start");
            if (measureAt < 0 && (cityDrive && driveTime >= 1 || speed >= 195 / 3.6f || driveTime >= 38))
            {
                measureAt = driveTime;
                originalStation = station;
                nextReport = driveTime;
                Write("measure", new { station, speed = speed * 3.6f, driveTime });
            }
            var (point, tangent) = route.Sample(station + 5 + speed * .52f);
            var onPath = route.Sample(station);
            if (game.measureTrafficRender && measureAt >= 0)
            {
                readinessSamples++;
                var ahead = route.Sample(station + 150).Point;
                if (game.stream!.InBounds(ahead) && !game.stream.IsReady(ahead)) incompleteAhead++;
                if (game.measureAt200)
                {
                    if (!game.streamHolding && speed is >= (195 / 3.6f) and <= (205 / 3.6f))
                    {
                        highSpeedSamples++;
                        highSpeedTime += dt;
                        highSpeedDistance += speed * dt;
                        currentHighSpeedStreak += dt;
                        longestHighSpeedStreak = Math.Max(longestHighSpeedStreak, currentHighSpeedStreak);
                        if (!game.stream.IsReflectionAreaReady(ahead, 35)) incompleteAt200++;
                        if (!game.stream.IsReflectionAreaReady(route.Sample(station + 300).Point, 35)) incompleteCorridor300++;
                    }
                    else currentHighSpeedStreak = 0;
                }
            }
            var pathRight = onPath.Forward.Cross(Vector3.Up);
            var nose = (-car.Basis.Z with { Y = 0 }).Normalized();
            var right = nose.Cross(Vector3.Up);
            while (laneSection + 1 < course.Lanes.Count && course.Lanes[laneSection + 1].Station <= station) laneSection++;
            var options = course.Lanes[laneSection].Offsets;
            if (laneSection + 1 < course.Lanes.Count && course.Lanes[laneSection + 1].Station < station + 25 + speed * 1.8f &&
                course.Lanes[laneSection + 1].Offsets.Length < options.Length)
                options = options[..course.Lanes[laneSection + 1].Offsets.Length];
            lane = Math.Min(lane, options.Length - 1);
            Array.Fill(clearAhead, 140);
            Array.Fill(clearBehind, 60);
            Array.Fill(leaderSpeed, 65);
            var curve = Mathf.Abs(route.Sample(station + 8).Forward.SignedAngleTo(tangent, Vector3.Up)) /
                Mathf.Max(4, speed * .52f - 3);
            var target = Mathf.Sqrt(6 / Mathf.Max(.0005f, curve));
            if (game.measureAt200) target = Mathf.Min(target, 200 / 3.6f);
            if (cityDrive)
            {
                target = Mathf.Min(target, 55 / 3.6f);
                for (var ahead = 3; ahead <= 40; ahead += 4)
                {
                    var left = route.Sample(station + ahead - 2).Forward;
                    var rightTurn = route.Sample(station + ahead + 2).Forward;
                    var bend = Mathf.Abs(left.SignedAngleTo(rightTurn, Vector3.Up)) / 4;
                    target = Mathf.Min(target, Mathf.Sqrt(2.2f / Mathf.Max(.001f, bend) + 2 * 4 * ahead));
                }
                if (!canalReached && game.road?.Name.Contains("канала Грибоедова", StringComparison.OrdinalIgnoreCase) == true)
                {
                    canalReached = true;
                    canalStation = station;
                    Write("canal", new { station, speed = speed * 3.6f });
                    _ = Capture(game, "canal");
                }
            }
            foreach (var driver in game.traffic)
            {
                var vehicle = driver.Vehicle;
                if (vehicle == null || !vehicle.Visible) continue;
                var delta = vehicle.Position - position;
                if (Mathf.Abs(delta.Y) > 3 || delta.LengthSquared() > 400 * 400 ||
                    Mathf.Abs(delta.Dot(right)) > 28) continue;
                var ahead = delta.Dot(nose);
                if (ahead > 0 && seen.Add(driver.Id))
                {
                    if (driver.Forward.Dot(nose) < -.45f) opposingCount++;
                    else if (driver.Forward.Dot(nose) > .45f) followingCount++;
                }
                var carSpeed = vehicle.Freeze ? driver.Speed : vehicle.LinearVelocity.Length();
                if (driver.Bus && ahead > 0 && seenBuses.Add(driver.Id))
                {
                    if (visibleBuses++ == 0) _ = Capture(game, "bus");
                    Write("bus", new { driver.Id, road = driver.Road.Id, speed = carSpeed });
                }
                if (ahead is > 0 and < 145 && carSpeed < .65f && stopped.Add(driver.Id))
                {
                    Write("traffic-stop", new { id = driver.Id, station = driver.Travel, road = driver.Road.Id,
                        continuation = driver.Next?.Id, graph = game.city!.NetworkVersion, driver.StopReason,
                        target = driver.Speed, actual = carSpeed, ready = game.stream!.IsReady(driver.Point), playerSpeed = speed * 3.6f });
                    if (captures < 6) _ = Capture(game, $"stop-{driver.Id}");
                }
                if (driver.Forward.Dot(onPath.Forward) < .6f || Mathf.Abs(delta.Y) > 2.3f) continue;
                var roadDelta = vehicle.Position - onPath.Point;
                var along = roadDelta.Dot(onPath.Forward);
                var lateral = roadDelta.Dot(pathRight);
                for (var i = 0; i < options.Length; i++)
                {
                    if (Mathf.Abs(lateral - options[i]) > 2.25f) continue;
                    if (along >= 0 && along < clearAhead[i])
                    {
                        clearAhead[i] = along;
                        leaderSpeed[i] = carSpeed;
                    }
                    else if (along < 0 && -along < clearBehind[i]) clearBehind[i] = -along;
                }
            }
            if (driveTime >= decisionAt)
            {
                var selected = lane;
                for (var other = Math.Max(0, lane - 1); other <= Math.Min(options.Length - 1, lane + 1); other++)
                {
                    if (clearBehind[other] < 14 || clearAhead[other] < Mathf.Max(22, speed * 1.25f)) continue;
                    if (LaneSpeed(other) > LaneSpeed(selected) + 4) selected = other;
                }
                if (selected != lane)
                {
                    Write("lane-change", new { station, from = lane, to = selected, speed = speed * 3.6f,
                        spaceAhead = clearAhead[selected], spaceBehind = clearBehind[selected] });
                    lane = selected;
                    decisionAt = driveTime + 2.4f;
                }
            }
            laneChange.SetTarget(options[lane], speed);
            var desiredOffset = laneChange.Sample(speed * .42f).Offset;
            var aim = (point + tangent.Cross(Vector3.Up) * desiredOffset - position) with { Y = 0 };
            var angle = Mathf.Atan(5.5f * aim.Dot(right) / Mathf.Max(1, aim.LengthSquared()));
            var limit = car.SteeringFor(1, velocity.Dot(nose), car.Grip, false).Angle;
            var steer = Mathf.Clamp(angle / Mathf.Max(.015f, limit), -1, 1);
            if (aim.Dot(nose) < 0 && Mathf.Abs(aim.Dot(right)) > .2f) steer = Mathf.Sign(aim.Dot(right)) * .9f;
            target = Mathf.Min(target, LaneSpeed(lane));
            var throttle = game.measureAt200 ? Mathf.Clamp((target - speed) * .8f + .3f, 0, 1)
                : target >= speed ? 1f : 0f;
            var brake = Mathf.Clamp((speed - target) * .19f, 0, 1);
            if (cityDrive || speed < 4 || reversingFor > 0 || rejoinFor > 0)
            {
                var ahead = ObstacleDistance(nose);
                if (ahead < 5f && throttle > 0 && LaneSpeed(lane) > 5)
                {
                    var leftOpen = ObstacleDistance((nose - right * .70f).Normalized());
                    var rightOpen = ObstacleDistance((nose + right * .70f).Normalized());
                    escapeSide = rightOpen > leftOpen ? 1 : -1;
                    if (Mathf.Max(rightOpen, leftOpen) > ahead + 1)
                        steer = Mathf.Lerp(steer, escapeSide * .78f, Mathf.Clamp((5 - ahead) * .27f, 0, .9f));
                    blockedFor = speed < .7f ? blockedFor + dt : 0;
                }
                else blockedFor = 0;
                if (blockedFor > 1.4f && reversingFor <= 0 && rejoinFor <= 0)
                {
                    reversingFor = 1.25f;
                    Write("maneuver", new { station, reason = "объезд препятствия", escapeSide });
                }
                if (reversingFor > 0)
                {
                    reversingFor -= dt;
                    car.ComputerControls = null;
                    Input.ActionPress("brake");
                    Input.ActionRelease("left");
                    Input.ActionRelease("right");
                    Input.ActionPress(escapeSide > 0 ? "left" : "right", .45f);
                    if (reversingFor <= 0)
                    {
                        Input.ActionRelease("brake");
                        Input.ActionRelease("left");
                        Input.ActionRelease("right");
                        blockedFor = 0;
                        rejoinFor = 1.2f;
                    }
                    return;
                }
                if (rejoinFor > 0)
                {
                    rejoinFor -= dt;
                    steer = Mathf.Lerp(steer, escapeSide, Mathf.Clamp(rejoinFor, 0, .85f));
                }
            }
            car.ComputerControls = new DriverControls(steer, throttle, brake);
            if (measureAt < 0) return;
            timed += dt;
            if (!game.streamHolding && throttle == 1) throttleTime += dt;
            speedSum += speed;
            samples++;
            topSpeed = Mathf.Max(topSpeed, speed);
            if (timed >= nextImageAt)
            {
                nextImageAt += 40;
                _ = Capture(game, $"motion-{timed:F0}");
            }
            if (driveTime >= nextReport)
            {
                nextReport += 5;
                Write("drive", new { station, x = position.X, y = position.Y, z = position.Z, road = game.road?.Name,
                    speed = speed * 3.6f, timed, opposingCount, followingCount, heldTime, throttleTime });
            }
            var canalPassed = cityDrive && station > canalStation + 80 &&
                game.road?.Name.Contains("канала Грибоедова", StringComparison.OrdinalIgnoreCase) == true;
            if (!canalPassed && timed < duration && station < route.Length - 55 && best < 26 * 26) return;
            done = true;
            var complete = (cityDrive && !game.measureTrafficRender) ? canalPassed : timed >= duration || canalPassed;
            if (game.measureTrafficRender)
            {
                var size = game.GetViewport().GetTexture().GetSize();
                Write("renderer", new { width = size.X, height = size.Y, frames = frames.Count,
                    p50FrameMs = Percentile(frames, .5), p95GpuMs = Percentile(gpu, .95),
                    readinessSamples, incompleteAhead, split = game.measureSplit, separated = game.measureSeparated,
                    device = RenderingServer.GetVideoAdapterName() });
                if (game.measureAt200) Write("high-speed", new { highSpeedSamples, highSpeedTime, highSpeedDistance,
                    longestHighSpeedStreak, incompleteAt200, incompleteCorridor300 });
            }
            var result = new { complete, timed, meters = station - originalStation, throttleTime, heldTime,
                meanKmh = 3.6f * speedSum / samples, peakKmh = 3.6f * topSpeed, peakWithRunUpKmh = runPeak * 3.6f, opposingCount, followingCount,
                stops = stopped.Count, turns, wrongLaneTurns, streetTransitions, courtyardEntries, visibleBuses,
                p95FrameMs = Percentile(frames, .95), p99FrameMs = Percentile(frames, .99),
                p95TrafficMs = Percentile(trafficSteps, .95), p99TrafficMs = Percentile(trafficSteps, .99) };
            Write("finish", result);
            GD.Print(JsonSerializer.Serialize(result));
            log.Dispose();
            QuitAfterCapture(game, complete, canalPassed);

            float LaneSpeed(int index) =>
                Mathf.Sqrt(leaderSpeed[index] * leaderSpeed[index] + 2 * 7 * Mathf.Max(0, clearAhead[index] - 11));

            float ObstacleDistance(Vector3 direction)
            {
                var origin = position - Vector3.Up * .22f;
                using var ray = PhysicsRayQueryParameters3D.Create(origin, origin + direction * 7, 1);
                var hit = car.GetWorld3D().DirectSpaceState.IntersectRay(ray);
                return hit.Count == 0 ? 7 : ((Vector3)hit["position"]).DistanceTo(origin);
            }
        }

        internal void Write(string kind, object data)
        {
            log.StoreLine(JsonSerializer.Serialize(new { kind, data }));
            log.Flush();
        }

        private async void QuitAfterCapture(StreetGame game, bool complete, bool canalPassed)
        {
            if (canalPassed) await Capture(game, "canal-flow");
            game.CallDeferred(nameof(RequestQuit), complete ? 0 : 1);
        }

        private async Task Capture(StreetGame game, string label)
        {
            if (capture == null || DisplayServer.GetName() == "headless") return;
            captures++;
            await game.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = game.GetViewport().GetTexture().GetImage();
            image.SavePng($"{capture}-{label}.png");
        }

        private static double Percentile(List<double> values, double percentile)
        {
            if (values.Count == 0) return 0;
            values.Sort();
            return values[(int)Math.Ceiling(values.Count * percentile) - 1];
        }
    }
}
