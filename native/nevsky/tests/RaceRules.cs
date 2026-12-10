using System;
using System.Linq;
using System.Threading;
using Godot;

public partial class RaceRules : Node
{
    public override void _Ready()
    {
        try
        {
            var city = CityData.Read();
            var sprint = city.Routes.First(r => r.Kind == "sprint");
            var circuit = city.Routes.Where(r => r.Kind == "circuit").OrderBy(r => r.Length).First();
            CheckCheckpoints(sprint);
            CheckRoadWidthCheckpoint();
            CheckCornerCheckpoint();
            CheckSharedStraightGates();
            CheckRivalHandoff();
            CheckBranchGuides();
            CheckNavigation();
            CheckMissedNavigation();
            CheckGridAndPassing();
            CheckLaps(circuit);
            CheckStartWithSprintOnly(city);
            CheckCoverageBetweenCheckpoints();
            CheckLaneNearCoverageEdge(city);
            var args = OS.GetCmdlineUserArgs();
            if (args.Any(arg => arg.StartsWith("--map-cache=", StringComparison.Ordinal)))
            {
                using var cache = MapTileCache.OpenForGame(city.Center);
                city.TileCache = cache;
                var partial = args.Contains("--partial-race-cache");
                Require(city.HasCoverage(CityData.Point(sprint.Points[0])) &&
                    city.HasCoverage(CityData.Point(sprint.Points[^1])) != partial,
                    "Проверочный кэш должен покрывать старт, а покрытие финиша зависит от сценария.");
                Require(city.AvailableRaces.Contains(sprint) != partial, "Доступность спринта не соответствует покрытию.");
                var start = CityData.Point(sprint.Points[0]);
                var startCell = new Vector2I(Mathf.FloorToInt(start.X / city.Size), Mathf.FloorToInt(-start.Z / city.Size));
                Require(city.HasCuratedRouteCell(startCell) != partial, "Зона готовых гонок сохранена без доступных маршрутов.");
                if (!partial) CheckDividedStreetGuides(city, cache, sprint);
                GD.Print(partial ? "PASS: при неполном кэше недоступный спринт скрыт" :
                    "PASS: спринт доступен при полном покрытии маршрута");
            }
            GetTree().Quit();
        }
        catch (InvalidOperationException error)
        {
            GD.PushError("FAIL: " + error.Message);
            GetTree().Quit(1);
        }
    }

    private static void CheckSharedStraightGates()
    {
        var route = new RaceInfo("straight-gates", "sprint", "Прямые участки", 1, 200,
            [[0, 0, 0], [0, 0, -80], [120, 0, -80]], []);
        var path = new TravelPath(route.Points);
        var sites = RaceGateSite.Along(route, path, RaceTurn.Along(path, route), []);
        Require(sites.Select(site => site.Station).SequenceEqual([40f, 140f, 200f]),
            "Ворота стоят в середине прямых, в повороте зачёта нет.");
        var player = new RaceRun(route, sites);
        var rival = new RaceRun(route, sites);
        foreach (var run in new[] { player, rival }) run.Step(Vector3.Zero, Vector3.Zero, RaceRun.StartCountdown);
        var gate = sites[0].Resolve([]);
        rival.Step(gate.Point - gate.Forward * 2, gate.Point + gate.Forward * 2, .016f, gate);
        player.Step(gate.Point - gate.Forward * 2 + gate.Across * 12,
            gate.Point + gate.Forward * 2 + gate.Across * 12, .016f, gate);
        Require(rival.Passed == 1 && player.Passed == 0 && player.Missed,
            "Соперник и игрок проходят общий створ с отдельным зачётом.");
        foreach (var site in sites.Skip(1))
            rival.Step(site.Point - site.Forward * 2, site.Point + site.Forward * 2, .016f, site.Resolve([]));
        Require(rival.Finished && rival.Passed == sites.Length && !player.Finished,
            "Финиш засчитывается только участнику, который прошёл все общие ворота.");
        Require(RivalDriver.CanContinuePass([new(38, 1.7f, 6)], 1.7f, -2.3f, 17) &&
            !RivalDriver.CanContinuePass([], 1.7f, -2.3f, 17) &&
            !RivalDriver.CanContinuePass([new(38, 1.7f, 6), new(48, -2.3f, -16)], 1.7f, -2.3f, 17),
            "Соперник остаётся на свободной встречной рядом с очередью и возвращается при свободной своей полосе или встречной машине.");
        GD.Print("PASS: ворота на прямых, отдельный зачёт и продолжение обгона");
    }

