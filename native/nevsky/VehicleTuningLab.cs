using System;
using System.Collections.Generic;
using Godot;

public partial class VehicleTuningLab : Node3D
{
    private const float RunwayZ = -127, RunwayStart = -120, RunwayEnd = 2460, RunwayHalfWidth = 12;
    private const float RunwayWest = RunwayStart - 32, RingHalfStraight = 108, RingRadius = 75, RingHalfWidth = 9;
    private const float PadWidth = 157.4f, PadDepth = 31.4f;
    private const float AidLampHold = .25f;
    private static readonly Color ReadoutMuted = new("#b5ccc8"), ReadoutAccent = new("#a6efce"),
        LampActive = new("#ffd285"), LampPaused = new("#bfe7ee");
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
    private Label speedReadout = null!, rpmReadout = null!, gearReadout = null!;
    private Label absLamp = null!, espLamp = null!;
    private ProgressBar rpmMeter = null!;
    private float absLampTime, espCorrectionLampTime, tractionLampTime;
    private int exercise;
    private float demoDistance, elapsed;
    private bool restart, wet, dirt;
    private StreetAudioSynth? rx7Audio;
    private AudioStreamPlayer? rx7Player;
    private AudioStreamGeneratorPlayback? rx7Playback;
    private readonly Vector2[] audioBuffer = new Vector2[StreetAudioSynth.BufferSize];
    internal Drive View { get; set; } = null!;
    internal Rx7DriveAxle? Rx7Axle { get; init; }
    internal bool Rx7CombinedTyres { get; init; }
    internal Rx7Differential RearDifferential { get; init; }
    internal Rx7EspMode Rx7Esp { get; init; }
    internal bool Rx7Abs { get; init; }
    internal bool Rx7AdaptiveGears { get; init; }

    public override void _Ready()
    {
        BuildCourse();
        car = new PlayerCar
        {
            Name = "Car", StreetMode = true, Handling = CarHandling.Parabola, IsLabAsphalt = PavedAt,
            Rx7 = Rx7Axle is { } axle ? new Rx7Powertrain(axle) : null,
            Rx7CombinedTyres = Rx7CombinedTyres,
            RearDifferential = RearDifferential,
            Rx7Esp = Rx7Esp,
            Rx7Abs = Rx7Abs,
            Rx7AdaptiveGears = Rx7AdaptiveGears,
        };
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
        if (car.Rx7 != null && DisplayServer.GetName() != "headless") StartRx7Audio();
        SetProcess(rx7Audio != null);
        ResetExercise();
        View.FollowPlayer(car, 0, true);
    }

    private void StartRx7Audio()
    {
        rx7Audio = new StreetAudioSynth();
        rx7Player = new AudioStreamPlayer
        {
            Name = "Rx7Audio",
            Stream = new AudioStreamGenerator { MixRate = StreetAudioSynth.SampleRate, BufferLength = .08f },
        };
        AddChild(rx7Player);
        rx7Player.Play();
        rx7Playback = (AudioStreamGeneratorPlayback)rx7Player.GetStreamPlayback();
    }

    public override void _Process(double delta)
    {
        if (rx7Audio == null || rx7Playback == null) return;
        FeedRx7Audio(rx7Audio, (float)delta);
        while (rx7Playback.GetFramesAvailable() >= audioBuffer.Length)
        {
            rx7Audio.Fill(audioBuffer);
            if (!rx7Playback.PushBuffer(audioBuffer)) break;
        }
    }

    internal void FeedRx7Audio(StreetAudioSynth synth, float dt)
    {
        var speed = car.LinearVelocity.Dot(-car.GlobalBasis.Z);
        var input = new DriveAudioInput(speed, car.AudioThrottle, car.Grounded, car.DriftAngle, car.Wetness,
            car.OffRoad, car.Boosting, car.Impact, car.RearBrakeForce, car.Rx7?.Frame);
        synth.SetFrame(input, default, 0, 0, [], 0, new DriveAudioMix(.7f, 1, .42f), dt);
    }

    public override void _ExitTree()
    {
        GetWindow().FocusExited -= ReleaseInputs;
        GetViewport().SizeChanged -= FrameCamera;
        rx7Player?.Stop();
        rx7Playback?.Dispose();
        rx7Playback = null;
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
        var speedText = $"{horizontal * 3.6f:0} км/ч";
        var courseText = $"Занос {Mathf.RadToDeg(car.DriftAngle):0.0}°   ·   {elapsed:0.0} с";
        telemetry.Text = car.Rx7 != null ? courseText : $"{speedText}   ·   {courseText}";
        gripTelemetry.Text = $"Зацеп шин ×{grip}";
        if (car.Rx7 != null) UpdateInstruments(speedText, dt);
    }

