using System;
using Godot;

internal sealed partial class StreetWeatherEffects : Node3D
{
    internal const uint RainOccluderLayer = 524288;
    private static readonly Vector3 CoverUpdateStep = new(12, 24, 12);
    private const float CoverWidth = 76;
    private struct Drop
    {
        internal Vector3 Position, Velocity;
        internal float Age, Life, Size, Floor;
    }

    private readonly Drop[] drops = new Drop[160];
    private readonly float[] sprayIntervals = new float[4];
    private readonly Random random = new(20139);
    private GpuParticles3D? rain;
    private GpuParticlesCollisionHeightField3D? rainCover;
    private ShaderMaterial? rainMaterial;
    private int coverGeometryVersion = -1;
    private int rainQuality = -1;
    private float rainIntensity;
    private double rainTail;
    private MultiMesh? spray;
    private int next;

    internal void Follow(Camera3D camera, CityStream? stream = null)
    {
        if (rain == null || rainCover == null || !rain.Emitting && rainTail <= 0) return;
        var anchor = camera.GlobalPosition - camera.GlobalBasis.Z * 6;
        if (rain.Emitting) rain.GlobalPosition = anchor + Vector3.Up * 9;
        var coverPosition = anchor.Snapped(CoverUpdateStep) + Vector3.Up * 34;
        var geometryVersion = stream?.RainGeometryVersion(coverPosition, CoverWidth / 2) ?? 0;
        if (rainCover.GlobalPosition != coverPosition)
            rainCover.GlobalPosition = coverPosition;
        else if (coverGeometryVersion != geometryVersion)
            RenderingServer.ParticlesCollisionHeightFieldUpdate(rainCover.GetBase());
        coverGeometryVersion = geometryVersion;
    }

    internal void SetRain(float intensity, int quality, Camera3D camera, CityStream? stream = null)
    {
        if (intensity <= StreetWater.RainThreshold)
        {
            if (rain?.Emitting == true)
            {
                rainTail = rain.Lifetime;
                rain.Emitting = false;
            }
            return;
        }

        if (rain == null)
        {
            rainCover = new GpuParticlesCollisionHeightField3D
            {
                Name = "RainCover", Size = new Vector3(CoverWidth, 116, CoverWidth),
                Resolution = GpuParticlesCollisionHeightField3D.ResolutionEnum.Resolution256,
                HeightfieldMask = RainOccluderLayer, CullMask = RainOccluderLayer
            };
            AddChild(rainCover);
            rainMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://StreetRain.gdshader"), RenderPriority = 1 };
            rain = new GpuParticles3D
            {
                Name = "Rain", Amount = 2200, Lifetime = .62, Preprocess = .55, LocalCoords = false,
                Emitting = false, Layers = RainOccluderLayer,
                VisibilityAabb = new Aabb(new Vector3(-32, -25, -32), new Vector3(64, 30, 64)),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                DrawPass1 = new QuadMesh { Size = new Vector2(.066f, .43f), Material = rainMaterial },
                ProcessMaterial = new ParticleProcessMaterial
                {
                    EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(19, 3, 19),
                    Direction = new Vector3(.10f, -1, .05f).Normalized(), Spread = 3,
                    InitialVelocityMin = 20, InitialVelocityMax = 26,
                    CollisionMode = ParticleProcessMaterial.CollisionModeEnum.HideOnContact
                }
            };
            AddChild(rain);
        }
        if (rainQuality != quality || !Mathf.IsEqualApprox(rainIntensity, intensity))
        {
            rainQuality = quality;
            rainIntensity = intensity;
            rain.AmountRatio = Mathf.Lerp(.32f, 1, intensity) * (quality switch { 0 => 1, 1 => .82f, 2 => .62f, _ => .4f });
            rainMaterial!.SetShaderParameter("intensity", intensity);
        }
        if (!rain.Emitting)
        {
            rainCover!.Show();
            rain.Emitting = true;
            Follow(camera, stream);
        }
    }