    private static void CheckRivalHandoff()
    {
        var route = new RaceInfo("handoff", "sprint", "Смена режима", 1, 120,
            [[0, 0, 20], [0, 0, -40], [0, 0, -100]], []);
        RaceGateSite[] sites = [new(20, Vector3.Zero, Vector3.Forward), new(120, Vector3.Forward * 100, Vector3.Forward)];
        var step = .02f;
        var before = Vector3.Back;
        var after = Vector3.Forward;
        var vehicle = Start();
        vehicle.Step(before * 2, before, step, afterHandoff: (before, after));
        Require(vehicle.Passed == 1 && vehicle.Seconds == step,
            "Первый виртуальный шаг засчитывает створ, а время учитывается один раз.");

        var jump = Start();
        jump.Step(before * 2, before, step, afterHandoff: (after, after * 2));
        Require(jump.Passed == 0 && !jump.Missed, "Смена координат между физической и виртуальной позой не пересекает створ.");

        var both = Start();
        both.Step(before, after, step, afterHandoff: (before, after));
        Require(both.Passed == 1 && !both.Finished, "Два отрезка одного кадра засчитывают створ один раз.");
        GD.Print("PASS: зачёт соперника при переходе из физического режима в виртуальный");

        RaceRun Start()
        {
            var run = new RaceRun(route, sites);
            run.Step(before, before, RaceRun.StartCountdown);
            return run;
        }
    }

    private static void CheckBranchGuides()
    {
        var approach = Edge("подход", 1, 2, Vector3.Back * 70, Vector3.Zero, 10);
        var straight = Edge("прямо", 2, 3, Vector3.Zero, Vector3.Forward * 50, 8);
        var right = Edge("направо", 2, 4, Vector3.Zero, Vector3.Right * 30, 6);
        var left = Edge("налево", 2, 5, Vector3.Zero, Vector3.Left * 30, 6);

        var rightPanel = RaceBranchGuides.TryPlace(approach, straight, right);
        var leftPanel = RaceBranchGuides.TryPlace(approach, straight, left);
        var missedTurn = RaceBranchGuides.TryPlace(approach, right, straight);
        var shortRight = right with { Points = [[0, 0, 0], [8, 0, 0]] };
        var rightBeyond = Edge("продолжение", 4, 6, Vector3.Right * 8, Vector3.Right * 30, 7);
        var joined = RaceBranchGuides.TryPlace(approach, straight, shortRight, edge => edge == shortRight ? rightBeyond : null);
        Require(rightPanel is { Arrow: -1, Width: 6 } && rightPanel.Value.Position.IsEqualApprox(Vector3.Right * 9) &&
            leftPanel is { Arrow: 1 } && missedTurn is { Arrow: 1 } &&
            joined is { Arrow: -1, Width: 7 } && joined.Value.Position.IsEqualApprox(Vector3.Right * 9),
            "Подсказки стоят за перекрёстком и указывают к маршруту при проезде прямо и с поворотом.");
        Require(RaceBranchGuides.TryPlace(approach, straight, straight) is null &&
            RaceBranchGuides.TryPlace(approach, straight, right with { From = 0 }) is null &&
            RaceBranchGuides.TryPlace(approach, straight, right with { Offsets = [] }) is null &&
            RaceBranchGuides.TryPlace(approach, straight, right with { Bridge = true }) is null &&
            RaceBranchGuides.TryPlace(approach, straight, shortRight) is null,
            "Подсказка отсутствует на маршруте, вне общего узла, на другом уровне и посреди короткого стыка.");

        var diagonal = Edge("косой съезд", 2, 7, Vector3.Zero, new Vector3(18, 0, -24), 6);
        var guide = RaceBranchGuides.TryPlace(approach, straight, diagonal);
        Require(guide is { Arrow: -1 } && guide.Value.Forward.IsEqualApprox(Vector3.Right) &&
            guide.Value.Position.X >= approach.Width * .5f + .499f &&
            Mathf.IsEqualApprox(guide.Value.Width * .6f, diagonal.Width),
            "На косом съезде направляющая продолжает линию тротуара, перекрывая ширину проезда.");
        var merge = Edge("пологий съезд", 2, 8, Vector3.Zero, new Vector3(7, 0, -25), 6);
        var mergeGuide = RaceBranchGuides.TryPlace(approach, straight, merge);
        Require(mergeGuide is { } && mergeGuide.Value.Forward.IsEqualApprox(merge.TrafficPath.Sample(0).Forward),
            "Пологий съезд сохраняет поперечную направляющую в пределах ширины проезда.");
        GD.Print("PASS: направляющие на боковых проездах");

        static RoadInfo Edge(string id, long from, long to, Vector3 a, Vector3 b, float width) =>
            new(id, id, width, 1, false, [0], 10, false, false,
                [[a.X, a.Y, a.Z], [b.X, b.Y, b.Z]], -1, [], from, to, from, "residential");
    }