    private void ResetExercise()
    {
        restart = false;
        elapsed = demoDistance = 0;
        absLampTime = espCorrectionLampTime = tractionLampTime = 0;
        var start = Exercises[exercise];
        car.StartExercise(start.Point, -Mathf.Pi / 2, start.Speed / 3.6f);
        rx7Audio?.ResetDrive();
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

        var rx7 = car.Rx7 != null;
        var bottom = new PanelContainer { Name = "CourseStatus" };
        var bottomStyle = VehicleTuningPanel.Plate();
        if (rx7) bottomStyle.ContentMarginTop = bottomStyle.ContentMarginBottom = 8;
        bottom.AddThemeStyleboxOverride("panel", bottomStyle);
        var status = new VBoxContainer();
        if (rx7) status.AddChild(BuildInstruments());
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 12);
        telemetry = new Label { Name = "Telemetry", Text = rx7 ? "Занос — · — с" : "Скорость — · занос —",
            CustomMinimumSize = new Vector2(rx7 ? 168 : 252, 0) };
        var reset = new Button { Name = "Repeat", Text = "Повторить старт · R", FocusMode = Control.FocusModeEnum.None };
        reset.Pressed += () => restart = true;
        actions.AddChild(telemetry);
        gripTelemetry = new Label { Name = "GripTelemetry", Text = "Зацеп шин ×1" };
        gripTelemetry.AddThemeColorOverride("font_color", ReadoutMuted);
        if (rx7)
        {
            gripTelemetry.AddThemeFontSizeOverride("font_size", 13);
            actions.AddChild(gripTelemetry);
        }
        actions.AddChild(reset);
        status.AddChild(actions);
        if (!rx7) status.AddChild(gripTelemetry);
        var keys = new Label { Text = "WASD или стрелки · пробел — ручник · газ + Shift — нитро" };
        keys.AddThemeColorOverride("font_color", ReadoutMuted);
        if (rx7) keys.AddThemeFontSizeOverride("font_size", 13);
        status.AddChild(keys);
        bottom.AddChild(status);
        screen.AddChild(bottom);
        bottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        bottom.OffsetLeft = 18;
        bottom.OffsetBottom = -18;
        bottom.OffsetTop = rx7 ? -18 : -123;
        if (rx7) bottom.GrowVertical = Control.GrowDirection.Begin;
    }

    private HBoxContainer BuildInstruments()
    {
        var instruments = new HBoxContainer { Name = "Rx7Instruments" };
        instruments.AddThemeConstantOverride("separation", 7);
        speedReadout = InstrumentLabel("Rx7Speed", "— км/ч", 74, 16);
        instruments.AddChild(speedReadout);
        var tachometer = new VBoxContainer();
        tachometer.AddThemeConstantOverride("separation", 0);
        rpmReadout = InstrumentLabel("Rx7Rpm", "— об/мин", 88, 14);
        tachometer.AddChild(rpmReadout);
        rpmMeter = new ProgressBar { Name = "Rx7RpmMeter", AccessibilityName = "Обороты двигателя", ShowPercentage = false,
            MaxValue = Rx7Powertrain.Redline, CustomMinimumSize = new Vector2(0, 3), MouseFilter = Control.MouseFilterEnum.Ignore };
        rpmMeter.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color("#365358") });
        rpmMeter.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = ReadoutAccent });
        tachometer.AddChild(rpmMeter);
        instruments.AddChild(tachometer);
        gearReadout = InstrumentLabel("Rx7Gear", "Передача —", 78, 14);
        gearReadout.AddThemeColorOverride("font_color", ReadoutAccent);
        instruments.AddChild(gearReadout);
        if (car.Rx7CombinedTyres)
        {
            absLamp = InstrumentLabel("Rx7AbsLamp", "АБС", 79, 13);
            espLamp = InstrumentLabel("Rx7EspLamp", "ЕСП", 103, 13);
            instruments.AddChild(absLamp);
            instruments.AddChild(espLamp);
        }
        return instruments;
    }

    private static Label InstrumentLabel(string name, string text, float width, int fontSize)
    {
        var label = new Label { Name = name, Text = text, CustomMinimumSize = new Vector2(width, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        return label;
    }

    private void UpdateInstruments(string speedText, float dt)
    {
        speedReadout.Text = speedText;
        rpmReadout.Text = $"{car.Rx7Rpm:0} об/мин";
        rpmMeter.Value = car.Rx7Rpm;
        gearReadout.Text = car.Rx7Gear switch
        {
            < 0 => "Передача R",
            0 => "Передача —",
            _ => $"Передача {car.Rx7Gear}"
        };
        if (!car.Rx7CombinedTyres) return;

        absLampTime = car.Rx7Abs ? LampTime(car.Rx7AbsReleasing, absLampTime, dt) : 0;
        SetAidLamp(absLamp, !car.Rx7Abs ? "АБС · выкл." : absLampTime > 0 ? "АБС · сброс" : "АБС",
            absLampTime > 0 ? LampActive : ReadoutMuted);
        var autoDrift = car.Rx7Esp == Rx7EspMode.Auto && car.Rx7DriftIntent;
        var espEnabled = car.Rx7Esp != Rx7EspMode.Off && !autoDrift;
        espCorrectionLampTime = espEnabled ? LampTime(car.Rx7EspCorrecting, espCorrectionLampTime, dt) : 0;
        tractionLampTime = espEnabled ? LampTime(car.Rx7TractionLimited, tractionLampTime, dt) : 0;
        if (!espEnabled)
            SetAidLamp(espLamp, autoDrift ? "ЕСП · дрифт" : "ЕСП · выкл.", autoDrift ? LampPaused : ReadoutMuted);
        else if (espCorrectionLampTime > 0 || tractionLampTime > 0)
            SetAidLamp(espLamp, espCorrectionLampTime > 0 ? "ЕСП · коррекция" : "ЕСП · тяга", LampActive);
        else
            SetAidLamp(espLamp, car.Rx7EspRecovering ? "ЕСП · возврат" : "ЕСП", car.Rx7EspRecovering ? LampPaused : ReadoutMuted);
    }

    private static float LampTime(bool active, float remaining, float dt) =>
        active ? AidLampHold : Mathf.Max(0, remaining - dt);

    private static void SetAidLamp(Label lamp, string text, Color color)
    {
        if (lamp.Text == text && lamp.HasThemeColorOverride("font_color")) return;
        lamp.Text = text;
        lamp.AddThemeColorOverride("font_color", color);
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
