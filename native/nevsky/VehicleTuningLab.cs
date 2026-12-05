using System;
using System.Collections.Generic;
using Godot;

public partial class VehicleTuningLab : Node3D
{
    private const float RunwayZ = -127, RunwayStart = -120, RunwayEnd = 2460, RunwayHalfWidth = 12;
    private const float RunwayWest = RunwayStart - 32, RingHalfStraight = 108, RingRadius = 75, RingHalfWidth = 9;
    private const float PadWidth = 157.4f, PadDepth = 31.4f;
    private readonly record struct Exercise(string Name, Vector3 Point, float Speed);
    private static readonly Exercise[] Exercises =
    [
        new("Слалом между конусами", new Vector3(-69, .88f, 0), 0),
        new("Торможение в повороте", new Vector3(81, .88f, -75), 90),
        new("Скоростная дуга", new Vector3(87, .88f, -75), 105),
        new("Перестроение трафика", new Vector3(-126, .88f, 79), 0),
        new("Разгон до 200 км/ч", new Vector3(RunwayStart, .88f, RunwayZ), 0),
    ];
    private static readonly string[] DrivingActions = ["accelerate", "brake", "left", "right", "handbrake", "boost", "touch_boost"];
    private readonly List<(RigidBody3D Body, Transform3D Start)> cones = [];
    private readonly TrafficLaneChange demoLane = new(3.2f);
    private PlayerCar car = null!;
    private TrafficVehicle? demoSuv, demoTruck;
    private StandardMaterial3D track = null!;
    private Node3D groundSurface = null!;
    private Godot.Environment sky = null!;
    private DirectionalLight3D sun = null!;
    private Camera3D camera = null!;
    private VehicleTuningPanel tuningPanel = null!;
    private StreetWeatherEffects? weatherEffects;
    private Label telemetry = null!, gripTelemetry = null!;
    private int exercise;
    private float demoDistance, elapsed;
    private bool restart, wet, dirt;
    internal Drive View { get; set; } = null!;

    public override void _Ready()
    {
        BuildCourse();
        car = new PlayerCar { Name = "Car", StreetMode = true, Handling = CarHandling.Parabola, IsLabAsphalt = PavedAt };
        car.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(car);
        var ui = new CanvasLayer { Name = "TuningHud" };
        AddChild(ui);
        var screen = new Control { Name = "Screen", MouseFilter = Control.MouseFilterEnum.Ignore };
        ui.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        BuildCourseControls(screen);
        tuningPanel = new VehicleTuningPanel { Name = "TuningPanel", Car = car };
        screen.AddChild(tuningPanel);
        GetWindow().MinSize = new Vector2I(860, 560);
        GetWindow().FocusExited += ReleaseInputs;
        camera = View.GetNode<Camera3D>("Chase");
        GetViewport().SizeChanged += FrameCamera;
        FrameCamera();
        if (DisplayServer.GetName() != "headless")
        {
            weatherEffects = new StreetWeatherEffects { Name = "LabWeather", SkidMarkLift = .033f };
            AddChild(weatherEffects);
        }
        ResetExercise();
        View.FollowPlayer(car, 0, true);
    }

    public override void _ExitTree()
    {
        GetWindow().FocusExited -= ReleaseInputs;
        GetViewport().SizeChanged -= FrameCamera;
    }

    private void FrameCamera()
    {
        var viewport = GetViewport().GetVisibleRect().Size;
        if (viewport.Y <= 0) return;
        var height = 2 * camera.Near * Mathf.Tan(Mathf.DegToRad(camera.Fov * .5f));
        var coveredWidth = Mathf.Min(viewport.X, -tuningPanel.OffsetLeft);
        // Сдвиг проекции оставляет камеру на оси машины.
        var offset = new Vector2(height * coveredWidth / (2 * viewport.Y), -height * .075f);
        camera.SetFrustum(height, offset, camera.Near, camera.Far);
    }

