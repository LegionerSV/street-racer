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
        internal TyreSurface Surface;
        internal Color Color;
    }

    private struct GuardrailSpark
    {
        internal Vector3 Point, Velocity;
        internal float Lifetime;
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
    private MultiMesh? spray, smoke;
    private SkidMarks? skidMarks;
    private int next;
    private readonly GuardrailSpark[] guardrailSparks = new GuardrailSpark[24];
    private MultiMesh? sparkMesh;
    private int nextSpark;
    private float sparkDelay;
    internal int GuardrailBursts { get; private set; }
    internal Vector3 GuardrailSparkOrigin { get; private set; }
    internal float SkidMarkLift { get; init; } = .012f;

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
        Spark(dt, car);
        if (car.Freeze)
        {
            skidMarks?.BreakStrokes();
            return;
        }
        if (skidMarks == null && Array.Exists(car.TyreSlips, static wheel => wheel.Skid >= .05f))
        {
            skidMarks = new SkidMarks { Name = "SkidMarks", Lift = SkidMarkLift };
            AddChild(skidMarks);
        }
        skidMarks?.Record(car.TyreSlips);
        var velocity = car.LinearVelocity;
        var planar = velocity with { Y = 0 };
        var speed = planar.Length();
        for (var index = 0; index < car.WaterSpray.Length; index++)
        {
            var wheel = car.WaterSpray[index];
            var slip = car.TyreSlips[index];
            var splashing = wheel.Depth > .004f && (speed >= 1.3f || !wheel.Puddle && velocity.Y <= -1.6f);
            if (!splashing && slip.Strength < .08f)
            {
                sprayIntervals[index] = 0;
                continue;
            }
            sprayIntervals[index] -= dt;
            if (sprayIntervals[index] > 0) continue;
            sprayIntervals[index] = quality >= 2 ? .060f : .040f;
            var contactPoint = splashing ? wheel.Position : slip.Position;
            var offset = (contactPoint - car.GlobalPosition) with { Y = 0 };
            var outward = car.GlobalBasis.X;
            if (offset.Dot(outward) < 0) outward = -outward;
            if (!splashing)
            {
                EmitTyreSlip(slip, car, outward, planar, sprayIntervals[index], quality);
                continue;
            }
            spray ??= CreateParticles(TyreSurface.Wet);
            var power = wheel.Puddle ? Mathf.Clamp(speed * .15f, .45f, 3.2f)
                : Mathf.Clamp(speed * .18f - velocity.Y * .62f + wheel.Depth * 2.7f, .8f, 6);
            var count = wheel.Puddle ? (quality >= 2 ? 3 : 6) : (quality >= 2 ? 5 : 8);
            for (var i = 0; i < count; i++)
            {
                var age = .24f + random.NextSingle() * (wheel.Puddle ? .15f : .34f);
                var point = wheel.Position + outward * .11f + planar * .012f;
                AddDrop(new Drop
                {
                    Position = point, Life = age, Floor = point.Y,
                    Velocity = planar * (wheel.Puddle ? .45f : .16f) + outward * power * (.45f + random.NextSingle() * .75f) +
                        Vector3.Up * power * (.24f + random.NextSingle() * .54f),
                    Size = (wheel.Puddle ? .039f : .046f) * (.65f + random.NextSingle() * .95f),
                    Surface = TyreSurface.Wet, Color = new Color(.75f, .86f, .89f, .8f)
                });
            }
        }
    }

    private void Spark(float dt, PlayerCar car)
    {
        sparkDelay = Mathf.Max(0, sparkDelay - dt);
        if (sparkDelay > 0 || car.Freeze) return;
        sparkDelay = .075f;
        if ((car.GuardrailScrape ?? ProbeGuardrail(car)) is not { } scrape) return;
        if (sparkMesh == null)
        {
            var material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1f, .52f, .09f),
                EmissionEnabled = true, Emission = new Color(1f, .39f, .04f), EmissionEnergyMultiplier = 2.5f
            };
            sparkMesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new BoxMesh { Size = new Vector3(.026f, .026f, .16f), Material = material },
                InstanceCount = guardrailSparks.Length, VisibleInstanceCount = 0
            };
            AddChild(new MultiMeshInstance3D
            {
                Name = "GuardrailSparks", Multimesh = sparkMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
        GuardrailSparkOrigin = scrape.Point + scrape.SurfaceNormal * .055f;
        for (var i = 0; i < 8; i++)
        {
            guardrailSparks[nextSpark] = new GuardrailSpark
            {
                Point = GuardrailSparkOrigin,
                Velocity = -scrape.Tangent * (2.1f + i * .78f) + scrape.SurfaceNormal * (i % 3 * .55f + .72f) +
                    Vector3.Up * (.8f + i % 4 * .54f),
                Lifetime = .13f + i % 4 * .032f
            };
            nextSpark = (nextSpark + 1) % guardrailSparks.Length;
        }
        GuardrailBursts++;
    }

    private void AdvanceSparks(float dt)
    {
        if (sparkMesh == null) return;
        var visible = 0;
        foreach (ref var spark in guardrailSparks.AsSpan())
        {
            if (spark.Lifetime <= 0) continue;
            spark.Lifetime -= dt;
            if (spark.Lifetime <= 0) continue;
            spark.Point += spark.Velocity * dt;
            spark.Velocity += Vector3.Down * (13 * dt);
            var basis = Basis.LookingAt(spark.Velocity.Normalized());
            var scale = Mathf.Min(1, spark.Lifetime * 18);
            sparkMesh.SetInstanceTransform(visible++, new Transform3D(basis.Scaled(Vector3.One * scale), spark.Point));
        }
        sparkMesh.VisibleInstanceCount = visible;
    }

    private static (Vector3 Point, Vector3 SurfaceNormal, Vector3 Tangent)? ProbeGuardrail(PlayerCar car)
    {
        var velocity = car.LinearVelocity with { Y = 0 };
        var speed = velocity.Length();
        if (speed <= 4.5f) return null;
        var pose = car.GlobalTransform;
        var space = car.GetWorld3D().DirectSpaceState;
        using var query = new PhysicsRayQueryParameters3D { CollisionMask = 1, HitFromInside = true };
        for (var fore = -1; fore <= 1; fore++)
        {
            var origin = pose.Origin + pose.Basis.Z * (fore * 1.7f) - pose.Basis.Y * .14f;
            query.From = origin;
            for (var side = -1; side <= 1; side += 2)
            {
                query.To = origin + pose.Basis.X * (side * .90f);
                var hit = space.IntersectRay(query);
                if (hit.Count == 0 || hit["collider"].AsGodotObject() is not CityObstacle { Prop.Fence: "bridge" } rail) continue;
                var tangent = rail.GlobalBasis.Z;
                var pace = velocity.Dot(tangent);
                if (Mathf.Abs(pace) <= speed * .70f) continue;
                var normal = rail.GlobalBasis.X;
                if ((pose.Origin - rail.GlobalPosition).Dot(normal) < 0) normal = -normal;
                return ((Vector3)hit["position"], normal, tangent * Mathf.Sign(pace));
            }
        }
        return null;
    }

    private void EmitTyreSlip(TyreSlip slip, PlayerCar car, Vector3 outward, Vector3 velocity, float interval, int quality)
    {
        var loose = slip.Surface == TyreSurface.Dirt;
        var smoking = slip.Surface == TyreSurface.Dry;
        if (smoking) smoke ??= CreateParticles(TyreSurface.Dry);
        else spray ??= CreateParticles(slip.Surface);
        var count = 1 + Mathf.RoundToInt(slip.Strength * (quality >= 2 ? 3 : 6));
        if (smoking) count = Math.Min(4, count);
        var tint = slip.Surface switch
        {
            TyreSurface.Dirt => car.Wetness >= .2f ? new Color("#73543c") : new Color("#987553"),
            TyreSurface.Wet => new Color(.74f, .86f, .94f, .7f),
            _ => new Color(.76f, .79f, .82f, .48f)
        };
        var rollingBack = velocity.LengthSquared() > 1 ? -velocity.Normalized() : car.GlobalBasis.Z;
        for (var i = 0; i < count; i++)
        {
            var variation = random.NextSingle();
            var spread = random.NextSingle();
            var size = smoking ? .44f + variation * .46f : loose ? .024f + variation * .064f : .014f + variation * .030f;
            var lift = smoking ? size * .45f : .035f + spread * .045f;
            var start = slip.Position - velocity * (interval * i / count) +
                outward * (.06f + spread * .25f) + Vector3.Up * lift;
            var power = .45f + slip.Strength * 2.4f;
            var shade = Mathf.Lerp(.83f, 1.16f, random.NextSingle());
            AddDrop(new Drop
            {
                Position = start, Floor = slip.Position.Y, Life = smoking ? .7f + spread * .5f : .26f + spread * .38f,
                Velocity = velocity * (smoking ? .08f : .15f) + rollingBack * (power * variation) +
                    outward * (power * spread) + Vector3.Up * (smoking ? .48f + variation * .55f : power * (.40f + .68f * variation)),
                Size = size, Surface = slip.Surface, Color = new Color(tint.R * shade, tint.G * shade, tint.B * shade, tint.A)
            });
        }
    }

    private void AddDrop(Drop drop)
    {
        drops[next] = drop;
        next = (next + 1) % drops.Length;
    }

    private MultiMesh CreateParticles(TyreSurface surface)
    {
        var smoking = surface == TyreSurface.Dry;
        var material = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = .28f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, RenderPriority = 2
        };
        PrimitiveMesh mesh;
        if (smoking)
        {
            material.BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled;
            material.BillboardKeepScale = true;
            material.ProximityFadeEnabled = true;
            material.ProximityFadeDistance = .28f;
            material.AlbedoTexture = CreateSmokeTexture();
            mesh = new QuadMesh { Size = Vector2.One };
        }
        else mesh = new SphereMesh { Radius = .5f, Height = 1, RadialSegments = 8, Rings = 3 };
        mesh.Material = material;
        var instances = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh,
            InstanceCount = drops.Length, VisibleInstanceCount = 0
        };
        AddChild(new MultiMeshInstance3D
        {
            Name = smoking ? "WheelSmoke" : "WheelSplash", Multimesh = instances, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        return instances;
    }

    private static ImageTexture CreateSmokeTexture()
    {
        const int size = 64;
        using var field = new FastNoiseLite { Seed = 941, Frequency = .096f, FractalOctaves = 3 };
        using var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var local = new Vector2(x, y) * (2f / (size - 1)) - Vector2.One;
            var radius = new Vector2(local.X * .96f, local.Y * 1.12f).Length();
            var detail = field.GetNoise2D(x, y);
            var opacity = (1 - Mathf.SmoothStep(.13f, .77f + detail * .20f, radius)) * (.68f + detail * .24f);
            image.SetPixel(x, y, new Color(1, 1, 1, opacity));
        }
        return ImageTexture.CreateFromImage(image);
    }

    public override void _Process(double delta)
    {
        AdvanceSparks((float)delta);
        if (rainTail > 0)
        {
            rainTail = Math.Max(0, rainTail - delta);
            if (rainTail <= 0 && rain?.Emitting == false) rainCover?.Hide();
        }
        if (spray == null && smoke == null) return;
        var droplets = 0;
        var puffs = 0;
        var dt = (float)delta;
        for (var i = 0; i < drops.Length; i++)
        {
            ref var drop = ref drops[i];
            if (drop.Life <= 0) continue;
            drop.Age += dt;
            var smoking = drop.Surface == TyreSurface.Dry;
            drop.Position += drop.Velocity * dt;
            if (!smoking) drop.Velocity += Vector3.Down * 10 * dt;
            if (drop.Age >= drop.Life || !smoking && drop.Position.Y < drop.Floor - .015f)
            {
                drop.Life = 0;
                continue;
            }

            var fraction = drop.Age / drop.Life;
            var size = smoking ? drop.Size * (1 + fraction * 2.4f) : drop.Size;
            var scale = new Vector3(size, drop.Surface == TyreSurface.Wet ? size * 1.75f : size, size);
            var instances = (smoking ? smoke : spray)!;
            var index = smoking ? puffs++ : droplets++;
            instances.SetInstanceTransform(index, new Transform3D(Basis.FromScale(scale), drop.Position));
            instances.SetInstanceColor(index, drop.Color with { A = drop.Color.A * (1 - fraction) });
        }
        if (spray != null) spray.VisibleInstanceCount = droplets;
        if (smoke != null) smoke.VisibleInstanceCount = puffs;
    }
}
