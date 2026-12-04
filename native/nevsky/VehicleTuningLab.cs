using System;
using System.Collections.Generic;
using Godot;

public partial class VehicleTuningLab : Node3D
{
    private readonly record struct Exercise(string Name, Vector3 Point, float Speed);
    private static readonly Exercise[] Exercises =
    [
        new("Слалом между конусами", new Vector3(-69, .88f, 0), 0),
        new("Торможение в повороте", new Vector3(81, .88f, -75), 90),
        new("Скоростная дуга", new Vector3(87, .88f, -75), 105),
        new("Перестроение трафика", new Vector3(-126, .88f, 79), 0),
    ];
    private static readonly string[] DrivingActions = ["accelerate", "brake", "left", "right", "handbrake", "boost", "touch_boost"];
    private readonly List<(RigidBody3D Body, Transform3D Start)> cones = [];
    private readonly TrafficLaneChange demoLane = new(3.2f);
    private PlayerCar car = null!;
    private TrafficVehicle? demoSuv, demoTruck;
    private StandardMaterial3D asphalt = null!;
    private Label telemetry = null!;
    private int exercise;
    private float demoDistance, elapsed;
    private bool restart;
    internal Drive View { get; set; } = null!;

    public override void _Ready()
    {
        BuildCourse();
        car = new PlayerCar { Name = "Car", StreetMode = true };
        car.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(car);
        var ui = new CanvasLayer { Name = "TuningHud" };
        AddChild(ui);
        var screen = new Control { Name = "Screen", MouseFilter = Control.MouseFilterEnum.Ignore };
        ui.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        BuildCourseControls(screen);
        screen.AddChild(new VehicleTuningPanel { Name = "TuningPanel", Car = car });
        GetWindow().MinSize = new Vector2I(860, 560);
        GetWindow().FocusExited += ReleaseInputs;
        View.GetNode<Camera3D>("Chase").HOffset = 1.1f;
        ResetExercise();
        View.FollowPlayer(car, 0, true);
    }

    public override void _ExitTree() => GetWindow().FocusExited -= ReleaseInputs;

    public override void _PhysicsProcess(double delta)
    {
        var p = car.Position;
        if (restart || !p.IsFinite() || Mathf.Abs(p.X) > 226 || Mathf.Abs(p.Z) > 136 || p.Y < -6 ||
            Input.IsActionJustPressed("recover") && car.DrivingInputEnabled)
        {
            ResetExercise();
            View.FollowPlayer(car, 0, true);
        }
        var dt = (float)delta;
        elapsed += dt;
        if (demoSuv != null) StepTraffic(dt);
        View.FollowPlayer(car, dt, false);
        var horizontal = new Vector2(car.LinearVelocity.X, car.LinearVelocity.Z).Length();
        telemetry.Text = $"{horizontal * 3.6f:0} км/ч   ·   Занос {Mathf.RadToDeg(car.Slip):0.0}°   ·   {elapsed:0.0} с";
    }

    private void ResetExercise()
    {
        restart = false;
        elapsed = demoDistance = 0;
        var start = Exercises[exercise];
        car.StartExercise(start.Point, -Mathf.Pi / 2, start.Speed / 3.6f);
        foreach (var (cone, pose) in cones)
        {
            cone.GlobalTransform = pose;
            cone.LinearVelocity = cone.AngularVelocity = Vector3.Zero;
            cone.Sleeping = true;
            cone.ResetPhysicsInterpolation();
        }
        if (demoSuv != null)
        {
            RemoveChild(demoSuv);
            RemoveChild(demoTruck!);
            demoSuv.QueueFree();
            demoTruck!.QueueFree();
            demoSuv = demoTruck = null;
        }
        if (exercise != 3) return;
        demoSuv = NativeFleet.Instance.ForModel("trail-suv", new Color("#d1e4dc"));
        demoTruck = NativeFleet.Instance.ForModel("box-truck", new Color("#b0805a"));
        AddChild(demoSuv);
        AddChild(demoTruck);
        demoLane.SetTarget(3.2f, 0);
        demoLane.Advance(1000);
        StepTraffic(0);
    }

    private void StepTraffic(float dt)
    {
        const float suvSpeed = 14, truckSpeed = 9;
        var advance = Mathf.Min(dt * suvSpeed, 213 - demoDistance);
        demoDistance += advance;
        if (demoDistance >= 20) demoLane.SetTarget(demoDistance < 121 ? -3.2f : 3.2f, suvSpeed);
        demoLane.Advance(advance);
        var lane = demoLane.Sample();
        var suvPoint = new Vector3(-114 + demoDistance, 0, 75 + lane.Offset);
        var truckPoint = new Vector3(-82 + demoDistance * truckSpeed / suvSpeed, 0, 78.2f);
        var driving = demoDistance < 213;
        demoSuv!.Follow(suvPoint, lane.Forward(Vector3.Right), driving ? suvSpeed : 0, true, car.Position, dt,
            !driving, clock: elapsed, steer: lane.Steering(demoSuv.Spec.Wheelbase, 0));
        demoTruck!.Follow(truckPoint, Vector3.Right, driving ? truckSpeed : 0, true, car.Position, dt, !driving, clock: elapsed);
    }

