using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record VehicleSpec(string Id, string Kind, float Length, float Width, float Height, float Wheelbase,
    float Track, float WheelRadius, float RideHeight, bool Aged, int[] Weights)
{
    internal float AxleCenter { get; init; }

    internal float Mass => Id switch
    {
        "trail-suv" => 1600,
        "angular-suv" => 1650,
        "square-suv" => 1600,
        "compact-suv" => 1450,
        "utility-suv" => 1400,
        "touring-suv" => 1550,
        "short-suv" => 1380,
        "metro-suv" => 1500,
        "coupe-suv" => 1430,
        "delivery-van" => 2150,
        "small-truck" => 2420,
        "box-truck" => 4280,
        "nefaz-5299-40-57" => 11500,
        _ => 1200,
    };

    internal Vector3 Inertia(float height)
    {
        var lengthSquared = Length * Length;
        var widthSquared = Width * Width;
        var heightSquared = height * height;
        return Mass / 1200 * new Vector3(
            1700 * (lengthSquared + heightSquared) / (4.22f * 4.22f + .60f * .60f),
            2100 * (lengthSquared + widthSquared) / (4.22f * 4.22f + 1.76f * 1.76f),
            760 * (heightSquared + widthSquared) / (.60f * .60f + 1.76f * 1.76f));
    }
}

internal readonly record struct TrafficAppearance(VehicleSpec Spec, Color Color, bool Aged);

internal sealed class NativeFleet
{
    private const string Folder = "res://assets/traffic/";
    private static NativeFleet? shared;
    internal static NativeFleet Instance => shared ??= new NativeFleet();
    internal static TrafficAppearance Bus { get; } = new(
        new VehicleSpec("nefaz-5299-40-57", "bus", 12.4f, 2.55f, 3.2f, 5.84f, 2.088f, .477f, .495f, false, [0, 0])
            { AxleCenter = .33f }, new Color("#25b8c6"), false);
    private static readonly string[] Colors =
        ["#c5c8c7", "#b2b6b8", "#343b42", "#e3e0d7", "#384d63", "#704339", "#647567", "#a29680"];
    private readonly VehicleSpec[] specs;
    private readonly Dictionary<string, PackedScene> scenes = new();
    private readonly int[] totals;

