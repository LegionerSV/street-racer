using System;
using System.Linq;
using Godot;

internal readonly record struct DriverControls(float Steering, float Throttle, float Brake);
internal enum TyreSurface { Dry, Wet, Dirt }
internal readonly record struct TyreSlip(Vector3 Position, float Strength, TyreSurface Surface, Vector3 Normal, float Skid);

public partial class PlayerCar : RigidBody3D
{
    private const float FrontTyreStiffness = 2100;
    private const float RearTyreStiffness = 2200;
    private const float Rx7TyreStiffness = 4200;
    private const float Rx7AerodynamicDrag = .336f, Rx7RollingResistance = .012f, LooseRollingDrag = 175;
    private static readonly Vector3 ExhaustExit = new(.55f, -.485f, 2.16f);
    private const string NitroFlameShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, shadows_disabled;

        void fragment() {
            float t = 1.0 - UV.y;
            float phase = TIME * 26.0;
            float wobble = (sin(14.0 * t - phase) * 0.13 + sin(31.0 * t + phase * 0.6) * 0.065) * t;
            float width = (0.53 + 0.49 * sin(t * PI)) * pow(1.0 - t, 0.70);
            float edge = abs(UV.x * 2.0 - 1.0 - wobble);
            float end = 0.81 + sin(phase * 0.77) * 0.085 + sin(phase * 1.57) * 0.06;
            float body = 1.0 - smoothstep(width * 0.30, max(width, 0.015), edge);
            float core = (1.0 - smoothstep(0.0, max(width * 0.58, 0.015), edge)) * (1.0 - t * 0.85);
            vec3 outside = mix(vec3(0.10, 0.43, 0.97), vec3(1.0, 0.36, 0.10), smoothstep(0.45, 0.97, t));
            vec3 color = mix(outside, vec3(0.84, 0.97, 1.0), core);
            ALBEDO = color;
            EMISSION = color * (0.13 + core * 0.50);
            ALPHA = body * smoothstep(0.0, 0.075, t) * (1.0 - smoothstep(end - 0.17, end, t));
        }
        """;
    private readonly record struct TyreContact(Vector3 Point, Vector3 Normal, float Load, float Grip, bool Front, int Wheel, bool Asphalt);
    private readonly record struct CombinedContact(TyreContact Tyre, Vector3 Tangent, Vector3 Across, Vector2 Speed)
    {
        internal Rx7TyreModel.Contact Model(float lateralAssist) => new(Speed, Tyre.Load, Tyre.Grip, Tyre.Front, lateralAssist);
    }
    private readonly Node3D[] wheels = new Node3D[4];
    private readonly Vector3[] mounts = new Vector3[4];
    internal readonly WheelSpray[] WaterSpray = new WheelSpray[4];
    internal readonly TyreSlip[] TyreSlips = new TyreSlip[4];
    private PhysicsRayQueryParameters3D query = null!;
    private float steering;
    private float wheelRadius;
    private readonly float[] roll = new float[4];
    private readonly float[] wheelAngular = new float[4];
    private readonly Rx7WheelMotion[] rx7Wheels = new Rx7WheelMotion[4];
    private readonly float[] rx7BrakePressure = [1, 1, 1, 1], rx7Brakes = new float[4];
    private readonly Rx7DriverAids rx7Aids = new();
    private Rx7Stability rx7Stability = Rx7Stability.Idle;
    private float rx7TractionTorque = float.PositiveInfinity;
    private bool streetTractionLimited;
    private float lastRoadSpeed, roadAcceleration;
    private int rearLeftWheel, rearRightWheel;
    private Node3D? brakeLamps;
    private SpotLight3D? beam;
    private Node3D? nitroJets;
    private CpuParticles3D? nitroPurge;
    internal bool StreetMode { get; init; }
    internal DriverControls? ComputerControls { get; set; }
    internal CarHandling Handling { get; set; } = CarHandling.Road;
    internal Rx7Powertrain? Rx7 { get; init; }
    internal bool Rx7CombinedTyres { get; init; }
    internal Rx7Differential RearDifferential { get; set; }
    internal Rx7EspMode Rx7Esp { get; set; }
    internal bool Rx7Abs { get; set; }
    internal bool Rx7AdaptiveGears { get; init; }
    internal bool Rx7DriftIntent => rx7Aids.IntentionalDrift;
    internal float DriftAngle
    {
        get
        {
            if (!Rx7CombinedTyres) return Slip;
            var axle = (mounts[rearLeftWheel] + mounts[rearRightWheel]) * .5f;
            var velocity = LinearVelocity + AngularVelocity.Cross(GlobalBasis * (axle - CenterOfMass));
            return Mathf.Atan2(velocity.Dot(GlobalBasis.X), Mathf.Max(.75f, Mathf.Abs(velocity.Dot(GlobalBasis.Z))));
        }
    }
    internal bool Rx7EspActive => Rx7EspAuthority > 0;
    internal float Rx7EspAuthority => Rx7CombinedTyres ? rx7Aids.EspAuthority(Rx7Esp) : 0;
    internal bool Rx7EspRecovering => Rx7CombinedTyres && Rx7Esp == Rx7EspMode.Auto && !rx7Aids.EntryCandidate &&
        !Rx7DriftIntent && Rx7EspAuthority < 1;
    internal float Rx7EspBrake => rx7Stability.Brake;
    internal bool Rx7EspCorrecting => rx7Stability.Brake > 0 || rx7Stability.TorqueScale < 1;
    internal bool Rx7TractionLimited => Rx7?.TractionLimited ?? streetTractionLimited;
    internal bool Rx7AbsReleasing { get; private set; }
    internal int Rx7Gear => Rx7?.Frame.Gear ?? 0;
    internal float Rx7Rpm => Rx7?.Frame.Rpm ?? 0;
    internal float Rx7CoupledRpm => Rx7?.DrivenRpm ?? 0;
    internal int Rx7EarlyShifts => Rx7?.EarlyShifts ?? 0;
    private Rx7DriveAxle DriveAxle => Rx7?.Axle ?? Rx7DriveAxle.Rear;
    private bool SimulatedWheelRotation => Rx7 != null || Rx7CombinedTyres;
    private bool UsesRearDifferential => Rx7CombinedTyres && DriveAxle == Rx7DriveAxle.Rear &&
        RearDifferential != Rx7Differential.EqualTorque;
    internal bool DrivingInputEnabled { get; set; } = true;
    internal float Wetness { get; set; }
    internal float RainIntensity { get; set; }
    internal Func<Vector3, float?>? WaterLevel { get; init; }
    internal Func<Vector3, bool>? IsLabAsphalt { get; init; }
    internal bool InTunnel { get; set; }
    internal float WaterDepth { get; private set; }
    internal bool TouchingWater { get; private set; }
    internal float Nitro { get; private set; } = 1;
    internal bool Boosting { get; private set; }
    internal float Slip { get; private set; }
    internal bool OffRoad { get; private set; }
    internal float Grip => CityWeather.AsphaltGrip(Wetness) * (StreetMode && OffRoad ? .58f : 1);
    internal bool BodyContact { get; private set; }
    internal (Vector3 Point, Vector3 SurfaceNormal, Vector3 Tangent)? GuardrailScrape { get; private set; }
    internal float Impact { get; private set; }
    internal float AudioThrottle { get; private set; }
    internal float RearBrakeForce { get; private set; }
    private bool exhausted;
    private bool driven;
    private Vector3 beforeStep;
    public bool Grounded { get; private set; }

    public override void _Ready()
    {
        Mass = 1200;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = Vector3.Down * .36f;
        Inertia = new Vector3(1700, 2100, 760);
        AngularDamp = .65f;
        LinearDamp = Rx7 != null ? 0 : StreetMode ? .015f : .02f;
        if (StreetMode) LinearDampMode = DampMode.Replace;
        CanSleep = false;
        ContinuousCd = true;
        CollisionLayer = ComputerControls.HasValue ? 4u : 2u;
        CollisionMask = ComputerControls.HasValue ? 7u : StreetMode ? 5u : 1u;
        MaxContactsReported = 12;
        ContactMonitor = StreetMode && !ComputerControls.HasValue;
        PhysicsMaterialOverride = new PhysicsMaterial { Friction = .22f, Bounce = .02f };
        using var chassis = new BoxShape3D { Size = new Vector3(1.76f, .60f, 4.22f) };
        AddChild(new CollisionShape3D { Shape = chassis });
        for (int i = 0; i < wheels.Length; i++)
        {
            wheels[i] = (Node3D)FindChild("Wheel" + i, true, false);
            var pivot = ToLocal(wheels[i].GlobalPosition);
            mounts[i] = new Vector3(pivot.X, .05f, pivot.Z);
            if (pivot.Z >= 0)
            {
                if (pivot.X < 0) rearLeftWheel = i;
                else rearRightWheel = i;
            }
        }
        wheelRadius = wheels[0].FindChildren("*", "MeshInstance3D", true, false)
            .OfType<MeshInstance3D>().Select(mesh => mesh.GetAabb().Size.Y * .5f)
            .Where(radius => radius > 0).DefaultIfEmpty(.37f).Max();
        query = PhysicsRayQueryParameters3D.Create(Vector3.Zero, Vector3.Down, 1);
        query.HitBackFaces = true;
        brakeLamps = FindChild("BrakeLights", true, false) as Node3D;
        if (brakeLamps != null && FindChild("sport-coupe-taillight-lens-*", true, false) != null)
            brakeLamps.Position += Vector3.Back * .028f;
        brakeLamps?.Hide();
        (FindChild("LeftIndicator", true, false) as Node3D)?.Hide();
        (FindChild("RightIndicator", true, false) as Node3D)?.Hide();
        if (StreetMode && !ComputerControls.HasValue)
        {
            beam = new SpotLight3D
            {
                Name = "Headlight", Position = new Vector3(0, -.12f, -2.21f),
                RotationDegrees = new Vector3(-3, 0, 0), SpotRange = 55, SpotAngle = 23,
                LightColor = new Color(.91f, .95f, 1), LightEnergy = 2.65f, Visible = false
            };
            AddChild(beam);
            if (DisplayServer.GetName() != "headless")
            {
                AddNitroFlame();
                AddNitroPurge();
            }
        }
    }

    internal void SetHeadlight(bool enabled, bool shadows)
    {
        if (beam == null) return;
        beam.Visible = enabled;
        beam.ShadowEnabled = shadows;
    }

    internal void ShowBrake(bool braking)
    {
        if (brakeLamps != null) brakeLamps.Visible = braking;
    }

    private void AddNitroFlame()
    {
        var outlet = new Node3D { Name = "ExhaustOutlet", Position = ExhaustExit };
        AddChild(outlet);
        AddPipePart("ExhaustPipe", .061f, .21f, -.105f, new Color("#7d8286"), .65f);
        AddPipePart("ExhaustOpening", .048f, .006f, .003f, new Color("#16171a"), 0);

        nitroJets = new Node3D { Name = "NitroJets", Visible = false };
        outlet.AddChild(nitroJets);
        const float length = .85f;
        var flame = new QuadMesh
        {
            Size = new Vector2(.27f, length),
            Material = new ShaderMaterial { Shader = new Shader { Code = NitroFlameShader }, RenderPriority = 1 }
        };
        foreach (var roll in new[] { -Mathf.Pi / 4, Mathf.Pi / 4 })
        {
            var basis = new Basis(Vector3.Back, roll) * new Basis(Vector3.Right, Mathf.Pi / 2);
            nitroJets.AddChild(new MeshInstance3D
            {
                Mesh = flame, Transform = new Transform3D(basis, Vector3.Back * (length / 2 + .002f)),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        void AddPipePart(string name, float radius, float height, float z, Color color, float metal)
        {
            outlet.AddChild(new MeshInstance3D
            {
                Name = name, Position = new Vector3(0, 0, z), RotationDegrees = new Vector3(90, 0, 0),
                Scale = new Vector3(1, 1, .77f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Mesh = new CylinderMesh
                {
                    TopRadius = radius, BottomRadius = radius, Height = height, RadialSegments = 18, Rings = 1,
                    Material = new StandardMaterial3D { AlbedoColor = color, Roughness = .39f, Metallic = metal }
                }
            });
        }
    }

    private void AddNitroPurge()
    {
        var softEdge = new GradientTexture2D
        {
            Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
            Gradient = new Gradient
            {
                Offsets = [0, .35f, 1], Colors = [Colors.White, new Color(1, 1, 1, .6f), new Color(1, 1, 1, 0)]
            }
        };
        var material = new StandardMaterial3D
        {
            AlbedoTexture = softEdge, VertexColorUseAsAlbedo = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true
        };
        var growth = new Curve();
        growth.AddPoint(new Vector2(0, .24f));
        growth.AddPoint(new Vector2(1, 1));
        nitroPurge = new CpuParticles3D
        {
            Name = "NitroPurge", Emitting = false, Amount = 32, Lifetime = .65,
            Mesh = new QuadMesh { Size = new Vector2(.85f, .85f), Material = material },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Points,
            EmissionPoints = [ExhaustExit],
            Direction = new Vector3(0, .22f, 1), Spread = 14, Gravity = Vector3.Up * .9f,
            InitialVelocityMin = 1.65f, InitialVelocityMax = 2.6f,
            ScaleAmountMin = .68f, ScaleAmountMax = 1, ScaleAmountCurve = growth,
            ColorRamp = new Gradient
            {
                Colors = [new Color(.82f, .85f, .88f, .67f), new Color(.82f, .85f, .88f, 0)]
            }
        };
        AddChild(nitroPurge);
    }

    internal void HideNitro()
    {
        nitroJets?.Hide();
        if (nitroPurge != null) nitroPurge.Emitting = false;
    }

    public override void _ExitTree() => query?.Dispose();

    public void ResetPose(Vector3 point, float yaw)
    {
        GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), point);
        if (IsInsideTree())
            PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.Transform, GlobalTransform);
        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
        ResetPhysicsInterpolation();
        steering = 0;
        Array.Clear(roll);
        Array.Clear(wheelAngular);
        Rx7?.Reset(0);
        Array.Clear(rx7Wheels);
        Array.Fill(rx7BrakePressure, 1);
        Array.Clear(rx7Brakes);
        rx7Aids.Reset();
        rx7Stability = Rx7Stability.Idle;
        rx7TractionTorque = float.PositiveInfinity;
        streetTractionLimited = false;
        lastRoadSpeed = roadAcceleration = 0;
        Rx7AbsReleasing = false;
        Grounded = false;
        WaterDepth = 0;
        TouchingWater = InTunnel = false;
        Array.Clear(WaterSpray);
        Array.Clear(TyreSlips);
        driven = false;
        Impact = 0;
        AudioThrottle = 0;
        HideNitro();
    }

    internal void StartExercise(Vector3 point, float yaw, float speed)
    {
        ResetPose(point, yaw);
        LinearVelocity = -GlobalBasis.Z * speed;
        lastRoadSpeed = speed;
        if (SimulatedWheelRotation) Array.Fill(wheelAngular, speed / wheelRadius);
        Rx7?.Reset(speed / wheelRadius);
        driven = speed > 0;
        Nitro = 1;
        Boosting = exhausted = false;
    }

    internal void MoveOnRoute(Vector3 point, float yaw, float speed, float dt)
    {
        GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), point);
        for (int i = 0; i < wheels.Length; i++) RotateWheel(i, 0, speed / wheelRadius, dt);
    }

    private void RotateWheel(int index, float angle, float angularSpeed, float dt)
    {
        var front = mounts[index].Z < 0;
        roll[index] -= angularSpeed * dt;
        wheels[index].Rotation = new Vector3(0, front ? -angle : 0, 0);
        wheels[index].RotateObjectLocal(Vector3.Right, roll[index]);
    }

    internal (float Angle, float DesiredYaw) SteeringFor(float input, float speed, float grip, bool handbrake, CarHandling? basis = null)
    {
        var handling = basis ?? Handling;
        var angle = input * handling.SteeringLimit(speed, grip, handbrake);
        var desiredYaw = -Mathf.Tan(angle) * speed / 2.75f;
        if (handbrake) return (angle, -input * speed / (11 + Mathf.Abs(speed) * .4f) * 1.5f);

        var wheelAngle = angle;
        if (speed > 3)
        {
            var tyreCompensation = -desiredYaw * Mass / 2.75f *
                (1.4f / (2 * FrontTyreStiffness) - 1.35f / (2 * RearTyreStiffness));
            wheelAngle = Mathf.Clamp(angle + tyreCompensation, -.61f, .61f);
        }
        if (speed > 0 && handling.Curve is { } curve)
        {
            var reduction = Mathf.Abs(input) * curve.Reduction(speed);
            wheelAngle = Mathf.MoveToward(wheelAngle, 0, reduction);
            desiredYaw = -Mathf.Tan(Mathf.MoveToward(angle, 0, reduction)) * speed / 2.75f;
        }
        return (wheelAngle, desiredYaw);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Freeze) return;
        var dt = (float)delta;
        var combined = StreetMode ? Handling.CombinedGrip : 0;
        var forward = -GlobalBasis.Z;
        var right = GlobalBasis.X;
        var velocity = LinearVelocity;
        beforeStep = velocity;
        float speed = velocity.Dot(forward);
        var playerInput = DrivingInputEnabled && !ComputerControls.HasValue;
        bool keyboardBoost = StreetMode && playerInput && Input.IsActionPressed("boost");
        bool touchBoost = StreetMode && playerInput && Input.IsActionPressed("touch_boost");
        float throttleAmount = ComputerControls?.Throttle ?? (playerInput && (Input.IsActionPressed("accelerate") || touchBoost) ? 1 : 0);
        float brakeAmount = ComputerControls?.Brake ?? (playerInput && Input.IsActionPressed("brake") ? 1 : 0);
        bool throttle = throttleAmount > 0, brake = brakeAmount > 0;
        bool serviceBrake = brake && speed > 1;
        driven |= throttle || brake;
        var grip = Grip;
        Slip = Mathf.Atan2(velocity.Dot(right), Mathf.Abs(speed) + .1f);
        bool handbrake = playerInput && Input.IsActionPressed("handbrake");
        AudioThrottle = ComputerControls?.Throttle ?? (brake ? speed <= 1 && speed > -12 ? .62f : 0 :
            !DrivingInputEnabled || handbrake && Grounded ? 0 : touchBoost ? 1 : Input.GetActionStrength("accelerate"));
        ShowBrake(brake || handbrake);
        Impact = Mathf.MoveToward(Impact, 0, (float)delta * 3);
        float input = ComputerControls?.Steering ?? (playerInput ? Input.GetAxis("left", "right") : 0);
        var smoothing = StreetMode ? Handling.SteeringSmoothing : 1;
        steering = smoothing <= 0 ? input :
            Mathf.Lerp(steering, input, 1 - Mathf.Exp(-dt * (input == 0 ? 12 : 5.5f) / smoothing));
        float angle = steering * .54f / (1 + Math.Abs(speed) * .045f);
        float desiredYaw = -Mathf.Tan(angle) * speed / 2.75f;
        if (StreetMode)
        {
            (angle, desiredYaw) = SteeringFor(steering, speed, grip, handbrake);
            if (AngularVelocity.LengthSquared() > 20.25f) AngularVelocity = AngularVelocity.Normalized() * 4.5f;
        }
        int contacts = 0;
        Span<TyreContact> tyres = stackalloc TyreContact[4];
        int dirt = 0;
        var totalWater = 0f;
        var totalPuddles = 0f;
        TouchingWater = false;
        RearBrakeForce = 0;
        var space = GetWorld3D().DirectSpaceState;
        for (int i = 0; i < mounts.Length; i++)
        {
            TyreSlips[i] = default;
            var mount = GlobalTransform * mounts[i];
            query.From = mount;
            query.To = mount + Vector3.Down * 1.2f;
            var hit = space.IntersectRay(query);
            var normal = hit.Count == 0 ? Vector3.Up : (Vector3)hit["normal"];
            var hitPoint = hit.Count == 0 ? mount - Vector3.Up * .96f : (Vector3)hit["position"];
            var contact = hit.Count != 0 && normal.Y >= .4f && mount.DistanceSquaredTo(hitPoint) < 1.02f * 1.02f;
            var body = contact ? hit["collider"].AsGodotObject() as Node : null;
            var surface = body?.GetParent()?.Name.ToString();
            var surfacePoint = contact ? hitPoint : mount - Vector3.Up * .96f;
            var surfaceNormal = normal;
            var depression = body is RoadSurfaceCollider profile ? profile.Sample(surfacePoint, ref normal) : default;
            var ground = surfacePoint + Vector3.Down * depression.Depth;
            var depth = StreetWater.InWater(WaterLevel?.Invoke(ground), ground.Y, InTunnel);
            var puddle = 0f;
            if (depth <= .018f && RainIntensity > StreetWater.RainThreshold && surface is "road" or "junction")
                puddle = StreetWater.PuddleDepth(ground, RainIntensity, depression);
            totalWater += depth;
            totalPuddles += puddle;
            TouchingWater |= depth > .018f;
            WaterSpray[i] = depth > .018f ? new WheelSpray(ground + Vector3.Up * depth, depth, false)
                : new WheelSpray(surfacePoint + Vector3.Up * .02f, puddle, true);
            bool front = mounts[i].Z < 0;
            if (!SimulatedWheelRotation) RotateWheel(i, angle, StreetMode && handbrake && !front ? 0 : speed / wheelRadius, dt);
            if (hit.Count == 0)
            {
                var wheel = wheels[i].Position;
                wheels[i].Position = new Vector3(wheel.X, Mathf.Lerp(wheel.Y, -.70f, Math.Min(1, 16 * dt)), wheel.Z);
                continue;
            }
            if (normal.Y < .4f) continue;
            float distance = mount.DistanceTo(contact ? ground : hitPoint);
            var wp = wheels[i].Position;
            wheels[i].Position = new Vector3(wp.X, Mathf.Lerp(wp.Y, Mathf.Clamp(mounts[i].Y + wheelRadius - distance, -.72f, -.12f), Math.Min(1, 24 * dt)), wp.Z);
            if (distance >= 1.02f) continue;
            var loose = surface?.StartsWith("terrain", StringComparison.Ordinal) == true ||
                surface?.StartsWith("shoulders", StringComparison.Ordinal) == true;
            if (loose) dirt++;
            var offset = mount - GlobalPosition;
            var wheelVelocity = velocity + AngularVelocity.Cross(offset - GlobalBasis * CenterOfMass);
            float spring = Mathf.Clamp((.96f - distance) * 40000 - wheelVelocity.Dot(normal) * 3400, 0, 18000);
            ApplyForce(normal * spring, offset);
            var wheelGrip = grip * StreetWater.Grip(depth + puddle);
            var labAsphalt = StreetMode ? IsLabAsphalt?.Invoke(ground) : null;
            var asphalt = surface is "road" or "junction" || labAsphalt == true;
            tyres[contacts++] = new TyreContact(ground, normal, spring, wheelGrip, front, i, asphalt);
            var wheelRight = front ? right.Rotated(GlobalBasis.Y, -angle) : right;
            var sideways = wheelVelocity.Dot(wheelRight);
            var slip = 0f;
            if (!Rx7CombinedTyres)
            {
                float capacity = Math.Max(1600, spring) * wheelGrip * (front ? 1.25f : 1.4f) * (handbrake && !front ? .15f : 1);
                var stiffness = StreetMode ? (front ? FrontTyreStiffness : RearTyreStiffness) : (front ? 3500 : 4400);
                float sideDemand = -sideways * stiffness;
                float side = Mathf.Clamp(sideDemand, -capacity, capacity);
                if (combined < 1) ApplyForce(wheelRight * (side * (1 - combined)), offset);
                if (spring > 200) slip = SlipFromForce(Mathf.Abs(sideDemand - side)) * (1 - combined);
                if (StreetMode && handbrake && !front && combined < 1)
                {
                    var tangent = (forward - normal * forward.Dot(normal)).Normalized();
                    var gripLimit = spring * wheelGrip * .95f;
                    var hold = Mass * 9.81f * .5f * tangent.Dot(Vector3.Down);
                    var brakeForce = Mathf.Clamp(-wheelVelocity.Dot(tangent) * 3600 - hold, -gripLimit, gripLimit) * (1 - combined);
                    ApplyForce(tangent * brakeForce, offset);
                    RearBrakeForce += Mathf.Abs(brakeForce);
                    if (spring > 200)
                        slip = Mathf.Max(slip, LockedSlip(wheelVelocity.Dot(tangent)) * (1 - combined));
                }
            }
            if (StreetMode)
            {
                var kind = loose || labAsphalt == false ? TyreSurface.Dirt :
                    Wetness >= .2f || depth + puddle > .004f ? TyreSurface.Wet : TyreSurface.Dry;
                var skid = !Rx7CombinedTyres && kind == TyreSurface.Dry && RainIntensity <= StreetWater.RainThreshold &&
                    spring > 200 && Mathf.Abs(Slip) > .085f && asphalt
                    ? Mathf.SmoothStep(1.7f, 7, Mathf.Abs(sideways)) : 0;
                TyreSlips[i] = new TyreSlip(surfacePoint, slip, kind, surfaceNormal, skid);
            }
        }
        Grounded = contacts >= 2;
        OffRoad = Grounded && dirt >= 2;
        WaterDepth = totalWater / mounts.Length;
        var resistanceDepth = WaterDepth + (Grounded ? totalPuddles / mounts.Length : 0);
        if (resistanceDepth > 0) ApplyCentralForce(Mass * StreetWater.Drag(velocity, resistanceDepth));
        grip *= StreetWater.Grip(resistanceDepth);
        var purging = keyboardBoost && !throttle && !brake && !handbrake;
        var canBoost = throttle && Grounded && speed >= 0 && !brake && !handbrake;
        var nitroFlow = StreetMode ? StepNitro(dt, keyboardBoost || touchBoost, canBoost || purging) : 0;
        Boosting = !purging && nitroFlow > 0;
        if (nitroJets != null) nitroJets.Visible = Boosting;
        if (nitroPurge != null) nitroPurge.Emitting = purging && nitroFlow > 0;
        var reverse = brake && !serviceBrake || speed < -1 && !throttle;
        var pedal = brake ? (reverse ? brakeAmount : 0) : throttleAmount;
        var shift = Rx7CombinedTyres ? PrepareRx7(tyres[..contacts], speed, input, desiredYaw,
            throttleAmount, serviceBrake ? brakeAmount : 0, reverse, handbrake, grip, dt) : default;
        streetTractionLimited = false;
        if (Rx7 is { } powertrain)
            StepRx7(powertrain, tyres[..contacts], speed, pedal, reverse, handbrake, dt, shift);
        if (SimulatedWheelRotation) DecayUnloadedWheels(tyres[..contacts], dt);
        var serviceBrakeForce = serviceBrake ? -16000 * brakeAmount : 0;
        if (!Grounded)
        {
            if (UsesRearDifferential || contacts > 0 && (combined > 0 || SimulatedWheelRotation))
                ApplyTyreForces(tyres[..contacts], velocity, forward, angle, 0, 0,
                    Rx7CombinedTyres && serviceBrake, handbrake, combined, dt);
            if (SimulatedWheelRotation) AnimateDrivenWheels(angle, dt, handbrake);
            return;
        }
        float drive = Rx7 == null ? throttleAmount * 9500 *
            (1 - Mathf.Clamp(speed, 0, StreetMode ? 90 : 65) / (StreetMode ? 90 : 65)) : 0;
        if (brake)
        {
            drive = serviceBrakeForce;
            if (!serviceBrake && Rx7 == null && !ComputerControls.HasValue && speed > -12) drive = -4500 * brakeAmount;
        }
        if (handbrake && !StreetMode) drive -= Mathf.Clamp(speed * 3000, -11000, 11000);
        var rolling = !throttle && !brake ? -speed * (StreetMode && OffRoad ? LooseRollingDrag : 65) :
            StreetMode && OffRoad ? -speed * LooseRollingDrag : 0;
        if (Rx7 != null && !OffRoad) rolling = -Mass * 9.81f * Rx7RollingResistance * Mathf.Clamp(speed * 2, -1, 1);
        var centralDrive = drive + rolling;
        if (StreetMode)
        {
            var hold = -speed * 9000 + Mass * 9.81f * forward.Y;
            centralDrive = !driven ? hold : centralDrive;
            if (handbrake && !brake) centralDrive = 0;
            var boost = Boosting ? nitroFlow * 10000 * grip * (1 - Mathf.Clamp(speed, 0, 110) / 110) : 0;
            centralDrive = Mathf.Clamp(centralDrive, -16500 * grip, 12500 * grip) + (Rx7 == null ? boost : 0);
            var sideAssist = handbrake ? 0 :
                Mathf.Clamp(-velocity.Dot(right) * 1300, -3200 * grip, 3200 * grip) * Handling.SideAssist;
            if (!Rx7CombinedTyres) ApplyCentralForce(right * (sideAssist * (1 - combined)));
            if (combined > 0 || SimulatedWheelRotation)
            {
                var wheelDrive = !driven || handbrake && !brake ? 0 : drive + (Rx7 == null ? boost : 0);
                var roadResistance = handbrake && !brake ? 0 : driven ? rolling : Mathf.Clamp(hold, -16500 * grip, 12500 * grip);
                centralDrive = Mathf.Lerp(centralDrive, roadResistance, Rx7CombinedTyres ? 1 : combined);
                ApplyTyreForces(tyres[..contacts], velocity, forward, angle, wheelDrive, sideAssist,
                    serviceBrake, handbrake, combined, dt, boost);
            }
            ApplyCentralForce(Vector3.Down * Mathf.Min(3800, speed * speed * .8f));
        }
        if (SimulatedWheelRotation) AnimateDrivenWheels(angle, dt, handbrake);
        var drag = Rx7 == null ? .8f : Rx7AerodynamicDrag;
        ApplyCentralForce(forward * (centralDrive - speed * Math.Abs(speed) * drag));
        var force = (desiredYaw - AngularVelocity.Y) * (StreetMode ? (handbrake ? 1800 : 3500) : 3100);
        ApplyTorque(Vector3.Up * (Mathf.Clamp(force, -5000, 5000) * (StreetMode ? Handling.YawAssist : 1)));
        var stable = GlobalBasis.Y.Cross(Vector3.Up) * 2600;
        ApplyTorque(new Vector3(stable.X - AngularVelocity.X * 900, 0, stable.Z - AngularVelocity.Z * 900));
    }

    private void ApplyTyreForces(ReadOnlySpan<TyreContact> tyres, Vector3 velocity, Vector3 forward, float angle,
        float drive, float sideAssist, bool serviceBrake, bool handbrake, float blend, float dt, float boost = 0)
    {
        var center = GlobalBasis * CenterOfMass;
        var coupledRear = UsesRearDifferential;
        var streetAxleTorque = 0f;
        if (Rx7CombinedTyres && Rx7 == null && !serviceBrake && !handbrake)
        {
            var requested = drive * wheelRadius * rx7Stability.TorqueScale;
            streetAxleTorque = Math.Min(requested, rx7TractionTorque);
            streetTractionLimited = streetAxleTorque < requested;
        }
        var left = default(CombinedContact);
        var right = default(CombinedContact);
        foreach (var tyre in tyres)
        {
            var offset = tyre.Point - GlobalPosition;
            var direction = tyre.Front ? forward.Rotated(GlobalBasis.Y, -angle) : forward;
            var tangent = (direction - tyre.Normal * direction.Dot(tyre.Normal)).Normalized();
            var across = tangent.Cross(tyre.Normal);
            var velocityAtWheel = velocity + AngularVelocity.Cross(offset - center);
            var rollingSpeed = velocityAtWheel.Dot(tangent);
            var locked = handbrake && !tyre.Front;
            var driveShare = serviceBrake ? (tyre.Front ? .34f : .16f) : (tyre.Front ? 0 : .5f);
            if (Rx7CombinedTyres)
            {
                var contact = new CombinedContact(tyre, tangent, across, new Vector2(rollingSpeed, velocityAtWheel.Dot(across)));
                if (coupledRear && !tyre.Front)
                {
                    if (tyre.Wheel == rearLeftWheel) left = contact;
                    else right = contact;
                    continue;
                }
                var torque = locked || serviceBrake ? 0 : Rx7 is { } powertrain ?
                    Rx7WheelTorque(powertrain, tyre.Front, boost) : tyre.Front ? 0 : streetAxleTorque * .5f;
                var brakeTorque = rx7Brakes[tyre.Wheel];
                var result = Rx7TyreModel.Step(wheelAngular[tyre.Wheel], wheelRadius, torque, brakeTorque, contact.Speed,
                    tyre.Load, tyre.Grip, tyre.Front, locked, dt, sideAssist * .25f);
                wheelAngular[tyre.Wheel] = result.AngularSpeed;
                ApplyCombinedForce(contact, result.AngularSpeed, result.Force, locked);
                continue;
            }
            var longitudinal = drive * driveShare;
            if (locked)
                longitudinal -= velocityAtWheel.Dot(tangent) * 3600 + Mass * 9.81f * .5f * tangent.Dot(Vector3.Down);
            var lateral = -velocityAtWheel.Dot(across) * (tyre.Front ? FrontTyreStiffness : RearTyreStiffness) + sideAssist * .25f;
            var limit = new Vector2(locked ? .95f : 1.25f, tyre.Front ? 1.25f : locked ? 1.4f * .15f : 1.4f) *
                (tyre.Load * tyre.Grip);
            var rollingPowertrain = locked || serviceBrake ? null : Rx7;
            var freeSpin = 0f;
            if (rollingPowertrain != null)
            {
                var torque = Rx7WheelTorque(rollingPowertrain, tyre.Front, boost);
                freeSpin = wheelAngular[tyre.Wheel] + torque * dt / Rx7TyreModel.WheelInertia;
                // Solve contact force and wheel speed together before applying the grip limit.
                longitudinal = Rx7TyreStiffness * (freeSpin * wheelRadius - rollingSpeed) /
                    (1 + Rx7TyreStiffness * wheelRadius * wheelRadius * dt / Rx7TyreModel.WheelInertia);
            }
            var demand = new Vector2(longitudinal, lateral);
            var available = CarHandling.LimitTyre(demand, limit);
            if (tyre.Load > 200)
            {
                var slip = SlipFromForce((demand - available).Length());
                if (locked) slip = Mathf.Max(slip, LockedSlip(rollingSpeed));
                if (rollingPowertrain != null)
                    slip = Mathf.Max(slip, Mathf.Clamp((Mathf.Abs(wheelAngular[tyre.Wheel] * wheelRadius - rollingSpeed) - 1) / 8, 0, 1));
                var wheel = TyreSlips[tyre.Wheel];
                TyreSlips[tyre.Wheel] = wheel with { Strength = Mathf.Max(wheel.Strength, slip * (rollingPowertrain != null ? 1 : blend)) };
            }
            var force = available * blend;
            if (rollingPowertrain != null)
            {
                force.X = available.X;
                wheelAngular[tyre.Wheel] = freeSpin - force.X * wheelRadius * dt / Rx7TyreModel.WheelInertia;
            }
            else if (Rx7 != null) wheelAngular[tyre.Wheel] = locked ? 0 : rollingSpeed / wheelRadius;
            ApplyForce(tangent * force.X + across * force.Y, offset);
            if (locked) RearBrakeForce += Mathf.Abs(force.X);
        }
        if (coupledRear)
        {
            var angularSpeed = new Vector2(wheelAngular[rearLeftWheel], wheelAngular[rearRightWheel]);
            if (left.Tyre.Load <= 0 && right.Tyre.Load <= 0)
                angularSpeed = new Vector2(Mathf.MoveToward(angularSpeed.X, 0, dt * .5f), Mathf.MoveToward(angularSpeed.Y, 0, dt * .5f));
            var totalDrive = serviceBrake || handbrake ? 0 :
                Rx7 is { } engine ? 2 * Rx7WheelTorque(engine, false, boost) : streetAxleTorque;
            var brakes = new Vector2(rx7Brakes[rearLeftWheel], rx7Brakes[rearRightWheel]);
            var result = Rx7TyreModel.StepAxle(RearDifferential, angularSpeed, wheelRadius, totalDrive, brakes,
                left.Model(sideAssist * .25f), right.Model(sideAssist * .25f), handbrake, dt);
            wheelAngular[rearLeftWheel] = result.LeftSpeed;
            wheelAngular[rearRightWheel] = result.RightSpeed;
            ApplyCombinedForce(left, result.LeftSpeed, result.LeftForce, handbrake);
            ApplyCombinedForce(right, result.RightSpeed, result.RightForce, handbrake);
        }
    }

    private void ApplyCombinedForce(CombinedContact contact, float angularSpeed, Vector2 force, bool locked)
    {
        var tyre = contact.Tyre;
        if (tyre.Load <= 0) return;
        ApplyForce(contact.Tangent * force.X + contact.Across * force.Y, tyre.Point - GlobalPosition);
        var treadSpeed = angularSpeed * wheelRadius;
        rx7Wheels[tyre.Wheel] = new Rx7WheelMotion(tyre.Load, contact.Speed.X, treadSpeed, contact.Speed.Y);
        if (locked) RearBrakeForce += Mathf.Abs(force.X);
        if (tyre.Load <= 200) return;
        var sample = TyreSlips[tyre.Wheel];
        if (sample.Surface == TyreSurface.Dry)
        {
            var (smoke, skid) = Rx7TyreModel.DrySlipEffects(treadSpeed, contact.Speed, force);
            TyreSlips[tyre.Wheel] = sample with
            {
                Strength = smoke,
                Skid = tyre.Asphalt && RainIntensity <= StreetWater.RainThreshold ? skid : 0
            };
            return;
        }
        var slipSpeed = (new Vector2(treadSpeed, 0) - contact.Speed).Length();
        var slip = locked ? LockedSlip(contact.Speed.X) : Mathf.Clamp((slipSpeed - 1) / 8, 0, 1);
        TyreSlips[tyre.Wheel] = sample with { Strength = slip };
    }

    private float Rx7WheelTorque(Rx7Powertrain powertrain, bool front, float boost)
    {
        var torque = powertrain.WheelTorque(front);
        if (!powertrain.Drives(front) || powertrain.Frame.Shifting) return torque;
        return Math.Min(torque + boost * rx7Stability.TorqueScale * wheelRadius * .5f, rx7TractionTorque * .5f);
    }

    private Rx7ShiftInput PrepareRx7(ReadOnlySpan<TyreContact> tyres, float speed, float input,
        float desiredYaw, float throttle, float brake, bool reverse, bool handbrake, float grip, float dt)
    {
        roadAcceleration = Mathf.Lerp(roadAcceleration, (speed - lastRoadSpeed) / dt, Mathf.Min(1, dt * 7.5f));
        lastRoadSpeed = speed;
        var drivenContacts = 0;
        var knownContacts = 0;
        var axleGripTorque = 0f;
        var minSpin = float.PositiveInfinity;
        var maxSpin = 0f;
        var forwardSpin = 0f;
        var overspeed = 0f;
        var rearLateral = 0f;
        var frontLateral = 0f;
        var frontDrive = DriveAxle == Rx7DriveAxle.Front;
        var leftRearBrakeLimit = 0f;
        var rightRearBrakeLimit = 0f;
        foreach (var tyre in tyres)
        {
            var previous = rx7Wheels[tyre.Wheel];
            if (tyre.Load <= 200 || !previous.Loaded) continue;
            knownContacts++;
            var gripTorque = Rx7TyreModel.LongitudinalLimit(tyre.Load, tyre.Grip) * wheelRadius;
            if (tyre.Front) frontLateral = Mathf.Max(frontLateral, previous.LateralSlip);
            else
            {
                var lateral = previous.LateralSlip;
                rearLateral = Mathf.Max(rearLateral, lateral);
                var brakeShare = Mathf.Lerp(.65f, .22f, Mathf.SmoothStep(.065f, .18f, lateral));
                if (mounts[tyre.Wheel].X > 0) rightRearBrakeLimit = gripTorque * brakeShare;
                else leftRearBrakeLimit = gripTorque * brakeShare;
            }
            if (tyre.Front != frontDrive) continue;
            drivenContacts++;
            axleGripTorque += gripTorque;
            minSpin = Mathf.Min(minSpin, previous.Spin);
            maxSpin = Mathf.Max(maxSpin, previous.Spin);
            forwardSpin = Mathf.Max(forwardSpin, previous.ForwardSpin);
            overspeed = Mathf.Max(overspeed, previous.Overspeed);
        }

        var yaw = AngularVelocity.Y;
        var reliable = drivenContacts == 2 && tyres.Length >= 3;
        var bodySpeed = new Vector2(LinearVelocity.X, LinearVelocity.Z).Length();
        rx7Aids.StepIntent(new Rx7DriftInput(reverse ? 0 : bodySpeed, Slip, yaw, desiredYaw, input, brake > 0 ? 0 : throttle,
            handbrake, !frontDrive, reliable && knownContacts >= 3, maxSpin, rearLateral,
            frontLateral, BodyContact || Impact > .22f), dt);
        var authority = Rx7EspAuthority;
        var rearAxleSpinningIntoDrift = Rx7Esp == Rx7EspMode.Auto && rx7Aids.EntryCandidate &&
            !frontDrive && drivenContacts == 2 && minSpin >= .10f;
        var stability = authority > 0 && tyres.Length >= 3 && !reverse && !handbrake ?
            Rx7DriverAids.Stability(speed, desiredYaw, yaw, Slip, grip,
                knownContacts >= 3 && !rearAxleSpinningIntoDrift ? new Rx7AxleSlip(frontLateral, rearLateral) : null) :
            Rx7Stability.Idle;
        var brakeLimit = stability.Right ? rightRearBrakeLimit : leftRearBrakeLimit;
        rx7Stability = stability with
        {
            Brake = stability.Front ? stability.Brake * authority : Math.Min(stability.Brake * authority, brakeLimit),
            TorqueScale = Mathf.Lerp(1, stability.TorqueScale, authority)
        };
        rx7TractionTorque = rx7Aids.TractionTorque(Rx7Esp,
            Grounded && drivenContacts > 0 && brake == 0 && !reverse && !handbrake,
            speed, forwardSpin, overspeed, axleGripTorque, dt,
            dryLaunchRequested: !OffRoad && Wetness < .2f && throttle >= .90f && Mathf.Abs(input) <= .24f);

        Rx7AbsReleasing = false;
        for (var i = 0; i < mounts.Length; i++)
        {
            var front = mounts[i].Z < 0;
            var motion = rx7Wheels[i];
            var request = 16000 * brake * (front ? .34f : .16f) * wheelRadius;
            if (front == rx7Stability.Front && (mounts[i].X > 0) == rx7Stability.Right) request += rx7Stability.Brake;
            var controlling = Rx7Abs && request > 0 && motion.Loaded && Mathf.Abs(motion.RoadSpeed) > 3 && (!handbrake || front);
            rx7BrakePressure[i] = Rx7DriverAids.AbsPressure(rx7BrakePressure[i], -motion.Spin, controlling, dt);
            rx7Brakes[i] = request * rx7BrakePressure[i];
            Rx7AbsReleasing |= controlling && rx7BrakePressure[i] < .99f;
        }
        Array.Clear(rx7Wheels);

        var straight = Mathf.Abs(Slip) < .14f && Mathf.Abs(yaw) < .36f && !rx7Aids.EntryCandidate;
        var spinning = reliable && (minSpin > .10f || maxSpin > .26f && minSpin > .025f);
        var canShift = straight && reliable && speed > 1 && brake == 0 && rx7Stability.Brake == 0 && !Rx7AbsReleasing;
        var resistanceTorque = OffRoad ? (LooseRollingDrag * Mathf.Abs(speed) + Rx7AerodynamicDrag * speed * speed) * wheelRadius : 0;
        return new Rx7ShiftInput(Rx7AdaptiveGears, canShift && spinning && !Rx7TractionLimited,
            rx7Aids.IntentionalDrift, roadAcceleration, reliable && maxSpin < .075f, axleGripTorque, OffRoad,
            resistanceTorque, OffRoad && canShift && float.IsFinite(rx7TractionTorque));
    }

    private void StepRx7(Rx7Powertrain powertrain, ReadOnlySpan<TyreContact> tyres, float speed, float pedal,
        bool reverse, bool handbrake, float dt, Rx7ShiftInput shift)
    {
        var drivenCount = 0;
        var axleSpeed = 0f;
        foreach (var tyre in tyres)
        {
            if (tyre.Load <= 200 || !powertrain.Drives(tyre.Front)) continue;
            axleSpeed += wheelAngular[tyre.Wheel];
            drivenCount++;
        }
        var coupledRear = UsesRearDifferential;
        var drivenAngularSpeed = coupledRear ? Rx7TyreModel.CarrierSpeed(wheelAngular[rearLeftWheel], wheelAngular[rearRightWheel]) :
            axleSpeed / Math.Max(1, drivenCount);
        powertrain.Step(drivenAngularSpeed, speed / wheelRadius, pedal, drivenCount, reverse, handbrake, dt, shift,
            rx7Stability.TorqueScale, rx7TractionTorque);
    }

    private void DecayUnloadedWheels(ReadOnlySpan<TyreContact> tyres, float dt)
    {
        var contactMask = 0;
        foreach (var tyre in tyres) contactMask |= 1 << tyre.Wheel;
        for (var i = 0; i < wheels.Length; i++)
            if ((contactMask & (1 << i)) == 0 && (!UsesRearDifferential || mounts[i].Z < 0))
                wheelAngular[i] = Mathf.MoveToward(wheelAngular[i], 0, dt * .5f);
    }

    private void AnimateDrivenWheels(float angle, float dt, bool handbrake)
    {
        for (var i = 0; i < wheels.Length; i++)
        {
            if (handbrake && mounts[i].Z >= 0) wheelAngular[i] = 0;
            RotateWheel(i, angle, wheelAngular[i], dt);
        }
    }

    private static float SlipFromForce(float excess) => Mathf.Clamp((excess - 280) / 3000, 0, 1);
    private static float LockedSlip(float speed) => Mathf.SmoothStep(0, 1, Mathf.Clamp((Mathf.Abs(speed) - 1) / 7, 0, 1));

    private float StepNitro(float dt, bool requested, bool eligible)
    {
        if (!requested) exhausted = false;
        if (requested && eligible && !exhausted && Nitro > 0)
        {
            var amount = Mathf.Min(Nitro, dt / 4.5f);
            Nitro = Mathf.Max(0, Nitro - amount);
            exhausted = Nitro < .000001f;
            return amount / (dt / 4.5f);
        }
        Nitro = Mathf.Min(1, Nitro + dt / 18);
        return 0;
    }

    public override void _IntegrateForces(PhysicsDirectBodyState3D state)
    {
        if (!StreetMode) return;
        var speed = new Vector2(beforeStep.X, beforeStep.Z).Length();
        BodyContact = state.GetContactCount() > 0;
        GuardrailScrape = null;
        for (int i = 0; i < state.GetContactCount(); i++)
        {
            var impulse = state.GetContactImpulse(i).Length();
            if (impulse >= 240) Impact = Mathf.Max(Impact, Mathf.Clamp(impulse / 6500, 0, 1));
            if (state.GetContactColliderObject(i) is not CityObstacle obstacle) continue;
            if (obstacle.Prop.Fence == "bridge" && speed > 4.5f)
            {
                var axis = obstacle.GlobalBasis.Z;
                var travel = beforeStep.Dot(axis);
                if (Mathf.Abs(travel) > speed * .70f)
                {
                    var side = obstacle.GlobalBasis.X;
                    if ((state.Transform.Origin - obstacle.GlobalPosition).Dot(side) < 0) side = -side;
                    GuardrailScrape = (state.GetContactLocalPosition(i), side, axis * Mathf.Sign(travel));
                }
            }
            if (!CityObstacle.ShouldBreak(obstacle.Prop.Kind, obstacle.Prop.Fence, impulse, speed)) continue;
            var direction = beforeStep;
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(obstacle)) obstacle.Hit(impulse, speed, direction);
            }).CallDeferred();
        }
    }
}