    private static void CheckDividedStreetGuides(CityData city, MapTileCache cache, RaceInfo route)
    {
        var junction = new Vector3(-18.7f, 0, 32.75f);
        var (roads, restrictions) = new StreetMapBuilder(cache, city).RoadNetwork(junction, 110, CancellationToken.None);
        var crossing = roads.Single(road => road.Id == "1086013691/9950956455/9950956454/0");
        var incoming = roads.Single(road => road.Id == "576484874/5083898395/9950956455/2");
        var opposite = roads.Single(road => road.Id == "1214997059/9950956454/5083898392/0");
        var cell = new Vector2I(-1, -1);
        city.AddGenerated(cell, new StreamGeometry(new(), roads, [], [], [], [], [], restrictions, []));
        var owner = new Node3D();
        try
        {
            Require(!city.TrafficConnects(incoming, crossing), "На Невском поворот на левый съезд ограничен для трафика.");
            var panels = new RaceBranchGuides(owner, route.Edges, false).Find(city, roads);
            var farSide = opposite.TrafficPath.Sample(0);
            var north = farSide.Forward.Cross(Vector3.Up);
            Require(panels.Any(panel => (panel.Position - farSide.Point).Dot(north) >= opposite.Width * .5f) &&
                panels.Any(panel => panel.Position.Z > 31 && panel.Position.Z < 55),
                "Садовая: направляющие на обоих съездах, левая за встречной проезжей частью Невского.");
            GD.Print("PASS: направляющие на обоих съездах с Невского на Садовую");
        }
        finally
        {
            owner.Free();
            city.RemoveGenerated(cell);
        }
    }

    private static void CheckCheckpoints(RaceInfo route)
    {
        var run = new RaceRun(route);
        Vector3 Point(int i) => CityData.Point(route.Points[i]);
        run.Step(Point(0), Point(1), RaceRun.StartCountdown);
        run.Step(Point(0), Point(1) + Vector3.Up * 8, .016f);
        Require(run.Next == 1, "Контрольная точка засчитана с другого уровня.");
        run.Step(Point(2), Point(3), .016f);
        Require(run.Next == 1, "Пропущенная контрольная точка засчитана.");
        run.Step(Point(1) + (Point(1) - Point(0)).Normalized() * 2, Point(1), .016f);
        Require(run.Next == 1, "Проезд через точку в обратном направлении засчитан.");
        run.Step(Point(0), Point(1), .016f);
        Require(run.Next == 2, "Проезд в правильном направлении не засчитан.");
        GD.Print("PASS: пропуск точки, другой уровень, обратное направление и корректный проезд");
    }

    private static void CheckMissedNavigation()
    {
        var route = new RaceInfo("return", "sprint", "Пропуск точки", 1, 200,
            [[0, 0, 0], [0, 0, -60], [0, 0, -200]], []);
        var run = new RaceRun(route);
        var gate = new RaceCheckpoint(new Vector3(0, 0, -60), Vector3.Forward, -3, 3);
        var before = new Vector3(6, .88f, -55);
        var after = before with { Z = -70 };
        run.Step(before, before, RaceRun.StartCountdown);
        run.Step(before, after, .016f, gate);
        Require(run.Missed && !run.OnReturnApproach && run.Next == 1 &&
            run.ReturnTo(gate, after, Vector3.Forward) is ("↶", > 10),
            "За пропущенной точкой подсказка возвращает на подход к воротам.");
        var approach = new Vector3(0, .88f, -55);
        run.Step(after, approach, .016f, gate);
        run.Step(approach, approach with { Z = -58 }, .016f, gate);
        Require(run.Missed && run.OnReturnApproach && run.ReturnTo(gate, approach with { Z = -58 }, Vector3.Forward) == ("↑", 2),
            "После возврата на подход подсказка сохраняет направление до пересечения створа.");
        run.Step(approach, approach with { Z = -62 }, .016f, gate);
        Require(!run.Missed && run.Next == 2, "После повторного проезда навигация возвращается на маршрут.");
        GD.Print("PASS: промах, возврат на подход и навигация после повторного проезда");
    }

