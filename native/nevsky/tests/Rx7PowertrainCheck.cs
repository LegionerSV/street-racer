using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class Rx7PowertrainCheck : Node3D
{
    private const float Step = 1f / 60;

    public override async void _Ready()
    {
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            CheckEngine();
            CheckCombinedTyre();
            CheckDifferentials();
            CheckDriverAids();
            CheckTractionControl();
            CheckDirtShifts();
            if (OS.GetCmdlineUserArgs().Contains("--rx7-slip-effects-check"))
            {
                await CheckSlipEffects();
                GD.Print("PASS: дым и следы шин RX-7 на полигоне");
            }
            else
            {
                await DriveRunway();
                GD.Print("PASS: характеристики RX-7, выбор ведущей оси, переключения и звук на полигоне");
            }
            foreach (var child in GetChildren()) child.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void CheckDifferentials()
    {
        const float radius = .316f, speed = 12, torque = 1000;
        var spin = speed / radius;
        var loaded = new Rx7TyreModel.Contact(new Vector2(speed, 0), 4200, 1, false);
        var light = new Rx7TyreModel.Contact(new Vector2(speed, 0), 600, 1, false);
        var fasterRoad = loaded with { RoadSpeed = new Vector2(14, 0) };

        var turn = Rx7TyreModel.StepAxle(Rx7Differential.Welded, new Vector2(spin, spin), radius,
            0, 0, fasterRoad, loaded, false, Step);
        var air = Rx7TyreModel.StepAxle(Rx7Differential.Welded, new Vector2(spin, 0), radius,
            torque, 0, default, loaded, false, Step);
        var airborne = Rx7TyreModel.StepAxle(Rx7Differential.Welded, new Vector2(spin, spin), radius,
            torque, 0, default, default, false, Step);
        var braking = Rx7TyreModel.StepAxle(Rx7Differential.Welded, new Vector2(spin, spin), radius,
            0, 0, loaded, light, true, Step);
        Check(turn.LeftSpeed == turn.RightSpeed && turn.LeftForce.X < 0 && turn.RightForce.X > 0,
            "Заварка связывает скорости, а силы на колёсах зависят от траектории каждого колеса");
        Check(air.LeftSpeed == air.RightSpeed && air.LeftForce == Vector2.Zero && air.RightForce.X < 0,
            "При вывешивании одного колеса заварка сохраняет связь с опорным колесом");
        Near(airborne.LeftSpeed, spin + torque * Step / (2 * Rx7TyreModel.WheelInertia), .001f,
            "Оба вывешенных колеса разгоняются с инерцией всей оси");
        Check(braking.LeftSpeed == 0 && braking.RightSpeed == 0 && braking.LeftForce.X < 0 && braking.RightForce.X < 0,
            "Ручник блокирует заваренную ось целиком");

        var bias = Rx7TyreModel.StepAxle(Rx7Differential.Torsen, new Vector2(spin, spin), radius,
            torque, 0, light, loaded, false, Step);
        var swapped = Rx7TyreModel.StepAxle(Rx7Differential.Torsen, new Vector2(spin, spin), radius,
            torque, 0, loaded, light, false, Step);
        var coast = Rx7TyreModel.StepAxle(Rx7Differential.Torsen, new Vector2(14 / radius, spin), radius,
            0, 0, fasterRoad, loaded, false, Step);
        var reverse = Rx7TyreModel.StepAxle(Rx7Differential.Torsen, new Vector2(-spin, -spin), radius,
            -torque, 0, light with { RoadSpeed = -light.RoadSpeed }, loaded with { RoadSpeed = -loaded.RoadSpeed }, false, Step);
        var even = Rx7TyreModel.StepAxle(Rx7Differential.Torsen, new Vector2(spin, spin), radius,
            torque, 0, loaded, loaded, false, Step);
        var left = Rx7TyreModel.WheelInertia * (bias.LeftSpeed - spin) / Step + bias.LeftForce.X * radius;
        var right = Rx7TyreModel.WheelInertia * (bias.RightSpeed - spin) / Step + bias.RightForce.X * radius;
        Near(left + right, torque, 5, "Torsen сохраняет суммарный момент");
        Check(right > left && right <= left * 2 + 5 && bias.LeftSpeed > bias.RightSpeed,
            "При пробуксовке Torsen отдаёт больше момента нагруженному колесу в пределах 2:1");
        Near(swapped.LeftSpeed, bias.RightSpeed, .001f, "Симметрия распределения при смене поворота");
        Near(reverse.LeftSpeed, -bias.LeftSpeed, .001f, "Torsen перераспределяет момент и при движении назад");
        Check(even.LeftSpeed == even.RightSpeed && even.LeftForce == even.RightForce,
            "При одинаковой нагрузке Torsen сохраняет симметрию");
        Check(coast.LeftSpeed > coast.RightSpeed && coast.LeftForce.Length() < 5 && coast.RightForce.Length() < 5,
            "Без тяги Torsen позволяет колёсам свободно проходить разные дуги");

        var open = Rx7TyreModel.StepAxle(Rx7Differential.Open, new Vector2(spin, spin), radius,
            torque, 0, default, loaded, false, Step);
        var openMirror = Rx7TyreModel.StepAxle(Rx7Differential.Open, new Vector2(spin, spin), radius,
            torque, 0, loaded, default, false, Step);
        Check(open.LeftSpeed > open.RightSpeed && open.LeftForce == Vector2.Zero &&
            Mathf.IsEqualApprox(open.LeftSpeed, openMirror.RightSpeed), "Открытый дифференциал учитывает вывешенное колесо симметрично");
        Near(Rx7TyreModel.CarrierSpeed(open.LeftSpeed, open.RightSpeed), (open.LeftSpeed + open.RightSpeed) * .5f,
            .001f, "Скорость корпуса открытого дифференциала учитывает обе полуоси");
    }

    private static void CheckDriverAids()
    {
        var aids = new Rx7DriverAids();
        var straight = new Rx7DriftInput(12, 0, 0, 0, 0, 0, false, true, true, 0, 0, 0, false);
        var turn = straight with { Steering = .8f, Throttle = 1, DesiredYaw = -.6f };
        var slide = turn with { Beta = -.26f, Yaw = -.61f, RearSpin = .28f, RearLateral = .31f, FrontLateral = .10f };

        aids.StepIntent(turn with { Speed = 2.8f }, Step);
        aids.StepIntent(turn with { Speed = 3.8f, Beta = .02f, Yaw = -.18f }, Step);
        AdvanceIntent(aids, turn with { Speed = 3.8f, Beta = .20f, Yaw = -.60f }, 12);
        Check(!aids.EntryCandidate && aids.EspAuthority(Rx7EspMode.Auto) == 1,
            "Медленный обычный поворот держит помощь даже с педалью в пол");
        aids.StepIntent(turn, Step);
        Check(!aids.EntryCandidate, "Разгон с уже зажатым газом и рулём не считается новым входом");
        aids.StepIntent(straight, Step);
        aids.StepIntent(turn, Step);
        AdvanceIntent(aids, turn with { Yaw = -.61f, RearSpin = .68f }, 7);
        Check(aids.EntryCandidate && !aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) >= .75f,
            "Пробуксовка без бокового срыва задней оси оставляет основную помощь ЕСП");
        AdvanceIntent(aids, slide, 12);
        Check(aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) == 0 &&
            aids.EspAuthority(Rx7EspMode.On) == 1 && aids.EspAuthority(Rx7EspMode.Off) == 0,
            "Сильный газ с поворотом и срывом задней оси подтверждает намеренный занос только для автоматической ЕСП");
        aids.Reset();

        AdvanceIntent(aids, slide with { RearDrive = false }, 25);
        AdvanceIntent(aids, straight with { Throttle = 1, RearSpin = .60f }, 25);
        Check(!aids.IntentionalDrift && !aids.EntryCandidate && aids.EspAuthority(Rx7EspMode.Auto) == 1,
            "На переднем приводе и при прямолинейной пробуксовке автоматическая ЕСП сохраняет полную помощь");
        aids.StepIntent(turn, Step);
        AdvanceIntent(aids, slide with { FrontLateral = .40f }, 20);
        AdvanceIntent(aids, slide with { Reliable = false }, 75);
        Check(!aids.IntentionalDrift && !aids.EntryCandidate && aids.EspAuthority(Rx7EspMode.Auto) == 1,
            "Срыв передней оси и пропавшие данные контакта не подтверждают вход с газа");

        var slowTurn = turn with { Speed = 3.8f, Steering = -.40f, DesiredYaw = .45f };
        aids.StepIntent(slowTurn with { Handbrake = true }, Step);
        AdvanceIntent(aids, slowTurn with { RearSpin = .22f }, 90);
        Check(!aids.IntentionalDrift && !aids.EntryCandidate, "Ручник без вызванного рыскания не подтверждает занос");
        aids.StepIntent(slowTurn with { Handbrake = true, Yaw = .25f }, Step);
        var slowSlide = slowTurn with { Beta = .28f, Yaw = .50f, RearSpin = .24f, RearLateral = .31f };
        AdvanceIntent(aids, slowSlide, 12);
        Check(aids.IntentionalDrift, "Медленный вход с ручника распознаётся и в другом направлении");

        AdvanceIntent(aids, straight, 16);
        AdvanceIntent(aids, slide with { Throttle = 0 }, 14);
        AdvanceIntent(aids, straight, 21);
        Check(aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) == 0,
            "Короткий сброс газа и разрыв сцепления во время перекладки откладывают возврат ЕСП");
        AdvanceIntent(aids, straight, 17);
        Check(!aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) is > 0 and < 1,
            "При непрерывном сцеплении ЕСП возвращается постепенно");
        AdvanceIntent(aids, straight, 24);
        Check(aids.EspAuthority(Rx7EspMode.Auto) == 1, "После выхода ЕСП восстанавливает полную помощь");
        aids.StepIntent(turn, Step);
        AdvanceIntent(aids, slide, 10);
        AdvanceIntent(aids, straight with { RearSpin = .50f }, 42);
        Check(aids.IntentionalDrift, "Короткое выравнивание при буксе на перекладке сохраняет намерение");
        AdvanceIntent(aids, straight with { RearSpin = .50f }, 38);
        Check(!aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) == 1,
            "Продолжительный прямой букс после дрифта снова обрабатывается ЕСП");
        aids.StepIntent(turn, Step);
        AdvanceIntent(aids, slide, 10);
        AdvanceIntent(aids, slide with { Reliable = false }, 22);
        Check(aids.IntentionalDrift, "Короткая потеря контакта в заносе не возвращает помощь мгновенно");
        AdvanceIntent(aids, slide with { Reliable = false }, 60);
        Check(!aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) == 1,
            "При длительной потере данных помощь возвращается в готовность");
        aids.StepIntent(straight, Step);
        aids.StepIntent(turn, Step);
        AdvanceIntent(aids, slide, 10);
        aids.StepIntent(slide with { Collision = true }, Step);
        Check(!aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) == 1, "Удар сбрасывает намеренный занос");
        aids.Reset();
        Check(!aids.IntentionalDrift && aids.EspAuthority(Rx7EspMode.Auto) == 1, "Повтор упражнения сбрасывает намерение");

        var understeer = Rx7DriverAids.Stability(15, -.6f, -.15f, 0, 1, new Rx7AxleSlip(.24f, .09f));
        var oversteer = Rx7DriverAids.Stability(15, -.2f, -.95f, -.3f, 1);
        Check(understeer.Brake > 0 && !understeer.Front && understeer.Right &&
            oversteer.Brake > 0 && oversteer.Front && !oversteer.Right && oversteer.TorqueScale < 1,
            "ЕСП выбирает внутреннее заднее или внешнее переднее колесо по ошибке рыскания");
        const float arcSpeed = 105 / 3.6f;
        var frontSliding = new Rx7AxleSlip(.28f, .10f);
        var fastUndersteer = Rx7DriverAids.Stability(arcSpeed, -.95f, -.28f, -.09f, 1, frontSliding);
        Check(fastUndersteer.Brake > 0 && !fastUndersteer.Front && fastUndersteer.Right && fastUndersteer.TorqueScale < 1,
            "На скоростной дуге ЕСП помогает при недовороте передней оси");
        var mirrored = Rx7DriverAids.Stability(arcSpeed, .95f, .28f, .09f, 1, frontSliding);
        Check(mirrored == (fastUndersteer with { Right = false }), "При сносе влево ЕСП выбирает левое заднее колесо");
        var slight = Rx7DriverAids.Stability(arcSpeed, -.95f, -.28f, -.09f, 1, new Rx7AxleSlip(.19f, .10f));
        Check(slight.Brake > 0 && slight.Brake < fastUndersteer.Brake && slight.TorqueScale > fastUndersteer.TorqueScale,
            "При начале сноса помощь растёт постепенно");
        Check(Rx7DriverAids.Stability(arcSpeed, -.95f, -.28f, -.09f, 1, new Rx7AxleSlip(.12f, .10f)) == Rx7Stability.Idle &&
            Rx7DriverAids.Stability(arcSpeed, -.35f, -.28f, -.09f, 1, frontSliding) == Rx7Stability.Idle &&
            Rx7DriverAids.Stability(arcSpeed, 0, -.10f, -.09f, 1, frontSliding) == Rx7Stability.Idle,
            "ЕСП не подтормаживает при обычном повороте, достаточном рыскании или нейтральном руле");
        Check(Rx7DriverAids.Stability(arcSpeed, -.95f, -.28f, -.09f, 1) == Rx7Stability.Idle &&
            Rx7DriverAids.Stability(arcSpeed, -.95f, -.28f, -.09f, 1, new Rx7AxleSlip(.28f, .30f)) == Rx7Stability.Idle,
            "Неизвестный контакт и срыв обеих осей не подтверждают снос передней оси");
        var release = Rx7DriverAids.AbsPressure(1, .6f, true, Step);
        Check(release < 1 && Rx7DriverAids.AbsPressure(release, .03f, true, Step) > release &&
            Rx7DriverAids.AbsPressure(release, .6f, false, Step) == 1, "АБС сбрасывает и восстанавливает давление по скольжению отдельного колеса");

        var engine = new Rx7Powertrain(Rx7DriveAxle.Rear);
        var follow = new Rx7ShiftInput(true, true, false, .6f);
        for (var i = 0; i < 40; i++) engine.Step(60, 36, 1, 2, false, false, Step, follow);
        Check(engine.Frame.Gear == 1, "Мокрый старт ниже порога удерживает первую передачу");
        for (var i = 0; i < 30; i++) engine.Step(59, 48, 1, 2, false, false, Step, follow with { HoldGear = true });
        Check(engine.Frame.Gear == 1, "Подтверждённый дрифт не даёт повысить передачу по буксу");
        for (var i = 0; i < 25; i++) engine.Step(59, 48, 1, 2, false, false, Step, follow with { AxleGripTorque = 500 });
        Check(engine.Frame.Gear == 1, "Раннее повышение пропускается, если следующая передача опять сорвёт сцепление");
        for (var i = 0; i < 32 && engine.Frame.Gear == 1; i++) engine.Step(59, 48, 1, 2, false, false, Step, follow);
        Check(engine.Frame.Gear == 2 && engine.EarlyShifts == 1, "Устойчивый букс повышает передачу один раз");
        for (var i = 0; i < 30; i++) engine.Step(45, 37, 1, 2, false, false, Step, follow);
        Check(engine.Frame.Gear == 2, "Сразу после раннего повышения коробка не проваливается обратно");
        for (var i = 0; i < 100; i++) engine.Step(105, 72, 1, 2, false, false, Step, follow);
        Check(engine.Frame.Gear == 2 && engine.EarlyShifts == 1, "Одного эпизода пробуксовки хватает только на одно раннее повышение");
        for (var i = 0; i < 35; i++) engine.Step(72, 72, 1, 2, false, false, Step, follow with { GripRecovered = true });
        for (var i = 0; i < 32; i++) engine.Step(105, 72, 1, 2, false, false, Step, follow);
        Check(engine.Frame.Gear == 3 && engine.EarlyShifts == 2, "Устойчивое восстановление зацепа разрешает следующий эпизод");
    }

    private static void AdvanceIntent(Rx7DriverAids aids, Rx7DriftInput input, int frames)
    {
        for (var i = 0; i < frames; i++) aids.StepIntent(input, Step);
    }

    private static void CheckDirtShifts()
    {
        var engine = new Rx7Powertrain(Rx7DriveAxle.Rear);
        var dirt = new Rx7ShiftInput(true, true, false, .6f, AxleGripTorque: 1550,
            LooseSurface: true, RoadResistanceTorque: 1020);
        engine.Reset(57);
        Check(engine.Frame.Gear == 2, "Контрольный старт на грунте на второй передаче");
        for (var i = 0; i < 30; i++) engine.Step(107, 57, 1, 2, false, false, Step, dirt);
        Check(engine.Frame.Gear == 3 && engine.EarlyShifts == 1, "Третья снимает букс на грунте, если тяги хватает при текущей скорости");
        for (var i = 0; i < 90; i++) engine.Step(62, 57, 1, 2, false, false, Step, dirt);
        Check(engine.Frame.Gear == 3, "После выдержки третья не понижается обратно, пока на грунте есть запас тяги");
        for (var i = 0; i < 30; i++) engine.Step(62, 57, 1, 2, false, false, Step, dirt with { RoadResistanceTorque = 1520 });
        Check(engine.Frame.Gear == 2, "Под нагрузкой коробка возвращает понижение на грунте");

        engine.Reset(57);
        for (var i = 0; i < 30; i++) engine.Step(107, 57, 1, 2, false, false, Step, dirt with { LooseSurface = false });
        Check(engine.Frame.Gear == 2, "Порог раннего повышения на асфальте сохраняется");

        var front = new Rx7Powertrain(Rx7DriveAxle.Front);
        for (var i = 0; i < 30; i++)
            front.Step(59, 54.2f, 1, 2, false, false, Step, dirt with { AxleGripTorque = 1350 });
        Check(front.Frame.Gear == 1, "Повышение до передачи с избыточной тягой отклоняется и на грунте");
    }

    private static void CheckTractionControl()
    {
        var aids = new Rx7DriverAids();
        const float gripTorque = 1400;
        var rolling = aids.TractionTorque(Rx7EspMode.Auto, true, 12, .07f, .84f, gripTorque, Step);
        var spinning = aids.TractionTorque(Rx7EspMode.Auto, true, 12, .38f, 7.35f, gripTorque, Step);
        Check(float.IsPositiveInfinity(rolling) && spinning is > 0 and < gripTorque,
            "Антипробуксовка ограничивает тягу по ведущим колёсам только после срыва сцепления");

        var returning = spinning;
        for (var i = 0; i < 80; i++) returning = aids.TractionTorque(Rx7EspMode.Auto, true, 12, .03f, .36f, gripTorque, Step);
        Check(float.IsPositiveInfinity(returning), "После восстановления сцепления ограничение снимается");
        aids.TractionTorque(Rx7EspMode.Auto, true, 12, .45f, 9.82f, gripTorque, Step);
        Check(float.IsPositiveInfinity(aids.TractionTorque(Rx7EspMode.Off, true, 12, .45f, 9.82f, gripTorque, Step)) &&
            float.IsPositiveInfinity(aids.TractionTorque(Rx7EspMode.Auto, false, 12, .45f, 9.82f, gripTorque, Step)),
            "Выключенная ЕСП и отсутствие валидной тяги сбрасывают антипробуксовку");

        var gentleLaunch = aids.TractionTorque(Rx7EspMode.Auto, true, .35f, .31f, .94f, gripTorque, Step);
        var beginning = aids.TractionTorque(Rx7EspMode.Auto, true, .45f, .49f, 1.48f, gripTorque, Step);
        var runaway = aids.TractionTorque(Rx7EspMode.Auto, true, .55f, .88f, 4.2f, gripTorque, Step);
        Check(float.IsPositiveInfinity(gentleLaunch) && beginning > gripTorque && runaway < gripTorque,
            "Старт допускает небольшой букс, снижает тягу плавно и сразу пресекает раскрутку колёс");

        aids.Reset();
        aids.TractionTorque(Rx7EspMode.Auto, true, .05f, 0, 0, gripTorque, Step, dryLaunchRequested: true);
        var briefSpin = aids.TractionTorque(Rx7EspMode.Auto, true, .35f, .52f, 1.55f, gripTorque, Step, dryLaunchRequested: true);
        for (var i = 0; i < 30; i++)
            aids.TractionTorque(Rx7EspMode.Auto, true, .35f, 0, 0, gripTorque, Step, dryLaunchRequested: true);
        var heldGas = aids.TractionTorque(Rx7EspMode.Auto, true, .35f, .52f, 1.55f, gripTorque, Step, dryLaunchRequested: true);
        Check(float.IsPositiveInfinity(briefSpin) && float.IsFinite(heldGas),
            "Старт с полным газом допускает букс один раз и возвращает обычную помощь при удержании педали");

        var entry = new Rx7DriftInput(12, -.04f, -.55f, -.6f, .55f, 1, true, true, true, 0, 0, 0, false);
        aids.StepIntent(entry, Step);
        var slide = entry with { Handbrake = false, Beta = -.31f, Steering = -.2f, RearSpin = .28f, RearLateral = .37f };
        AdvanceIntent(aids, slide with { Throttle = 0 }, 12);
        Check(aids.IntentionalDrift && float.IsPositiveInfinity(aids.TractionTorque(Rx7EspMode.Auto, true, 12, .45f, 9.82f, gripTorque, Step)) &&
            float.IsFinite(aids.TractionTorque(Rx7EspMode.On, true, 12, .45f, 9.82f, gripTorque, Step)),
            "Авто отключает антипробуксовку в подтверждённом дрифте, принудительно включённая ЕСП продолжает её применять");

        var engine = new Rx7Powertrain(Rx7DriveAxle.Front);
        engine.Step(30, 30, 1, 2, false, false, Step, tractionTorque: 950);
        Check(engine.TractionLimited && engine.WheelTorque(true) <= 475 && engine.WheelTorque(false) == 0,
            "Ограничение применяется к моменту всей ведущей оси, передача сохраняется");
    }

    private static void CheckCombinedTyre()
    {
        const float speed = 20, load = 3000, radius = .316f;
        var straight = new Vector2(speed, 0);
        var turning = new Vector2(speed, 3);
        var rolling = Rx7TyreModel.Force(speed, straight, load, 1, front: false);
        var airborne = Rx7TyreModel.Force(36, turning, 0, 1, front: false);
        var lowSlip = Rx7TyreModel.Force(20.3f, straight, load, 1, front: false);
        var atPeak = Rx7TyreModel.Force(speed / .88f, straight, load, 1, front: false);
        var wheelspin = Rx7TyreModel.Force(40, straight, load, 1, front: false);
        var freeCorner = Rx7TyreModel.Force(speed, turning, load, 1, front: false);
        var poweredCorner = Rx7TyreModel.Force(40, turning, load, 1, front: false);
        var wetCorner = Rx7TyreModel.Force(40, turning, load, .6f, front: false);
        var reverseCorner = Rx7TyreModel.Force(-40, -turning, load, 1, front: false);

        Check(rolling == Vector2.Zero && airborne == Vector2.Zero, "Свободное качение и колесо без нагрузки не создают силы");
        Check(lowSlip.X > 0 && atPeak.X > lowSlip.X && wheelspin.X < atPeak.X, "Тяга растёт до пика и падает при глубокой пробуксовке");
        Check(poweredCorner.X > 0 && poweredCorner.Y < 0 && Mathf.Abs(poweredCorner.Y) < Mathf.Abs(freeCorner.Y),
            "Тяга и боковой увод расходуют сцепление одного колеса");
        Check((poweredCorner / new Vector2(load * 1.25f, load * 1.4f)).Length() <= 1,
            "Общая сила остаётся внутри предела контакта");
        Check(wetCorner.IsEqualApprox(poweredCorner * .6f) && reverseCorner.IsEqualApprox(-poweredCorner),
            "Покрытие масштабирует обе силы, задний ход меняет их знак");
        Check(Rx7TyreModel.Force(24, turning, load * .5f, 1, front: false)
            .IsEqualApprox(Rx7TyreModel.Force(24, turning, load, 1, front: false) * .5f), "Сила зависит от нагрузки каждого колеса");

        var launch = Rx7TyreModel.Step(0, radius, 1700, 0, Vector2.Zero, load, 1, front: false, locked: false, Step);
        var stopped = Rx7TyreModel.Step(.8f, radius, 0, 1800, Vector2.Zero, load, 1, front: false, locked: false, Step);
        var handbrake = Rx7TyreModel.Step(speed / radius, radius, 0, 0, turning, load, 1, front: false, locked: true, Step);
        var afterRelease = Rx7TyreModel.Step(handbrake.AngularSpeed, radius, 0, 0, turning, load, 1, front: false, locked: false, Step);
        Check(launch.AngularSpeed > 0 && launch.Force.X > 0, "Пуск с места: колесо одновременно набирает обороты и передаёт тягу");
        Check(stopped.AngularSpeed == 0 && stopped.Force == Vector2.Zero, "Рабочий тормоз удерживает колесо без обратного вращения");
        Check(handbrake.AngularSpeed == 0 && handbrake.Force.X < 0 && handbrake.Force.Y < 0 &&
            afterRelease.AngularSpeed > 0 && afterRelease.Force.X < 0,
            "Ручник блокирует колесо, после отпускания вращение восстанавливается от контакта");

        var lateralSlide = new Vector2(speed, 9);
        var frontEffects = Rx7TyreModel.DrySlipEffects(speed, lateralSlide,
            Rx7TyreModel.Force(speed, lateralSlide, load, 1, front: true));
        Check(frontEffects.Smoke > .4f && frontEffects.Skid > .4f,
            "При настоящем боковом скольжении передняя шина тоже дымит и рисует след");
        Check(Rx7TyreModel.DrySlipEffects(speed, lateralSlide, Vector2.Zero) == (0, 0),
            "Без силы контакта скольжение не оставляет дым или след");
    }

    private static void CheckEngine()
    {
        Near(Rx7Powertrain.TorqueAt(5000), 294.2f, .2f, "Паспортный момент");
        var power = Rx7Powertrain.TorqueAt(6500) * 6500 * Mathf.Tau / 60;
        Near(power, 255 * 735.499f, 450, "Паспортная мощность");
        Near(Rx7Powertrain.TorqueAt(5250), (Rx7Powertrain.TorqueAt(5000) + Rx7Powertrain.TorqueAt(5500)) / 2,
            .05f, "Интерполяция кривой");

        foreach (var axle in new[] { Rx7DriveAxle.Rear, Rx7DriveAxle.Front })
        {
            var engine = new Rx7Powertrain(axle);
            var front = axle == Rx7DriveAxle.Front;
            engine.Step(0, 0, 0, 2, false, false, Step);
            Check(engine.Frame is { Gear: 1, Rpm: Rx7Powertrain.IdleRpm, Load: 0 }, "Холостой ход после старта");
            for (var i = 0; i < 30; i++) engine.Step(0, 0, .5f, 1, false, false, Step);
            var partial = engine.WheelTorque(front);
            Check(partial > 0 && engine.WheelTorque(!front) == 0, "Половина газа и один контакт ведущей оси");
            for (var i = 0; i < 30; i++) engine.Step(0, 0, 1, 2, false, false, Step);
            Check(engine.WheelTorque(front) > partial && engine.Frame.Rpm > 2000, "Полный газ увеличивает момент со старта");
            for (var i = 0; i < 60; i++) engine.Step(0, 0, 1, 0, false, false, Step);
            Check(engine.WheelTorque(front) == 0 && engine.Frame.Rpm > 5000 && engine.Frame.Gear == 1,
                "Без контакта ведущих колёс двигатель набирает обороты без переключения и тяги");
            engine.Step(0, 0, 1, 2, false, true, Step);
            Check(engine.WheelTorque(front) == 0, "Ручник прерывает передачу тяги");
            engine.Reset(0);
            for (var i = 0; i < 30; i++) engine.Step(0, 0, 1, 2, true, false, Step);
            Check(engine.Frame.Gear == -1 && engine.WheelTorque(front) < 0, "Задний ход меняет знак момента");
            engine.Reset(100);
            Check(engine.Frame is { Gear: > 1, Shifting: false }, "Повтор упражнения на ходу выбирает подходящую передачу");
            engine.Reset(170);
            Check(engine.Frame.Gear == 4, "Быстрый старт упражнения на четвёртой");
            engine.Step(195, 195, 1, 2, false, false, Step);
            Check(engine.Frame is { Gear: 5, Shifting: true } && engine.WheelTorque(front) == 0, "Переход с четвёртой на пятую");
            engine.Reset(0);
            Check(engine.Frame is { Gear: 1, Rpm: Rx7Powertrain.IdleRpm, Shifting: false }, "Повтор с места сбрасывает коробку");
        }

        var audio = new DriveAudioState();
        var physical = new PowertrainFrame(4650, .48f, 3, true);
        audio.Step(new DriveAudioInput(0, 0, false, 0, 0, false, false, 0, Powertrain: physical), Step);
        Check(audio.Rpm == physical.Rpm && audio.Gear == physical.Gear && audio.Load == physical.Load && audio.Shift > 0,
            "Звуковая модель принимает обороты, передачу, нагрузку и смену передачи из физики");
    }

    private async Task CheckSlipEffects()
    {
        var drive = GD.Load<PackedScene>("res://Drive.tscn").Instantiate<Drive>();
        AddChild(drive);
        var lab = drive.GetNode<VehicleTuningLab>("VehicleTuningLab");
        var car = lab.GetNode<PlayerCar>("Car");
        Check(car.Rx7CombinedTyres && car.Rx7 is { Axle: Rx7DriveAxle.Rear }, "Для проверки нужна заднеприводная RX-7 с новыми шинами");
        var front = Enumerable.Range(0, 4)
            .Select(i => car.FindChild($"Wheel{i}", true, false) as Node3D ?? throw new InvalidOperationException("Не найдено колесо"))
            .Select(wheel => car.ToLocal(wheel.GlobalPosition).Z < 0).ToArray();
        var marks = new SkidMarks { Visible = false };
        AddChild(marks);
        var faults = new System.Collections.Generic.List<string>();

        car.StartExercise(new Vector3(180, .88f, -127), -Mathf.Pi / 2, 15);
        await WaitPhysics(10);
        Input.ActionPress("right", .48f);
        try
        {
            var frontSmoke = 0f;
            for (var i = 0; i < 24; i++)
            {
                await WaitPhysics(1);
                for (var wheel = 0; wheel < front.Length; wheel++)
                    if (front[wheel]) frontSmoke = Mathf.Max(frontSmoke, car.TyreSlips[wheel].Strength);
            }
            GD.Print($"Поворот с качением передних колёс: сила дыма {frontSmoke:F3}");
            if (frontSmoke >= .08f) faults.Add("Передние колёса без срыва сцепления дымят в обычном повороте");
        }
        finally { VehicleTuningLab.ReleaseInputs(); }

        car.StartExercise(new Vector3(180, .88f, -127), -Mathf.Pi / 2, 15);
        await WaitPhysics(10);
        Input.ActionPress("handbrake");
        try
        {
            for (var i = 0; i < 32; i++)
            {
                await WaitPhysics(1);
                marks.Record(car.TyreSlips);
            }
            var rear = car.TyreSlips.Where((_, wheel) => !front[wheel]).ToArray();
            GD.Print($"Скольжение с ручником: сила дыма {rear[0].Strength:F3}/{rear[1].Strength:F3}, сегментов {marks.Count}");
            if (rear.Any(wheel => wheel.Surface != TyreSurface.Dry || wheel.Strength < .4f || wheel.Skid < .05f) || marks.Count < 6)
                faults.Add("Обе заблокированные задние шины должны дымить и оставлять след на сухом асфальте");
            if (car.TyreSlips.Where((_, wheel) => front[wheel]).Any(wheel => wheel.Strength >= .08f || wheel.Skid >= .05f))
                faults.Add("Свободно катящиеся передние колёса оставляют дым или след");
            if (Argument("--rx7-shot=") is { } shot && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Check(GetViewport().GetTexture().GetImage().SavePng(shot) == Error.Ok, "Снимок дыма и следов сохранён");
            }
        }
        finally { VehicleTuningLab.ReleaseInputs(); }

        car.StartExercise(new Vector3(180, .88f, -130), -Mathf.Pi / 2, 15);
        await WaitPhysics(10);
        Input.ActionPress("right", .6f);
        Input.ActionPress("accelerate");
        try
        {
            await WaitPhysics(10);
            Input.ActionPress("handbrake");
            await WaitPhysics(20);
            Input.ActionRelease("handbrake");
            Input.ActionRelease("right");
            Input.ActionPress("left", .42f);
            var cleanRearSmoke = 0;
            var rearStrokes = 0;
            for (var i = 0; i < 40; i++)
            {
                await WaitPhysics(1);
                var rearSliding = car.TyreSlips.Where((_, wheel) => !front[wheel])
                    .Any(wheel => wheel.Surface == TyreSurface.Dry && wheel.Strength >= .08f && wheel.Skid >= .05f);
                var frontSmoking = car.TyreSlips.Where((_, wheel) => front[wheel]).Any(wheel => wheel.Strength >= .08f);
                if (rearSliding) rearStrokes++;
                if (rearSliding && !frontSmoking) cleanRearSmoke++;
            }
            GD.Print($"Занос под газом: следы сзади {rearStrokes} кадров, из них {cleanRearSmoke} без дыма спереди");
            if (cleanRearSmoke < 6) faults.Add("В заносе под газом задний дым и следы должны появляться при качении передних шин");
        }
        finally { VehicleTuningLab.ReleaseInputs(); }

        var weather = (OptionButton)lab.FindChild("Weather", true, false);
        weather.Select(1);
        weather.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        car.StartExercise(new Vector3(180, .88f, -127), -Mathf.Pi / 2, 15);
        await WaitPhysics(10);
        Input.ActionPress("handbrake");
        try
        {
            await WaitPhysics(15);
            var rear = car.TyreSlips.Where((_, wheel) => !front[wheel]);
            if (rear.Any(wheel => wheel.Surface != TyreSurface.Wet || wheel.Strength < .4f || wheel.Skid != 0))
                faults.Add("На мокром асфальте заблокированные шины дают брызги без сухого следа");
        }
        finally { VehicleTuningLab.ReleaseInputs(); }
        Check(faults.Count == 0, string.Join("\n", faults));
    }

    private async Task DriveRunway()
    {
        var drive = GD.Load<PackedScene>("res://Drive.tscn").Instantiate<Drive>();
        AddChild(drive);
        var lab = drive.GetNode<VehicleTuningLab>("VehicleTuningLab");
        var car = lab.GetNode<PlayerCar>("Car");
        var engine = car.Rx7 ?? throw new InvalidOperationException("Запустите проверку с --tuning-lab --rx7=rwd или --rx7=fwd");
        var front = OS.GetCmdlineUserArgs().Contains("--rx7=fwd");
        Check(engine.Axle == (front ? Rx7DriveAxle.Front : Rx7DriveAxle.Rear), "Полигон выбрал привод из параметра запуска");
        Check(car.Rx7CombinedTyres == OS.GetCmdlineUserArgs().Contains("--rx7-tyres=combined"),
            "Полигон выбрал модель шин из параметра запуска");
        var args = OS.GetCmdlineUserArgs();
        var differential = args.Contains("--rx7-diff=welded") ? Rx7Differential.Welded :
            args.Contains("--rx7-diff=torsen") ? Rx7Differential.Torsen :
            args.Contains("--rx7-diff=equal") ? Rx7Differential.EqualTorque : Rx7Differential.Open;
        Check(car.RearDifferential == (!front && car.Rx7CombinedTyres ? differential : Rx7Differential.EqualTorque),
            "Режим заднего дифференциала применяется с новыми шинами");
        Check(car.Rx7AdaptiveGears == (car.Rx7CombinedTyres && !args.Contains("--rx7-gearbox=legacy")),
            "Контрольный флаг сохраняет прежнюю карту коробки");
        var abs = lab.FindChild("ABS", true, false) as CheckButton;
        var esp = lab.FindChild("ESP", true, false) as OptionButton;
        var differentialChoice = lab.FindChild("RearDifferential", true, false) as OptionButton;
        if (car.Rx7CombinedTyres)
        {
            Check(abs != null && esp?.ItemCount == 3 && differentialChoice?.ItemCount == 3 &&
                differentialChoice.Disabled == front, "Вкладка «Помощники» отражает выбранный привод и три режима ЕСП");
            var wasAbs = car.Rx7Abs;
            var wasEsp = car.Rx7Esp;
            abs!.ButtonPressed = !wasAbs;
            esp!.EmitSignal(OptionButton.SignalName.ItemSelected, (long)Rx7EspMode.Auto);
            Check(car.Rx7Abs != wasAbs && car.Rx7Esp == Rx7EspMode.Auto, "Переключатели передают команды машине");
            abs.ButtonPressed = wasAbs;
            esp.EmitSignal(OptionButton.SignalName.ItemSelected, (long)wasEsp);
            if (!front)
            {
                differentialChoice!.EmitSignal(OptionButton.SignalName.ItemSelected, 0L);
                Check(car.RearDifferential == Rx7Differential.Open, "Выбор меняет дифференциал без перезапуска сцены");
                car.RearDifferential = differential;
            }
        }
        else Check(abs == null && esp == null && differentialChoice == null, "Базовый полигон не показывает настройки трансмиссии RX-7");
        var exercise = (OptionButton)lab.FindChild("Exercise", true, false);
        var repeat = (Button)lab.FindChild("Repeat", true, false);
        if (car.Rx7CombinedTyres) await CheckSlowTurn(car);
        exercise.Select(4);
        exercise.EmitSignal(OptionButton.SignalName.ItemSelected, 4L);
        await WaitPhysics(10);
        var speedReadout = lab.FindChild("Rx7Speed", true, false) as Label;
        var rpmReadout = lab.FindChild("Rx7Rpm", true, false) as Label;
        var gearReadout = lab.FindChild("Rx7Gear", true, false) as Label;
        Check(speedReadout?.Text == "0 км/ч" && rpmReadout?.Text == "850 об/мин" && gearReadout?.Text == "Передача 1",
            "Приборка показывает скорость, обороты холостого хода и первую передачу");
        var absLamp = lab.FindChild("Rx7AbsLamp", true, false) as Label;
        var espLamp = lab.FindChild("Rx7EspLamp", true, false) as Label;
        if (car.Rx7CombinedTyres)
        {
            Check(absLamp?.Text == (car.Rx7Abs ? "АБС" : "АБС · выкл.") &&
                espLamp?.Text == (car.Rx7Esp == Rx7EspMode.Off ? "ЕСП · выкл." : "ЕСП"),
                "Приборка различает готовые и выключенные помощники");
        }
        else Check(absLamp == null && espLamp == null, "Приборка показывает помощники только с новой моделью шин");
        var tracePath = Argument("--rx7-trace=");
        var wavePath = Argument("--rx7-wav=");
        var shotPath = Argument("--rx7-shot=");
        using var trace = tracePath == null ? null : new StreamWriter(tracePath);
        trace?.WriteLine("seconds,kmh,gear,rpm,load,shifting,front_torque_nm,rear_torque_nm");
        using var pcm = new MemoryStream();
        using var samples = new BinaryWriter(pcm);
        var synth = wavePath == null ? null : new StreetAudioSynth();
        var sampleBuffer = new Vector2[StreetAudioSynth.SampleRate / 60 + 1];
        var recordedTicks = 0;
        RecordAudio();

        var peakFirst = 0f;
        var speed = 0f;
        var gear = 1;
        var ticks = 0;
        var rpmDrop = false;
        var torqueCut = false;
        var reachedThird = false;
        var dryLaunch = 0f;
        Input.ActionPress("accelerate");
        try
        {
            for (; ticks < 1500 && speed < 200; ticks++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                var frame = engine.Frame;
                speed = car.LinearVelocity.Dot(-car.GlobalBasis.Z) * 3.6f;
                if (ticks == 119) dryLaunch = speed;
                Check(float.IsFinite(speed) && float.IsFinite(frame.Rpm), "Скорость и обороты конечны");
                Check(engine.WheelTorque(!front) == 0, "Момент поступает только на выбранную ось");
                if (frame.Gear == 1) peakFirst = Mathf.Max(peakFirst, frame.Rpm);
                if (frame.Gear == 2 && frame.Rpm < peakFirst - 1000) rpmDrop = true;
                if (frame.Shifting && engine.WheelTorque(front) == 0) torqueCut = true;
                if (frame.Gear >= 3) reachedThird = true;
                gear = Math.Max(gear, frame.Gear);
                trace?.WriteLine(FormattableString.Invariant(
                    $"{ticks * Step:F3},{speed:F2},{frame.Gear},{frame.Rpm:F1},{frame.Load:F3},{frame.Shifting},{engine.WheelTorque(true):F2},{engine.WheelTorque(false):F2}"));
                RecordAudio();
                if (shotPath != null && ticks == 200 && DisplayServer.GetName() != "headless")
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    Check(GetViewport().GetTexture().GetImage().SavePng(shotPath) == Error.Ok, "Снимок заезда сохранён");
                }
            }
        }
        finally { VehicleTuningLab.ReleaseInputs(); }
        Check(speed >= 200 && reachedThird && rpmDrop && torqueCut,
            FormattableString.Invariant($"Разгон и переключения {engine.Axle}: {speed:F1} км/ч, передача {gear}, пик первой {peakFirst:F0}, провал оборотов {rpmDrop}, разрыв тяги {torqueCut}"));
        GD.Print(FormattableString.Invariant($"{engine.Axle}: 200 км/ч за {ticks * Step:F2} с, передача {gear}"));

        Input.ActionPress("brake");
        try
        {
            for (var i = 0; i < 90; i++)
            {
                await WaitPhysics(1);
                RecordAudio();
            }
            Check(car.LinearVelocity.Dot(-car.GlobalBasis.Z) * 3.6f < 175 && engine.WheelTorque(front) <= 0,
                "Рабочий тормоз замедляет машину и снимает тягу");
            for (var i = 0; i < 190 && engine.Frame.Gear == gear; i++) await WaitPhysics(1);
            Check(engine.Frame.Gear > 0 && engine.Frame.Gear < gear, "По мере торможения коробка понижает передачу");
        }
        finally { VehicleTuningLab.ReleaseInputs(); }

        if (wavePath != null)
        {
            using var wave = new AudioStreamWav { MixRate = StreetAudioSynth.SampleRate, Stereo = true,
                Format = AudioStreamWav.FormatEnum.Format16Bits, Data = pcm.ToArray() };
            Check(wave.SaveToWav(wavePath) == Error.Ok, "Сохранение WAV с реального заезда");
        }

        repeat.EmitSignal(Button.SignalName.Pressed);
        await WaitPhysics(10);
        Check(engine.Frame is { Gear: 1, Rpm: Rx7Powertrain.IdleRpm, Shifting: false }, "Повтор сбрасывает машину и трансмиссию вместе");
        Input.ActionPress("brake");
        try
        {
            await WaitPhysics(60);
            Check(engine.Frame.Gear == -1 && car.LinearVelocity.Dot(-car.GlobalBasis.Z) < -1,
                "Удержание тормоза с места включает задний ход");
            Check(gearReadout!.Text == "Передача R", "На приборке отображается задний ход");
        }
        finally { VehicleTuningLab.ReleaseInputs(); }

        var weather = (OptionButton)lab.FindChild("Weather", true, false);
        weather.Select(1);
        weather.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        repeat.EmitSignal(Button.SignalName.Pressed);
        await WaitPhysics(10);
        Input.ActionPress("accelerate");
        try
        {
            await WaitPhysics(120);
            var wetLaunch = car.LinearVelocity.Dot(-car.GlobalBasis.Z) * 3.6f;
            Check(wetLaunch > 0 && wetLaunch < dryLaunch, "На мокром асфальте машина едет, но стартует медленнее");
        }
        finally { VehicleTuningLab.ReleaseInputs(); }

        if (absLamp != null && espLamp != null)
            await CheckAidIndication(car, absLamp, espLamp);

        void RecordAudio()
        {
            if (synth == null) return;
            lab.FeedRx7Audio(synth, Step);
            var from = recordedTicks++ * StreetAudioSynth.SampleRate / 60;
            var length = recordedTicks * StreetAudioSynth.SampleRate / 60 - from;
            synth.Fill(sampleBuffer.AsSpan(0, length));
            foreach (var sample in sampleBuffer.AsSpan(0, length))
            {
                samples.Write((short)Mathf.RoundToInt(Mathf.Clamp(sample.X, -1, 1) * short.MaxValue));
                samples.Write((short)Mathf.RoundToInt(Mathf.Clamp(sample.Y, -1, 1) * short.MaxValue));
            }
        }
    }

    private async Task CheckAidIndication(PlayerCar car, Label absLamp, Label espLamp)
    {
        car.Rx7Esp = Rx7EspMode.Auto;
        car.Rx7Abs = true;
        car.StartExercise(new Vector3(-120, .88f, -127), -Mathf.Pi / 2, 0);
        await WaitPhysics(12);
        Input.ActionPress("accelerate");
        var indicatedTraction = false;
        try
        {
            for (var i = 0; i < 48 && !indicatedTraction; i++)
            {
                await WaitPhysics(1);
                indicatedTraction = espLamp.Text == "ЕСП · тяга";
            }
        }
        finally { VehicleTuningLab.ReleaseInputs(); }
        Check(indicatedTraction, "На мокром старте приборка показывает ограничение тяги");

        car.StartExercise(new Vector3(-120, .88f, -127), -Mathf.Pi / 2, 80 / 3.6f);
        await WaitPhysics(14);
        Input.ActionPress("brake");
        var indicatedAbs = false;
        try
        {
            for (var i = 0; i < 60 && !indicatedAbs; i++)
            {
                await WaitPhysics(1);
                indicatedAbs = absLamp.Text == "АБС · сброс";
            }
        }
        finally { VehicleTuningLab.ReleaseInputs(); }
        Check(indicatedAbs, "При торможении приборка показывает сброс давления АБС");
        car.Rx7Abs = false;
        car.Rx7Esp = Rx7EspMode.Off;
        await WaitPhysics(2);
        Check(absLamp.Text == "АБС · выкл." && espLamp.Text == "ЕСП · выкл.",
            "Отключение помощников сразу гасит индикацию вмешательства");
    }

    private async Task CheckSlowTurn(PlayerCar car)
    {
        car.StartExercise(new Vector3(0, .88f, -65), Mathf.Pi, 10 / 3.6f);
        await WaitPhysics(12);
        Input.ActionPress("right");
        var peakBodyAngle = 0f;
        var peakAxleAngle = 0f;
        try
        {
            for (var frame = 0; frame < 32; frame++)
            {
                await WaitPhysics(1);
                peakBodyAngle = Mathf.Max(peakBodyAngle, Mathf.Abs(car.Slip));
                peakAxleAngle = Mathf.Max(peakAxleAngle, Mathf.Abs(car.DriftAngle));
                Check(!car.Rx7DriftIntent, "Поворот накатом не считается намеренным заносом");
            }
        }
        finally { VehicleTuningLab.ReleaseInputs(); }
        Check(peakBodyAngle > Mathf.DegToRad(14) && peakAxleAngle < Mathf.DegToRad(8),
            "В медленном повороте индикатор показывает боковое скольжение задней оси");
    }

    private async Task WaitPhysics(int ticks)
    {
        for (var i = 0; i < ticks; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static string? Argument(string prefix) => OS.GetCmdlineUserArgs()
        .FirstOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];

    private static void Near(float actual, float expected, float tolerance, string name) =>
        Check(Mathf.Abs(actual - expected) <= tolerance, FormattableString.Invariant($"{name}: {actual:F2}, ожидалось {expected:F2}"));

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
