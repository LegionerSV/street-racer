using System.Linq;
using Godot;

public partial class TrafficRulesCheck : Node
{
    private int failures;

    public override async void _Ready()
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
        var junction = StreetGame.CheckJunctionClearance();
        Check(junction.Basic,
            "Пропуск учитывает свободную полосу и занятый выезд, сохраняется при смене фазы после стоп-линии и снимается при удалении машины");
        Check(junction.ExitFills,
            "Если выезд заняли после выдачи пропуска, машина ждёт перед стоп-линией и продолжает после освобождения выезда");
        var (courtyard, rightLane, leftLane) = StreetGame.CheckTrafficApproach();
        Check(courtyard is > 0 and <= 24, $"При наличии улицы въезд во двор редок: {courtyard} из 4000");
        Check(rightLane, "Слева перед перекрёстком можно ехать прямо или налево, а со средней полосы нельзя повернуть направо");
        Check(leftLane, "Справа перед перекрёстком можно ехать прямо или направо, а со средней полосы нельзя повернуть налево");
        Check(StreetGame.CheckMandatoryTurn(false), "После освобождения полос машина завершает обязательный правый поворот");
        Check(StreetGame.CheckMandatoryTurn(true), "После подгрузки выезда машина завершает обязательный левый поворот");
        Check(StreetGame.CheckMandatoryTurn(false, shortSegment: true),
            "Перестроение начинается до короткого сегмента и заканчивается перед поворотом");
        GD.Print($"Дворовые проезды на контрольном перекрёстке: {courtyard} из 4000");
        CheckTurnLanes();
        Check(StreetGame.CheckBusStop(), "Автобус останавливается у правого края, ждёт пять секунд и продолжает движение");
        CheckRamp();
        CheckSingleLaneWidth();
        CheckStreetSigns();
        CheckPassageWidth();
        CheckReuse();
        await CheckVisualGrounding();
        GD.Print(failures == 0 ? "PASS: правила спавна, полос и обгона" : $"FAIL: правил трафика {failures}");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private void CheckTurnLanes()
    {
        var approach = new RoadInfo("подход", "", 10.2f, 3, false, [-3.4f, 0, 3.4f], 13, false, false,
            [[0, 0, 20], [0, 0, 0]], -1, [], 1, 2, 1, "primary");
        var right = approach with { Way = 2, Points = [[0, 0, 0], [20, 0, 0]] };
        var through = approach with { Points = [[0, 0, 0], [0, 0, -20]] };
        var only = approach with { Offsets = [0] };
        var tagged = approach with { TurnLanes = [StreetMapBuilder.LaneTurn.Through,
            StreetMapBuilder.LaneTurn.Through | StreetMapBuilder.LaneTurn.Right, StreetMapBuilder.LaneTurn.Right] };
        var partial = tagged with { TurnLanes = [StreetMapBuilder.LaneTurn.Through,
            StreetMapBuilder.LaneTurn.Through, StreetMapBuilder.LaneTurn.None] };
        var reverse = partial with { TurnLanes = [StreetMapBuilder.LaneTurn.Through,
            StreetMapBuilder.LaneTurn.Through, StreetMapBuilder.LaneTurn.Reverse] };
        Check(TrafficRouting.Describe(only, right, true).Lanes == 1, "С одной полосы возможен разрешённый поворот");
        Check(TrafficRouting.Describe(tagged, right, true).Lanes == 6 &&
            TrafficRouting.Describe(tagged, through, true).Lanes == 3 &&
            TrafficRouting.Describe(tagged, through, false).Lanes == 7,
            "Разметка позволяет поворот из двух размеченных полос и действует на перекрёстке");
        var pair = TrafficRouting.Describe(tagged, right, true);
        var slip = right with { Category = "primary_link", Points = [[0, 0, 0], [8, 0, -27]] };
        Check(pair.DepartureLane(1) == 1 && pair.DepartureLane(2) == 2 &&
            TrafficRouting.Describe(tagged, slip, true).Lanes == 6,
            "Параллельные повороты сохраняют порядок полос и учитывают пологий съезд с разметкой");
        Check(TrafficRouting.Describe(partial, right, true).Lanes == 4 &&
            TrafficRouting.Describe(reverse, right, true).Lanes == 0,
            "Неизвестная крайняя полоса допускает поворот, а полоса для разворота — нет");
        var access = right with { Category = "service" };
        var exit = TrafficRouting.Describe(approach, access, true);
        Check(TrafficRouting.Choose(approach, [exit], 1, false, false)?.Road == access &&
            TrafficRouting.Choose(approach, [exit], 1, false, true) == null &&
            TrafficRouting.Choose(approach, [exit], 1, true, false) == null &&
            TrafficRouting.Choose(approach, [], 1, false, false) == null,
            "Двор допустим для машины при единственном выезде; при неполной карте водитель ждёт улицу");
    }

