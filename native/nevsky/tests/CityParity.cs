using System;
using System.Linq;
using Godot;

public partial class CityParity : Node3D
{
    private CityStream stream = null!;
    private CityData city = null!;
    private MapTileCache cache = null!;
    private CityStream water = null!;
    private PlayerCar player = null!;
    private TrafficVehicle target = null!;
    private TrafficVehicle waiting = null!;
    private TrafficVehicle yielding = null!;
    private TrafficVehicle following = null!;
    private TrafficVehicle stopped = null!;
    private readonly Vector3 waitingPoint = new(6028, 0, -25);
    private readonly Vector3 yieldingPoint = new(6053, 0, -12);
    private readonly Vector3 queuePoint = new(6035, 0, 20);
    private Vector3 park;
    private readonly Vector3 riverCell = new(-1125, 0, -1125);
    private int tick;
    private int failed;
    private float transfer;
    private float yaw;
    private float airGap;
    private CityDecoration decoration = null!;
    private Node3D propBlock = null!;
    private Node3D signBlock = null!;
    private MultiMeshInstance3D[] poleBatches = [];
    private StreetProp[] props = [];

    public override void _ExitTree() => cache?.Dispose();

    public override void _Ready()
    {
        Check(TrafficFlow.StopAtSignal(60, 100, 0, 25) == 95 &&
            TrafficFlow.StopAtSignal(97, 100, 0, 25) == 97 &&
            float.IsPositiveInfinity(TrafficFlow.StopAtSignal(60, 100, 1, 25)),
            "Красный держит машину перед перекрёстком, смена фаз не откатывает её назад");
        var curve = new StationPath([Vector3.Zero, new Vector3(0, 0, -20), new Vector3(20, 0, -20)], 8);
        var bend = curve.Sample(20);
        Check(curve.Length == 40 && bend.Point.X > 0 && bend.Point.Z > -20 &&
            bend.Forward.X > .5f && bend.Forward.Z < -.5f,
            "Траектория скругляет угол с сохранением станций дорожной сети");
        var through = new TrafficMotion(Vector3.Zero, Vector3.Forward, 4);
        var crossing = new TrafficMotion(new Vector3(8, 0, -8), Vector3.Left, 4);
        Check(Mathf.IsEqualApprox(TrafficFlow.ConflictDistance(through, crossing), 8) &&
            float.IsPositiveInfinity(TrafficFlow.ConflictDistance(through, crossing with { Point = crossing.Point + Vector3.Up * 6 })),
            "Пересечение траекторий на одном уровне требует уступить, на другом уровне пути независимы");
        var turns = new TrafficTurns([new WayRestriction([10, 20], 30, false), new WayRestriction([40, 50], 60, true)]);
        var history = new System.Collections.Generic.List<long>();
        turns.Enter(history, 20);
        var partialAllowed = turns.Allows(history, 20, 30);
        turns.Enter(history, 10);
        turns.Enter(history, 20);
        turns.Enter(history, 20);
        var completed = !turns.Allows(history, 20, 30) && turns.Allows(history, 20, 31);
        turns.Enter(history, 40);
        var mustEnter = turns.Allows(history, 40, 50) && !turns.Allows(history, 40, 31);
        turns.Enter(history, 50);
        Check(partialAllowed && completed && mustEnter && turns.Allows(history, 50, 60) &&
            !turns.Allows(history, 50, 31), "Ограничения OSM зависят от пройденной цепочки дорог и допускают продолжение по той же дороге");
        var noon = CityWeather.At(0, 12, 1);
        var late = CityWeather.At(1200, 2, 2);
        var rain = CityWeather.At(360, 17, 0);
        Check(noon.Daylight == 1 && noon.Wetness == 0 && late.Hour == 2 && late.Daylight == 0 && late.Rain == 0 &&
            Mathf.IsEqualApprox(late.Wetness, .28f) && Mathf.IsEqualApprox(rain.Rain, .8f) && rain.Wetness == rain.Rain,
            "Сутки, динамический дождь и сцепление под облаками совпадают с формулами браузерной игры");
        Check(noon.Caption == "12:00 · Ясно" && late.Caption == "02:00 · Облачно · Мокрая дорога",
            "Часы и состояние поверхности видны в интерфейсе");
        var drizzle = CityWeather.At(0, 12, 3);
        var downpour = CityWeather.At(540, 12, 0);
        var weatherProbe = new PlayerCar { Wetness = downpour.Wetness };
        var stormGrip = weatherProbe.Grip;
        weatherProbe.Wetness = drizzle.Wetness;
        Check(downpour.Rain == 1 && stormGrip >= .8f && weatherProbe.Grip > stormGrip,
            "Сцепление на асфальте в ливень не ниже 0,8, в обычный дождь выше");
        weatherProbe.Free();
        var sunset = new WetSunset(new Vector3(25, 0, -25));
        var inside = sunset.Strength(new Vector3(25, 40, -25));
        var boundary = sunset.Strength(new Vector3(475, 0, -25));
        var outside = sunset.Strength(new Vector3(625, 0, -25));
        Check(inside == 1 && Mathf.IsEqualApprox(boundary, .5f) && outside == 0,
            "На границе демонстрационного участка форсированный закат плавно возвращается к погоде поездки");
        var evening = CityWeather.At(0, 18, 1);
        var cloudyEvening = CityWeather.At(0, 18, 2);
        Check(noon.Sunset == 0 && late.Sunset == 0 && evening.Sunset > .8f &&
            cloudyEvening.Sunset > 0 && cloudyEvening.Sunset < evening.Sunset,
            "Закат появляется по часам поездки и приглушается облаками");
        var traitsRandom = new Random(7307);
        var firstRacer = RacerTraits.Create(traitsRandom);
        _ = RacerTraits.Create(traitsRandom);
        var thirdRacer = RacerTraits.Create(traitsRandom);
        Check(firstRacer.Description == "Нервный · Жёсткий · Задумчивый" &&
            thirdRacer.Description == "Точный · Осторожный · Молния",
            "Соперники получают описания из оригинала, у каждого не больше одной ведущей черты");
        Check(CityObstacle.ShouldBreak("pole", null, 500, 10) &&
            !CityObstacle.ShouldBreak("fence", "embankment", 600, 120 / 3.6f) &&
            CityObstacle.ShouldBreak("fence", "embankment", 600, 34) &&
            CityObstacle.ShouldBreak("fence", "park", 120, 4),
            "Пороги разрушения фонаря, парапета и ограды соответствуют правилам исходной игры");
        var batch = new CityPropBatch(new BoxMesh(), [Transform3D.Identity, Transform3D.Identity, Transform3D.Identity]);
        batch.Hide(0);
        batch.Hide(0);
        var oneRemoved = batch.Mesh.VisibleInstanceCount == 2;
        batch.Hide(2);
        Check(oneRemoved && batch.Mesh.VisibleInstanceCount == 1,
            "Повреждение одного объекта не скрывает соседние и не ломает повторное удаление");
        city = CityData.Read();
        city.TileCache = cache = MapTileCache.OpenForGame(city.Center);
        park = city.ToLocal(59.9395, 30.3358);
        stream = new CityStream(city) { Radius = 1 };
        AddChild(stream);
        water = new CityStream(city) { Radius = 0 };
        AddChild(water);

        var floor = new StaticBody3D { Position = new Vector3(6000, -.5f, 0) };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(150, 1, 150) } });
        AddChild(floor);
        player = new PlayerCar { StreetMode = true };
        player.AddChild(GD.Load<PackedScene>("res://assets/sport.glb").Instantiate<Node3D>());
        AddChild(player);
        player.ResetPose(new Vector3(6000, .9f, 0), 0);

        target = NativeFleet.Instance.ForStyle(0, Colors.IndianRed);
        target.Position = new Vector3(6000.88f, .84f, -25);
        AddChild(target);
        waiting = NativeFleet.Instance.ForStyle(0, Colors.Beige);
        AddChild(waiting);
        yielding = NativeFleet.Instance.ForStyle(0, Colors.SteelBlue);
        AddChild(yielding);
        stopped = NativeFleet.Instance.ForStyle(0, Colors.DarkGreen);
        following = NativeFleet.Instance.ForStyle(0, Colors.Silver);
        var painted = target.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
            .Any(mesh => mesh.Mesh != null && Enumerable.Range(0, mesh.Mesh.GetSurfaceCount())
                .Any(index => mesh.GetActiveMaterial(index)?.ResourceName == "vehicle-paint"));
        Check(target.FindChild("Wheel0", true, false) != null && painted,
            "Трафик использует исходный кузов и отдельные колёса");
        foreach (string action in new[] { "accelerate", "brake", "boost", "left", "right", "handbrake" })
            if (!InputMap.HasAction(action)) InputMap.AddAction(action);
    }

    public override void _PhysicsProcess(double delta)
    {
        stream.UpdateAround(park, park);
        water.UpdateAround(riverCell, riverCell);
        tick++;
        if (tick == 45) Input.ActionPress("accelerate");
        if (tick == 1)
            yielding.Follow(yieldingPoint, Vector3.Forward, 7, true, yieldingPoint, (float)delta);
        if (tick is > 1 and <= 65)
            yielding.Follow(yieldingPoint + Vector3.Forward * 3, Vector3.Forward, 0, true, yieldingPoint,
                (float)delta, braking: true, yielding: true);
        if (tick == 66)
        {
            var travel = yieldingPoint.Z - yielding.Position.Z;
            var speed = yielding.LinearVelocity.Dot(Vector3.Forward);
            Check(travel is > 1 and < 5 && Math.Abs(speed) < 1.4f,
                $"При уступании движущаяся машина останавливается управляемо: путь {travel:F2} м, скорость {speed:F2} м/с");
            yielding.QueueFree();
        }
        if (tick == 70)
        {
            AddChild(stopped);
            AddChild(following);
        }
        if (tick is >= 70 and <= 155)
        {
            stopped.Follow(queuePoint, Vector3.Forward, 0, true, queuePoint, (float)delta, braking: true, yielding: true);
            var moving = tick < 99;
            var point = queuePoint + new Vector3(.35f, 0, 5.2f - Math.Min(29, tick - 70) * .05f);
            following.Follow(point, Vector3.Forward, moving ? 3 : 0, true, queuePoint, (float)delta,
                braking: !moving, yielding: !moving);
        }
        if (tick == 156)
        {
            var push = queuePoint.Z - stopped.Position.Z;
            var settled = stopped.LinearVelocity.Length();
            Check(push is > .04f and < 2.2f && settled < .45f,
                $"Две машины в очереди передают толчок и останавливаются: смещение {push:F2} м, скорость {settled:F2} м/с");
            stopped.QueueFree();
            following.QueueFree();
        }
        if (tick < 285)
        {
            target.Follow(new Vector3(6000.88f, 0, -25), Vector3.Forward, 0, true, player.Position,
                (float)delta, yielding: true);
            transfer = Math.Max(transfer, -target.LinearVelocity.Z);
            yaw = Math.Max(yaw, Math.Abs(player.AngularVelocity.Y));
            var guide = tick < 75 ? waitingPoint : waitingPoint + new Vector3(0, 1.5f, -8);
            waiting.Follow(guide, Vector3.Forward, 0, true, waitingPoint, (float)delta, yielding: true);
            if (tick > 75) airGap = Math.Max(airGap, waiting.Position.Y - waiting.Spec.RideHeight);
            return;
        }
        if (tick == 285)
        {
            Input.ActionRelease("accelerate");
            var point = city.ToLocal(59.9402896, 30.3358731);
            Check(city.TryRoadPose(point, 0, out var spawn, out var spawnRoad, forSpawn: true) &&
                spawnRoad?.Name == "Садовая улица" && CityData.Point(spawn).DistanceTo(point) < 20,
                "Сгенерированные дороги у перекрёстка дают старт вдоль Садовой");
            var trees = CityTreeCheck.CountTreeInstances(stream);
            Check(trees > 0, $"У загруженного парка есть отрисованные деревья: {trees}");
            for (var i = 0; i < 9; i++) stream.UpdateLighting(park, i * .1f, 0, true);
            var lights = stream.GetChildren().OfType<OmniLight3D>().ToArray();
            var lit = lights.Where(light => light.Visible).ToArray();
            var night = lit.Length > 4 && lit.All(light => light.Position.Y > 5 && light.LightEnergy > 3) &&
                lit.Any(light => light.Position.DistanceTo(park) > 85);
            var positions = lights.Select(light => light.Position).ToArray();
            var nextView = park + 190 * Vector3.Right;
            stream.UpdateLighting(nextView, 1, 0, true);
            var fades = lit.Any(light => light.LightEnergy is > 0 and < 3);
            var stays = lit.All(light => light.Position == positions[Array.IndexOf(lights, light)]);
            for (var i = 0; i < 12; i++) stream.UpdateLighting(nextView, 1.1f + i * .1f, 0, true);
            Check(fades && stays && lights.Select((light, i) => light.Position != positions[i]).Any(moved => moved),
                "При смене фонарей старые источники плавно гаснут на исходной позиции");
            stream.UpdateLighting(park, 2.4f, 1, true);
            var day = lights.All(light => !light.Visible);
            stream.UpdateLighting(park, 2.5f, 0, true, mobile: true);
            var mobile = lights.Count(light => light.Visible) is > 0 and <= 8;
            stream.UpdateLighting(park, 3, 0, false);
            Check(night && day && mobile && lights.All(light => !light.Visible),
                "Фонари освещают ближний и дальний участок ночью, днём гаснут, на мобильном действует лимит");
            Check(water.IsReady(riverCell) && water.ErrorMessage == null,
                "Водный квартал считается готовым без твёрдых поверхностей");
            Check(transfer > 3 && yaw > .08f,
                $"Смещённый удар передаёт скорость и рыскание: {transfer:F2} м/с, {yaw:F2} рад/с");
            Check(airGap < .22f && Math.Abs(waiting.Position.Y - waiting.Spec.RideHeight) < .16f,
                $"Машина, пропускающая игрока, держится текущей дороги при цели выше · зазор {airGap:F2} м");
            target.QueueFree();
            waiting.QueueFree();
            player.ResetPose(new Vector3(6000, .9f, 0), 0);
            decoration = new CityDecoration();
            propBlock = new Node3D();
            AddChild(propBlock);
            props = [new StreetProp("pole-check", "pole", null, [6000, 0, -25], 0, 2, 0)];
            decoration.Populate(propBlock, props);
            poleBatches = propBlock.GetChildren().OfType<MultiMeshInstance3D>().ToArray();
            Check(propBlock.GetChildren().OfType<CityObstacle>().Single().GetNodeOrNull<Node3D>("Visual") == null &&
                poleBatches.Length == 3 && poleBatches.All(n => n.Multimesh.VisibleInstanceCount == 1),
                "Целый фонарь полностью виден через инстансы");
            signBlock = new Node3D();
            AddChild(signBlock);
            decoration.Populate(signBlock, [new StreetProp("crossing-check", "crossing-sign", null, [6000, 0, -13], 0, 0, 0)]);
            return;
        }
        if (tick == 330) Input.ActionPress("accelerate");
        if (tick < 570) return;
        Input.ActionRelease("accelerate");
        var debris = propBlock.GetChildren().OfType<RigidBody3D>().SingleOrDefault(node => node.Name == "StreetDebris");
        Check(debris?.GetNodeOrNull<Node3D>("Visual")?.GetChildren().OfType<MeshInstance3D>().Count() == 3 &&
            debris.GetChildren().OfType<CollisionShape3D>().Count() == 1,
            "Фонарь от удара стал подвижным обломком с тремя исходными деталями и коллизией");
        Check(poleBatches.Length == 3 && poleBatches.All(n => n.Multimesh.VisibleInstanceCount == 0),
            "После удара исчезает исходный инстанс фонаря");
        var reloaded = new Node3D();
        AddChild(reloaded);
        decoration.Populate(reloaded, props);
        Check(reloaded.GetChildCount() == 0, "Разбитый фонарь не появляется при повторной загрузке квартала");
        var sign = signBlock.GetChildren().OfType<RigidBody3D>().SingleOrDefault();
        Check(sign?.GetNodeOrNull<Node3D>("Visual")?.GetChildren().OfType<MeshInstance3D>().Count() == 1 &&
            sign.GetChildren().OfType<CollisionShape3D>().Count() == 1 &&
            signBlock.GetChildren().OfType<MultiMeshInstance3D>().Single().Multimesh.VisibleInstanceCount == 0,
            "Машина сбивает знак перехода, стойка и щит падают вместе");
        decoration.Populate(reloaded, [new StreetProp("crossing-check", "crossing-sign", null, [6000, 0, -13], 0, 0, 0)]);
        Check(reloaded.GetChildCount() == 0, "Сбитый знак не восстанавливается после подгрузки квартала");
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    private void Check(bool success, string message)
    {
        if (!success) failed++;
        GD.Print((success ? "PASS: " : "FAIL: ") + message);
    }
}