    private static void CheckGridAndPassing()
    {
        var wide = new RaceCheckpoint(Vector3.Zero, Vector3.Forward, -3.4f, 3.4f);
        var narrow = wide with { Left = -.9f, Right = 3 };
        var grid = RaceRun.Grid(wide, wide);
        Require(grid.Length == 4 && grid.Distinct().Count() == 4 && grid[^1] == (0, 1.4f) &&
            RaceRun.Grid(wide, narrow).Select(slot => slot.Station).Distinct().Count() == 4 &&
            RaceRun.Grid(null, null)[^1] == (0, 0),
            "На широкой дороге формируются два ряда, на узкой и неизвестной — один.");
        RivalObstacle[] queue = [new(14, 1.6f, 0)];
        Require(RivalDriver.PassingLane(queue, 1.6f, 10, -2.35f, 3.9f, 25) is < 0,
            "За стоящей машиной свободная встречная полоса используется для обгона.");
        RivalObstacle[] withOncoming = [new(14, 1.6f, 0), new(33, -1.6f, -13)];
        Require(RivalDriver.PassingLane(withOncoming, 1.6f, 10, -2.35f, 4.4f, 25) is > 4 &&
            RivalDriver.PassingLane(withOncoming, 1.6f, 10, -2.35f, 3.3f, 25) == null &&
            RivalDriver.PassingLane([], 1.6f, 10, -2.35f, 4.4f, 25) == null,
            "При занятой встречной используется свободная обочина, а при нехватке места соперник замедляется.");
        GD.Print("PASS: стартовая решётка, объезд по встречной и обочине, полностью занятая дорога");
    }

    private static void CheckLaps(RaceInfo route)
    {
        var run = new RaceRun(route);
        var start = CityData.Point(route.Points[0]);
        Require(route.Laps == 3 && start.DistanceTo(CityData.Point(route.Points[^1])) < .3f,
            "Кольцевой маршрут должен замыкаться и требовать трёх кругов.");
        run.Step(start, start, RaceRun.StartCountdown);
        for (int lap = 1; lap <= 3; lap++)
        {
            for (int i = 1; i < route.Points.Length; i++)
                run.Step(CityData.Point(route.Points[i - 1]), CityData.Point(route.Points[i]), .016f);
            Require(lap == 3 ? run.Finished : !run.Finished && run.Lap == lap + 1 && run.Next == 1,
                "Неверная смена круга или досрочный финиш.");
        }
        GD.Print("PASS: три круга реального маршрута, финиш только после третьего круга");
    }

