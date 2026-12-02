using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record StreetProp(string Id, string Kind, string? Fence, float[] Point, float Heading, float Length, float Rise,
    float Height = 0, float Width = 0);
internal sealed record CityBlockDetails(int X, int Z, float[][] Trees, StreetProp[] Props, float[][] Lamps);
internal sealed record RailTrack(long Id, float[][] Points, string Service, long[] Nodes);
internal sealed record CityDetails(CityBlockDetails[] Blocks, RailTrack[] Rails,
    float[][][]? Structures = null, float[][][]? Parks = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal static CityDetails Read(string directory)
    {
        using var file = Godot.FileAccess.Open(directory + "details.json", Godot.FileAccess.ModeFlags.Read);
        if (file == null) throw new InvalidDataException("Отсутствуют данные объектов района.");
        var details = JsonSerializer.Deserialize<CityDetails>(file.GetAsText(), JsonOptions);
        if (details is not { Blocks.Length: > 0, Rails: not null } ||
            details.Blocks.Any(b => b.Trees.Length != 3 || b.Trees.Any(v => v.Length % 12 != 0)))
            throw new InvalidDataException("Данные объектов района повреждены.");
        return details;
    }
}

internal sealed class CityDecoration
{
    private readonly StandardMaterial3D wood = new() { AlbedoColor = new Color("#3b3c34"), Roughness = 1 };
    private readonly StandardMaterial3D foliage = new() { AlbedoColor = new Color("#526d3d"), Roughness = 1 };
    private readonly StandardMaterial3D steel = new() { AlbedoColor = new Color("#555951"), Roughness = .92f };
    private readonly StandardMaterial3D stone = new() { AlbedoColor = new Color("#8b8c80"), Roughness = .96f };
    private readonly StandardMaterial3D lamp = new() { AlbedoColor = new Color("#b0aaa0"), Roughness = .72f, Emission = new Color("#ffe2a2") };
    private readonly HashSet<string> broken = new();
    private readonly Dictionary<Material, BoxMesh> boxes = new();
    private CylinderMesh? trunk;
    private CylinderMesh? branch;
    private SphereMesh? crown;
    private CylinderMesh? lampPole;
    internal bool Night { set => lamp.EmissionEnabled = value; }

