using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed record StreetProp(string Id, string Kind, string? Fence, float[] Point, float Heading, float Length, float Rise,
    float Height = 0, float Width = 0, bool CustomVisual = false, BridgeLamp LampModel = BridgeLamp.None,
    bool GraniteParapet = false, bool SlenderRailing = false, string? Text = null);
internal sealed record RailTrack(long Id, float[][] Points, string Service, long[] Nodes,
    bool Tram = false, int OneWay = 0, float[]? Stops = null);

internal sealed class CityDecoration
{
    internal const float LampHeight = 7;
    private static readonly Vector3 RoadLampLens = new(0, 6.93f, 1.15f);

    private readonly record struct PropLayout(float Length, float Height, float Width, float Slope)
    {
        internal Basis Tilt => new(Vector3.Right, Slope);

        internal static PropLayout Of(StreetProp prop)
        {
            if (prop.Kind == "pole") return new(0, LampHeight, .08f, 0);
            if (prop.Kind == "crossing-sign") return new(0, 2.82f, .065f, 0);
            var parapet = prop.GraniteParapet || prop.Fence == "embankment";
            return new(Mathf.Sqrt(prop.Length * prop.Length + prop.Rise * prop.Rise),
                prop.Height > 0 ? prop.Height : parapet ? 1 : 1.82f,
                prop.Width > 0 ? prop.Width : parapet ? .60f : .12f,
                Mathf.Atan2(prop.Rise, prop.Length));
        }
    }

    private readonly record struct PropPart(Vector3 Size, Vector3 Position, Material? BoxMaterial);
    private readonly StandardMaterial3D wood = new() { AlbedoColor = new Color("#3b3c34"), Roughness = 1 };
    private readonly StandardMaterial3D foliage = new() { AlbedoColor = new Color("#526d3d"), Roughness = 1 };
    private readonly Material steel;
    private readonly Material stone;
    private readonly Material concrete;
    private readonly StandardMaterial3D lamp = new()
    {
        AlbedoColor = new Color("#b0aaa0"), Roughness = .72f, Emission = new Color("#ffe2a2"), EmissionEnergyMultiplier = 2.1f
    };
    private readonly StandardMaterial3D bridgeLampGlass = new()
    {
        VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = .20f, Metallic = .25f,
        Emission = new Color("#ffe2a2"), EmissionEnergyMultiplier = 1.65f
    };
    private readonly HashSet<string> broken = new();
    private readonly Dictionary<Material, BoxMesh> boxes = new();
    private readonly Dictionary<BridgeLamp, ArrayMesh> bridgeLamps = new();
    private CylinderMesh? trunk;
    private CylinderMesh? branch;
    private SphereMesh? crown;
    private ArrayMesh? lampPole;
    private ArrayMesh? crossingSign;
    private readonly Action<StreetProp, Node3D> attachDebrisVisual;
    internal bool Night
    {
        set
        {
            if (lamp.EmissionEnabled == value) return;
            lamp.EmissionEnabled = bridgeLampGlass.EmissionEnabled = value;
        }
    }

    internal CityDecoration(StreamMaterials? materials = null)
    {
        materials ??= new StreamMaterials();
        steel = materials.Surface(CityFinish.Iron, new Color("#555951"));
        stone = materials.Surface(CityFinish.Granite, new Color("#a49d90"));
        concrete = materials.Surface(CityFinish.Concrete, new Color("#aaa69e"));
        attachDebrisVisual = AttachDebrisVisual;
    }

