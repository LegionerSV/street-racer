using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record VehicleSpec(string Id, string Kind, float Length, float Width, float Height, float Wheelbase,
    float Track, float WheelRadius, float RideHeight, bool Aged, int[] Weights);

internal sealed class NativeFleet
{
    private const string Folder = "res://assets/traffic/";
    private static NativeFleet? shared;
    internal static NativeFleet Instance => shared ??= new NativeFleet();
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

    internal TrafficVehicle Create(int id, bool petersburg)
    {
        var column = petersburg ? 1 : 0;
        var ticket = Seed(id * 941 + 17) * totals[column];
        var spec = specs.First(p => (ticket -= p.Weights[column]) < 0);
        return Build(spec, new Color(Colors[(int)(Seed(id * 631 + 31) * Colors.Length)]),
            spec.Aged && Seed(id * 379 + 53) < .55);
    }

    internal TrafficVehicle ForStyle(int style, Color color) => Build(specs[1 + style % (specs.Length - 1)], color, false);
    internal TrafficVehicle Racer(Color color) => Build(specs.First(p => p.Kind == "sport"), color, false);

    internal static double Seed(int id)
    {
        var n = unchecked((uint)id);
        n = unchecked((n ^ (n >> 16)) * 73244475u);
        n = unchecked((n ^ (n >> 16)) * 73244475u);
        return (n ^ (n >> 16)) / 4294967296d;
    }

    private TrafficVehicle Build(VehicleSpec spec, Color color, bool aged)
    {
        if (!scenes.TryGetValue(spec.Id, out var scene))
            scenes[spec.Id] = scene = GD.Load<PackedScene>(Folder + spec.Id + ".glb") ??
                throw new InvalidDataException("Отсутствует модель " + spec.Id);
        var model = scene.Instantiate<Node3D>();
        VehicleMaterials.Apply(model, color, aged);
        var body = new TrafficVehicle { Spec = spec, Name = "Traffic_" + spec.Id };
        body.AddChild(model);
        return body;
    }
}

internal partial class TrafficVehicle : RigidBody3D
{
    internal VehicleSpec Spec { get; init; } = null!;
    private readonly Node3D?[] wheels = new Node3D?[4];
    private Node3D? brakes, left, right;
    private float rotation;
    private float impact;
    private bool placed;
    private Vector3 previousVelocity;

    public override void _Ready()
    {
        Mass = 1200;
        CollisionLayer = 4;
        CollisionMask = 7;
        ContinuousCd = true;
        FreezeMode = FreezeModeEnum.Kinematic;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = new Vector3(0, -.38f, 0);
        Inertia = new Vector3(1700, 2100, 760);
        LinearDamp = .12f;
        AngularDamp = 1;
        PhysicsMaterialOverride = new PhysicsMaterial { Friction = .25f, Bounce = .04f };
        MaxContactsReported = 12;
        bool sport = Spec.Kind == "sport";
        var height = sport ? .55f : Spec.Height - .28f;
        using var shape = new BoxShape3D { Size = new Vector3(Spec.Width, height, Spec.Length) };
        AddChild(new CollisionShape3D
        {
            Shape = shape,
            Position = sport ? Vector3.Zero : Vector3.Up * (height * .5f + .18f - Spec.RideHeight)
        });
        for (int i = 0; i < wheels.Length; i++) wheels[i] = FindChild("Wheel" + i, true, false) as Node3D;
        brakes = FindChild("BrakeLights", true, false) as Node3D;
        left = FindChild("LeftIndicator", true, false) as Node3D;
        right = FindChild("RightIndicator", true, false) as Node3D;
        Lights(false, 0, 0);
    }

    internal void Hold() => Freeze = true;
    internal bool ReactingToImpact => impact > 0 && !Freeze;
    internal TrafficMotion Motion(Vector3 routePoint, Vector3 routeForward, float routeSpeed)
    {
        if (Freeze || !Visible) return new TrafficMotion(Visible ? Position : routePoint, routeForward, routeSpeed);
        var nose = (-Basis.Z) with { Y = 0 };
        var velocity = LinearVelocity with { Y = 0 };
        var heading = velocity.LengthSquared() > .36f ? velocity.Normalized() :
            nose.LengthSquared() > .04f ? nose.Normalized() : routeForward;
        return new TrafficMotion(Position, heading, velocity.Length());
    }