    private void CheckRamp()
    {
        var ramp = new MapWay(10, [1, 2], new() { ["highway"] = "motorway_link", ["lanes"] = "1", ["oneway"] = "yes" });
        var constrained = ramp with { Tags = new(ramp.Tags) { ["maxwidth:physical"] = "4.5" } };
        var tunnel = ramp with { Tags = new(ramp.Tags) { ["tunnel"] = "yes" } };
        var tunnelMainRoad = tunnel with { Tags = new(tunnel.Tags) { ["highway"] = "primary", ["oneway"] = "-1" } };
        var tunnelLimited = tunnel with { Tags = new(tunnel.Tags) { ["maxwidth:physical"] = "4.5" } };
        var tunnelTwoWay = tunnel with { Tags = new(tunnel.Tags) { ["oneway"] = "no" } };
        var lanes = StreamLanes.Read(ramp);
        Check(lanes.Offsets(false).SequenceEqual(new[] { 0f }) && lanes.PavedWidth / 2 >= 1.2f + 1.88f &&
            StreamLanes.Read(constrained).PavedWidth == 4.5f,
            "Съезд оставляет боковой габарит с центральной полосой и учитывает физические ограничения");
        var tunnelLanes = StreamLanes.Read(tunnel);
        var reverseLanes = StreamLanes.Read(tunnelMainRoad);
        Check(tunnelLanes.Offsets(false).SequenceEqual(new[] { 0f }) && tunnelLanes.PavedWidth == 6.8f &&
            reverseLanes.Offsets(true).SequenceEqual(new[] { 0f }) && reverseLanes.PavedWidth == 6.8f &&
            StreamLanes.Read(tunnelLimited).PavedWidth == 4.5f && StreamLanes.Read(tunnelTwoWay).PavedWidth == 3.4f,
            "Однополосный тоннель оставляет боковой габарит и учитывает физическое ограничение");
    }