    private NativeFleet()
    {
        using var file = Godot.FileAccess.Open(Folder + "fleet.json", Godot.FileAccess.ModeFlags.Read);
        if (file == null) throw new InvalidDataException("Отсутствуют данные моделей трафика.");
        specs = JsonSerializer.Deserialize<VehicleSpec[]>(file.GetAsText(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        if (!specs.Any(p => p.Kind == "sport") || specs.Any(p =>
            p.Weights.Length != 2 || p.WheelRadius <= 0 || p.Track <= 0 || p.Wheelbase <= 0 ||
            !ResourceLoader.Exists(Folder + p.Id + ".glb")))
            throw new InvalidDataException("Пакет кузовов трафика повреждён.");
        totals = [specs.Sum(p => p.Weights[0]), specs.Sum(p => p.Weights[1])];
        if (totals.Any(n => n == 0)) throw new InvalidDataException("Данные моделей трафика повреждены.");
    }

    internal TrafficAppearance Pick(int id, bool petersburg)
    {
        var column = petersburg ? 1 : 0;
        var ticket = Seed(id * 941 + 17) * totals[column];
        var spec = specs.First(p => (ticket -= p.Weights[column]) < 0);
        return new TrafficAppearance(spec, new Color(Colors[(int)(Seed(id * 631 + 31) * Colors.Length)]),
            spec.Aged && Seed(id * 379 + 53) < .55);
    }

    internal TrafficVehicle Create(int id, bool petersburg) => Create(Pick(id, petersburg));

    internal TrafficVehicle Create(TrafficAppearance appearance) =>
        Build(appearance.Spec, appearance.Color, appearance.Aged);

    internal TrafficVehicle ForStyle(int style, Color color) => Build(specs[1 + style % (specs.Length - 1)], color, false);

    internal TrafficVehicle ForModel(string id, Color color) => Build(specs.First(spec => spec.Id == id), color, false);
    internal PlayerCar Racer(Color color, Func<Vector3, float?>? waterLevel)
    {
        var spec = specs.First(p => p.Kind == "sport");
        var racer = new PlayerCar { Name = "Rival", StreetMode = true, ComputerControls = default(DriverControls), WaterLevel = waterLevel };
        racer.AddChild(BuildModel(spec, color, false));
        return racer;
    }

    internal static double Seed(int id)
    {
        var n = unchecked((uint)id);
        n = unchecked((n ^ (n >> 16)) * 73244475u);
        n = unchecked((n ^ (n >> 16)) * 73244475u);
        return (n ^ (n >> 16)) / 4294967296d;
    }

    private TrafficVehicle Build(VehicleSpec spec, Color color, bool aged)
    {
        var body = new TrafficVehicle { Appearance = new TrafficAppearance(spec, color, aged), Name = "Traffic_" + spec.Id };
        body.AddChild(BuildModel(spec, color, aged));
        return body;
    }

    private Node3D BuildModel(VehicleSpec spec, Color color, bool aged)
    {
        if (!scenes.TryGetValue(spec.Id, out var scene))
            scenes[spec.Id] = scene = GD.Load<PackedScene>(Folder + spec.Id + ".glb") ??
                throw new InvalidDataException("Отсутствует модель " + spec.Id);
        var model = scene.Instantiate<Node3D>();
        VehicleMaterials.Apply(model, color, aged);
        if (spec.Kind == "bus") TransitModels.AddDestination(model, "АВТОБУС");
        return model;
    }
}

internal partial class TrafficVehicle : RigidBody3D
{
    internal TrafficAppearance Appearance { get; set; }
    internal VehicleSpec Spec => Appearance.Spec;
    private readonly Node3D?[] wheels = new Node3D?[4];
    private readonly bool[] frontWheels = new bool[4];
    private readonly Vector3[] wheelScales = new Vector3[4];
    private Node3D? brakes, left, right;
    private VehicleHeadlamps? headlamps;
    private float rotation, wheelTurn;
    private float impact;
    private bool placed;
    private bool brakeOn, visualDirty;
    private int indicator;
    private Transform3D? pendingRoadPose;
    private Transform3D renderFrom;
    private float pendingAge, pendingTime;
    private Vector3 groundPoint;
    private Vector3 groundHeading;
    private Vector3 groundUp;
    private float groundLift, groundAge;
    private Vector3 previousVelocity;
    private (Vector3 Linear, Vector3 Angular)? heldMotion;
    internal bool DeferVisuals { get; set; }
    internal bool VisualOnly { get; private set; }

    public override void _Ready()
    {
        Mass = Spec.Mass;
        CollisionLayer = 4;
        CollisionMask = 7;
        ContinuousCd = true;
        FreezeMode = FreezeModeEnum.Kinematic;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = new Vector3(0, -.38f, 0);
        LinearDamp = .12f;
        AngularDamp = 1;
        PhysicsMaterialOverride = new PhysicsMaterial { Friction = .25f, Bounce = .04f };
        MaxContactsReported = 12;
        bool sport = Spec.Kind == "sport";
        var height = sport ? .55f : Spec.Height - .28f;
        Inertia = Spec.Inertia(height);
        using var shape = new BoxShape3D { Size = new Vector3(Spec.Width, height, Spec.Length) };
        AddChild(new CollisionShape3D
        {
            Shape = shape,
            Position = sport ? Vector3.Zero : Vector3.Up * (height * .5f + .18f - Spec.RideHeight)
        });
        for (int i = 0; i < wheels.Length; i++)
        {
            wheels[i] = FindChild("Wheel" + i, true, false) as Node3D;
            if (wheels[i] is not { } wheel) continue;
            frontWheels[i] = ToLocal(wheel.GlobalPosition).Z < 0;
            wheelScales[i] = wheel.Scale;
        }
        brakes = FindChild("BrakeLights", true, false) as Node3D;
        left = FindChild("LeftIndicator", true, false) as Node3D;
        right = FindChild("RightIndicator", true, false) as Node3D;
        Lights(false, 0, 0);
    }

    internal void Hold()
    {
        if (!Freeze) heldMotion = (LinearVelocity, AngularVelocity);
        Freeze = true;
    }

    internal void Reuse(TrafficAppearance appearance)
    {
        if (Appearance != appearance)
        {
            VehicleMaterials.Repaint(GetChild<Node3D>(0), appearance.Color, appearance.Aged);
            Appearance = appearance;
        }
    }

    internal void Park()
    {
        Visible = false;
        headlamps?.SetEnabled(false);
        Freeze = true;
        CollisionLayer = 0;
        CollisionMask = 0;
        placed = false;
        impact = wheelTurn = rotation = 0;
        groundUp = Vector3.Zero;
        heldMotion = null;
        visualDirty = true;
        VisualOnly = false;
        pendingRoadPose = null;
        brakeOn = false;
        indicator = 0;
        previousVelocity = LinearVelocity = AngularVelocity = Vector3.Zero;
        Lights(false, 0, 0);
    }

    internal void SetHeadlights(bool night)
    {
        if (night && Visible)
            headlamps ??= new VehicleHeadlamps(this, player: false, new Vector3(
                Spec.Width * .37f, .65f - Spec.RideHeight, -Spec.Length * .5f - .04f));
        headlamps?.SetEnabled(night && Visible);
    }
    internal bool ReactingToImpact => impact > 0 && !Freeze;
    internal TrafficMotion Motion(Vector3 routePoint, Vector3 routeForward, float routeSpeed)
    {
        if (VisualOnly) return new TrafficMotion(routePoint, routeForward, routeSpeed);
        if (Freeze || !Visible) return new TrafficMotion(Visible ? Position : routePoint, routeForward, routeSpeed);
        var nose = (-Basis.Z) with { Y = 0 };
        var velocity = LinearVelocity with { Y = 0 };
        var heading = velocity.LengthSquared() > .36f ? velocity.Normalized() :
            nose.LengthSquared() > .04f ? nose.Normalized() : routeForward;
        return new TrafficMotion(Position, heading, velocity.Length());
    }

    internal void Follow(Vector3 point, Vector3 forward, float speed, bool active, Vector3 observer,
        float dt, bool braking = false, int turn = 0, float clock = 0, bool held = false, bool yielding = false,
        float steer = 0, bool collidable = true)
    {
        if (Visible != active) Visible = active;
        if (!active)
        {
            if (!Freeze) Freeze = true;
            if (CollisionLayer != 0) CollisionLayer = 0;
            if (CollisionMask != 0) CollisionMask = 0;
            placed = false;
            groundUp = Vector3.Zero;
            heldMotion = null;
            VisualOnly = false;
            pendingRoadPose = null;
            return;
        }
        if (forward.LengthSquared() < .001f) forward = placed ? -Basis.Z : Vector3.Forward;
        var roadPose = new Transform3D(Basis.LookingAt(forward), point + Vector3.Up * Spec.RideHeight);
        if (!collidable && DeferVisuals)
        {
            if (!Freeze) Freeze = true;
            if (CollisionLayer != 0) CollisionLayer = 0;
            if (CollisionMask != 0) CollisionMask = 0;
            if (point.DistanceSquaredTo(observer) < 150 * 150)
            {
                groundAge += dt;
                if (!VisualOnly || !placed || groundAge >= .10f || groundPoint.DistanceSquaredTo(point) > 3 * 3)
                {
                    var (grounded, supports) = GroundedPose(point, forward, .95f, above: 1.6f, findRoadBelow: true);
                    groundPoint = point;
                    groundAge = 0;
                    groundUp = supports >= 2 ? grounded.Basis.Y : Vector3.Zero;
                    groundLift = grounded.Origin.Y - point.Y;
                }
                if (groundUp != Vector3.Zero)
                    roadPose = new Transform3D(Basis.LookingAt(forward.Slide(groundUp), groundUp), point + Vector3.Up * groundLift);
            }
            else groundUp = Vector3.Zero;
            if (VisualOnly && placed)
            {
                renderFrom = Transform;
                pendingAge = 0;
                pendingTime = Mathf.Min(.035f, dt);
            }
            else pendingAge = pendingTime = 0;
            pendingRoadPose = roadPose;
            VisualOnly = true;
            placed = true;
            Animate(speed, dt, braking, turn, clock, held, steer);
            return;
        }
        if (VisualOnly)
        {
            VisualOnly = false;
            pendingRoadPose = null;
            placed = false;
            groundUp = Vector3.Zero;
        }
        if (CollisionMask != 7) CollisionMask = 7;
        var distance = Position.DistanceSquaredTo(observer);
        var near = point.DistanceSquaredTo(observer) < 85 * 85;
        impact = Mathf.Max(0, impact - dt);
        var keepPhysical = placed && (!Freeze || heldMotion.HasValue) && (distance < 40 * 40 || impact > 0);
        var enterPhysics = !held && !keepPhysical && roadPose.Origin.DistanceSquaredTo(observer) < 18 * 18;
        if (!placed || (!keepPhysical && !held))
        {
            if (near)
            {
                groundAge += dt;
                if (enterPhysics || !DeferVisuals || !placed || groundUp == Vector3.Zero ||
                    groundAge > .085f || point.DistanceSquaredTo(groundPoint) > 1.55f * 1.55f ||
                    groundHeading.Dot(forward) < .998f)
                {
                    var (grounded, supports) = GroundedPose(point, forward, enterPhysics ? 1.7f : .95f,
                        above: 1.6f, findRoadBelow: true);
                    if (enterPhysics && supports < 2)
                    {
                        Visible = false;
                        if (!Freeze) Freeze = true;
                        if (CollisionLayer != 0) CollisionLayer = 0;
                        if (CollisionMask != 0) CollisionMask = 0;
                        placed = false;
                        groundUp = Vector3.Zero;
                        return;
                    }
                    roadPose = grounded;
                    groundPoint = point;
                    groundHeading = forward;
                    groundUp = grounded.Basis.Y;
                    groundLift = grounded.Origin.Y - point.Y;
                    groundAge = 0;
                }
                else roadPose = new Transform3D(Basis.LookingAt(forward.Slide(groundUp), groundUp), point + Vector3.Up * groundLift);
            }
            else groundUp = Vector3.Zero;
            if (!Freeze) Freeze = true;
            heldMotion = null;
            Transform = roadPose;
            if (!placed) ResetPhysicsInterpolation();
            placed = true;
        }
        if (CollisionLayer != 4) CollisionLayer = 4;
        if (held)
        {
            if (!Freeze) Freeze = true;
        }
        else if (keepPhysical || enterPhysics)
        {
            if (Freeze)
            {
                Freeze = false;
                LinearVelocity = heldMotion?.Linear ?? forward * speed;
                AngularVelocity = heldMotion?.Angular ?? Vector3.Zero;
                heldMotion = null;
            }
            ApplyGuidance(roadPose, forward, speed, yielding);
        }
        Animate(speed, dt, braking, turn, clock, held, steer);
        previousVelocity = Freeze ? forward * speed : LinearVelocity;
    }

    private void Animate(float speed, float dt, bool braking, int turn, float clock, bool held, float steer)
    {
        var signal = clock % .8f < .4f ? turn : 0;
        visualDirty |= brakeOn != braking || indicator != signal;
        brakeOn = braking;
        indicator = signal;
        if (!held)
        {
            visualDirty |= speed > .001f || Mathf.Abs(wheelTurn - steer) > .0001f;
            rotation = Mathf.Wrap(rotation - speed / Spec.WheelRadius * dt, -Mathf.Pi, Mathf.Pi);
            wheelTurn = Mathf.Lerp(wheelTurn, steer, 1 - Mathf.Exp(-10 * dt));
        }
        if (!DeferVisuals) FlushVisuals();
    }

    internal void FlushVisuals(float frameTime = 0)
    {
        if (!Visible) return;
        if (pendingRoadPose is { } roadPose)
        {
            pendingAge += frameTime;
            if (pendingAge < pendingTime)
                Transform = renderFrom.InterpolateWith(roadPose, pendingAge / pendingTime);
            else
            {
                Transform = roadPose;
                pendingRoadPose = null;
            }
        }
        if (!visualDirty) return;
        visualDirty = false;
        Lights(brakeOn, indicator, 0);
        var spin = new Basis(Vector3.Right, rotation);
        var front = new Basis(Vector3.Up, wheelTurn) * spin;
        for (int i = 0; i < wheels.Length; i++)
        {
            if (wheels[i] is not { } wheel) continue;
            var basis = frontWheels[i] ? front : spin;
            var scale = wheelScales[i];
            wheel.Basis = new Basis(basis.X * scale.X, basis.Y * scale.Y, basis.Z * scale.Z);
        }
    }

    private (Transform3D Pose, int Supports) GroundedPose(Vector3 point, Vector3 forward, float depth, float above = .65f,
        bool findRoadBelow = false)
    {
        forward.Y = 0;
        forward = forward.Normalized();
        var perpendicular = forward.Cross(Vector3.Up);
        var space = GetWorld3D().DirectSpaceState;
        var supports = 0;
        var sum = 0f;
        float Height(Vector3 p)
        {
            using var query = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * above, p - Vector3.Up * depth, 1);
            var hit = space.IntersectRay(query);
            if (!HasSupport(hit))
            {
                if (!findRoadBelow) return p.Y;
                query.From = p - Vector3.Up * Math.Max(0, depth - .04f);
                query.To = p - Vector3.Up * 2.15f;
                hit = space.IntersectRay(query);
                if (!HasSupport(hit) || hit["collider"].AsGodotObject() is not Node hitBody ||
                    hitBody.GetParent()?.Name.ToString() is not ("road" or "junction")) return p.Y;
            }
            var height = ((Vector3)hit["position"]).Y;
            supports++;
            sum += height;
            return height;
        }
        static bool HasSupport(Godot.Collections.Dictionary hit) =>
            hit.Count > 0 && ((Vector3)hit["normal"]).Y >= .6f;
        var half = forward * (Spec.Wheelbase * .5f);
        var lateral = perpendicular * (Spec.Track * .5f);
        var axles = point + forward * Spec.AxleCenter;
        var frontLeft = Height(axles + half - lateral);
        var frontRight = Height(axles + half + lateral);
        var backLeft = Height(axles - half - lateral);
        var backRight = Height(axles - half + lateral);
        forward.Y = (frontLeft + frontRight - backLeft - backRight) / (2 * Spec.Wheelbase);
        perpendicular.Y = (frontRight + backRight - frontLeft - backLeft) / (2 * Spec.Track);
        var basis = new Basis(perpendicular.Normalized(), perpendicular.Cross(forward).Normalized(), -forward.Normalized()).Orthonormalized();
        point.Y = (supports == 0 ? point.Y : sum / supports - forward.Y * Spec.AxleCenter) + Spec.RideHeight;
        return (new Transform3D(basis, point), supports);
    }

    private void ApplyGuidance(Transform3D road, Vector3 forward, float speed, bool yielding)
    {
        var error = road.Origin - Position;
        var velocity = LinearVelocity;
        var angular = AngularVelocity;
        var chassisDirection = -Basis.Z;
        if (new Vector2(chassisDirection.X, chassisDirection.Z).LengthSquared() < .04f) chassisDirection = forward;
        var (surface, supports) = GroundedPose(Position - Vector3.Up * Spec.RideHeight, chassisDirection, 1.7f);
        if (supports >= 2)
        {
            var compression = surface.Origin.Y - Position.Y;
            var lift = SupportForce(Mass, compression, velocity.Y);
            ApplyCentralForce(Vector3.Up * lift);
            var upright = Basis.Y.Cross(surface.Basis.Y) * (impact > 0 ? 1200 : 68000);
            ApplyTorque(new Vector3((upright.X - angular.X * 2600) * (Inertia.X / 1700), 0,
                (upright.Z - angular.Z * 2600) * (Inertia.Z / 760)));
        }
        if (impact > 0)
        {
            if (supports >= 2)
            {
                var horizontal = velocity with { Y = 0 };
                ApplyCentralForce((-horizontal * Mass * 1.4f).LimitLength(Mass * 3.2f));
            }
            return;
        }
        if (yielding)
        {
            if (supports < 2) return;
            var heading = (chassisDirection with { Y = 0 }).Normalized();
            var along = velocity.Dot(heading);
            var lateral = (velocity with { Y = 0 }) - heading * along;
            var acceleration = Mathf.Clamp((speed - along) * 2.8f, -8.5f, 2.7f);
            ApplyCentralForce(Mass * (heading * acceleration - (lateral * 3).LimitLength(4)));
            ApplyTorque(Vector3.Up * (Mathf.Clamp(-angular.Y * 2700, -8000, 8000) * (Inertia.Y / 2100)));
            return;
        }
        var force = (forward * speed - velocity) * 2200 + error * 900;
        force.Y = 0;
        ApplyCentralForce(force.LimitLength(14000) * (Mass / 1200));
        var from = -Basis.Z;
        from.Y = 0;
        var delta = from.Normalized().SignedAngleTo(forward, Vector3.Up);
        ApplyTorque(Vector3.Up * (Mathf.Clamp(delta * 6000 - angular.Y * 2500, -8000, 8000) * (Inertia.Y / 2100)));
    }

    internal static float SupportForce(float mass, float compression, float verticalSpeed) =>
        mass * Mathf.Clamp(9.8f + compression * 40 - verticalSpeed * (11000f / 1200), 0, 30);

    private void Lights(bool braking, int turn, float time)
    {
        if (brakes != null) brakes.Visible = braking;
        if (left != null) left.Visible = turn < 0 && time % .8f < .4f;
        if (right != null) right.Visible = turn > 0 && time % .8f < .4f;
    }

    public override void _IntegrateForces(PhysicsDirectBodyState3D state)
    {
        var speed = new Vector2(previousVelocity.X, previousVelocity.Z).Length();
        for (int i = 0; i < state.GetContactCount(); i++)
        {
            var impulse = state.GetContactImpulse(i).Length();
            var collider = state.GetContactColliderObject(i);
            if (collider is RigidBody3D && impulse >= 180)
                impact = .7f;
            if (collider is not CityObstacle obstacle ||
                !CityObstacle.ShouldBreak(obstacle.Prop.Kind, obstacle.Prop.Fence, impulse, speed)) continue;
            var velocity = previousVelocity;
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(obstacle)) obstacle.Hit(impulse, speed, velocity);
            }).CallDeferred();
        }
    }
}