    internal void Follow(Vector3 point, Vector3 forward, float speed, bool active, Vector3 observer,
        float dt, bool braking = false, int turn = 0, float clock = 0, bool held = false, bool yielding = false)
    {
        Visible = active;
        if (!active)
        {
            Freeze = true;
            CollisionLayer = 0;
            placed = false;
            return;
        }
        if (forward.LengthSquared() < .001f) forward = placed ? -Basis.Z : Vector3.Forward;
        var distance = Position.DistanceSquaredTo(observer);
        var near = point.DistanceSquaredTo(observer) < 70 * 70;
        var roadPose = new Transform3D(Basis.LookingAt(forward), point + Vector3.Up * Spec.RideHeight);
        impact = Mathf.Max(0, impact - dt);
        var keepPhysical = placed && !Freeze && (distance < 40 * 40 || impact > 0);
        var activatePhysical = !held && (keepPhysical || roadPose.Origin.DistanceSquaredTo(observer) < 18 * 18);
        if (!placed || (!activatePhysical && !held))
        {
            Freeze = true;
            if (near) roadPose = GroundedPose(point, forward, .95f).Pose;
            Transform = roadPose;
            placed = true;
        }
        CollisionLayer = 4;
        if (held) Freeze = true;
        else if (activatePhysical)
        {
            if (Freeze)
            {
                Freeze = false;
                LinearVelocity = forward * speed;
                AngularVelocity = Vector3.Zero;
            }
            ApplyGuidance(roadPose, forward, speed, yielding);
        }
        Lights(braking, turn, clock);
        rotation -= speed / Spec.WheelRadius * dt;
        foreach (var wheel in wheels)
            if (wheel != null) wheel.Rotation = new Vector3(rotation, 0, 0);
        previousVelocity = LinearVelocity;
    }

    private (Transform3D Pose, int Supports) GroundedPose(Vector3 point, Vector3 forward, float depth)
    {
        forward.Y = 0;
        forward = forward.Normalized();
        var perpendicular = forward.Cross(Vector3.Up);
        var space = GetWorld3D().DirectSpaceState;
        var supports = 0;
        var sum = 0f;
        float Height(Vector3 p)
        {
            using var query = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * .65f, p - Vector3.Up * depth, 1);
            var hit = space.IntersectRay(query);
            if (hit.Count == 0 || ((Vector3)hit["normal"]).Y < .6f) return p.Y;
            var height = ((Vector3)hit["position"]).Y;
            supports++;
            sum += height;
            return height;
        }
        var half = forward * (Spec.Wheelbase * .5f);
        var lateral = perpendicular * (Spec.Track * .5f);
        var frontLeft = Height(point + half - lateral);
        var frontRight = Height(point + half + lateral);
        var backLeft = Height(point - half - lateral);
        var backRight = Height(point - half + lateral);
        forward.Y = (frontLeft + frontRight - backLeft - backRight) / (2 * Spec.Wheelbase);
        perpendicular.Y = (frontRight + backRight - frontLeft - backLeft) / (2 * Spec.Track);
        var basis = new Basis(perpendicular.Normalized(), perpendicular.Cross(forward).Normalized(), -forward.Normalized()).Orthonormalized();
        point.Y = (supports == 0 ? point.Y : sum / supports) + Spec.RideHeight;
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
            var lift = Mathf.Clamp(Mass * 9.8f + compression * 48000 - velocity.Y * 11000, 0, 36000);
            ApplyCentralForce(Vector3.Up * lift);
            var upright = Basis.Y.Cross(surface.Basis.Y) * (impact > 0 ? 1200 : 68000);
            ApplyTorque(new Vector3(upright.X - angular.X * 2600, 0, upright.Z - angular.Z * 2600));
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
            ApplyTorque(Vector3.Up * Mathf.Clamp(-angular.Y * 2700, -8000, 8000));
            return;
        }
        var force = (forward * speed - velocity) * 2200 + error * 900;
        force.Y = 0;
        ApplyCentralForce(force.LimitLength(14000));
        var from = -Basis.Z;
        from.Y = 0;
        var delta = from.Normalized().SignedAngleTo(forward, Vector3.Up);
        ApplyTorque(Vector3.Up * Mathf.Clamp(delta * 6000 - angular.Y * 2500, -8000, 8000));
    }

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
