using System;
using System.Threading.Tasks;
using Godot;

public partial class StreetVehicleCheck : Node3D
{
    public override async void _Ready()
    {
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            foreach (var action in new[] { "accelerate", "brake", "boost", "left", "right", "handbrake", "touch_boost" })
                if (!InputMap.HasAction(action)) InputMap.AddAction(action);
            CheckSettings();
            await CheckDriving();
            await CheckDryCityTurn();
            await CheckRoadContact();
            foreach (var child in GetChildren()) child.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print("PASS: помощники и шины машины игрока в городе");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private async Task CheckDryCityTurn()
    {
        var game = new StreetGame();
        var car = game.CreatePlayerCar(null);
        game.Free();
        car.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(car);
        var road = new Node3D { Name = "road", Position = new Vector3(360, 0, 0) };
        AddChild(road);
        var floor = new StaticBody3D { Position = new Vector3(0, -.5f, 0) };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(200, 1, 200) } });
        road.AddChild(floor);
        foreach (var kmh in new[] { 35, 55, 75 })
        {
            car.StartExercise(road.Position + Vector3.Up * .88f, 0, kmh / 3.6f);
            await Physics(10);
            Input.ActionPress("accelerate");
            Input.ActionPress("right");
            var peak = 0f;
            var drift = 0;
            try
            {
                for (var frame = 0; frame < 60; frame++)
                {
                    await Physics(1);
                    peak = Math.Max(peak, Math.Abs(car.Slip));
                    if (car.Rx7DriftIntent) drift++;
                }
            }
            finally { Input.ActionRelease("right"); Input.ActionRelease("accelerate"); }
            await Physics(65);
            GD.Print($"Сухой асфальт, {kmh} км/ч: угол до {Mathf.RadToDeg(peak):F1}°, " +
                $"ЕСП распознала занос на {drift} из 60 кадров, после выпрямления {Mathf.RadToDeg(Math.Abs(car.Slip)):F1}°");
        }
        car.QueueFree();
        road.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void CheckSettings()
    {
        using var settings = new ConfigFile();
        Check(StreetGame.ReadDrivingAids(settings) == (true, true), "Для старого профиля АБС включена и ЕСП в режиме «Авто»");
        settings.SetValue("settings", "abs", false);
        Check(StreetGame.ReadDrivingAids(settings) == (false, true), "АБС отключается независимо от ЕСП");
        settings.SetValue("settings", "esp", false);
        Check(StreetGame.ReadDrivingAids(settings) == (false, false), "Профиль читает оба выключенных помощника");
        settings.SetValue("settings", "abs", "bad");
        settings.SetValue("settings", "esp", 42);
        Check(StreetGame.ReadDrivingAids(settings) == (true, true), "Повреждённые значения получают настройки по умолчанию");

        var game = new StreetGame { PlayerDifferential = Rx7Differential.Welded };
        var welded = game.CreatePlayerCar(null);
        Check(welded.Handling == CarHandling.Parabola &&
            welded.Handling.Curve == new SteeringCurve(70, 9.5f, -.7f, 0),
            "Машина игрока получает полный пресет «Парабола 70»");
        Check(welded.RearDifferential == Rx7Differential.Welded && welded.Rx7CombinedTyres,
            "Код города позволяет поставить заварку на машину игрока");
        welded.Free();
        game.Free();
    }

    private async Task CheckDriving()
    {
        var game = new StreetGame();
        var car = game.CreatePlayerCar(null);
        game.Free();
        car.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(car);
        var floor = new StaticBody3D { Position = new Vector3(0, -.5f, 0) };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(90, 1, 200) } });
        AddChild(floor);
        var instruments = new StreetInstruments();
        AddChild(instruments);
        var engine = new DriveAudioState();
        const float step = 1f / 60;
        Check(car.Rx7 == null && car.Rx7CombinedTyres && car.RearDifferential == Rx7Differential.Torsen &&
            car.Rx7Abs && car.Rx7Esp == Rx7EspMode.Auto, "Городская машина использует новые шины, Торсен и помощники с игровой тягой");
        instruments.Step(car, engine, step);
        Check(instruments.Frame is { Speed: 0, Rpm: 920, Gear: 1, Abs: false, Esp: false },
            "Приборы показывают холостые обороты и погашенные лампы до старта");

        car.Wetness = 1;
        car.StartExercise(new Vector3(0, .88f, 80), 0, 0);
        await Physics(15);
        Input.ActionPress("accelerate");
        var controlled = false;
        try
        {
            for (var i = 0; i < 80; i++)
            {
                await Physics(1);
                instruments.Step(car, engine, step);
                if (!car.Rx7TractionLimited) continue;
                Check(instruments.Frame is { Esp: true, Abs: false }, "При ограничении тяги горит только ЕСП");
                controlled = true;
            }
        }
        finally { Input.ActionRelease("accelerate"); }
        Check(controlled && car.LinearVelocity.Dot(Vector3.Forward) > 3, "Мокрый старт в городе ограничивает букс и разгоняет машину");

        car.StartExercise(new Vector3(0, .88f, 80), 0, 22);
        await Physics(12);
        var speed = car.LinearVelocity.Length();
        engine.Step(new DriveAudioInput(speed, 1, true, 0, 1, false, false, 0), step);
        instruments.Step(car, engine, step);
        Check(instruments.Frame.Rpm == engine.Rpm && instruments.Frame.Gear == engine.Gear && engine.Gear == 2 &&
            instruments.Frame.Speed == Mathf.RoundToInt(new Vector2(car.LinearVelocity.X, car.LinearVelocity.Z).Length() * 3.6f),
            "Тахометр и передача используют данные звуковой модели, спидометр показывает скорость машины");
        Input.ActionPress("brake");
        var released = false;
        try
        {
            for (var i = 0; i < 42; i++)
            {
                await Physics(1);
                instruments.Step(car, engine, step);
                if (!car.Rx7AbsReleasing) continue;
                Check(instruments.Frame.Abs, "Лампа АБС загорается при сбросе давления");
                if (!released)
                {
                    var displayedSpeed = instruments.Frame.Speed;
                    instruments.Suspend(new DriveAudioState());
                    Check(instruments.Frame is { Rpm: 920, Gear: 1, Abs: false, Esp: false } &&
                        instruments.Frame.Speed == displayedSpeed,
                        "При ожидании дороги тахометр следует звуку, скорость сохраняется и лампы гаснут");
                    instruments.Step(car, engine, step);
                    Check(!instruments.Frame.Abs, "После снятия паузы лампа ждёт нового кадра физики");
                }
                released = true;
            }
        }
        finally { Input.ActionRelease("brake"); }
        Check(released && car.LinearVelocity.Dot(Vector3.Forward) < 22, "При торможении в городе АБС сбрасывает давление");
        car.Rx7Abs = false;
        car.Rx7Esp = Rx7EspMode.Off;
        instruments.Step(car, engine, step);
        Check(instruments.Frame is { Abs: false, Esp: false }, "Выключенные помощники сразу гасят лампы");

        car.StartExercise(new Vector3(0, .88f, 0), 0, 0);
        await Physics(15);
        Input.ActionPress("brake");
        try { await Physics(55); }
        finally { Input.ActionRelease("brake"); }
        Check(car.LinearVelocity.Dot(Vector3.Back) > 2, "С места городская машина по-прежнему включает задний ход");
        instruments.Step(car, engine, step);
        Check(instruments.Frame is { Speed: > 0, Gear: < 0 }, "При движении назад спидометр показывает модуль скорости и передачу R");
        instruments.Reset();
        Check(instruments.Frame is { Speed: 0, Rpm: 920, Gear: 1, Abs: false, Esp: false },
            "После восстановления приборы начинают с холостых оборотов без сигналов");
    }

    private async Task CheckRoadContact()
    {
        var game = new StreetGame();
        var car = game.CreatePlayerCar(null);
        game.Free();
        car.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(car);
        var surface = new SurfaceData(
            [new(95, 0, -8), new(105, 0, -8), new(95, 0, 8), new(105, 0, -8), new(105, 0, 8), new(95, 0, 8)], [],
            UV: [new(1.265f, 0), new(1.265f, 0), new(1.265f, 1), new(1.265f, 0), new(1.265f, 1), new(1.265f, 1)]);
        var flat = surface with { Vertices = Array.ConvertAll(surface.Vertices, point => point + Vector3.Right * 14), UV = null };
        AddRoad(flat);
        AddRoad(surface);

        car.StartExercise(new Vector3(114, .88f, 4), 0, 0);
        await Physics(80);
        var flatHeight = car.Position.Y;
        car.StartExercise(new Vector3(100, .88f, 4), 0, 0);
        await Physics(80);
        Check(car.Grounded && flatHeight - car.Position.Y > .006f, "Подвеска проседает на физических колеях");

        car.StartExercise(new Vector3(100, .88f, 4), 0, 1.6f);
        await Physics(12);
        foreach (var tyre in car.TyreSlips)
            Check(tyre.Position.X > 95 && Mathf.IsZeroApprox(tyre.Position.Y) && tyre.Surface == TyreSurface.Dry,
                "Следы шин в колее проецируются на видимый асфальт");

        car.RainIntensity = 1;
        await Physics(12);
        for (var i = 0; i < car.TyreSlips.Length; i++)
        {
            var tyre = car.TyreSlips[i];
            var spray = car.WaterSpray[i];
            Check(tyre.Surface == TyreSurface.Wet && spray.Puddle && spray.Depth >= .008f &&
                Mathf.IsEqualApprox(spray.Position.Y, tyre.Position.Y + .02f),
                "Колея удерживает воду, брызги идут от её видимой поверхности");
        }
        GD.Print("PASS: сухой и мокрый проезд через колеи");
    }

    private void AddRoad(SurfaceData surface)
    {
        var road = new Node3D { Name = "road" };
        var tile = new Node3D();
        tile.AddChild(road);
        StaticBody3D body = surface.UV == null ? new StaticBody3D() : new RoadSurfaceCollider { Mesh = new RoadSurfaceMesh(surface) };
        using var shape = new ConcavePolygonShape3D { BackfaceCollision = true };
        shape.SetFaces(surface.Vertices);
        body.AddChild(new CollisionShape3D { Shape = shape });
        road.AddChild(body);
        AddChild(tile);
    }

    private async Task Physics(int frames)
    {
        for (var i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
