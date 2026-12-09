using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public partial class Drive : Node3D
{
    private sealed record Route([property: JsonPropertyName("bounds")] float[] Bounds,
        [property: JsonPropertyName("start")] float[] Start, [property: JsonPropertyName("poses")] float[][] Poses);

    [Export(PropertyHint.File, "*.json")]
    public string RouteFile { get; set; } = "res://assets/route.json";

    private Route route = null!;
    private PlayerCar? car;
    private Camera3D camera = null!;
    private Label speed = null!;
    private Label status = null!;
    private Vector3 followDirection;
    private Vector3 lastRoadPosition;
    private int displayedSpeed = -1;

    public override void _Ready()
    {
        AddKeys("accelerate", Key.W, Key.Up);
        AddKeys("brake", Key.S, Key.Down);
        AddKeys("left", Key.A, Key.Left);
        AddKeys("right", Key.D, Key.Right);
        AddKeys("handbrake", Key.Space);
        AddKeys("recover", Key.R);
        AddKeys("boost", Key.Shift);
        AddKeys("pause", Key.Escape);
        AddKeys("race", Key.E);
        camera = GetNode<Camera3D>("Chase");
        speed = GetNode<Label>("HUD/Speed");
        status = GetNode<Label>("HUD/Status");
        var args = OS.GetCmdlineUserArgs();
        if (OS.HasFeature("vehicle_tuning_lab") || args.Contains("--tuning-lab"))
        {
            speed.Hide();
            status.Hide();
            GetNode<WorldEnvironment>("Day").Environment = null;
            GetNode<DirectionalLight3D>("Sun").Hide();
            SetPhysicsProcess(false);
            Rx7DriveAxle? axle = args.Contains("--rx7=fwd") ? Rx7DriveAxle.Front :
                args.Contains("--rx7=rwd") ? Rx7DriveAxle.Rear : null;
            var combinedTyres = axle.HasValue && args.Contains("--rx7-tyres=combined");
            var differential = args.Contains("--rx7-diff=welded") ? Rx7Differential.Welded :
                args.Contains("--rx7-diff=torsen") ? Rx7Differential.Torsen :
                args.Contains("--rx7-diff=equal") ? Rx7Differential.EqualTorque : Rx7Differential.Open;
            var esp = args.Contains("--rx7-esp=off") ? Rx7EspMode.Off :
                args.Contains("--rx7-esp=on") ? Rx7EspMode.On : Rx7EspMode.Auto;
            AddChild(new VehicleTuningLab
            {
                Name = "VehicleTuningLab", View = this, Rx7Axle = axle,
                Rx7CombinedTyres = combinedTyres,
                RearDifferential = combinedTyres && axle == Rx7DriveAxle.Rear ? differential : Rx7Differential.EqualTorque,
                Rx7Esp = combinedTyres ? esp : Rx7EspMode.Off,
                Rx7Abs = combinedTyres && args.Contains("--rx7-abs"),
                Rx7AdaptiveGears = combinedTyres && !args.Contains("--rx7-gearbox=legacy"),
            });
            return;
        }
        if (args.Any(arg => arg.StartsWith("--palace-drive-check=", StringComparison.Ordinal)))
        {
            speed.Hide();
            status.Hide();
            SetPhysicsProcess(false);
            AddChild(new PalaceDriveCheck());
            return;
        }
        if (args.Any(arg => arg.StartsWith("--facade-comparison=", StringComparison.Ordinal)))
        {
            speed.Hide();
            status.Hide();
            SetPhysicsProcess(false);
            AddChild(new FacadeComparison());
            return;
        }
        if (args.Any(arg => arg.StartsWith("--city-audit=", StringComparison.Ordinal)))
        {
            speed.Hide();
            status.Hide();
            SetPhysicsProcess(false);
            AddChild(new CityAudit());
            return;
        }
        var verification = args.Contains("--sadovaya-check") ? "SadovayaCheck" :
            args.Contains("--speed-check") ? "VehicleHandling" :
            args.Contains("--city-details-check") ? "StreamCityDetailsCheck" : null;
        if (verification != null)
        {
            speed.Hide();
            status.Hide();
            SetPhysicsProcess(false);
            AddChild(GD.Load<PackedScene>($"res://tests/{verification}.tscn").Instantiate());
            return;
        }
        if (RouteFile == "res://assets/route.json" && !args.Contains("--drive-check"))
        {
            speed.Hide();
            status.Hide();
            SetPhysicsProcess(false);
            AddChild(new StreetGame { Name = "StreetGame", View = this });
            return;
        }
        try
        {
            using var file = Godot.FileAccess.Open(RouteFile, Godot.FileAccess.ModeFlags.Read);
            if (file == null) throw new InvalidDataException("Маршрут отсутствует.");
            route = JsonSerializer.Deserialize<Route>(file.GetAsText()) ?? throw new InvalidDataException("Маршрут пуст.");
            if (route.Bounds is not { Length: 4 } || route.Start is not { Length: 4 } ||
                route.Poses is not { Length: > 0 } || route.Poses.Any(p => p is not { Length: 4 }))
                throw new InvalidDataException("Точки маршрута повреждены.");
            var map = GD.Load<PackedScene>("res://assets/nevsky.glb");
            var model = GD.Load<PackedScene>("res://assets/sport.glb");
            if (map == null || model == null) throw new InvalidDataException("Отсутствует геометрия карты или машины.");
            AddChild(map.Instantiate<Node3D>());
            car = new PlayerCar { Name = "Car" };
            car.AddChild(model.Instantiate<Node3D>());
            AddChild(car);
            ResetTo(route.Start);
            status.Hide();
        }
        catch (Exception e)
        {
            status.Text = "Не удалось загрузить участок Невского. Проверьте файлы игры.";
            GD.PushError($"{status.Text} {e.Message}");
            speed.Hide();
            SetPhysicsProcess(false);
        }
    }

    private static void AddKeys(string action, params Key[] keys)
    {
        if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        foreach (var key in keys)
        {
            var binding = new InputEventKey { PhysicalKeycode = key };
            if (!InputMap.ActionHasEvent(action, binding)) InputMap.ActionAddEvent(action, binding);
        }
    }

    private static Vector3 Point(float[] pose) => new(pose[0], pose[1], pose[2]);

    private void ResetTo(float[] pose)
    {
        car!.ResetPose(Point(pose), pose[3]);
        lastRoadPosition = Point(pose);
        followDirection = -car.GlobalBasis.Z;
        UpdateCamera(1, true);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (car == null) return;
        var p = car.Position;
        var bounds = route.Bounds;
        if (!p.IsFinite() || p.X < bounds[0] + 3 || p.X > bounds[1] - 3 || p.Z < bounds[2] + 3 || p.Z > bounds[3] - 3)
        {
            ResetTo(route.Start);
        }
        else if (p.Y < -8 || Input.IsActionJustPressed("recover"))
        {
            var near = p.Y < -8 ? lastRoadPosition : p;
            ResetTo(route.Poses.MinBy(pose => Point(pose).DistanceSquaredTo(near))!);
        }
        else if (car.Grounded) lastRoadPosition = p;
        UpdateCamera((float)delta, false);
        var kmh = Mathf.RoundToInt(new Vector2(car.LinearVelocity.X, car.LinearVelocity.Z).Length() * 3.6f);
        if (kmh != displayedSpeed) speed.Text = $"{kmh} км/ч";
        displayedSpeed = kmh;
    }

    internal void FollowPlayer(PlayerCar player, float dt, bool snap)
    {
        car = player;
        if (snap) followDirection = -player.GlobalBasis.Z;
        UpdateCamera(dt, snap);
    }

    private void UpdateCamera(float dt, bool snap)
    {
        var forward = -car!.GlobalBasis.Z;
        forward.Y = 0;
        if (forward.LengthSquared() < 0.001f) forward = followDirection;
        forward = forward.Normalized();
        if (snap) followDirection = forward;
        else
        {
            var yaw = Mathf.LerpAngle(Mathf.Atan2(followDirection.X, followDirection.Z), Mathf.Atan2(forward.X, forward.Z),
                1 - Mathf.Exp(-8 * dt));
            followDirection = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
        }
        var p = car.Position;
        var target = p + Vector3.Up * .55f;
        var desired = p - followDirection * (6.6f + Math.Min(.7f, car.LinearVelocity.Length() * .012f)) + Vector3.Up * 1.85f;
        if (!snap)
        {
            using var query = PhysicsRayQueryParameters3D.Create(target, desired, 1);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
            if (hit.Count != 0) desired = (Vector3)hit["position"] + (target - desired).Normalized() * .3f;
        }
        camera.Position = snap ? desired : camera.Position.Lerp(desired, 1 - Mathf.Exp(-18 * dt));
        camera.LookAt(target + followDirection * 3);
    }
}