    public override void _PhysicsProcess(double delta)
    {
        var p = car.Position;
        var runway = Mathf.Abs(p.Z - RunwayZ) < 34;
        if (restart || !p.IsFinite() || p.X < -226 || p.X > (runway ? RunwayEnd + 28 : 226) ||
            Mathf.Abs(p.Z) > (runway ? 163 : 136) || p.Y < -6 ||
            Input.IsActionJustPressed("recover") && car.DrivingInputEnabled)
        {
            ResetExercise();
            View.FollowPlayer(car, 0, true);
        }
        var dt = (float)delta;
        elapsed += dt;
        if (demoSuv != null) StepTraffic(dt);
        View.FollowPlayer(car, dt, false);
        weatherEffects?.Follow(camera);
        weatherEffects?.Spray(dt, car, 1);
        var horizontal = new Vector2(car.LinearVelocity.X, car.LinearVelocity.Z).Length();
        var grip = car.Grip.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
        telemetry.Text = $"{horizontal * 3.6f:0} км/ч   ·   Занос {Mathf.RadToDeg(car.Slip):0.0}°   ·   {elapsed:0.0} с";
        gripTelemetry.Text = $"Зацеп шин ×{grip}";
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
        var options = new VBoxContainer();
        var course = new OptionButton { Name = "Exercise", FocusMode = Control.FocusModeEnum.None };
        course.AccessibilityName = "Упражнение";
        foreach (var item in Exercises) course.AddItem(item.Name);
        course.ItemSelected += index => { exercise = (int)index; restart = true; };
        options.AddChild(course);
        var conditions = new HBoxContainer();
        conditions.AddThemeConstantOverride("separation", 10);
        AddCondition(conditions, "Weather", "Погода", "Сухо", "Дождь", selected => { wet = selected; ApplyConditions(); });
        AddCondition(conditions, "Surface", "Покрытие", "Асфальт", "Грунт", selected => { dirt = selected; ApplyConditions(); });
        options.AddChild(conditions);
        top.AddChild(options);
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
        gripTelemetry = new Label { Name = "GripTelemetry", Text = "Зацеп шин ×1" };
        gripTelemetry.AddThemeColorOverride("font_color", new Color("#b5ccc8"));
        status.AddChild(gripTelemetry);
        var keys = new Label { Text = "WASD или стрелки · пробел — ручник · газ + Shift — нитро" };
        keys.AddThemeColorOverride("font_color", new Color("#b5ccc8"));
        status.AddChild(keys);
        bottom.AddChild(status);
        screen.AddChild(bottom);
        bottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        bottom.OffsetLeft = 18;
        bottom.OffsetBottom = -18;
        bottom.OffsetTop = -123;
    }

    private static void AddCondition(HBoxContainer row, string name, string title, string first, string second, Action<bool> change)
    {
        var group = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        group.AddChild(new Label { Text = title });
        var choice = new OptionButton { Name = name, FocusMode = Control.FocusModeEnum.None, AccessibilityName = title };
        choice.AddItem(first);
        choice.AddItem(second);
        choice.ItemSelected += index => change(index == 1);
        group.AddChild(choice);
        row.AddChild(group);
    }

    private void ApplyConditions()
    {
        car.Wetness = wet ? 1 : 0;
        groundSurface.Name = dirt ? "terrainLab" : "LabGround";
        var dryColor = new Color(dirt ? "#8c7358" : "#4e5558");
        var wetColor = new Color(dirt ? "#635344" : "#343f43");
        track.AlbedoColor = wet ? wetColor : dryColor;
        track.Roughness = wet && !dirt ? .38f : .91f;
        sky.BackgroundColor = new Color(wet ? "#6a7c87" : "#7797a5");
        sun.LightEnergy = wet ? .88f : 1.28f;
        weatherEffects?.SetRain(wet ? .85f : 0, 1, camera);
    }

    internal static void ReleaseInputs()
    {
        foreach (var action in DrivingActions) Input.ActionRelease(action);
    }