    private static void CheckRoadWidthCheckpoint()
    {
        var start = new Vector3(0, 0, 30);
        var point = Vector3.Zero;
        var own = Road("own", 1, 0, 0, false);
        var oncoming = Road("oncoming", 2, 10, 0, true);
        var upper = Road("upper", 3, 10, 5, true);
        var other = Road("other", 4, -10, 0, true) with { Name = "Соседняя улица" };
        var partial = RaceCheckpoint.At(start, point, [own, upper, other]);
        var full = RaceCheckpoint.At(start, point, [own, upper, other, oncoming]);
        var unknown = RaceCheckpoint.At(start, point, [upper]);
        var unnamed = RaceCheckpoint.At(start, point, [
            own with { Name = "Безымянная улица", Category = "primary", Offsets = [0, 3.4f] },
            Road("unnamed", 5, -10, 0, true) with { Name = "Безымянная улица", Category = "primary", Offsets = [0, 3.4f] }
        ]);

        Require(partial is { Left: -4, Right: 4 } && full is { Left: -4, Right: 14 } && unknown == null &&
            unnamed is { Left: -14, Right: 4 },
            "Контрольная линия строится по известным полосам на своём уровне и расширяется после загрузки встречной стороны.");
        var gate = full!.Value;
        Require(gate.Crossed(new(0, .8f, 4), new(0, .8f, -4)) &&
            gate.Crossed(new(13.5f, .8f, 4), new(13.5f, .8f, -4)) &&
            !gate.Crossed(new(14.5f, .8f, 4), new(14.5f, .8f, -4)) &&
            !gate.Crossed(new(10, 4, 4), new(10, 4, -4)) &&
            !gate.Crossed(new(10, .8f, -4), new(10, .8f, 4)),
            "Проезд по обеим сторонам засчитывается только внутри линии, в направлении гонки и на её высоте.");
        var taper = own with { Width = 3.4f, PavementWidths = [3.4f, 6.8f] };
        var taperedGate = RaceCheckpoint.At(start, point, [taper]);
        Require(taperedGate is { } section && Mathf.IsEqualApprox(section.Width, 5.1f) &&
            section.Crossed(new(2.4f, .8f, 4), new(2.4f, .8f, -4)) &&
            !section.Crossed(new(2.7f, .8f, 4), new(2.7f, .8f, -4)),
            "Контрольная линия следует за фактической шириной покрытия на плавном уширении.");
        GD.Print("PASS: ширина контрольной точки, второй поток, частичная загрузка и другой уровень");

        static RoadInfo Road(string id, long way, float x, float y, bool reverse) => new(id, "Улица", 8, 2, false,
            [0], 15, false, false, [[x, y, reverse ? -20 : 20], [x, y, reverse ? 20 : -20]], -1, [], Way: way);
    }

    private static void CheckNavigation()
    {
        float[][] points = [[0, 0, 250], [0, 0, 160], [0, 0, 95], [0, 0, 0], [120, 0, 0], [120, 0, -100]];
        var route = new RaceInfo("nav", "sprint", "Проверка", 1, 470, points, []);
        var path = new TravelPath(points);
        var turns = RaceTurn.Along(path, route);
        var first = RaceTurn.Ahead(turns, 80, path.Length, false);
        var second = RaceTurn.Ahead(turns, 260, path.Length, false);
        var finish = RaceTurn.Ahead(turns, path.Length - 25, path.Length, false);
        var start = new RaceRun(route);
        for (var seconds = 5; seconds > 0; seconds--)
        {
            Require(start.Countdown == seconds && start.Seconds == 0, "Отсчёт гонки должен идти от пяти без запуска таймера.");
            start.Step(Vector3.Zero, Vector3.Zero, 1);
        }
        Require(start.Countdown == 0 && first == ("↱", 170) && second == ("↰", 110) && finish == ("↑", 25),
            "Подсказка находит поворот за промежуточными точками и меняет направление после его проезда.");
        GD.Print("PASS: отсчёт 5–1, поворот за следующими точками и смена направления");
    }

