using System.Linq;
using Godot;

public partial class TrafficRulesCheck : Node
{
    private int failures;

    public override void _Ready()
    {
        var straight = Vector3.Forward;
        var candidate = new TrafficFootprint(Vector3.Zero, straight, 4.3f, 1.8f);
        var sameLane = candidate with { Point = new Vector3(0, 0, -3) };
        var otherLane = candidate with { Point = new Vector3(3.4f, 0, 0) };
        var bridge = candidate with { Point = new Vector3(0, 5, 0) };
        var crossing = candidate with { Point = new Vector3(0, 0, -2), Forward = Vector3.Right };
        var merge = candidate with
        {
            Point = new Vector3(2.3f, 0, 0),
            Forward = straight.Rotated(Vector3.Up, Mathf.DegToRad(40))
        };
        Check(TrafficFlow.Overlaps(candidate, sameLane) && TrafficFlow.Overlaps(candidate, crossing) &&
            TrafficFlow.Overlaps(candidate, merge) && !TrafficFlow.Overlaps(candidate, otherLane) &&
            !TrafficFlow.Overlaps(candidate, bridge),
            "Спавн проверяет центры на одном уровне и оставляет место на соседней полосе");
        var moving = new TrafficMotion(Vector3.Zero, straight, 22);
        var incoming = new TrafficMotion(new Vector3(3.4f, 0, -58), -straight, 13);
        Check(float.IsPositiveInfinity(TrafficFlow.ConflictDistance(moving, incoming)) &&
            float.IsFinite(TrafficFlow.ConflictDistance(moving, incoming with { Point = incoming.Point with { X = 0 } })),
            "Встречная машина в соседней полосе не вызывает остановку, общая полоса требует уступить");
        Check(TrafficFlow.LaneMeters(120, 4, false) == 480 && TrafficFlow.LaneMeters(120, 0, false) == 0 &&
            TrafficFlow.LaneMeters(120, 1, true) == 60 &&
            Mathf.IsEqualApprox(TrafficFlow.MeetingDistance(200 / 3.6f, 50 / 3.6f), 278),
            "Бюджет учитывает направленные полосы и дистанцию до встречи");
        Check(TrafficFlow.SpawnGap(2, 1) > TrafficFlow.SpawnGap(2, 4) &&
            TrafficFlow.SpawnGap(2, 4) > TrafficFlow.SpawnGap(2, 5),
            "Непрерывный поток на узкой дороге оставляет больший запас");
        Check(!TrafficFlow.InFlowWindow(75, 0, 2) && TrafficFlow.InFlowWindow(75, 1, 2) &&
            TrafficFlow.InFlowWindow(75, 0, 1), "В час пик окна сдвигаются между соседними полосами");
        Check(TrafficFlow.PreviewBody(new Vector3(0, 0, -300), straight, straight, 55, false, false) &&
            TrafficFlow.PreviewBody(new Vector3(150, 0, 2), straight, Vector3.Right, 30, true, true) &&
            !TrafficFlow.PreviewBody(new Vector3(0, 0, 180), straight, straight, 0, false, false),
            "Кузова готовятся заранее по ходу движения и при быстром повороте камеры");

        var maneuver = new TrafficManeuver();
        Check(!maneuver.CanStart(0, 3, true) && !maneuver.CanStart(.2f, 3, true) &&
            maneuver.CanStart(.6f, 3, true), "Для обгона нужен устойчивый повод");
        maneuver.Start(1, 24);
        maneuver.Observe(1, 3.4f, 3.4f, 25);
        Check(maneuver.Phase == TrafficManeuverPhase.Passing && !maneuver.CanReturn(27, true),
            "После перестроения автомобиль проходит медленного соседа");
        maneuver.Observe(2, 3.4f, 3.4f, 62);
        Check(!maneuver.CanReturn(62, true), "Смена участка сохраняет дистанцию прохода");
        maneuver.Observe(3, 3.4f, 3.4f, 70);
        Check(maneuver.CanReturn(70, true) && !maneuver.CanReturn(70, false), "Возврат требует свободной полосы");
        maneuver.Return();
        maneuver.Observe(4, 0, 0, 82);
        Check(maneuver.Phase == TrafficManeuverPhase.Following && !maneuver.CanStart(4.05f, 3, true),
            "После возврата действует выдержка перед новым обгоном");
        maneuver.Start(1, 10);
        maneuver.Cancel(5);
        Check(maneuver.Phase == TrafficManeuverPhase.Following && maneuver.Lane == null,
            "Отмена снимает выбор полосы при исчезновении продолжения");
        Check(StreetGame.CheckTrafficGraph(),
            "При подгрузке перекрёстка водитель сохраняет выбранный выезд и обновляет число доступных направлений");
        CheckRamp();
        CheckReuse();
        GD.Print(failures == 0 ? "PASS: правила спавна, полос и обгона" : $"FAIL: правил трафика {failures}");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private void CheckRamp()
    {
        var ramp = new MapWay(10, [1, 2], new() { ["highway"] = "motorway_link", ["lanes"] = "1", ["oneway"] = "yes" });
        var constrained = ramp with { Tags = new(ramp.Tags) { ["maxwidth:physical"] = "4.5" } };
        var tunnel = ramp with { Tags = new(ramp.Tags) { ["tunnel"] = "yes" } };
        var lanes = StreamLanes.Read(ramp);
        Check(lanes.Offsets(false).SequenceEqual(new[] { 0f }) && lanes.PavedWidth / 2 >= 1.2f + 1.88f &&
            StreamLanes.Read(constrained).PavedWidth == 4.5f && StreamLanes.Read(tunnel).PavedWidth == 3.4f,
            "Съезд оставляет боковой габарит с центральной полосой и учитывает физические ограничения");
    }

    private void CheckReuse()
    {
        var fleet = NativeFleet.Instance;
        var appearance = fleet.Pick(22, true);
        var body = fleet.Create(appearance);
        body.DeferVisuals = true;
        AddChild(body);
        var instance = body.GetInstanceId();
        var point = new Vector3(20, 0, -150);
        body.Follow(point, Vector3.Forward, 14, true, Vector3.Zero, .03f, braking: true, turn: -1, collidable: false);
        body.FlushVisuals();
        var brake = body.FindChild("BrakeLights", true, false) as Node3D;
        var shown = body.Visible && body.VisualOnly && body.CollisionLayer == 0 && brake?.Visible == true;
        body.Park();
        var parked = !body.Visible && body.Freeze && body.CollisionLayer == 0 && body.CollisionMask == 0 &&
            body.LinearVelocity == Vector3.Zero && brake?.Visible == false;
        var position = point + Vector3.Forward * 12;
        var color = new Color("#1c3e7e");
        body.Reuse(appearance with { Color = color });
        body.Follow(position, Vector3.Forward, 0, true, Vector3.Zero, .03f, collidable: false);
        body.FlushVisuals();
        Check(shown && parked && body.Visible && body.GetInstanceId() == instance && brake?.Visible == false &&
            body.Position.DistanceTo(position + Vector3.Up * appearance.Spec.RideHeight) < .02f &&
            body.Appearance.Color == color, "Кузов восстанавливается из пула с новой позицией, цветом и чистым состоянием");
    }

    private void Check(bool condition, string message)
    {
        if (condition) return;
        failures++;
        GD.PushError(message);
    }
}