    private void CheckSingleLaneWidth()
    {
        var street = new MapWay(10, [1, 2], new() { ["highway"] = "residential", ["lanes"] = "1", ["oneway"] = "yes" });
        StreamLanes With(params (string Key, string Value)[] changes)
        {
            var tags = new System.Collections.Generic.Dictionary<string, string>(street.Tags);
            foreach (var (key, value) in changes) tags[key] = value;
            return StreamLanes.Read(street with { Tags = tags });
        }

        var known = StreamLanes.Read(street);
        var reverse = With(("oneway", "-1"));
        var estimated = With(("lanes", ""));
        var shared = With(("oneway", "no"));
        var contradictory = With(("lanes:both_ways", "1"));
        Check(known.Total == 1 && known.PavedWidth == 6.8f && known.Offsets(false).SequenceEqual(new[] { 0f }) &&
            reverse.PavedWidth == 6.8f && reverse.Offsets(true).SequenceEqual(new[] { 0f }) &&
            With(("highway", "service"), ("tunnel", "building_passage")).PavedWidth == 6.8f &&
            With(("junction", "roundabout")).PavedWidth == 6.8f &&
            With(("lanes", ""), ("lanes:forward", "1")).PavedWidth == 6.8f &&
            estimated.Estimated && estimated.PavedWidth == 3.4f && shared.Shared && shared.PavedWidth == 3.4f &&
            contradictory.PavedWidth == 3.4f && With(("lanes", "2")).Offsets(false).Length == 2,
            "Боковое место получают явно размеченные однополосные дороги без встречного движения");

        Check(With(("width", "4.2")).PavedWidth == 4.2f &&
            With(("highway", "motorway_link"), ("width", "4.5")).PavedWidth == 4.5f &&
            With(("tunnel", "yes"), ("width", "4")).PavedWidth == 4f &&
            With(("maxwidth:physical", "4.8")).PavedWidth == 4.8f &&
            With(("maxwidth:physical", "2.8")).PavedWidth == 2.8f &&
            With(("width", "narrow")).PavedWidth == 3.4f,
            "Явная ширина и физические ограничения имеют приоритет перед уширением");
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

    private void CheckStreetSigns()
    {
        var plain = new MapPoint(1, Vector3.Zero, null, null);
        var tagged = plain with { Highway = "crossing" };
        var separated = tagged with { Crossing = "unmarked" };
        var pending = tagged with { CrossingMarkings = "no" };
        Check(StreetMapBuilder.IsMarkedCrossing(tagged, false) && StreetMapBuilder.IsMarkedCrossing(plain, true) &&
            !StreetMapBuilder.IsMarkedCrossing(plain, false) && !StreetMapBuilder.IsMarkedCrossing(separated, true) &&
            !StreetMapBuilder.IsMarkedCrossing(pending, true),
            "Зебра ставится по точке OSM или линии перехода, запрет разметки сохраняется");
        var way = new MapWay(10, [1, 2], new() { ["highway"] = "primary", ["lanes"] = "2", ["oneway"] = "yes",
            ["turn:lanes"] = "left|through;right" });
        var directions = StreetMapBuilder.LaneTurns(way, StreamLanes.Read(way), false);
        var absent = way with { Tags = new(way.Tags) { ["turn:lanes"] = "" } };
        var incomplete = way with { Tags = new(way.Tags) { ["turn:lanes"] = "left|none" } };
        var includesUTurn = way with { Tags = new(way.Tags) { ["turn:lanes"] = "left;reverse|through" } };
        Check(directions.SequenceEqual(new[] { StreetMapBuilder.LaneTurn.Left, StreetMapBuilder.LaneTurn.Through | StreetMapBuilder.LaneTurn.Right }) &&
            StreetMapBuilder.LaneTurns(way, StreamLanes.Read(way), true).Length == 0 &&
            StreetMapBuilder.LaneTurns(absent, StreamLanes.Read(absent), false).Length == 0 &&
            StreetMapBuilder.LaneTurns(incomplete, StreamLanes.Read(incomplete), false)[1] == StreetMapBuilder.LaneTurn.None &&
            StreetMapBuilder.LaneTurns(includesUTurn, StreamLanes.Read(includesUTurn), false)[0] == StreetMapBuilder.LaneTurn.None,
            "Стрелки повторяют разрешённые направления полос OSM, сохраняя неизвестную полосу");
    }

    private async System.Threading.Tasks.Task CheckVisualGrounding()
    {
        var point = new Vector3(900, 0, 0);
        AddSurface(1.05f);
        AddSurface(5.5f);
        var vehicle = NativeFleet.Instance.ForModel("box-truck", new Color("#637c95"));
        vehicle.DeferVisuals = true;
        AddChild(vehicle);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var observer = point + Vector3.Back * 90;

        vehicle.Follow(point, Vector3.Forward, 10, true, observer, .02f, collidable: false);
        vehicle.FlushVisuals();

        Check(vehicle.VisualOnly && Mathf.Abs(vehicle.Position.Y - vehicle.Spec.RideHeight - 1.05f) < .02f,
            "Виртуальная машина опирается на полотно выше направляющей и остаётся под верхним мостом");

        void AddSurface(float height)
        {
            var surface = new StaticBody3D { Position = point + Vector3.Up * (height - .10f) };
            surface.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(18, .2f, 20) } });
            AddChild(surface);
        }
    }

    private void CheckPassageWidth()
    {
        var way = new MapWay(628428246, [1, 2], new()
        {
            ["highway"] = "service", ["tunnel"] = "building_passage", ["maxheight"] = "below_default"
        });
        var known = way with { Tags = new(way.Tags) { ["lanes"] = "2", ["maxheight:physical"] = "4.5" } };
        var lanes = StreamLanes.Read(way);
        Check(lanes.Shared && lanes.PavedWidth == 3.4f && StreetMapBuilder.BuildingPassageClearance(way) == 3.15f &&
            StreamLanes.Read(known).PavedWidth == 6.8f && StreetMapBuilder.BuildingPassageClearance(known) == 4.5f,
            "Низкий дворовый проезд остаётся узким, а известный габарит берётся из OSM");
    }

    private void Check(bool condition, string message)
    {
        if (condition) return;
        failures++;
        GD.PushError(message);
    }
}