    private static bool PavedAt(Vector3 point)
    {
        if (point.X is >= RunwayWest and <= RunwayEnd && Mathf.Abs(point.Z - RunwayZ) <= RunwayHalfWidth) return true;
        if (Mathf.Abs(point.X) <= PadWidth / 2 && Mathf.Abs(point.Z) <= PadDepth / 2) return true;
        var arc = new Vector2(Mathf.Max(0, Mathf.Abs(point.X) - RingHalfStraight), point.Z).Length();
        return Mathf.Abs(arc - RingRadius) <= RingHalfWidth;
    }

    private void BuildCourse()
    {
        track = Paint("#4e5558");
        sun = new DirectionalLight3D { RotationDegrees = new Vector3(-54, -32, 0), LightEnergy = 1.28f, ShadowEnabled = true };
        AddChild(sun);
        sky = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("#7797a5"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("#d3e2ea"), AmbientLightEnergy = .57f,
        };
        AddChild(new WorldEnvironment { Environment = sky });
        var fieldSize = new Vector3(2780, 1, 360);
        Pad(new Vector3(1105, 0, 0), fieldSize.X, fieldSize.Z, Paint("#425a40"));
        groundSurface = new Node3D { Name = "LabGround" };
        var ground = new StaticBody3D { Position = new Vector3(1105, -.5f, 0) };
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = fieldSize } });
        groundSurface.AddChild(ground);
        AddChild(groundSurface);

        var route = new List<Vector3>();
        for (int end = 0; end < 2; end++)
        for (int i = 0; i <= 56; i++)
        {
            var angle = -Mathf.Pi / 2 + end * Mathf.Pi + i * Mathf.Pi / 56;
            route.Add(new Vector3((end == 0 ? RingHalfStraight : -RingHalfStraight) + RingRadius * Mathf.Cos(angle),
                .014f, RingRadius * Mathf.Sin(angle)));
        }
        var edge = Paint("#c9d1c5");
        Strip(route, RingHalfWidth + .3f, edge, 0);
        Strip(route, RingHalfWidth, track, .008f);
        Strip(route, .065f, Paint("#9ea9a3"), .013f);
        Pad(new Vector3(0, .018f, 0), 158, 32, edge);
        Pad(new Vector3(0, .027f, 0), PadWidth, PadDepth, track);
        Pad(new Vector3(-66, .036f, 0), .22f, 27, edge);
        Pad(new Vector3(63, .036f, 0), .22f, 27, edge);
        Pad(new Vector3(81, .036f, -75), .19f, 17, Paint("#eab16e"));
        for (int i = 0; i < 10; i++) AddCone(new Vector3(-53 + i * 11.6f, .29f, i % 2 == 0 ? -.35f : .35f));
        BuildRunway(edge);
    }

    private void BuildRunway(Material edge)
    {
        var center = (RunwayWest + RunwayEnd) / 2;
        var length = RunwayEnd - RunwayWest;
        Pad(new Vector3(center, .017f, RunwayZ), length, RunwayHalfWidth * 2 + .45f, edge);
        Pad(new Vector3(center, .024f, RunwayZ), length, RunwayHalfWidth * 2, track);
        Pad(new Vector3(RunwayStart, .033f, RunwayZ), .36f, RunwayHalfWidth * 2, edge);
        Pad(new Vector3(RunwayEnd - 35, .033f, RunwayZ), .6f, RunwayHalfWidth * 2, Paint("#eab16e"));
        var post = new BoxMesh { Size = new Vector3(.35f, 1.3f, .35f), Material = edge };
        for (float x = RunwayStart; x < RunwayEnd - 10; x += 50)
        {
            for (int side = -1; side <= 1; side += 2)
                AddChild(new MeshInstance3D { Mesh = post, Position = new Vector3(x, .65f, RunwayZ + side * (RunwayHalfWidth + 1.8f)) });
            Pad(new Vector3(x + 25, .032f, RunwayZ), 10, .09f, edge);
        }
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