    internal void Populate(Node3D block, StreetProp[] props, uint collisionLayer = 1)
    {
        var instances = new Dictionary<Mesh, List<(CityObstacle Body, Transform3D Transform)>>();
        foreach (var prop in props)
        {
            if (prop.Kind == "fuel-sign" && prop.Text is { Length: > 0 } text)
            {
                block.AddChild(new Label3D
                {
                    Name = "FuelSign",
                    Text = text,
                    Position = CityData.Point(prop.Point),
                    Rotation = new Vector3(0, prop.Heading, 0),
                    FontSize = 32,
                    PixelSize = Math.Min(.012f, prop.Width / (text.Length * 20)),
                    OutlineSize = 1,
                    DoubleSided = false
                });
                continue;
            }
            if (broken.Contains(prop.Id)) continue;
            var layout = PropLayout.Of(prop);
            var body = CreateProp(prop, layout, collisionLayer);
            if (prop.Kind == "pole")
                body.Lamp = body.Transform * (prop.LampModel == BridgeLamp.None ? RoadLampLens : Vector3.Up * 6.7f);
            block.AddChild(body);
            if (prop.Kind == "crossing-sign")
            {
                AddInstance(CrossingSignMesh(), body, body.Transform);
                continue;
            }
            if (prop.LampModel != BridgeLamp.None)
            {
                AddInstance(BridgeLampMesh(prop.LampModel), body, body.Transform);
                continue;
            }
            if (prop.CustomVisual) continue;
            var transform = body.Transform * new Transform3D(layout.Tilt, Vector3.Zero);
            foreach (var part in Parts(prop, layout))
            {
                Mesh primitive;
                if (part.BoxMaterial is { } material)
                {
                    if (!boxes.TryGetValue(material, out var unit))
                        boxes[material] = unit = new BoxMesh { Size = Vector3.One, Material = material };
                    primitive = unit;
                }
                else primitive = LampPole();
                AddInstance(primitive, body, transform * new Transform3D(Basis.FromScale(part.Size), part.Position));
            }
        }
        foreach (var group in instances)
        {
            var batch = new CityPropBatch(group.Key, group.Value.Select(item => item.Transform).ToArray());
            for (int i = 0; i < group.Value.Count; i++)
                group.Value[i].Body.RegisterMesh(batch, i);
            block.AddChild(new MultiMeshInstance3D { Name = "StreetProps", Multimesh = batch.Mesh });
        }

        void AddInstance(Mesh mesh, CityObstacle body, Transform3D transform)
        {
            if (!instances.TryGetValue(mesh, out var batch)) instances[mesh] = batch = [];
            batch.Add((body, transform));
        }
    }

