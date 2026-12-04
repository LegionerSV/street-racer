using System;
using System.Threading.Tasks;
using Godot;

public partial class RivalDrivingCheck : Node3D
{
    public override async void _Ready()
    {
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var floor = new StaticBody3D { Position = Vector3.Down * .5f };
            floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(700, 1, 700) } });
            AddChild(floor);
            if (!InputMap.HasAction("left")) InputMap.AddAction("left");
            if (!InputMap.HasAction("handbrake")) InputMap.AddAction("handbrake");
            await RunCourse([Vector3.Zero, new(0, 0, -96), new(95, 0, -96)], 1);
            await RunCourse([Vector3.Zero, new(0, 0, -96), new(95, 0, -96), new(95, 0, 0), Vector3.Zero], 2);
            GD.Print("PASS: соперник на физике игрока проходит поворот и завершает спринт и два круга");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.Message);
            GetTree().Quit(1);
        }
        finally
        {
            Input.ActionRelease("left");
            Input.ActionRelease("handbrake");
        }
    }

    private async Task RunCourse(Vector3[] points, int laps)
    {
        var path = new StationPath(points, 7);
        var racer = NativeFleet.Instance.Racer(Colors.Goldenrod, null);
        AddChild(racer);
        var traits = new RacerTraits(.85f, .5f, .8f);
        var virtualDriver = new RivalDriver(path, laps, traits, 0);
        virtualDriver.Place(racer, 0);
        for (int i = 0; i < 180; i++) virtualDriver.StepVirtual(200, 0, 1f / 60);
        Check(virtualDriver.PositionForGap(racer, false, 0).Z < racer.Position.Z - 15 &&
            Mathf.IsEqualApprox(virtualDriver.PositionForGap(racer, false, 0).Y, racer.Position.Y) &&
            virtualDriver.PositionForGap(racer, true, 0) == racer.Position,
            "Вдали соперник оценивает помехи от своей позиции на маршруте, рядом — от физического кузова");
        var wheel = (Node3D)racer.FindChild("Wheel0", true, false);
        var restingWheel = wheel.Basis;
        virtualDriver.Place(racer, 0, 1f / 60);
        Check(!restingWheel.IsEqualApprox(wheel.Basis), "При движении вне физической зоны колёса продолжают вращаться");
        var driver = new RivalDriver(path, laps, traits, 0);
        driver.Place(racer, 0);
        Input.ActionPress("left");
        Input.ActionPress("handbrake");
        for (int i = 0; i < 80; i++)
        {
            driver.Step(racer, 0, 200, 1f / 60);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        Check(racer.Handling == CarHandling.Road && racer.CollisionLayer == 4 && racer.CollisionMask == 7,
            "У соперника тот же пресет, кузов взаимодействует с дорогой, игроком и трафиком");
        Check(racer.Grounded && racer.Position.Z < -3 && Mathf.Abs(racer.Position.X) < .7f,
            "Руль и ручник игрока не управляют соперником");
        Input.ActionRelease("left");
        Input.ActionRelease("handbrake");
        var peakSpeed = 0f;
        var groundedFrames = 0;
        for (int i = 0; i < 6200 && !driver.Finished; i++)
        {
            var previous = racer.Position;
            driver.Step(racer, 0, 200, 1f / 60);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Check(previous.DistanceTo(racer.Position) < 3, $"Соперник прошёл участок без возврата на дорогу: {racer.Position}");
            if (racer.Grounded) groundedFrames++;
            peakSpeed = Mathf.Max(peakSpeed, driver.Speed);
        }
        Check(driver.Finished && groundedFrames > 120 && peakSpeed > 12,
            $"Соперник финиширует после {laps} кр.: {driver.Distance:F1} из {path.Length * laps:F1} м, скорость {driver.Speed:F1} м/с, позиция {racer.Position}");
        racer.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