    private static void CheckCornerCheckpoint()
    {
        float[][] points = [[-30, 0, 0], [0, 0, 0], [0, 0, 30]];
        var route = new RaceInfo("corner", "sprint", "Поворот", 1, 60, points, []);
        var lap = new RaceRun(route);
        var from = new Vector3(-8, .8f, 2);
        var afterGate = new Vector3(-4, .8f, 2.4f);

        lap.Step(from, from, RaceRun.StartCountdown);
        lap.Step(from, afterGate, .016f);
        var position = new TravelPath(points).ProgressNear(afterGate, lap.Next);

        Require(lap.Next == 2 && position < 30,
            "Точка на подходе засчитывается до правого поворота, а подсказка видна до вершины.");
        float[][] loopPoints = [[0, 0, 0], [0, 0, 30], [-30, 0, 30], [-30, 0, 0], [0, 0, 0]];
        var loop = new RaceInfo("loop", "circuit", "Кольцо", 3, 120, loopPoints, []);
        var loopPath = new TravelPath(loopPoints);
        var loopRun = new RaceRun(loop);
        loopRun.Step(Vector3.Zero, Vector3.Zero, RaceRun.StartCountdown);
        for (var i = 1; i < loopPoints.Length - 1; i++)
            loopRun.Step(CityData.Point(loopPoints[i - 1]), CityData.Point(loopPoints[i]), .016f);
        loopRun.Step(from, afterGate, .016f);
        var approach = loopPath.ProgressNear(afterGate, loopRun.Next, wrapping: true);
        var departure = loopPath.ProgressNear(new Vector3(-2, .8f, 9), loopRun.Next, wrapping: true);
        Require(loopRun.Lap == 2 && approach is < -3 and > -5 && departure > 0 &&
            RaceTurn.Ahead(RaceTurn.Along(loopPath, loop), approach, loopPath.Length, true).Arrow == "↱",
            "Круг засчитывается до замыкающего поворота, а подсказка сохраняется до выхода на следующий круг.");
        Require(Math.Abs(RaceCheckpoint.FinishStation(loop, loopPath.Length) - 113) < .001f &&
            RaceCheckpoint.FinishStation(route, 60) == 60,
            "Финишная отметка для сравнения с соперниками совпадает с линией кольца и спринта.");
        var sites = RaceGateSite.Along(loop, loopPath, RaceTurn.Along(loopPath, loop), []);
        var racer = new RaceRun(loop, sites);
        racer.Step(from, from, RaceRun.StartCountdown);
        for (int lapNumber = 1; lapNumber <= loop.Laps; lapNumber++)
        {
            racer.Step(from, afterGate, .016f);
            Require(lapNumber == loop.Laps ? racer.Finished : !racer.Finished && racer.Lap == lapNumber + 1,
                "Общие ворота засчитывают каждый круг до правого поворота, включая финиш соперника.");
        }
        var player = new RaceRun(loop, sites);
        player.Step(from, from, RaceRun.StartCountdown);
        player.Step(from, afterGate, .016f);
        var beforeTurn = player.Progress(loopPath, afterGate);
        Require(beforeTurn < 0 && player.Progress(loopPath, new Vector3(-2, .8f, 9)) > 0 &&
            RaceTurn.Ahead(RaceTurn.Along(loopPath, loop), beforeTurn, loopPath.Length, true).Arrow == "↱",
            "После общего створа навигация показывает замыкающий поворот до выезда на новый круг.");
        GD.Print("PASS: правый поворот по своей полосе после контрольной линии");
    }

    private static void CheckStartWithSprintOnly(CityData city)
    {
        var start = CityData.Point(city.Districts[0].Start);
        var nearby = city.Routes.Where(r => city.RaceMarker(r).DistanceTo(start) < 32).ToArray();
        Require(nearby.Any(r => r.Kind == "sprint") && nearby.All(r => r.Kind != "circuit"),
            "На стартовой позиции спринта показан недоступный кольцевой заезд.");
        GD.Print("PASS: со стартовой позиции доступен спринт, кольцо не предлагается");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void CheckCoverageBetweenCheckpoints()
    {
        Vector3[] diagonal = [new(249.8f, 0, -249.7f), new(251, 0, -250.1f)];
        bool Covered(Vector2I cell) => cell != new Vector2I(1, 0);
        Require(!CityData.RouteFits(diagonal, 250, Covered) &&
            !CityData.RouteFits(diagonal.Reverse().ToArray(), 250, Covered) &&
            CityData.RouteFits(diagonal, 250, _ => true), "Проверка маршрута пропустила промежуточный квартал.");
        GD.Print("PASS: проверяются кварталы между контрольными точками");
    }

    private static void CheckLaneNearCoverageEdge(CityData city)
    {
        RoadInfo Road(string id, float z) => new(id, "Проверочная улица", 7, 2, false, [1.75f], 13,
            false, false, [[0, 0, z], [24, 0, z]], -1, [], Category: "secondary");
        var outside = Road("outside", -.4f);
        var inside = Road("inside", -4);
        city.AddGenerated(Vector2I.Zero, new StreamGeometry(new(), [outside, inside], [], [], [], [], [], new([], []), []));
        var start = new Vector3(12, 0, -.5f);
        Require(city.TryRoadPose(start, 0, out var pose, out var road, forSpawn: true, eligible: lane => lane.Z < 0) &&
            road == inside && pose[2] < 0 &&
            !city.TryRoadPose(start, 0, out _, out _, forSpawn: true, eligible: _ => false),
            "Старт должен выбирать доступную полосу и возвращать отказ при отсутствии подходящей.");
        city.RemoveGenerated(Vector2I.Zero);
        GD.Print("PASS: у края покрытия выбирается доступная полоса");
    }
}