    internal void PopulateTrees(Node3D block, StreamTree[] trees)
    {
        if (trees.Length == 0) return;
        EnsureTreeMeshes();
        var (trunks, branches, crowns) = StreamTrees.Poses(trees);
        AddInstances("TreeTrunks", trunks, trunk!);
        AddInstances("TreeBranches", branches, branch!);
        AddInstances("TreeCanopies", crowns, crown!);

        void AddInstances(string name, Transform3D[] poses, Mesh geometry)
        {
            var mesh = new CityPropBatch(geometry, poses).Mesh;
            block.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mesh });
        }
    }

    private void EnsureTreeMeshes()
    {
        trunk ??= new CylinderMesh { Height = 7, TopRadius = .275f, BottomRadius = .275f, RadialSegments = 5, Rings = 1, Material = wood };
        branch ??= new CylinderMesh { Height = 3.5f, TopRadius = .07f, BottomRadius = .17f, RadialSegments = 5, Rings = 1, Material = wood };
        crown ??= new SphereMesh { Radius = 3.1f, Height = 6.2f, RadialSegments = 12, Rings = 5, Material = foliage };
    }

    private CityObstacle CreateProp(StreetProp prop, PropLayout layout, uint collisionLayer)
    {
        var body = new CityObstacle
        {
            Prop = prop, Position = CityData.Point(prop.Point),
            Rotation = new Vector3(0, prop.Heading, 0),
            CollisionLayer = collisionLayer, CommitDamage = MarkBroken, AttachVisual = attachDebrisVisual
        };
        var pole = prop.Kind is "pole" or "crossing-sign";
        using Shape3D shape = pole ? new CylinderShape3D { Height = layout.Height, Radius = layout.Width }
            : new BoxShape3D { Size = new Vector3(layout.Width, layout.Height, layout.Length) };
        body.AddChild(new CollisionShape3D
        {
            Shape = shape, Position = layout.Tilt * (Vector3.Up * (layout.Height * .5f)),
            Rotation = new Vector3(layout.Slope, 0, 0)
        });
        return body;
    }

    private void MarkBroken(string id) => broken.Add(id);

    private ArrayMesh CrossingSignMesh()
    {
        if (crossingSign != null) return crossingSign;
        crossingSign = StreamScene.UploadSurface(StreetMapBuilder.CrossingSign());
        crossingSign.SurfaceSetMaterial(0, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
            Roughness = .78f, CullMode = BaseMaterial3D.CullModeEnum.Disabled
        });
        return crossingSign;
    }

    private ArrayMesh LampPole()
    {
        if (lampPole != null) return lampPole;
        var metal = new MeshTriangles();
        LandmarkMesh.Tube(metal, [(Vector3.Zero, .108f), (Vector3.Up * 6.06f, .059f),
            (new Vector3(0, 6.41f, .06f), .057f), (new Vector3(0, 6.74f, .27f), .053f),
            (new Vector3(0, 6.98f, .57f), .049f), (new Vector3(0, 7.01f, 1.10f), .044f)]);
        metal.Box(new Vector3(0, 6.96f, 1.16f), Vector3.Right * .148f, Vector3.Back * .315f, .115f);
        lampPole = StreamScene.UploadSurface(metal.Finish());
        lampPole.SurfaceSetMaterial(0, steel);
        return lampPole;
    }

    private ArrayMesh BridgeLampMesh(BridgeLamp model)
    {
        if (bridgeLamps.TryGetValue(model, out var mesh)) return mesh;
        var metal = new MeshTriangles();
        var glass = new MeshTriangles();
        NevaBridgeArt.BuildLamp(model, metal, glass);
        mesh = StreamScene.UploadSurface(metal.Finish());
        StreamScene.UploadSurface(glass.Finish(), mesh);
        mesh.SurfaceSetMaterial(0, LampMaterial(.88f, 0));
        mesh.SurfaceSetMaterial(1, bridgeLampGlass);
        bridgeLamps.Add(model, mesh);
        return mesh;

        static StandardMaterial3D LampMaterial(float roughness, float metallic) => new()
        {
            VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = roughness,
            Metallic = metallic, CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };
    }

    private void AttachDebrisVisual(StreetProp prop, Node3D debris)
    {
        var layout = PropLayout.Of(prop);
        // The native Z axis points opposite the source geometry.
        var visual = new Node3D { Name = "Visual", Rotation = new Vector3(layout.Slope, 0, 0) };
        if (prop.Kind == "crossing-sign")
            visual.AddChild(new MeshInstance3D { Mesh = CrossingSignMesh() });
        else if (prop.LampModel != BridgeLamp.None)
            visual.AddChild(new MeshInstance3D { Mesh = BridgeLampMesh(prop.LampModel) });
        else foreach (var part in Parts(prop, layout))
        {
            Mesh mesh = part.BoxMaterial is { } material ? new BoxMesh { Size = part.Size, Material = material } : LampPole();
            visual.AddChild(new MeshInstance3D { Mesh = mesh, Position = part.Position });
        }
        debris.AddChild(visual);
    }

    private IEnumerable<PropPart> Parts(StreetProp prop, PropLayout layout)
    {
        if (prop.Kind == "pole")
        {
            yield return new PropPart(Vector3.One, Vector3.Zero, null);
            yield return new PropPart(new Vector3(.252f, .055f, .51f), RoadLampLens, lamp);
            yield return new PropPart(new Vector3(.26f, .16f, .26f), Vector3.Up * .08f, stone);
            yield break;
        }
        var (length, height, width, _) = layout;
        if (prop.Kind == "wall")
            yield return new PropPart(new Vector3(width, height, length), Vector3.Up * (height * .5f), stone);
        else if (prop.Fence == "bridge-road-barrier")
        {
            yield return new PropPart(new Vector3(width, height * .38f, length), Vector3.Up * (height * .19f), concrete);
            yield return new PropPart(new Vector3(width * .72f, height * .45f, length), Vector3.Up * (height * .60f), concrete);
            yield return new PropPart(new Vector3(width * .65f, height * .18f, length), Vector3.Up * (height * .91f), concrete);
        }
        else if (prop.SlenderRailing)
        {
            var plinth = prop.Fence == "embankment" ? .19f : 0;
            if (plinth > 0) yield return new PropPart(new Vector3(width, plinth, length), Vector3.Up * (plinth / 2), stone);
            foreach (var y in new[] { plinth + .12f, height - .04f })
                yield return new PropPart(new Vector3(.075f, .061f, length), Vector3.Up * y, steel);
            var count = Math.Max(1, Mathf.CeilToInt(length / .25f));
            for (var i = 0; i <= count; i++)
            {
                var bar = i == 0 || i == count ? .075f : .027f;
                yield return new PropPart(new Vector3(bar, height - plinth, bar),
                    new Vector3(0, (height + plinth) * .5f, length * (i / (float)count - .5f)), steel);
            }
        }
        else if (prop.GraniteParapet || prop.Fence == "embankment")
        {
            yield return new PropPart(new Vector3(width, .16f * height, length), Vector3.Up * (.08f * height), stone);
            yield return new PropPart(new Vector3(width * .77f, .68f * height, length), Vector3.Up * (.50f * height), stone);
            yield return new PropPart(new Vector3(width, .12f * height, length), Vector3.Up * (.90f * height), stone);
            yield return new PropPart(new Vector3(width * .86f, .04f * height, length), Vector3.Up * (.98f * height), stone);
        }
        else
        {
            var bar = Math.Min(.10f, height * .14f);
            yield return new PropPart(new Vector3(width, bar, length), Vector3.Up * (height * .34f), steel);
            yield return new PropPart(new Vector3(width, bar, length), Vector3.Up * (height * .78f), steel);
            var count = Mathf.Max(1, Mathf.CeilToInt(length / .72f));
            for (int i = 0; i <= count; i++)
                yield return new PropPart(new Vector3(.1f, height, .1f), new Vector3(0, height * .5f, length * (i / (float)count - .5f)), steel);
        }
    }
}

