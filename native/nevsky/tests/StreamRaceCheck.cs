using System;
using System.Linq;
using System.Threading;
using Godot;

public partial class StreamRaceCheck : Node
{
    public override void _Ready()
    {
        var failures = 0;
        var lanes = StreamLanes.Read(new MapWay(1, [], new()
        {
            ["highway"] = "primary", ["lanes"] = "5", ["lanes:forward"] = "3", ["lanes:backward"] = "1",
            ["lanes:both_ways"] = "1", ["width"] = "17",
        }));
        Check(lanes.Offsets(false).Length == 3 && lanes.Offsets(true).Length == 1 && lanes.Separators().Count(s => s.Divider) == 2,
            "Раздельные полосы и две линии центральной полосы передаются из OSM");
        var reverse = StreamLanes.Read(new MapWay(2, [], new() { ["oneway"] = "-1", ["turn:lanes"] = "left|through" }));
        Check(!reverse.Travels(false) && reverse.Travels(true) && reverse.Offsets(true).Length == 2,
            "Обратное одностороннее движение с двумя полосами");
        var shared = StreamLanes.Read(new MapWay(3, [], new() { ["lanes"] = "1", ["width"] = "3,5" }));
        Check(shared.Shared && shared.Offsets(false).SequenceEqual(new[] { 0f }) && shared.Separators().Count() == 0,
            "На узкой двусторонней дороге обе стороны используют общую полосу без разделителя");
        var opposing = StreamLanes.Read(new MapWay(4, [], new() { ["lanes"] = "4", ["lanes:forward"] = "3", ["width"] = "14" }));
        Check(opposing.OpposingBoundary(1) && !opposing.OpposingBoundary(2) &&
            !reverse.OpposingBoundary(1) && !lanes.OpposingBoundary(1),
            "Осевая отделяет встречные потоки с учётом числа полос и общей поворотной полосы");
        Check(StreamLanes.Centerline(4, 3.4f, false) == CenterMarking.DoubleSolid &&
            StreamLanes.Centerline(3, 3.76f, false) == CenterMarking.DoubleSolid &&
            StreamLanes.Centerline(3, 3.75f, false) == CenterMarking.Dashed &&
            StreamLanes.Centerline(2, 3.4f, true) == CenterMarking.Solid,
            "Четыре полосы и широкие полосы требуют 1.3, запрет обгона даёт 1.1, обычная осевая остаётся 1.5");
        var linear = Enumerable.Range(0, 6).Select(i => new RoadInfo(i.ToString(), "Проверочная улица", 7, 2, false,
            [1.75f], 13, false, false, [[i * 400, 0, 0], [(i + 1) * 400, 0, 0]], i == 0 ? 0 : -1,
            i < 5 ? [(i + 1).ToString()] : [], i + 1, i + 2, 1, "secondary")).ToArray();
        var open = StreamRoutes.Create(linear, [], Vector3.Zero, _ => true, CancellationToken.None);
        Check(open.Length == 1 && open[0].Kind == "sprint" && open[0].Length >= 2000,
            "На длинной прямой появляется только спринт, кольцо отсутствует");
        Check(open.Length == 1 && open[0].GateSites is { Length: > 0 } sites &&
            Math.Abs(sites[0].Station - 400f / 6) < .1f && Math.Abs(sites[^1].Station - open[0].Length) < .1f,
            "План спринта включает светофор из графа до подгрузки кварталов и сохраняет финиш");
        Check(StreamRoutes.Create(linear, [], Vector3.Zero, p => p.X < 1550, CancellationToken.None).Length == 0,
            "Маршрут короче двух километров и путь за границу покрытия отклоняются");

        var city = CityData.Read();
        var arg = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--map-cache=", StringComparison.Ordinal));
        using var cache = new MapTileCache(arg[12..], city.Center);
        city.TileCache = cache;
        var start = city.ToLocal(59.7057, 30.3805);
        var cell = new Vector2I(Mathf.FloorToInt(start.X / city.Size), Mathf.FloorToInt(-start.Z / city.Size));
        var anchor = new Vector3((cell.X + .5f) * city.Size, 0, -(cell.Y + .5f) * city.Size);
        var (roads, rules) = new StreetMapBuilder(cache, city).RoadNetwork(anchor, 2600, CancellationToken.None);
        var races = StreamRoutes.Create(roads, rules.Ways, anchor, city.HasCoverage, CancellationToken.None);
        foreach (var race in races)
        {
            var p = CityData.Point(race.Points[0]);
            var lat = city.Center.Lat - p.Z / 111320;
            var lon = city.Center.Lon + p.X / (111320 * Math.Cos(city.Center.Lat * Math.PI / 180));
            GD.Print(FormattableString.Invariant($"{race.Title}: {race.Length:F0} м, {race.Laps} кругов, {race.GateSites?.Length ?? 0} контрольных точек, {lat:F7}, {lon:F7}"));
        }
        Check(races.Length == 2 && races.Any(race => race.Kind == "circuit" && race.Laps == 3) &&
            races.All(race => race.Length >= 2000 && race.Points.All(p => city.HasCoverage(CityData.Point(p)))),
            $"Пушкин: спринт и кольцо на дорожной сети из кэша ({roads.Length} дуг)");
        GetTree().Quit(failures == 0 ? 0 : 1);

        void Check(bool passed, string name)
        {
            if (!passed) failures++;
            GD.Print((passed ? "PASS: " : "FAIL: ") + name);
        }
    }
}
