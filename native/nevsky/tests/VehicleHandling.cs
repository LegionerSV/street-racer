using System;
using System.Linq;
using Godot;

public partial class VehicleHandling : Node3D
{
    private static readonly (int Speed, float MinAngle, float MaxAngle, float MaxSlip, bool Wet)[] Limits =
        [(36, 1.32f, 1.44f, .15f, false), (60, .95f, 1.07f, .15f, false), (80, .58f, .86f, .15f, false),
            (100, .57f, .73f, .15f, false), (120, .48f, .64f, .15f, false), (60, .68f, .83f, .21f, true)];
    private static int SteerTests => Limits.Length * 2;
    private PlayerCar player = null!;
    private int test;
    private int tick;
    private int failed;
    private float peakSlip;
    private float dryDistance;
    private Node3D rearWheel = null!;
    private Node3D frontWheel = null!;
    private Basis rearAtLock;
    private Basis frontAtLock;
    private float rearForce;
    private bool speedCheck;
    private float peakSpeed;
    public override void _Ready()
    {
        speedCheck = OS.GetCmdlineUserArgs().Contains("--speed-check");
        var floor = new StaticBody3D { Position = Vector3.Down * .5f };
        using var surface = new BoxShape3D { Size = new Vector3(1200, 1, speedCheck ? 3600 : 1200) };
        floor.AddChild(new CollisionShape3D { Shape = surface });
        AddChild(floor);
        player = new PlayerCar { StreetMode = true };
        player.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(player);
        var wheels = player.FindChildren("Wheel?", "Node3D", true, false).OfType<Node3D>().ToArray();
        rearWheel = wheels.OrderBy(n => n.GlobalPosition.Z).Last();
        frontWheel = wheels.OrderBy(n => n.GlobalPosition.Z).First();
        foreach (var action in new[] { "accelerate", "brake", "handbrake", "left", "right", "boost", "touch_boost" })
            if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        Reset();
        if (OS.GetCmdlineUserArgs().Contains("--nitro-check"))
        {
            SetPhysicsProcess(false);
            Callable.From(CheckNitro).CallDeferred();
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        tick++;
        if (speedCheck) Accelerate();
        else if (test < SteerTests) Steer();
        else if (test < SteerTests + 2) Brake();
        else Handbrake();
    }

    private void Accelerate()
    {
        if (tick == 45) Input.ActionPress("accelerate");
        if (tick <= 45) return;
        if (player.Grounded) peakSpeed = Math.Max(peakSpeed, -player.LinearVelocity.Z * 3.6f);
        if (tick != 1215) return;
        Input.ActionRelease("accelerate");
        Check(peakSpeed >= 155 && player.Grounded, $"Разгон на сухом асфальте за 19,5 с: {peakSpeed:F1} км/ч");
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    private void Reset()
    {
        tick = 0;
        peakSlip = 0;
        player.Wetness = test == SteerTests + 1 || test < SteerTests && Limits[test / 2].Wet ? 1 : 0;
        player.ResetPose(new Vector3(0, .9f, 0), 0);
        foreach (var action in new[] { "accelerate", "brake", "handbrake", "left", "right" }) Input.ActionRelease(action);
    }

    private void Steer()
    {
        var (kmh, minimum, maximum, maxSlip, wet) = Limits[test / 2];
        var right = test % 2 == 0;
        var turn = right ? "right" : "left";
        if (tick < 45) return;
        if (tick == 45)
        {
            player.LinearVelocity = Vector3.Forward * (kmh / 3.6f);
            Input.ActionPress(turn);
        }
        if (player.LinearVelocity.Length() < kmh / 3.6f) Input.ActionPress("accelerate");
        else Input.ActionRelease("accelerate");
        peakSlip = Mathf.Max(peakSlip, Mathf.Abs(player.Slip));
        if (tick != 135) return;
        var direction = -player.Basis.Z;
        var angle = Mathf.Atan2(direction.X, -direction.Z) * (right ? 1 : -1);
        var valid = angle > minimum && angle < maximum && player.LinearVelocity.Length() * 3.6f > kmh * .94f &&
            peakSlip < maxSlip && Mathf.Abs(player.Position.X) > 5;
        Check(valid, $"{kmh} км/ч {(right ? "вправо" : "влево")}, {(wet ? "мокро" : "сухо")}: " +
            $"{angle:F3} рад, скольжение {peakSlip:F3}, скорость {player.LinearVelocity.Length() * 3.6f:F1}");
        test++;
        Reset();
    }

    private void Brake()
    {
        if (tick < 45) return;
        if (tick == 45)
        {
            player.LinearVelocity = Vector3.Forward * 20;
            Input.ActionPress("brake");
            return;
        }
        if (-player.LinearVelocity.Z >= .5f && tick <= 645) return;
        var distance = -player.Position.Z;
        if (test == SteerTests)
        {
            dryDistance = distance;
            test++;
            Reset();
            return;
        }
        Check(distance > dryDistance * 1.2f && Mathf.Abs(player.Rotation.Y) < .03f,
            $"Тормозной путь: сухо {dryDistance:F2} м, дождь {distance:F2} м");
        test++;
        Reset();
    }

    private void Handbrake()
    {
        if (tick == 45)
        {
            rearAtLock = rearWheel.Basis;
            frontAtLock = frontWheel.Basis;
            player.LinearVelocity = Vector3.Forward * 15;
            Input.ActionPress("handbrake");
        }
        if (tick > 45) rearForce = Math.Max(rearForce, player.RearBrakeForce);
        if (tick == 75)
        {
            Check(rearAtLock.IsEqualApprox(rearWheel.Basis) && !frontAtLock.IsEqualApprox(frontWheel.Basis) && rearForce > 1300 &&
                -player.LinearVelocity.Z < 13, $"Ручник блокирует задний вал, передние колёса вращаются, заднее тормозное усилие {rearForce:F0} Н");
        }
        if (tick == 240) Input.ActionPress("accelerate");
        if (tick != 300) return;
        Check(player.LinearVelocity.Length() < .25f, "Ручник удерживает машину на месте при зажатом газе");
        Input.ActionRelease("handbrake");
        Input.ActionRelease("accelerate");
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    private async void CheckNitro()
    {
        await WaitPhysics(45);
        Input.ActionPress("boost");
        await WaitPhysics(24);
        Check(player.Grounded && !player.Boosting && player.Nitro < 1 && player.LinearVelocity.Length() < .25f,
            "Дым от Shift расходует нитро без разгона");
        if (DisplayServer.GetName() != "headless")
            Check(player.GetNodeOrNull<CpuParticles3D>("NitroPurge")?.Emitting == true, "Shift без газа выпускает дым");

        var afterPurge = player.Nitro;
        Input.ActionPress("accelerate");
        await WaitPhysics(24);
        Check(player.Boosting && player.Nitro < afterPurge && -player.LinearVelocity.Z > 2,
            "Газ с Shift даёт ускорение и расходует заряд");
        if (DisplayServer.GetName() != "headless")
            Check(player.GetNodeOrNull<CpuParticles3D>("NitroPurge")?.Emitting == false, "При разгоне дым перестаёт идти");

        Input.ActionRelease("boost");
        Input.ActionRelease("accelerate");
        Reset();
        await WaitPhysics(45);
        var chargeBeforeTouch = player.Nitro;
        Input.ActionPress("touch_boost");
        await WaitPhysics(24);
        Check(!Input.IsActionPressed("accelerate") && player.Boosting && player.Nitro < chargeBeforeTouch &&
            -player.LinearVelocity.Z > 2, "Сенсорное нитро разгоняет с места без отдельного газа");

        Input.ActionPress("accelerate");
        await WaitPhysics(2);
        Input.ActionRelease("accelerate");
        await WaitPhysics(2);
        Check(player.Boosting, "Отпускание газа не мешает зажатому сенсорному нитро");
        Input.ActionPress("accelerate");
        Input.ActionRelease("touch_boost");
        await WaitPhysics(2);
        var speedWithGas = -player.LinearVelocity.Z;
        await WaitPhysics(12);
        Check(!player.Boosting && -player.LinearVelocity.Z > speedWithGas, "Отпускание нитро сохраняет отдельно зажатый газ");

        Input.ActionRelease("accelerate");
        Input.ActionPress("touch_boost");
        Input.ActionPress("brake");
        var speedBeforeBrake = -player.LinearVelocity.Z;
        await WaitPhysics(12);
        Check(!player.Boosting && -player.LinearVelocity.Z < speedBeforeBrake, "Тормоз важнее сенсорного нитро");
        Input.ActionRelease("brake");
        Input.ActionPress("handbrake");
        await WaitPhysics(2);
        Check(!player.Boosting, "Ручник прерывает ускорение нитро");
        Input.ActionRelease("handbrake");

        await WaitPhysics(285);
        var emptySpeed = -player.LinearVelocity.Z;
        await WaitPhysics(18);
        Check(!player.Boosting && player.Nitro < .15f && -player.LinearVelocity.Z > emptySpeed,
            "После расхода заряда зажатое сенсорное нитро продолжает подавать газ");
        Input.ActionRelease("touch_boost");
        await WaitPhysics(2);
        var coastingSpeed = -player.LinearVelocity.Z;
        await WaitPhysics(12);
        Check(!player.Boosting && -player.LinearVelocity.Z < coastingSpeed, "Отпускание сенсорного нитро убирает газ");
        Input.ActionPress("touch_boost");
        await WaitPhysics(2);
        Check(player.Boosting, "Новое нажатие включает нитро с частично восстановленным зарядом");
        Input.ActionRelease("touch_boost");

        Reset();
        await WaitPhysics(45);
        Input.ActionPress("boost");
        await WaitPhysics(275);
        Check(!player.Boosting && player.LinearVelocity.Length() < .25f && player.Nitro < .3f,
            "Дым прекращается после расхода заряда, машина стоит");
        if (DisplayServer.GetName() != "headless")
            Check(player.GetNodeOrNull<CpuParticles3D>("NitroPurge")?.Emitting == false, "Пустой баллон не выпускает дым");
        Input.ActionRelease("boost");

        var normalSpeed = await AccelerateFromSpeed(false);
        var boostedSpeed = await AccelerateFromSpeed(true);
        Check(boostedSpeed > normalSpeed + .5f, "На ходу нитро увеличивает скорость сильнее обычного газа");
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    private async System.Threading.Tasks.Task<float> AccelerateFromSpeed(bool boost)
    {
        player.StartExercise(new Vector3(0, .88f, 0), 0, 120 / 3.6f);
        Input.ActionPress("accelerate");
        if (boost) Input.ActionPress("boost");
        await WaitPhysics(60);
        Input.ActionRelease("accelerate");
        Input.ActionRelease("boost");
        return -player.LinearVelocity.Z;
    }

    private async System.Threading.Tasks.Task WaitPhysics(int frames)
    {
        for (var i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private void Check(bool valid, string message)
    {
        if (!valid) failed++;
        GD.Print((valid ? "PASS: " : "FAIL: ") + message);
    }
}