    private void BuildCourseControls(Control screen)
    {
        var top = new PanelContainer { Position = new Vector2(18, 18) };
        top.AddThemeStyleboxOverride("panel", VehicleTuningPanel.Plate());
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        var course = new OptionButton { Name = "Exercise", FocusMode = Control.FocusModeEnum.None };
        course.AccessibilityName = "Упражнение";
        foreach (var item in Exercises) course.AddItem(item.Name);
        course.ItemSelected += index => { exercise = (int)index; restart = true; };
        var surface = new OptionButton { Name = "Surface", FocusMode = Control.FocusModeEnum.None, AccessibilityName = "Асфальт" };
        surface.AddItem("Сухой асфальт");
        surface.AddItem("Мокрый асфальт");
        surface.ItemSelected += index => SetWet(index == 1);
        row.AddChild(course);
        row.AddChild(surface);
        top.AddChild(row);
        screen.AddChild(top);

        var bottom = new PanelContainer();
        bottom.AddThemeStyleboxOverride("panel", VehicleTuningPanel.Plate());
        var status = new VBoxContainer();
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 12);
        telemetry = new Label { Name = "Telemetry", Text = "Скорость — · занос —", CustomMinimumSize = new Vector2(252, 0) };
        var reset = new Button { Name = "Repeat", Text = "Повторить старт · R", FocusMode = Control.FocusModeEnum.None };
        reset.Pressed += () => restart = true;
        actions.AddChild(telemetry);
        actions.AddChild(reset);
        status.AddChild(actions);
        var keys = new Label { Text = "WASD или стрелки · пробел — ручник · газ + Shift — нитро" };
        keys.AddThemeColorOverride("font_color", new Color("#b5ccc8"));
        status.AddChild(keys);
        bottom.AddChild(status);
        screen.AddChild(bottom);
        bottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        bottom.OffsetLeft = 18;
        bottom.OffsetBottom = -18;
        bottom.OffsetTop = -108;
    }

    private void SetWet(bool wet)
    {
        car.Wetness = wet ? 1 : 0;
        asphalt.AlbedoColor = new Color(wet ? "#343f43" : "#4e5558");
        asphalt.Roughness = wet ? .38f : .91f;
    }

    internal static void ReleaseInputs()
    {
        foreach (var action in DrivingActions) Input.ActionRelease(action);
    }

    private void BuildCourse()
    {
        asphalt = Paint("#4e5558");
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-54, -32, 0), LightEnergy = 1.28f, ShadowEnabled = true });
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("#7797a5"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color("#d3e2ea"), AmbientLightEnergy = .57f,
            },
        });
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(540, 360) }, MaterialOverride = Paint("#425a40") });
        var ground = new StaticBody3D { Position = new Vector3(0, -.5f, 0) };
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(540, 1, 360) } });
        AddChild(ground);

        var route = new List<Vector3>();
        for (int end = 0; end < 2; end++)
        for (int i = 0; i <= 56; i++)
        {
            var angle = -Mathf.Pi / 2 + end * Mathf.Pi + i * Mathf.Pi / 56;
            route.Add(new Vector3((end == 0 ? 108 : -108) + 75 * Mathf.Cos(angle), .014f, 75 * Mathf.Sin(angle)));
        }
        var edge = Paint("#c9d1c5");
        Strip(route, 9.3f, edge, 0);
        Strip(route, 9, asphalt, .008f);
        Strip(route, .065f, Paint("#9ea9a3"), .013f);
        Pad(new Vector3(0, .018f, 0), 158, 32, edge);
        Pad(new Vector3(0, .027f, 0), 157.4f, 31.4f, asphalt);
        Pad(new Vector3(-66, .036f, 0), .22f, 27, edge);
        Pad(new Vector3(63, .036f, 0), .22f, 27, edge);
        Pad(new Vector3(81, .036f, -75), .19f, 17, Paint("#eab16e"));
        for (int i = 0; i < 10; i++) AddCone(new Vector3(-53 + i * 11.6f, .29f, i % 2 == 0 ? -.35f : .35f));
    }

    private static StandardMaterial3D Paint(string color) => new()
    {
        AlbedoColor = new Color(color), Roughness = .91f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    private void Pad(Vector3 center, float width, float depth, Material paint) => AddChild(new MeshInstance3D
    {
        Position = center, Mesh = new PlaneMesh { Size = new Vector2(width, depth) }, MaterialOverride = paint,
    });

    private void Strip(List<Vector3> loop, float halfWidth, Material material, float lift)
    {
        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip, material);
        for (int step = 0; step <= loop.Count; step++)
        {
            var i = step % loop.Count;
            var tangent = loop[(i + 1) % loop.Count] - loop[(i + loop.Count - 1) % loop.Count];
            var side = tangent.Normalized().Cross(Vector3.Up) * halfWidth;
            var point = loop[i] + Vector3.Up * lift;
            mesh.SurfaceSetNormal(Vector3.Up);
            mesh.SurfaceAddVertex(point - side);
            mesh.SurfaceSetNormal(Vector3.Up);
            mesh.SurfaceAddVertex(point + side);
        }
        mesh.SurfaceEnd();
        AddChild(new MeshInstance3D { Mesh = mesh });
    }

    private void AddCone(Vector3 position)
    {
        var cone = new RigidBody3D { Position = position, Mass = 1.4f, CollisionLayer = 4, CollisionMask = 7, Sleeping = true };
        cone.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = .035f, BottomRadius = .25f, Height = .58f, RadialSegments = 12 },
            MaterialOverride = Paint("#ea843c"),
        });
        cone.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = .20f, Height = .58f } });
        AddChild(cone);
        cones.Add((cone, cone.GlobalTransform));
    }
}
