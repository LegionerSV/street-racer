using System;
using System.Linq;
using Godot;

public partial class VehicleTuningCheck : Node3D
{
    public override async void _Ready()
    {
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            CheckTyreForces();
            CheckSteeringCurve();
            CheckLaneChange();
            CheckTrafficWeights();
            CheckSkidBuffer();
            await CheckLab();
            GD.Print("PASS: шины, следы заноса, эффекты пробуксовки, трафик, парабола руля, погода, покрытия, разгон и пресеты полигона");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.Message);
            GetTree().Quit(1);
        }
    }

    private async System.Threading.Tasks.Task CheckLab()
    {
        var drive = GD.Load<PackedScene>("res://Drive.tscn").Instantiate<Drive>();
        AddChild(drive);
        var lab = drive.GetNode<Node3D>("VehicleTuningLab");
        var car = lab.GetNode<PlayerCar>("Car");
        var camera = drive.GetNode<Camera3D>("Chase");
        var panel = (Control)lab.FindChild("TuningPanel", true, false);
        await WaitPhysics(4);
        await Capture("slalom");
        CheckLabCamera(car, camera, panel);
        var brakeLamps = (Node3D)car.FindChild("BrakeLights", true, false);
        Check(!brakeLamps.Visible, "Без торможения стоп-сигналы выключены");
        Input.ActionPress("brake");
        await WaitPhysics(3);
        Check(brakeLamps.Visible, "Нажатие тормоза включает стоп-сигналы");
        await Capture("rear-brake");
        VehicleTuningLab.ReleaseInputs();
        await WaitPhysics(3);
        Check(!brakeLamps.Visible, "После отпускания тормоза стоп-сигналы гаснут");
        Input.ActionPress("accelerate");
        Input.ActionPress("boost");
        await WaitPhysics(8);
        Check(car.Boosting, "Газ с нитро включает наддув на ходу");
        if (DisplayServer.GetName() != "headless")
        {
            var jet = car.GetNode<Node3D>("ExhaustOutlet/NitroJets");
            Check(jet.Visible && jet.GetParent<Node3D>().Position.Y < -.4f, "Пламя выходит из выхлопа под бампером");
        }
        await Capture("rear-nitro");
        VehicleTuningLab.ReleaseInputs();
        Check(car.Handling == CarHandling.Parabola, "Полигон запускается с пробной параболой на базе «вар1»");
        var street = new StreetGame();
        var player = street.CreatePlayerCar(null);
        var presets = (OptionButton)panel.FindChild("Presets", true, false);
        Check(presets.GetItemText(1) == "Текущая игра", "Полигон показывает пресет «Текущая игра»");
        Select(presets, 2);
        Select(presets, 1);
        Check(car.Handling == player.Handling && car.Handling == CarHandling.Parabola,
            "«Текущая игра» восстанавливает полный пресет машины игрока");
        player.Free();
        street.Free();
        var tabs = (TabContainer)lab.FindChild("TuningTabs", true, false);
        Check(tabs.CurrentTab == 0 && tabs.GetTabTitle(0) == "Кривая руля" && tabs.GetTabTitle(1) == "Помощники",
            "При старте открыта вкладка кривой");
        var exercise = (OptionButton)lab.FindChild("Exercise", true, false);
        var reset = (Button)lab.FindChild("Repeat", true, false);
        var slider = (HSlider)lab.FindChild("Handling2", true, false);
        var surface = (OptionButton)lab.FindChild("Surface", true, false);
        var weather = (OptionButton)lab.FindChild("Weather", true, false);
        var drop = (HSlider)lab.FindChild("Curve1", true, false);
        var surfaceAssist = (HSlider)lab.FindChild("Curve3", true, false);
        Select(exercise, 1);
        await WaitPhysics(4);
        drop.Value = 12;
        Check(car.Handling.Curve?.DropDegrees == 12 && !car.Freeze, "Кривая обновляется на ходу");
        tabs.CurrentTab = 1;
        slider.Value = 24;
        Check(car.Grounded && car.LinearVelocity.Length() > 22 && !car.Freeze && Mathf.IsEqualApprox(car.Handling.YawAssist, .24f),
            "Ползунок тут же меняет помощь на скорости без паузы");
        var ahead = car.Position.X;
        await WaitPhysics(15);
        Check(car.Position.X > ahead + 5, "Заезд продолжается после изменения ползунка");
        reset.EmitSignal(Button.SignalName.Pressed);
        await WaitPhysics(2);
        Check(car.Position.X < ahead && Mathf.IsEqualApprox(car.Handling.YawAssist, .24f),
            "Повтор возвращает машину на старт и сохраняет настройки");
        Check(car.Handling.Curve?.DropDegrees == 12, "Повтор сохраняет кривую");
        CheckLabCamera(car, camera, panel);
        tabs.CurrentTab = 0;
        Select(weather, 1);
        Select(surface, 1);
        await WaitPhysics(4);
        var wetDirt = car.Grip;
        Check(car.Wetness == 1 && car.OffRoad && Mathf.IsEqualApprox(wetDirt, .464f),
            "Дождь и грунт независимо уменьшают зацеп, в том числе вместе");
        await Capture("wet-dirt");
        Select(weather, 0);
        await WaitPhysics(4);
        Check(car.Wetness == 0 && car.OffRoad && Mathf.IsEqualApprox(car.Grip, .58f),
            "Выключение дождя сохраняет грунт");
        Select(surface, 0);
        Select(weather, 1);
        await WaitPhysics(4);
        Check(car.Wetness == 1 && !car.OffRoad && Mathf.IsEqualApprox(car.Grip, .80f),
            "Переключение на асфальт сохраняет дождь");
        var dryAngle = car.SteeringFor(1, 200 / 3.6f, 1, false).Angle;
        Check(Mathf.IsEqualApprox(car.SteeringFor(1, 200 / 3.6f, wetDirt, false).Angle, dryAngle),
            "При 0% угол передних колёс одинаков при любом зацепе");
        surfaceAssist.Value = 100;
        Check(car.SteeringFor(1, 200 / 3.6f, wetDirt, false).Angle < dryAngle,
            "При 100% на скользком покрытии возвращается поправка к углу");
        Select(weather, 0);
        Select(exercise, exercise.ItemCount - 1);
        await WaitPhysics(4);
        Input.ActionPress("accelerate");
        var maxSpeed = 0f;
        for (int i = 0; i < 3200 && maxSpeed < 200; i++)
        {
            await WaitPhysics(1);
            maxSpeed = Mathf.Max(maxSpeed, car.LinearVelocity.Length() * 3.6f);
        }
        VehicleTuningLab.ReleaseInputs();
        Check(maxSpeed >= 200 && car.Grounded && car.Position.X > 500 && car.Position.X < 2200,
            $"Прямая позволяет разогнаться с места до 200 км/ч с запасом на торможение ({maxSpeed:F1} км/ч, x={car.Position.X:F0} м)");
        GD.Print($"PASS: на прямой {maxSpeed:F1} км/ч, x={car.Position.X:F0} м");
        await Capture("runway-200");
        Input.ActionPress("brake");
        for (int i = 0; i < 900 && car.LinearVelocity.Length() > 2; i++) await WaitPhysics(1);
        VehicleTuningLab.ReleaseInputs();
        Check(car.LinearVelocity.Length() <= 2 && car.Position.X > 500 && car.Position.X < 2460,
            "После 200 км/ч можно затормозить на прямой до автоматического возврата");
        Select(exercise, 1);
        await WaitPhysics(4);

        await CheckSkids(false, false);
        await CheckSkids(true, false);
        await CheckSkids(false, true);
        await CheckSkids(false, false, grass: true);
        await CheckSlipEffect(false, false, TyreSurface.Dry, "tyre-smoke");
        await CheckSlipEffect(true, false, TyreSurface.Wet, "tyre-water");
        await CheckSlipEffect(false, true, TyreSurface.Dirt, "tyre-dirt");
        await CheckSlipEffect(true, true, TyreSurface.Dirt, "tyre-mud");
        Select(surface, 0);

        var dry = await BrakeInTurn(false, CarHandling.Var1);
        var wet = await BrakeInTurn(true, CarHandling.Var1);
        var original = await BrakeInTurn(false, CarHandling.Original);
        Check(dry.Speed + .5f < wet.Speed && float.IsFinite(dry.Slip) && float.IsFinite(wet.Slip),
            $"Под тормозом в дуге сухой асфальт замедляет сильнее ({dry.Speed:F1} и {wet.Speed:F1} м/с)");
        Check(dry.Speed > original.Speed + .3f,
            $"Общий предел сцепления ограничивает резкое торможение в дуге ({dry.Speed:F1} и {original.Speed:F1} м/с)");
        GD.Print($"PASS: дуга с торможением, сухо {dry.Speed:F1} м/с, мокро {wet.Speed:F1} м/с, до изменений {original.Speed:F1} м/с");

        Select(exercise, 3);
        await WaitPhysics(169);
        var suv = lab.GetNode<TrafficVehicle>("Traffic_trail-suv");
        var truck = lab.GetNode<TrafficVehicle>("Traffic_box-truck");
        var wheel = FrontWheel(suv);
        Check(truck.Mass == 4280 && suv.Mass == 1600 && Mathf.Abs(wheel.Basis.X.Z) > .023f,
            "На прямой трафик меняет полосу с поворотом передних колёс");
        await WaitPhysics(125);
        Check(suv.Position.Z < 73 && Mathf.Abs(wheel.Basis.X.Z) < .01f,
            "Трафик закончил перестроение и выпрямил передние колёса");
        var truckRoad = new Vector3(200, 0, 100);
        var loadedTruck = NativeFleet.Instance.ForModel("box-truck", Colors.Tan);
        lab.AddChild(loadedTruck);
        for (int i = 0; i < 100; i++)
        {
            loadedTruck.Follow(truckRoad, Vector3.Right, 0, true, truckRoad + Vector3.Back * 5, 1f / 60);
            await WaitPhysics(1);
        }
        Check(!loadedTruck.Freeze && Mathf.Abs(loadedTruck.Position.Y - loadedTruck.Spec.RideHeight) < .2f,
            "Динамическая опора Jolt удерживает тяжёлый грузовик на высоте его подвески");
        loadedTruck.QueueFree();

        var directory = ProjectSettings.GlobalizePath("res://../../work/godot-build");
        System.IO.Directory.CreateDirectory(directory);
        var file = System.IO.Path.Combine(directory, $"tuning-test-{Guid.NewGuid():N}.cfg");
        try
        {
            var otherWindow = new CarHandlingPresets(file);
            Check(otherWindow.Load() == (Error.Ok, 0), "Второе окно открывает пустой список до первого сохранения");
            var presetPanel = new VehicleTuningPanel { Car = car, PresetsPath = file };
            lab.AddChild(presetPanel);
            var status = (Label)presetPanel.FindChild("PresetStatus", true, false);
            var save = (Button)presetPanel.FindChild("SavePreset", true, false);
            var name = (LineEdit)presetPanel.FindChild("PresetName", true, false);
            Check(status.Text == "Сохранённых пресетов пока нет.", "Пустое хранилище объясняет состояние");
            save.EmitSignal(Button.SignalName.Pressed);
            Check(status.Text == "Введите имя пресета.", "Пустое имя не создаёт пресет");
            name.Text = "Мокрая дуга";
            car.Handling = CarHandling.Original with { YawAssist = .38f };
            save.EmitSignal(Button.SignalName.Pressed);
            Check(status.Text == "Сохранён пресет «Мокрая дуга».", "Сохранение именованного пресета");
            name.Text = "мокрая дуга";
            save.EmitSignal(Button.SignalName.Pressed);
            Check(status.Text == "Это имя уже занято. Введите другое.", "Повтор имени сохраняет исходный пресет");
            name.Text = "Сухой асфальт";
            car.Handling = CarHandling.Road;
            save.EmitSignal(Button.SignalName.Pressed);
            Check(status.Text == "Сохранён пресет «Сухой асфальт».", "Второй пресет дописывается в существующий файл");
            Check(otherWindow.Save("Мокрая дуга", CarHandling.Road) == Error.AlreadyExists,
                "Устаревший список другого окна не заменяет пресет с тем же именем");
            Check(otherWindow.Save("Ещё один заезд", CarHandling.Original) == Error.Ok,
                "Второе окно добавляет свой пресет в актуальный список");
            Check(otherWindow.Save("Настроенная кривая", CarHandling.Parabola) == Error.Ok,
                "Новый пресет сохраняет кривую и влияние покрытия рядом со старыми пресетами");
            var store = new CarHandlingPresets(file);
            Check(store.Load() == (Error.Ok, 0) && store.Items.Count == 4 &&
                Mathf.IsEqualApprox(store.Items[0].Handling.YawAssist, .38f) && store.Items[1].Handling == CarHandling.Road &&
                store.Items[2].Handling == CarHandling.Original && store.Items[3].Handling == CarHandling.Parabola,
                "Новая сессия восстанавливает старые и новые пресеты из обоих окон");
            Check(otherWindow.Save("Парабола 70", CarHandling.Original) == Error.Ok,
                "Ранее сохранённый пресет может совпадать по имени с новым встроенным");
            var legacyPanel = new VehicleTuningPanel { Car = car, PresetsPath = file };
            lab.AddChild(legacyPanel);
            var entries = (OptionButton)legacyPanel.FindChild("Presets", true, false);
            Check(entries.GetItemText(0) == "Парабола 70" && entries.GetItemText(entries.ItemCount - 1) == "Парабола 70 · свой",
                "Свой пресет различим рядом со встроенным");
            Select(entries, entries.ItemCount - 1);
            Check(car.Handling == CarHandling.Original, "Одноимённый свой пресет остаётся доступен");
            legacyPanel.QueueFree();
            using var invalid = new ConfigFile();
            Check(invalid.Load(file) == Error.Ok, "Файл доступен для проверки повреждённой строки");
            invalid.EraseSectionKey("preset_3", "curve_bend");
            Check(invalid.Save(file) == Error.Ok && store.Load() == (Error.Ok, 1) && store.Items.Count == 4 &&
                store.Save("Повтор", CarHandling.Parabola) == Error.FileCorrupt,
                "Неполная кривая не загружается и не перезаписывает пользовательские данные");
            presetPanel.QueueFree();
        }
        finally
        {
            if (FileAccess.FileExists(file)) DirAccess.RemoveAbsolute(file);
            if (FileAccess.FileExists(file + ".lock")) DirAccess.RemoveAbsolute(file + ".lock");
        }
        return;

        async System.Threading.Tasks.Task CheckSlipEffect(bool wet, bool dirt, TyreSurface expected, string image)
        {
            car.Handling = CarHandling.Road;
            Select(surface, dirt ? 1 : 0);
            Select(weather, wet ? 1 : 0);
            reset.EmitSignal(Button.SignalName.Pressed);
            await WaitPhysics(38);
            Check(car.Grounded && car.TyreSlips.All(slip => slip.Strength < .08f),
                "При свободном качении эффекта пробуксовки нет");
            Input.ActionPress("handbrake");
            await WaitPhysics(16);
            Check(car.TyreSlips.Count(slip => slip.Surface == expected && slip.Strength > .4f) >= 2,
                $"Заблокированные задние колёса создают эффект {image}");
            Check(car.TyreSlips.All(slip => slip.Skid == 0), "При прямом торможении следы заноса не появляются");
            await Capture(image);
            VehicleTuningLab.ReleaseInputs();
            await WaitPhysics(3);
            Check(car.TyreSlips.All(slip => slip.Strength < .08f), "После отпускания ручника новая пробуксовка исчезает");
        }

        async System.Threading.Tasks.Task CheckSkids(bool rain, bool dirt, bool grass = false)
        {
            Select(surface, dirt ? 1 : 0);
            Select(weather, rain ? 1 : 0);
            reset.EmitSignal(Button.SignalName.Pressed);
            await WaitPhysics(4);
            if (grass)
            {
                car.StartExercise(new Vector3(0, .88f, 35), -Mathf.Pi / 2, 25);
                await WaitPhysics(4);
            }
            Check(car.Grounded, "Перед проверкой заноса колёса на земле");
            var marks = new SkidMarks { Visible = false };
            AddChild(marks);
            car.LinearVelocity += car.GlobalBasis.X * 8;
            Input.ActionPress("handbrake");
            for (int i = 0; i < 17; i++)
            {
                await WaitPhysics(1);
                marks.Record(car.TyreSlips);
            }
            VehicleTuningLab.ReleaseInputs();
            if (!rain && !dirt && !grass)
            {
                Check(marks.Count > 10, "В заносе на сухом асфальте за колёсами остаётся непрерывный след");
                await Capture("dry-skids");
                marks.Age(12);
                Check(marks.Count == 0, "Следы старого заноса исчезают");
            }
            else Check(marks.Count == 0, "На мокром асфальте, грунте и траве следы резины не создаются");
            if (grass)
                Check(car.TyreSlips.Any(slip => slip.Surface == TyreSurface.Dirt && slip.Strength > .4f),
                    "На траве вместо дыма летит грунт");
            marks.QueueFree();
        }

        async System.Threading.Tasks.Task<(float Speed, float Slip)> BrakeInTurn(bool wet, CarHandling handling)
        {
            car.Handling = handling;
            Select(weather, wet ? 1 : 0);
            reset.EmitSignal(Button.SignalName.Pressed);
            await WaitPhysics(4);
            Input.ActionPress("right");
            Input.ActionPress("brake");
            await WaitPhysics(33);
            VehicleTuningLab.ReleaseInputs();
            return (car.LinearVelocity.Length(), car.Slip);
        }
    }

    private void CheckSkidBuffer()
    {
        var renderer = new SkidMarks { Visible = false };
        AddChild(renderer);
        var wheels = new TyreSlip[4];
        for (int step = 0; step <= 128; step++)
        {
            for (int i = 0; i < wheels.Length; i++)
                wheels[i] = new TyreSlip(new Vector3(i, 0, step * .45f), 1, TyreSurface.Dry, Vector3.Up, 1);
            renderer.Record(wheels);
            renderer.Age(1f / 60);
        }
        Check(renderer.Count == 511, "Заполненный пул полностью гасит самый старый участок перед заменой");
        renderer.QueueFree();
    }

    private static void CheckLabCamera(PlayerCar car, Camera3D camera, Control panel)
    {
        var forward = -car.GlobalBasis.Z;
        var lateral = forward.Cross(Vector3.Up).Normalized();
        var offset = (camera.GetCameraTransform().Origin - car.GlobalPosition).Dot(lateral);
        Check(Mathf.Abs(offset) < .03f, $"Камера следует прямо за машиной. Боковое смещение {offset:F2} м");
        var width = camera.GetViewport().GetVisibleRect().Size.X;
        if (width < 860) return;
        var projected = camera.UnprojectPosition(car.GlobalPosition);
        var center = panel.GetGlobalRect().Position.X / 2;
        Check(Mathf.Abs(projected.X - center) < 3,
            $"Машина по центру свободной части кадра. Фактически {projected.X:F1}, центр {center:F1}");
    }

    private static void CheckSteeringCurve()
    {
        var car = new PlayerCar { Mass = 1200, Handling = CarHandling.Var1 };
        var speed = 220 / 3.6f;
        var old = car.SteeringFor(1, speed, 1, false);
        var oldWet = car.SteeringFor(1, speed, .6f, false);
        var oldStart = car.SteeringFor(1, 70 / 3.6f, 1, false);
        car.Handling = CarHandling.Parabola;
        var trial = car.SteeringFor(1, speed, 1, false);
        Check(Mathf.IsEqualApprox(Mathf.RadToDeg(old.Angle - trial.Angle), 9.5f),
            "Поправка ровно на 9,5° уменьшает угол передних колёс на 220 км/ч");
        Check(trial.Angle > 0 && Mathf.IsEqualApprox(trial.Angle, -car.SteeringFor(-1, speed, 1, false).Angle),
            "Кривая симметрична влево и вправо");
        var curve = car.Handling.Curve!.Value;
        Check(Mathf.IsEqualApprox(oldStart.Angle, car.SteeringFor(1, 70 / 3.6f, 1, false).Angle) &&
            Mathf.IsEqualApprox(curve.Reduction(270 / 3.6f), curve.Reduction(speed)),
            "До начала поправка равна нулю, после 220 км/ч перестаёт расти");
        car.Handling = CarHandling.Var1 with { Curve = new SteeringCurve(70, 0, -.7f, 1) };
        Check(Mathf.IsEqualApprox(oldWet.Angle, car.SteeringFor(1, speed, .6f, false).Angle),
            "Нулевая поправка и 100% влияния воспроизводят старое поведение");
        car.Free();
    }

    private async System.Threading.Tasks.Task Capture(string name)
    {
        const string prefix = "--tuning-capture=";
        var option = Array.Find(OS.GetCmdlineUserArgs(), arg => arg.StartsWith(prefix, StringComparison.Ordinal));
        if (option == null || DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var path = System.IO.Path.Combine(option[prefix.Length..], $"tuning-{name}.png");
        using var image = GetViewport().GetTexture().GetImage();
        Check(image.SavePng(path) == Error.Ok, $"Сохранение кадра «{name}»");
    }

    private static Node3D FrontWheel(TrafficVehicle vehicle)
    {
        for (int i = 0; i < 4; i++)
            if (vehicle.FindChild($"Wheel{i}", true, false) is Node3D wheel && vehicle.ToLocal(wheel.GlobalPosition).Z < 0)
                return wheel;
        throw new InvalidOperationException("У трафика отсутствует переднее колесо");
    }

    private static void Select(OptionButton option, int index)
    {
        option.Select(index);
        option.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private async System.Threading.Tasks.Task WaitPhysics(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static void CheckTyreForces()
    {
        var limits = new Vector2(4000, 3000);
        Check(CarHandling.LimitTyre(new Vector2(1600, 900), limits).IsEqualApprox(new Vector2(1600, 900)),
            "Усилия в пределах сцепления сохраняются");
        Check(CarHandling.LimitTyre(new Vector2(-6000, 3375), limits).IsEqualApprox(new Vector2(-3200, 1800)),
            "Сильное торможение и поворот делят общий предел сцепления");
        Check(CarHandling.LimitTyre(new Vector2(0, -6000), limits).IsEqualApprox(new Vector2(0, -3000)),
            "У шины без продольного усилия доступен полный боковой зацеп");
        Check(CarHandling.LimitTyre(Vector2.One, Vector2.Zero) == Vector2.Zero, "Разгруженная шина не создаёт усилие");
        Check(CarHandling.Original.CombinedGrip == 0 && CarHandling.Road.CombinedGrip == .85f,
            "Исходную модель можно сравнить с новой");
    }

    private static void CheckLaneChange()
    {
        var change = new TrafficLaneChange(0);
        Check(new TrafficLaneChange(3.2f).Sample(-1).Offset == 3.2f, "На прямой исходная полоса сохраняется по обе стороны от машины");
        change.SetTarget(3.2f, 15);
        change.Advance(0);
        Check(change.Sample() == new TrafficLaneSample(0, 0, 0), "На месте перестроение не продвигается");
        var begin = change.Sample(5);
        var middle = change.Sample(16);
        var end = change.Sample(28);
        Check(begin.Offset > 0 && begin.Slope > 0 && begin.Curvature > 0 && middle.Offset > begin.Offset && end.Curvature < 0,
            "Кузов плавно доворачивает в соседнюю полосу и распрямляется");
        change.Advance(12);
        var partial = change.Sample();
        change.SetTarget(-3.2f, 15);
        Check(change.Sample() == partial, "Смена цели в незавершённом манёвре сохраняет точку, курс и кривизну");
        change.Advance(200);
        Check(change.Sample() == new TrafficLaneSample(-3.2f, 0, 0), "В соседней полосе колёса выпрямляются");

        float[][] straight = [[0, 0, 0], [0, 0, -50]];
        var path = new TravelPath(straight);
        var three = new RoadInfo("wide", "Три полосы", 10.2f, 3, false, [-3.4f, 0, 3.4f], 15, false, false, straight, -1, [])
            { LaneVariation = [[-3.4f, -1.7f], [0, -.2f], [3.4f, 1.7f]] };
        var two = new RoadInfo("narrow", "Две полосы", 6.8f, 2, false, [-1.7f, 1.7f], 15, false, false, straight, -1, []);
        var changing = new TrafficLaneChange(0);
        changing.SetTarget(3.4f, 15);
        changing.Advance(14);
        var before = changing.OnRoad(three, path, path.Length);
        changing = changing.CrossTaper(three, path, two, path, 0, 1, 15);
        changing.SetTarget(1.7f, 15);
        var after = changing.OnRoad(two, path, 0);
        Check(Mathf.IsEqualApprox(before.Offset, after.Offset) && Mathf.IsEqualApprox(before.Slope, after.Slope) &&
            Mathf.IsEqualApprox(before.Curvature, after.Curvature) && after.Offset < 1.4f,
            "На сужении незавершённое перестроение сохраняет положение, курс и кривизну");
        var widening = three with { LaneVariation = [[-1.7f, -3.4f], [-.2f, 0], [1.7f, 3.4f]] };
        var widened = changing.CrossTaper(two, path, widening, path, 0, 2, 15);
        widened.SetTarget(3.4f, 15);
        Check(Mathf.Abs(widened.OnRoad(widening, path, 0).Offset - after.Offset) < .02f,
            "При переходе на расширение разметки положение тоже сохраняется");
        var one = new RoadInfo("single", "Одна полоса", 3.4f, 1, false, [0], 15, false, false, straight, -1, []);
        var opening = two with { LaneVariation = [[0, -1.7f], [0, 1.7f]] };
        var openLane = new TrafficLaneChange(0).CrossTaper(one, path, opening, path, 0, 0, 15);
        for (int station = 0; station <= 30; station++)
        {
            var wheelPath = openLane.OnRoad(opening, path, station);
            Check(Mathf.Abs(wheelPath.Offset) < 1.7f && Mathf.Abs(wheelPath.Slope) < .25f,
                "Совпадающие центры полос на шве не уводят машину за пределы асфальта");
            openLane.Advance(1);
        }
        float[][] shortRoad = [[0, 0, 0], [0, 0, -2.5f], [0, 0, -5]];
        var shortPath = new TravelPath(shortRoad);
        var shortOpening = opening with { Points = shortRoad, LaneVariation = [[0, -.85f, -1.7f], [0, .85f, 1.7f]] };
        var shortLane = new TrafficLaneChange(0).CrossTaper(one, path, shortOpening, shortPath, 0, 0, 15);
        for (int station = 0; station <= 18; station++)
        {
            var sample = station < 5 ? shortLane.OnRoad(shortOpening, shortPath, station) : shortLane.OnRoad(two, path, station - 5);
            Check(Mathf.Abs(sample.Offset) < 3.4f, "На коротком расширении поправка тоже остаётся в пределах дороги");
            shortLane.Advance(1);
        }
    }

    private static void CheckTrafficWeights()
    {
        var sport = Spec("sport-coupe", "sport", 4.29f);
        var suv = Spec("trail-suv", "suv", 4.64f);
        var truck = Spec("box-truck", "truck", 6.45f);
        Check(sport.Mass == 1200 && suv.Mass > sport.Mass && truck.Mass > 3700,
            "Массы внедорожника и грузовика отличаются от купе");
        Check(truck.Inertia(2).Y > suv.Inertia(1.2f).Y, "Тяжёлый длинный кузов получает большую инерцию поворота");
        Check(TrafficVehicle.SupportForce(truck.Mass, 0, 0) > 36000,
            "Опора держит снаряжённый грузовик тяжелее прежнего предела");
    }

    private static VehicleSpec Spec(string id, string kind, float length) =>
        new(id, kind, length, 1.8f, 2, 2.7f, 1.5f, .34f, .8f, false, [1, 1]);

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
