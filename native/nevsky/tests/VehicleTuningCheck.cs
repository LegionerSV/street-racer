using System;
using Godot;

public partial class VehicleTuningCheck : Node3D
{
    public override async void _Ready()
    {
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            CheckTyreForces();
            CheckLaneChange();
            CheckTrafficWeights();
            await CheckLab();
            GD.Print("PASS: сцепление шин, перестроение, массы трафика, управление и пресеты полигона");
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
        Check(car.Handling == new CarHandling(.55f, .4f, .2f, .15f, .85f), "Текущая игра запускается с пресетом «вар1»");
        var exercise = (OptionButton)lab.FindChild("Exercise", true, false);
        var reset = (Button)lab.FindChild("Repeat", true, false);
        var slider = (HSlider)lab.FindChild("Handling2", true, false);
        var surface = (OptionButton)lab.FindChild("Surface", true, false);
        Select(exercise, 1);
        await WaitPhysics(4);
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

        var dry = await BrakeInTurn(false, CarHandling.Road);
        var wet = await BrakeInTurn(true, CarHandling.Road);
        var original = await BrakeInTurn(false, CarHandling.Original);
        Check(dry.Speed + 1 < wet.Speed && float.IsFinite(dry.Slip) && float.IsFinite(wet.Slip),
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
            var panel = new VehicleTuningPanel { Car = car, PresetsPath = file };
            lab.AddChild(panel);
            var status = (Label)panel.FindChild("PresetStatus", true, false);
            var save = (Button)panel.FindChild("SavePreset", true, false);
            var name = (LineEdit)panel.FindChild("PresetName", true, false);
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
            var store = new CarHandlingPresets(file);
            Check(store.Load() == (Error.Ok, 0) && store.Items.Count == 3 &&
                Mathf.IsEqualApprox(store.Items[0].Handling.YawAssist, .38f) && store.Items[1].Handling == CarHandling.Road &&
                store.Items[2].Handling == CarHandling.Original, "Новая сессия восстанавливает пресеты из обоих окон");
            panel.QueueFree();
        }
        finally
        {
            if (FileAccess.FileExists(file)) DirAccess.RemoveAbsolute(file);
            if (FileAccess.FileExists(file + ".lock")) DirAccess.RemoveAbsolute(file + ".lock");
        }
        return;

        async System.Threading.Tasks.Task<(float Speed, float Slip)> BrakeInTurn(bool wet, CarHandling handling)
        {
            car.Handling = handling;
            Select(surface, wet ? 1 : 0);
            reset.EmitSignal(Button.SignalName.Pressed);
            await WaitPhysics(4);
            Input.ActionPress("right");
            Input.ActionPress("brake");
            await WaitPhysics(33);
            VehicleTuningLab.ReleaseInputs();
            return (car.LinearVelocity.Length(), car.Slip);
        }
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
