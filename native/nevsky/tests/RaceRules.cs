using System;
using System.Linq;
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
            CheckLaps(circuit);
            CheckStartWithSprintOnly(city);
            GetTree().Quit();
        }
        catch (InvalidOperationException error)
        {
            GD.PushError("FAIL: " + error.Message);
            GetTree().Quit(1);
        }
    }

    private static void CheckCheckpoints(RaceInfo route)
    {
        var run = new RaceRun(route);
        Vector3 Point(int i) => CityData.Point(route.Points[i]);
        run.Step(Point(0), Point(1), 3);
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

    private static void CheckLaps(RaceInfo route)
    {
        var run = new RaceRun(route);
        var start = CityData.Point(route.Points[0]);
        Require(route.Laps == 3 && start.DistanceTo(CityData.Point(route.Points[^1])) < .3f,
            "Кольцевой маршрут должен замыкаться и требовать трёх кругов.");
        run.Step(start, start, 3);
        for (int lap = 1; lap <= 3; lap++)
        {
            for (int i = 1; i < route.Points.Length; i++)
                run.Step(CityData.Point(route.Points[i - 1]), CityData.Point(route.Points[i]), .016f);
            Require(lap == 3 ? run.Finished : !run.Finished && run.Lap == lap + 1 && run.Next == 1,
                "Неверная смена круга или досрочный финиш.");
        }
        GD.Print("PASS: три круга реального маршрута, финиш только после третьего круга");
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
}
