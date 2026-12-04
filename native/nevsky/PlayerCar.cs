using System;
using System.Linq;
using Godot;

internal readonly record struct DriverControls(float Steering, float Throttle, float Brake);

public partial class PlayerCar : RigidBody3D
{
    private const float FrontTyreStiffness = 2100;
    private const float RearTyreStiffness = 2200;
    private readonly record struct TyreContact(Vector3 Point, Vector3 Normal, float Load, float Grip, bool Front);
    private readonly Node3D[] wheels = new Node3D[4];
    private readonly Vector3[] mounts = new Vector3[4];
    internal readonly WheelSpray[] WaterSpray = new WheelSpray[4];
    private PhysicsRayQueryParameters3D query = null!;
    private float steering;
    private float wheelRadius;
    private readonly float[] roll = new float[4];
    private Node3D? brakeLamps;
    private SpotLight3D? beam;
    private Node3D? nitroJets;
    private CpuParticles3D? nitroPurge;
    internal bool StreetMode { get; init; }
    internal DriverControls? ComputerControls { get; set; }
    internal CarHandling Handling { get; set; } = CarHandling.Road;
    internal bool DrivingInputEnabled { get; set; } = true;
    internal float Wetness { get; set; }
    internal float RainIntensity { get; set; }
    internal Func<Vector3, float?>? WaterLevel { get; init; }
    internal bool InTunnel { get; set; }
    internal float WaterDepth { get; private set; }
    internal bool TouchingWater { get; private set; }
    internal float Nitro { get; private set; } = 1;
    internal bool Boosting { get; private set; }
    internal float Slip { get; private set; }
    internal bool OffRoad { get; private set; }
    internal bool BodyContact { get; private set; }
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
        LinearDamp = StreetMode ? .015f : .02f;
        if (StreetMode) LinearDampMode = DampMode.Replace;
        CanSleep = false;
        ContinuousCd = true;
        CollisionLayer = ComputerControls.HasValue ? 4u : 2u;
        CollisionMask = ComputerControls.HasValue ? 7u : StreetMode ? 5u : 1u;
        MaxContactsReported = 12;
        PhysicsMaterialOverride = new PhysicsMaterial { Friction = .22f, Bounce = .02f };
        using var chassis = new BoxShape3D { Size = new Vector3(1.76f, .60f, 4.22f) };
        AddChild(new CollisionShape3D { Shape = chassis });
        for (int i = 0; i < wheels.Length; i++)
        {
            wheels[i] = (Node3D)FindChild("Wheel" + i, true, false);
            var pivot = ToLocal(wheels[i].GlobalPosition);
            mounts[i] = new Vector3(pivot.X, .05f, pivot.Z);
        }
        wheelRadius = wheels[0].FindChildren("*", "MeshInstance3D", true, false)
            .OfType<MeshInstance3D>().Select(mesh => mesh.GetAabb().Size.Y * .5f)
            .Where(radius => radius > 0).DefaultIfEmpty(.37f).Max();
        query = PhysicsRayQueryParameters3D.Create(Vector3.Zero, Vector3.Down, 1);
        query.HitBackFaces = true;
        brakeLamps = FindChild("BrakeLights", true, false) as Node3D;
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
                nitroJets = new Node3D { Name = "NitroJets", Visible = false };
                var glow = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("#6eefff")
                };
                var cone = new CylinderMesh
                {
                    Height = .9f, TopRadius = 0, BottomRadius = .105f, RadialSegments = 8, Rings = 1, Material = glow
                };
                foreach (float x in new[] { -.57f, .57f })
                    nitroJets.AddChild(new MeshInstance3D
                    {
                        Mesh = cone, Position = new Vector3(x, -.23f, 2.6f), RotationDegrees = new Vector3(90, 0, 0),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                    });
                AddChild(nitroJets);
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
            EmissionPoints = [new Vector3(-.57f, -.23f, 2.26f), new Vector3(.57f, -.23f, 2.26f)],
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
        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
        ResetPhysicsInterpolation();
        steering = 0;
        Array.Clear(roll);
        Grounded = false;
        WaterDepth = 0;
        TouchingWater = InTunnel = false;
        Array.Clear(WaterSpray);
        driven = false;
        Impact = 0;
        AudioThrottle = 0;
        HideNitro();
    }

    internal void StartExercise(Vector3 point, float yaw, float speed)
    {
        ResetPose(point, yaw);
        LinearVelocity = -GlobalBasis.Z * speed;
        driven = speed > 0;
        Nitro = 1;
        Boosting = exhausted = false;
    }

    internal void MoveOnRoute(Vector3 point, float yaw, float speed, float dt)
    {
        GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), point);
        for (int i = 0; i < wheels.Length; i++) RotateWheel(i, 0, speed, dt, false);
    }

    private void RotateWheel(int index, float angle, float speed, float dt, bool rearLocked)
    {
        var front = mounts[index].Z < 0;
        if (front || !rearLocked) roll[index] -= speed / wheelRadius * dt;
        wheels[index].Rotation = new Vector3(0, front ? -angle : 0, 0);
        wheels[index].RotateObjectLocal(Vector3.Right, roll[index]);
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
        driven |= throttle || brake;
        var grip = 1 - .4f * Wetness;
        if (StreetMode && OffRoad) grip *= .58f;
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
            var forwardTurn = speed > 0 && !handbrake;
            var maxAngle = forwardTurn ? .61f : .58f;
            angle = steering * Handling.SteeringLimit(speed, grip, handbrake);
            desiredYaw = -Mathf.Tan(angle) * speed / 2.75f;
            if (handbrake) desiredYaw = -steering * speed / (11 + Math.Abs(speed) * .4f) * 1.5f;
            else if (speed > 3)
            {
                var tyreCompensation = -desiredYaw * Mass / 2.75f *
                    (1.4f / (2 * FrontTyreStiffness) - 1.35f / (2 * RearTyreStiffness));
                angle = Mathf.Clamp(angle + tyreCompensation, -maxAngle, maxAngle);
            }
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
            var mount = GlobalTransform * mounts[i];
            query.From = mount;
            query.To = mount + Vector3.Down * 1.2f;
            var hit = space.IntersectRay(query);
            var contact = hit.Count != 0 && ((Vector3)hit["normal"]).Y >= .4f &&
                mount.DistanceSquaredTo((Vector3)hit["position"]) < 1.02f * 1.02f;
            var ground = contact ? (Vector3)hit["position"] : mount - Vector3.Up * .96f;
            var depth = StreetWater.InWater(WaterLevel?.Invoke(ground), ground.Y, InTunnel);
            var puddle = 0f;
            if (depth <= .018f && contact && RainIntensity > StreetWater.RainThreshold &&
                hit["collider"].AsGodotObject() is Node asphalt && asphalt.GetParent()?.Name.ToString() is "road" or "junction")
                puddle = StreetWater.PuddleDepth(ground, RainIntensity);
            totalWater += depth;
            totalPuddles += puddle;
            TouchingWater |= depth > .018f;
            WaterSpray[i] = depth > .018f ? new WheelSpray(ground + Vector3.Up * depth, depth, false)
                : new WheelSpray(ground + Vector3.Up * .02f, puddle, true);
            bool front = mounts[i].Z < 0;
            RotateWheel(i, angle, speed, dt, StreetMode && handbrake);
            if (hit.Count == 0)
            {
                var wheel = wheels[i].Position;
                wheels[i].Position = new Vector3(wheel.X, Mathf.Lerp(wheel.Y, -.70f, Math.Min(1, 16 * dt)), wheel.Z);
                continue;
            }
            var normal = (Vector3)hit["normal"];
            if (normal.Y < .4f) continue;
            float distance = mount.DistanceTo((Vector3)hit["position"]);
            var wp = wheels[i].Position;
            wheels[i].Position = new Vector3(wp.X, Mathf.Lerp(wp.Y, Mathf.Clamp(mounts[i].Y + wheelRadius - distance, -.72f, -.12f), Math.Min(1, 24 * dt)), wp.Z);
            if (distance >= 1.02f) continue;
            if (hit["collider"].AsGodotObject() is Node body &&
                (body.GetParent()?.Name.ToString().StartsWith("terrain", StringComparison.Ordinal) == true ||
                 body.GetParent()?.Name.ToString().StartsWith("shoulders", StringComparison.Ordinal) == true)) dirt++;
            var offset = mount - GlobalPosition;
            var wheelVelocity = velocity + AngularVelocity.Cross(offset - GlobalBasis * CenterOfMass);
            float spring = Mathf.Clamp((.96f - distance) * 40000 - wheelVelocity.Dot(normal) * 3400, 0, 18000);
            ApplyForce(normal * spring, offset);
            var wheelRight = front ? right.Rotated(GlobalBasis.Y, -angle) : right;
            var wheelGrip = grip * StreetWater.Grip(depth + puddle);
            tyres[contacts++] = new TyreContact((Vector3)hit["position"], normal, spring, wheelGrip, front);
            float capacity = Math.Max(1600, spring) * wheelGrip * (front ? 1.25f : 1.4f) * (handbrake && !front ? .15f : 1);
            var stiffness = StreetMode ? (front ? FrontTyreStiffness : RearTyreStiffness) : (front ? 3500 : 4400);
            float side = Mathf.Clamp(-wheelVelocity.Dot(wheelRight) * stiffness, -capacity, capacity);
            if (combined < 1) ApplyForce(wheelRight * (side * (1 - combined)), offset);
            if (StreetMode && handbrake && !front && combined < 1)
            {
                var tangent = (forward - normal * forward.Dot(normal)).Normalized();
                var gripLimit = spring * wheelGrip * .95f;
                var hold = Mass * 9.81f * .5f * tangent.Dot(Vector3.Down);
                var brakeForce = Mathf.Clamp(-wheelVelocity.Dot(tangent) * 3600 - hold, -gripLimit, gripLimit) * (1 - combined);
                ApplyForce(tangent * brakeForce, offset);
                RearBrakeForce += Mathf.Abs(brakeForce);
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
        if (!Grounded)
        {
            if (combined > 0 && contacts > 0)
                ApplyTyreForces(tyres[..contacts], velocity, forward, angle, 0, 0, false, handbrake, combined);
            return;
        }
        float drive = throttleAmount * 9500 * (1 - Mathf.Clamp(speed, 0, StreetMode ? 90 : 65) / (StreetMode ? 90 : 65));
        if (brake) drive = (speed > 1 ? -16000 : !ComputerControls.HasValue && speed > -12 ? -4500 : 0) * brakeAmount;
        if (handbrake && !StreetMode) drive -= Mathf.Clamp(speed * 3000, -11000, 11000);
        var rolling = !throttle && !brake ? -speed * (StreetMode && OffRoad ? 175 : 65) :
            StreetMode && OffRoad ? -speed * 175 : 0;
        var centralDrive = drive + rolling;
        if (StreetMode)
        {
            var hold = -speed * 9000 + Mass * 9.81f * forward.Y;
            centralDrive = !driven ? hold : centralDrive;
            if (handbrake && !brake) centralDrive = 0;
            var boost = Boosting ? nitroFlow * 10000 * grip * (1 - Mathf.Clamp(speed, 0, 110) / 110) : 0;
            centralDrive = Mathf.Clamp(centralDrive, -16500 * grip, 12500 * grip) + boost;
            var sideAssist = handbrake ? 0 :
                Mathf.Clamp(-velocity.Dot(right) * 1300, -3200 * grip, 3200 * grip) * Handling.SideAssist;
            ApplyCentralForce(right * (sideAssist * (1 - combined)));
            if (combined > 0)
            {
                var wheelDrive = !driven || handbrake && !brake ? 0 : drive + boost;
                var roadResistance = handbrake && !brake ? 0 : driven ? rolling : Mathf.Clamp(hold, -16500 * grip, 12500 * grip);
                centralDrive = Mathf.Lerp(centralDrive, roadResistance, combined);
                ApplyTyreForces(tyres[..contacts], velocity, forward, angle, wheelDrive, sideAssist,
                    brake && speed > 1, handbrake, combined);
            }
            ApplyCentralForce(Vector3.Down * Mathf.Min(3800, speed * speed * .8f));
        }
        ApplyCentralForce(forward * (centralDrive - speed * Math.Abs(speed) * .8f));
        var force = (desiredYaw - AngularVelocity.Y) * (StreetMode ? (handbrake ? 1800 : 3500) : 3100);
        ApplyTorque(Vector3.Up * (Mathf.Clamp(force, -5000, 5000) * (StreetMode ? Handling.YawAssist : 1)));
        var stable = GlobalBasis.Y.Cross(Vector3.Up) * 2600;
        ApplyTorque(new Vector3(stable.X - AngularVelocity.X * 900, 0, stable.Z - AngularVelocity.Z * 900));
    }

    private void ApplyTyreForces(ReadOnlySpan<TyreContact> tyres, Vector3 velocity, Vector3 forward, float angle,
        float drive, float sideAssist, bool serviceBrake, bool handbrake, float blend)
    {
        var center = GlobalBasis * CenterOfMass;
        foreach (var tyre in tyres)
        {
            var offset = tyre.Point - GlobalPosition;
            var direction = tyre.Front ? forward.Rotated(GlobalBasis.Y, -angle) : forward;
            var tangent = (direction - tyre.Normal * direction.Dot(tyre.Normal)).Normalized();
            var across = tangent.Cross(tyre.Normal);
            var velocityAtWheel = velocity + AngularVelocity.Cross(offset - center);
            var locked = handbrake && !tyre.Front;
            var driveShare = serviceBrake ? (tyre.Front ? .34f : .16f) : (tyre.Front ? 0 : .5f);
            var longitudinal = drive * driveShare;
            if (locked)
                longitudinal -= velocityAtWheel.Dot(tangent) * 3600 + Mass * 9.81f * .5f * tangent.Dot(Vector3.Down);
            var lateral = -velocityAtWheel.Dot(across) * (tyre.Front ? FrontTyreStiffness : RearTyreStiffness) + sideAssist * .25f;
            var limit = new Vector2(locked ? .95f : 1.25f, tyre.Front ? 1.25f : locked ? 1.4f * .15f : 1.4f) *
                (tyre.Load * tyre.Grip);
            var force = CarHandling.LimitTyre(new Vector2(longitudinal, lateral), limit) * blend;
            ApplyForce(tangent * force.X + across * force.Y, offset);
            if (locked) RearBrakeForce += Mathf.Abs(force.X);
        }
    }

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
        for (int i = 0; i < state.GetContactCount(); i++)
        {
            var impulse = state.GetContactImpulse(i).Length();
            if (impulse >= 240) Impact = Mathf.Max(Impact, Mathf.Clamp(impulse / 6500, 0, 1));
            if (state.GetContactColliderObject(i) is not CityObstacle obstacle) continue;
            if (!CityObstacle.ShouldBreak(obstacle.Prop.Kind, obstacle.Prop.Fence, impulse, speed)) continue;
            var direction = beforeStep;
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(obstacle)) obstacle.Hit(impulse, speed, direction);
            }).CallDeferred();
        }
    }
}