internal sealed class CityPropBatch
{
    private readonly Transform3D[] transforms;
    private readonly int[] originalToSlot;
    private readonly int[] slotToOriginal;
    private int visible;
    internal MultiMesh Mesh { get; }

    internal CityPropBatch(Mesh mesh, Transform3D[] transforms)
    {
        this.transforms = transforms;
        visible = transforms.Length;
        originalToSlot = Enumerable.Range(0, visible).ToArray();
        slotToOriginal = Enumerable.Range(0, visible).ToArray();
        Mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = mesh, InstanceCount = visible, VisibleInstanceCount = visible };
        for (int i = 0; i < visible; i++) Mesh.SetInstanceTransform(i, transforms[i]);
    }

    internal void Hide(int original)
    {
        var slot = originalToSlot[original];
        if (slot < 0) return;
        var last = --visible;
        if (slot != last)
        {
            var moved = slotToOriginal[last];
            slotToOriginal[slot] = moved;
            originalToSlot[moved] = slot;
            Mesh.SetInstanceTransform(slot, transforms[moved]);
        }
        originalToSlot[original] = -1;
        Mesh.VisibleInstanceCount = visible;
    }
}

internal partial class CityObstacle : StaticBody3D
{
    internal StreetProp Prop { get; init; } = null!;
    internal Vector3? Lamp { get; set; }
    internal Action<string> CommitDamage { get; init; } = null!;
    internal Action<StreetProp, Node3D> AttachVisual { get; init; } = null!;
    private bool broken;
    private readonly List<(CityPropBatch Batch, int Index)> staticMeshes = [];

    internal void RegisterMesh(CityPropBatch batch, int index) => staticMeshes.Add((batch, index));

    internal static bool ShouldBreak(string kind, string? fence, float impulse, float speed)
    {
        if (kind == "wall" || fence is "bridge" or "bridge-road-barrier") return false;
        if (kind == "pole") return impulse >= 500;
        if (fence == "embankment") return impulse >= 500 && speed > 120 / 3.6f;
        return impulse >= 120;
    }

    internal void Hit(float impulse, float speed, Vector3 velocity)
    {
        if (broken || !IsInsideTree() || !ShouldBreak(Prop.Kind, Prop.Fence, impulse, speed)) return;
        broken = true;
        CommitDamage(Prop.Id);
        foreach (var (batch, index) in staticMeshes)
            batch.Hide(index);
        CollisionLayer = 0;
        var debris = new RigidBody3D
        {
            Name = "StreetDebris", Mass = Prop.Kind switch { "crossing-sign" => 24, "pole" => 80, _ => 120 },
            CollisionLayer = 0, CollisionMask = 1, Position = Position, Rotation = Rotation,
            LinearVelocity = velocity.LimitLength(21) * .35f + Vector3.Up,
            AngularVelocity = new Vector3(velocity.Z, 0, -velocity.X).LimitLength(5)
        };
        GetParent().AddChild(debris);
        AttachVisual(Prop, debris);
        foreach (var child in GetChildren().OfType<Node3D>().ToArray()) child.Reparent(debris, false);
        QueueFree();
    }
}
