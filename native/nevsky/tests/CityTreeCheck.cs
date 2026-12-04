using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class CityTreeCheck : Node
{
    private int failures;

    public override void _Ready()
    {
        CheckSelection();
        CheckHabitat();
        CheckBatches();
        CheckAssets();
        if (OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--map-cache=", StringComparison.Ordinal)) is { } cache)
            CheckMap(cache[12..]);
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private void CheckHabitat()
    {
        static Vector3[] Square(float side) =>
            [new(-side, 0, -side), new(side, 0, -side), new(side, 0, side), new(-side, 0, side)];
        var park = new MapArea("park", 1, new() { ["leisure"] = "park" }, Square(50), [Square(9)]);
        var forest = new MapArea("wood", 2, new() { ["natural"] = "wood" }, Square(31), [Square(9)]);
        var roadside = new StreamRoadside();
        roadside.Add(new StreamRoadside.Road(new(-45, 0, -25), new(45, 0, -25), 3, 10, false, false, false, false));
        MapArea[] areas = [park, forest];

        var insideForest = StreamTrees.HabitatAt(new Vector3(19, 0, 0), areas, roadside);
        var nearRoad = StreamTrees.HabitatAt(new Vector3(19, 0, -22), areas, roadside);
        var insidePark = StreamTrees.HabitatAt(new Vector3(38, 0, 0), areas, roadside);
        var edge = StreamTrees.HabitatAt(new Vector3(46, 0, 0), areas, roadside);
        var opening = StreamTrees.HabitatAt(Vector3.Zero, areas, roadside);
        var missing = StreamTrees.HabitatAt(Vector3.Zero, [], roadside);

        Check(insideForest == TreeHabitat.Woodland && insidePark == TreeHabitat.Park &&
            nearRoad == TreeHabitat.Street && edge == TreeHabitat.Street &&
            opening == TreeHabitat.Street && missing == TreeHabitat.Street,
            "Вложенный лес, центр парка, край, дорога, отверстие и отсутствующая зона получают свои смеси");
    }

    private void CheckSelection()
    {
        var points = Enumerable.Range(0, 1200).Select(i => new Vector3(i % 40 * 19, 0, i / 40 * 19)).ToArray();

        var street = points.Select((point, i) => StreamTrees.ChooseSpecies(i, point, TreeHabitat.Street)).ToArray();
        var park = points.Select((point, i) => StreamTrees.ChooseSpecies(i, point, TreeHabitat.Park)).ToArray();
        var forest = points.Select((point, i) => StreamTrees.ChooseSpecies(i, point, TreeHabitat.Woodland)).ToArray();
        var palace = points.Select((point, i) => StreamTrees.ChooseSpecies(i, point, TreeHabitat.Park, palace: true)).ToArray();

        Check(!street.Contains(StreamTreeSpecies.Spruce) && street.Contains(StreamTreeSpecies.Birch) &&
            street.Contains(StreamTreeSpecies.Linden) && street.Contains(StreamTreeSpecies.Maple),
            "Улица: основа из лип и клёнов, отдельные берёзы");
        Check(park.Distinct().Count() == 4 &&
            forest.Count(IsBirchOrSpruce) > park.Count(IsBirchOrSpruce) && forest.Count(IsBirchOrSpruce) > points.Length / 2,
            "Парки используют все четыре породы, в лесу преобладают берёзы и ели");
        Check(palace.All(species => species is StreamTreeSpecies.Linden or StreamTreeSpecies.Maple) &&
            palace[27] == (StreetMapBuilder.Seed(27 + 712) < .57 ? StreamTreeSpecies.Maple : StreamTreeSpecies.Linden),
            "Посадки у дворца сохраняют прежнюю пару силуэтов и распределение");
        Check(park.SequenceEqual(points.Select((point, i) => StreamTrees.ChooseSpecies(i, point + Vector3.Up, TreeHabitat.Park))),
            "Порода повторяется при подгрузке и не зависит от высоты почвы");

        var grove = Enumerable.Range(1, 21).Select(index => new Vector3(index * 47 + 3, 0, 9)).ToArray();
        Check(grove.Any(point => Enumerable.Range(0, 24).Count(id =>
            StreamTrees.ChooseSpecies(id, point, TreeHabitat.Park) == StreamTreeSpecies.Spruce) >= 17),
            "Ели в парке образуют группы по местоположению");
        Check(StreamTrees.KnownSpecies("  Betula pendula ", null) == StreamTreeSpecies.Birch &&
            StreamTrees.KnownSpecies(null, "PICEA") == StreamTreeSpecies.Spruce &&
            StreamTrees.KnownSpecies("Quercus robur", null) == StreamTreeSpecies.Unknown &&
            StreamTrees.ChooseSpecies(3, points[3], TreeHabitat.Street, known: StreamTreeSpecies.Spruce) == StreamTreeSpecies.Spruce,
            "Известная порода из карты имеет приоритет, незнакомая использует местную смесь");

        static bool IsBirchOrSpruce(StreamTreeSpecies species) => species is StreamTreeSpecies.Birch or StreamTreeSpecies.Spruce;
    }

    private void CheckBatches()
    {
        using var near = new BoxMesh();
        using var far = new SphereMesh();
        var models = new Dictionary<StreamTreeSpecies, CityTreeArt.Models> { [StreamTreeSpecies.Birch] = new(near, far) };
        var birch = new StreamTree(1, new Vector3(3, 2, 4), 12, StreamTreeSpecies.Birch);
        var spruce = new StreamTree(2, new Vector3(7, 3, 8), 11, StreamTreeSpecies.Spruce);

        var empty = new Node3D();
        var none = CityTreeArt.Populate(empty, [], models, reflect: true);
        Check(none.Length == 0 && empty.GetChildCount() == 0, "Пустой квартал не создаёт пакеты деревьев");
        empty.Free();

        var partial = new Node3D();
        var missing = CityTreeArt.Populate(partial, [birch, spruce], models, reflect: true);
        var batches = partial.GetChildren().OfType<MultiMeshInstance3D>().ToArray();
        Check(missing.SequenceEqual([spruce]) && batches.Length == 2 &&
            batches.All(batch => batch.Position + batch.Multimesh.GetInstanceTransform(0).Origin == birch.Point),
            "Готовая берёза рисуется в исходной точке, отсутствующая ель возвращается для упрощённой отрисовки");
        Check(batches.Length == 2 && batches[0].VisibilityRangeEnd == batches[1].VisibilityRangeBegin &&
            batches[0].VisibilityRangeEnd > 0 && batches[1].VisibilityRangeEnd == 0 &&
            batches[1].CastShadow == GeometryInstance3D.ShadowCastingSetting.Off &&
            batches.All(batch => batch.Layers == 1),
            "У дерева за пределами дворцового сада совпадает граница ближнего и дальнего вида");
        partial.Free();

        models[StreamTreeSpecies.Spruce] = new(near, far);
        var ready = new Node3D();
        var unmatched = CityTreeArt.Populate(ready, [birch, spruce], models, reflect: true);
        Check(unmatched.Length == 0 && ready.GetChildCount() == 4, "Готовые породы рисуются по одному разу для каждой дальности");
        ready.Free();

        var unknown = new Node3D();
        var fallback = CityTreeArt.Populate(unknown, [spruce with { Species = StreamTreeSpecies.Unknown }], models, reflect: false);
        Check(fallback.Length == 1 && unknown.GetChildCount() == 0, "Неизвестная модель сохраняет экземпляр для запасной отрисовки");
        unknown.Free();
    }

    private void CheckAssets()
    {
        foreach (var (path, names) in new (string, string[])[]
        {
            ("palace-trees", ["Linden", "Maple"]),
            ("park-trees", ["Birch", "Spruce"])
        })
        {
            var file = $"res://assets/landmarks/{path}.glb";
            if (!ResourceLoader.Exists(file) || GD.Load<PackedScene>(file) is not { } scene)
            {
                Check(false, $"Не загрузилась модель {path}");
                continue;
            }
            var root = scene.Instantiate<Node3D>();
            foreach (var name in names)
            {
                var near = (root.FindChild(name + "Near", owned: false) as MeshInstance3D)?.Mesh;
                var far = (root.FindChild(name + "Far", owned: false) as MeshInstance3D)?.Mesh;
                Check(near != null && far != null && near.GetFaces().Length > far.GetFaces().Length && far.GetFaces().Length > 0,
                    $"{name}: дальняя модель содержит меньше геометрии");
            }
            root.Free();
        }
    }

    private void CheckMap(string path)
    {
        var city = CityData.Read();
        using var cache = new MapTileCache(path, city.Center);
        var builder = new StreetMapBuilder(cache, city);
        var park = city.ToLocal(59.86774, 30.33002);
        var center = new Vector2I(Mathf.FloorToInt(park.X / city.Size), Mathf.FloorToInt(-park.Z / city.Size));

        var blocks = Enumerable.Range(-1, 3).SelectMany(x => Enumerable.Range(-1, 3)
            .Select(z => builder.Build(center + new Vector2I(x, z), CancellationToken.None))).ToArray();
        var trees = blocks.SelectMany(block => block.Trees).ToArray();

        Check(trees.Select(tree => tree.Species).Distinct().Count() == 4 &&
            trees.All(tree => tree.Point.IsFinite() && tree.Species != StreamTreeSpecies.Unknown),
            "Московский парк Победы: из текущего кэша назначаются четыре породы");
        Check(blocks.Where(block => block.Trees.Length > 0).All(block => block.Surfaces.ContainsKey(MapSurface.TreeTrunks)),
            "У кварталов с деревьями сохраняется геометрия коллизий стволов");
    }

    internal static int CountTreeInstances(Node root) =>
        root.FindChildren("Trees", "Node3D", owned: false).SelectMany(node => node.GetChildren().OfType<MultiMeshInstance3D>())
            .Where(node => node.Name == "TreeTrunks" || node.VisibilityRangeEnd > 0)
            .Sum(node => node.Multimesh.InstanceCount);

    private void Check(bool success, string message)
    {
        if (success) GD.Print("OK " + message);
        else
        {
            failures++;
            GD.PushError(message);
        }
    }
}
