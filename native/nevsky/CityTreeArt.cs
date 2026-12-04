using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class CityTreeArt
{
    internal readonly record struct Models(Mesh Near, Mesh Far);

    private readonly CitySceneResource broadleaf = new("res://assets/landmarks/palace-trees.glb");
    private readonly CitySceneResource park = new("res://assets/landmarks/park-trees.glb");
    private readonly Dictionary<StreamTreeSpecies, Models> models = new();
    internal bool Pending => broadleaf.Pending || park.Pending;
    internal int Version { get; private set; }

    internal void Update()
    {
        // The original GLB names are reversed relative to the width of the two crowns.
        Take(broadleaf, (StreamTreeSpecies.Linden, "Maple"), (StreamTreeSpecies.Maple, "Linden"));
        Take(park, (StreamTreeSpecies.Birch, "Birch"), (StreamTreeSpecies.Spruce, "Spruce"));
    }

    private void Take(CitySceneResource asset, (StreamTreeSpecies Species, string Name) first,
        (StreamTreeSpecies Species, string Name) second)
    {
        if (asset.Take() is not { } scene) return;
        var root = scene.Instantiate<Node3D>();
        var before = models.Count;
        Add(first);
        Add(second);
        root.Free();
        if (models.Count != before) Version++;

        void Add((StreamTreeSpecies Species, string Name) pair)
        {
            if (root.FindChild(pair.Name + "Near", owned: false) is MeshInstance3D { Mesh: { } near } &&
                root.FindChild(pair.Name + "Far", owned: false) is MeshInstance3D { Mesh: { } far })
                models.Add(pair.Species, new Models(near, far));
            else GD.PushWarning("Не найдена пара моделей дерева. " + pair.Name);
        }
    }

    internal StreamTree[] Populate(Node3D block, StreamTree[] trees, bool reflect) =>
        Populate(block, trees, models, reflect);

    internal static StreamTree[] Populate(Node3D block, StreamTree[] trees,
        IReadOnlyDictionary<StreamTreeSpecies, Models> models, bool reflect)
    {
        if (trees.Length == 0 || models.Count == 0) return trees;
        var available = trees.ToLookup(tree => models.ContainsKey(tree.Species));
        foreach (var group in available[true].GroupBy(tree =>
            (tree.Species, tree.PalaceGarden, X: Mathf.FloorToInt(tree.Point.X / 50), Z: Mathf.FloorToInt(tree.Point.Z / 50))))
        {
            var origin = group.First().Point;
            var poses = group.Select(tree =>
            {
                var heading = (float)StreetMapBuilder.Seed(tree.Id + 62) * Mathf.Tau;
                var basis = new Basis(Vector3.Up, heading).Scaled(StreamTrees.Scale(tree));
                return new Transform3D(basis, tree.Point - origin);
            }).ToArray();
            var meshes = models[group.Key.Species];
            var distance = group.Key.PalaceGarden ? 72 : 54;
            var layers = reflect && group.Key.PalaceGarden ? 1u | PalaceSite.ReflectionLayer : 1u;
            Add(meshes.Near, true);
            Add(meshes.Far, false);

            void Add(Mesh mesh, bool near)
            {
                block.AddChild(new MultiMeshInstance3D
                {
                    Name = group.Key.Species + (near ? "Near" : "Far"),
                    Position = origin,
                    Multimesh = new CityPropBatch(mesh, poses).Mesh,
                    Layers = layers,
                    VisibilityRangeBegin = near ? 0 : distance,
                    VisibilityRangeEnd = near ? distance : 0,
                    CastShadow = near ? GeometryInstance3D.ShadowCastingSetting.On
                        : GeometryInstance3D.ShadowCastingSetting.Off
                }, forceReadableName: true);
            }
        }
        return available[false].ToArray();
    }
}

internal sealed class CitySceneResource(string path)
{
    internal bool Pending { get; private set; } = ResourceLoader.Exists(path, "PackedScene") &&
        (ResourceLoader.LoadThreadedRequest(path, "PackedScene", useSubThreads: true) == Error.Ok ||
         ResourceLoader.LoadThreadedGetStatus(path) is ResourceLoader.ThreadLoadStatus.InProgress or ResourceLoader.ThreadLoadStatus.Loaded);

    internal PackedScene? Take()
    {
        if (!Pending) return null;
        var status = ResourceLoader.LoadThreadedGetStatus(path);
        if (status == ResourceLoader.ThreadLoadStatus.InProgress) return null;
        Pending = false;
        if (status == ResourceLoader.ThreadLoadStatus.Loaded && ResourceLoader.LoadThreadedGet(path) is PackedScene scene)
            return scene;
        GD.PushWarning("Не удалось загрузить модель. " + path);
        return null;
    }
}