    internal void Populate(Node3D block, CityBlockDetails details)
    {
        if (details.Trees.Length == 3 && details.Trees[0].Length != 0)
        {
            EnsureTreeMeshes();
            foreach (var mesh in block.FindChildren("treeTrunks*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                mesh.Hide();
            AddInstances(block, "TreeTrunks", details.Trees[0], trunk!);
            AddInstances(block, "TreeBranches", details.Trees[1], branch!);
            AddInstances(block, "TreeCanopies", details.Trees[2], crown!);
        }
        var instances = new Dictionary<Mesh, List<(CityObstacle Body, Transform3D Transform)>>();
        var lamps = details.Lamps.Select(CityData.Point).ToLookup(point => new Vector2(point.X, point.Z));
        foreach (var prop in details.Props)
        {
            if (broken.Contains(prop.Id)) continue;
            var body = CreateProp(prop);
            if (prop.Kind == "pole")
                body.Lamp = lamps[new Vector2(prop.Point[0], prop.Point[2])].Select(point => (Vector3?)point).FirstOrDefault();
            block.AddChild(body);
            var visual = body.GetNode<Node3D>("Visual");
            foreach (var mesh in visual.GetChildren().OfType<MeshInstance3D>())
            {
                var transform = body.Transform * visual.Transform * mesh.Transform;
                Mesh primitive;
                if (mesh.Mesh is BoxMesh box)
                {
                    var material = box.Material ?? steel;
                    if (!boxes.TryGetValue(material, out var unit))
                        boxes[material] = unit = new BoxMesh { Size = Vector3.One, Material = material };
                    primitive = unit;
                    transform *= new Transform3D(Basis.FromScale(box.Size), Vector3.Zero);
                }
                else
                {
                    lampPole ??= new CylinderMesh
                    { Height = 7, TopRadius = .08f, BottomRadius = .08f, RadialSegments = 6, Rings = 1, Material = steel };
                    primitive = lampPole;
                }
                if (!instances.TryGetValue(primitive, out var batch)) instances[primitive] = batch = [];
                batch.Add((body, transform));
            }
            visual.Hide();
        }
        foreach (var group in instances)
        {
            var batch = new CityPropBatch(group.Key, group.Value.Select(item => item.Transform).ToArray());
            for (int i = 0; i < group.Value.Count; i++)
                group.Value[i].Body.RegisterMesh(batch, i);
            block.AddChild(new MultiMeshInstance3D { Name = "StreetProps", Multimesh = batch.Mesh });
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

    private static void AddInstances(Node3D block, string name, float[] values, Mesh mesh)
    {
        if (values.Length == 0) return;
        var multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh,
            InstanceCount = values.Length / 12
        };
        for (int i = 0; i < multimesh.InstanceCount; i++)
        {
            var j = i * 12;
            var basis = new Basis(new Vector3(values[j], values[j + 1], values[j + 2]),
                new Vector3(values[j + 3], values[j + 4], values[j + 5]),
                new Vector3(values[j + 6], values[j + 7], values[j + 8]));
            multimesh.SetInstanceTransform(i, new Transform3D(basis,
                new Vector3(values[j + 9], values[j + 10], values[j + 11])));
        }
        block.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = multimesh });
    }

    private CityObstacle CreateProp(StreetProp prop)
    {
        bool pole = prop.Kind == "pole";
        bool parapet = prop.Fence == "embankment";
        var body = new CityObstacle
        {
            Prop = prop, Position = CityData.Point(prop.Point),
            Rotation = new Vector3(0, prop.Heading, 0),
            CommitDamage = id => broken.Add(id)
        };
        var visual = new Node3D { Name = "Visual" };
        body.AddChild(visual);
        if (pole)
        {
            visual.AddChild(new MeshInstance3D
            {
                Mesh = lampPole ??= new CylinderMesh
                { Height = 7, TopRadius = .08f, BottomRadius = .08f, RadialSegments = 6, Rings = 1, Material = steel },
                Position = Vector3.Up * 3.5f
            });
            AddBox(visual, new Vector3(.7f, .14f, 1.4f), new Vector3(0, 6.95f, 0), lamp);
            using var poleShape = new CylinderShape3D { Height = 7, Radius = .08f };
            body.AddChild(new CollisionShape3D
            {
                Shape = poleShape, Position = Vector3.Up * 3.5f
            });
            return body;
        }
        var slope = Mathf.Atan2(prop.Rise, prop.Length);
        var length = Mathf.Sqrt(prop.Length * prop.Length + prop.Rise * prop.Rise);
        // The native Z axis points opposite the source geometry.
        visual.Rotation = new Vector3(slope, 0, 0);
        var height = prop.Height > 0 ? prop.Height : parapet ? 1 : 1.82f;
        var width = prop.Width > 0 ? prop.Width : parapet ? .60f : .12f;
        if (prop.Kind == "wall")
            AddBox(visual, new Vector3(width, height, length), new Vector3(0, height * .5f, 0), stone);
        else if (parapet)
        {
            AddBox(visual, new Vector3(width, .16f, length), new Vector3(0, .08f, 0), stone);
            AddBox(visual, new Vector3(.46f, .68f, length), new Vector3(0, .5f, 0), stone);
            AddBox(visual, new Vector3(width, .16f, length), new Vector3(0, .92f, 0), stone);
        }
        else
        {
            var bar = Math.Min(.10f, height * .14f);
            AddBox(visual, new Vector3(width, bar, length), new Vector3(0, height * .34f, 0), steel);
            AddBox(visual, new Vector3(width, bar, length), new Vector3(0, height * .78f, 0), steel);
            var count = Mathf.Max(1, Mathf.CeilToInt(length / .72f));
            for (int i = 0; i <= count; i++)
                AddBox(visual, new Vector3(.1f, height, .1f), new Vector3(0, height * .5f, length * (i / (float)count - .5f)), steel);
        }
        using var fenceShape = new BoxShape3D { Size = new Vector3(width, height, length) };
        body.AddChild(new CollisionShape3D
        {
            Shape = fenceShape,
            Position = visual.Basis * new Vector3(0, height * .5f, 0),
            Rotation = new Vector3(slope, 0, 0)
        });
        return body;
    }

    private static void AddBox(Node3D root, Vector3 size, Vector3 point, Material material) =>
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = material }, Position = point });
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
    private bool broken;
    private readonly List<(CityPropBatch Batch, int Index)> staticMeshes = [];

    internal void RegisterMesh(CityPropBatch batch, int index) => staticMeshes.Add((batch, index));

    internal static bool ShouldBreak(string kind, string? fence, float impulse, float speed)
    {
        if (kind == "wall" || fence == "bridge") return false;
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
        GetNode<Node3D>("Visual").Show();
        CollisionLayer = 0;
        var debris = new RigidBody3D
        {
            Name = "StreetDebris", Mass = Prop.Kind == "pole" ? 80 : 120,
            CollisionLayer = 0, CollisionMask = 1, Position = Position, Rotation = Rotation,
            LinearVelocity = velocity.LimitLength(21) * .35f + Vector3.Up,
            AngularVelocity = new Vector3(velocity.Z, 0, -velocity.X).LimitLength(5)
        };
        GetParent().AddChild(debris);
        foreach (var child in GetChildren().OfType<Node3D>().ToArray()) child.Reparent(debris, false);
        QueueFree();
    }
}