    internal void Spray(float dt, PlayerCar car, int quality)
    {
        if (car.Freeze) return;
        var velocity = car.LinearVelocity;
        var planar = velocity with { Y = 0 };
        var speed = planar.Length();
        if (speed < 1.3f && velocity.Y > -1.6f)
        {
            Array.Clear(sprayIntervals);
            return;
        }
        for (var index = 0; index < car.WaterSpray.Length; index++)
        {
            var wheel = car.WaterSpray[index];
            if (wheel.Depth <= .004f || wheel.Puddle && speed < 1.3f)
            {
                sprayIntervals[index] = 0;
                continue;
            }
            sprayIntervals[index] -= dt;
            if (sprayIntervals[index] > 0) continue;
            sprayIntervals[index] = quality >= 2 ? .060f : .040f;
            spray ??= CreateSpray();
            var offset = (wheel.Position - car.GlobalPosition) with { Y = 0 };
            var outward = car.GlobalBasis.X;
            if (offset.Dot(outward) < 0) outward = -outward;
            var power = wheel.Puddle ? Mathf.Clamp(speed * .15f, .45f, 3.2f)
                : Mathf.Clamp(speed * .18f - velocity.Y * .62f + wheel.Depth * 2.7f, .8f, 6);
            var count = wheel.Puddle ? (quality >= 2 ? 3 : 6) : (quality >= 2 ? 5 : 8);
            for (var i = 0; i < count; i++)
            {
                var age = .24f + random.NextSingle() * (wheel.Puddle ? .15f : .34f);
                var point = wheel.Position + outward * .11f + planar * .012f;
                drops[next] = new Drop
                {
                    Position = point, Life = age, Floor = point.Y,
                    Velocity = planar * (wheel.Puddle ? .45f : .16f) + outward * power * (.45f + random.NextSingle() * .75f) +
                        Vector3.Up * power * (.24f + random.NextSingle() * .54f),
                    Size = (wheel.Puddle ? .039f : .046f) * (.65f + random.NextSingle() * .95f)
                };
                next = (next + 1) % drops.Length;
            }
        }
    }

    private MultiMesh CreateSpray()
    {
        var mesh = new SphereMesh
        {
            Radius = .5f, Height = 1, RadialSegments = 8, Rings = 3,
            Material = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = .28f,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, RenderPriority = 2
            }
        };
        var instances = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh,
            InstanceCount = drops.Length, VisibleInstanceCount = 0
        };
        AddChild(new MultiMeshInstance3D
        {
            Name = "WheelSplash", Multimesh = instances, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        return instances;
    }

    public override void _Process(double delta)
    {
        if (rainTail > 0)
        {
            rainTail = Math.Max(0, rainTail - delta);
            if (rainTail <= 0 && rain?.Emitting == false) rainCover?.Hide();
        }
        if (spray == null || spray.VisibleInstanceCount == 0 && !Array.Exists(drops, drop => drop.Life > 0)) return;
        var count = 0;
        var dt = (float)delta;
        for (var i = 0; i < drops.Length; i++)
        {
            ref var drop = ref drops[i];
            if (drop.Life <= 0) continue;
            drop.Age += dt;
            drop.Position += drop.Velocity * dt;
            drop.Velocity += Vector3.Down * 10 * dt;
            if (drop.Age >= drop.Life || drop.Position.Y < drop.Floor - .015f)
            {
                drop.Life = 0;
                continue;
            }

            var scale = new Vector3(drop.Size, drop.Size * 1.75f, drop.Size);
            spray.SetInstanceTransform(count, new Transform3D(Basis.FromScale(scale), drop.Position));
            spray.SetInstanceColor(count++, new Color(.75f, .86f, .89f, .8f * (1 - drop.Age / drop.Life)));
        }
        spray.VisibleInstanceCount = count;
    }
}
