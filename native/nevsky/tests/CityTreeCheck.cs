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
        CheckGroundShadow();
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
        var left = new Rect2(-50, -50, 50, 100);
        var right = new Rect2(0, -50, 50, 100);
        var pavement = new MapArea("paved", 3, new(), Square(18).Select(point => point + Vector3.Right * 28).ToArray(), []);
        var mapped = new[] { new Vector3(-24, 0, 0) };
        var path = new StreetMapBuilder.ParkWalk(new Vector2(-48, 24), new Vector2(48, 24), 1.8f);
        var trees = new List<StreamTree>();
        StreetMapBuilder.AddParkTrees([park], left, _ => 0, roadside, [pavement], [path], mapped, trees);
        StreetMapBuilder.AddParkTrees([park], right, _ => 0, roadside, [pavement], [path], mapped, trees);
        var combined = new List<StreamTree>();
        StreetMapBuilder.AddParkTrees([park], left.Merge(right), _ => 0, roadside, [pavement], [path], mapped, combined);
        Check(trees.Count > 30 && trees.ToHashSet().SetEquals(combined) &&
            trees.All(t => park.Contains(t.Point) && !pavement.Contains(t.Point) &&
                !roadside.Occupied(t.Point, 3) && t.Point.DistanceTo(mapped[0]) >= 5 && Mathf.Abs(t.Point.Z - 24) >= path.Clearance),
            $"Посадка в парке: {trees.Count} деревьев, пустоты, стык кварталов и существующее дерево учтены");
        var gaps = trees.Select(t => trees.Where(other => other.Id != t.Id)
            .Min(other => t.Point.DistanceTo(other.Point))).ToArray();
        Check(gaps.All(gap => gap >= 4.49f) && gaps.Min() < 5.5f && gaps.Max() > 9,
            $"Деревья не сливаются в одну точку, расстояния до соседа меняются от {gaps.Min():F1} до {gaps.Max():F1} м");
        Check(trees.Count(t => Math.Abs(Mathf.PosMod(t.Point.X + 6, 12) - 6) > 2.1f ||
            Math.Abs(Mathf.PosMod(t.Point.Z + 6, 12) - 6) > 2.1f) > trees.Count / 2,
            "Положение стволов вышло за пределы рядов старой сетки");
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
                Check(near != null && far != null && near.GetAabb().Position.Y <= 0 && far.GetAabb().Position.Y <= 0,
                    $"{name}: основание обеих моделей доходит до земли");
            }
            root.Free();
        }
    }

    private void CheckGroundShadow()
    {
        static float Ground(Vector3 p) => 1 + p.X * .12f + p.Z * .17f;
        var mesh = new MeshTriangles();
        var point = new Vector3(3, 0, -4);
        point.Y = Ground(point);
        StreamTrees.AddGroundShadow(new StreamTree(1, point, 12), mesh, Ground);
        var data = mesh.Finish();
        Check(data.Vertices.Length == 12 && data.UV!.Contains(Vector2.One * .5f) &&
            data.Vertices.All(p => Mathf.IsEqualApprox(p.Y - Ground(p), .016f)),
            "Контактная тень начинается у ствола и повторяет уклон земли");
        var block = new Node3D();
        var collision = new StreamScene().AddSurface(block, MapSurface.TreeGroundShade, data);
        var visual = block.GetChildren().OfType<MeshInstance3D>().Single();
        Check(collision == null && visual.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off &&
            visual.MaterialOverride is StandardMaterial3D { AlbedoTexture: GradientTexture2D },
            "Под стволом мягкая тень без коллизии и отдельного источника света");
        block.Free();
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

        var priluk = city.ToLocal(59.91003, 30.34833);
        var tile = cache.Read(cache.Source(priluk));
        var area = MapAreas.Read(tile.Points, tile.Ways.ToDictionary(way => way.Id), tile.Relations)
            .Single(candidate => candidate.Id == 224902551);
        var start = Cell(area.Bounds.Position);
        var end = Cell(area.Bounds.End);
        var parkTrees = new List<(StreamTree Tree, float Gap)>();
        for (var x = start.X; x <= end.X; x++)
        for (var z = end.Y; z <= start.Y; z++)
        {
            var geometry = builder.Build(new Vector2I(x, z), CancellationToken.None);
            var terrain = geometry.Surfaces[MapSurface.Terrain].Vertices;
            foreach (var tree in geometry.Trees.Where(tree => area.Contains(tree.Point)))
                parkTrees.Add((tree, GroundGap(tree.Point, terrain)));
        }
        Check(parkTrees.Count >= 48, $"Прилукский сквер: {parkTrees.Count} деревьев в границах OSM");
        var supported = parkTrees.Count(item => Mathf.Abs(item.Gap) < .02f);
        var maximum = parkTrees.Count == 0 ? float.NaN : parkTrees.Max(item => Mathf.Abs(item.Gap));
        Check(parkTrees.Count > 0 && supported == parkTrees.Count,
            $"Прилукский сквер: {supported}/{parkTrees.Count} стволов на земле, максимальное отклонение {maximum:F3} м");

        Vector2I Cell(Vector2 point) => new(Mathf.FloorToInt(point.X / city.Size), Mathf.FloorToInt(-point.Y / city.Size));

        static float GroundGap(Vector3 point, Vector3[] terrain)
        {
            var ray = point + Vector3.Up * 2;
            for (var i = 0; i + 2 < terrain.Length; i += 3)
            {
                var hit = Geometry3D.RayIntersectsTriangle(ray, Vector3.Down, terrain[i], terrain[i + 1], terrain[i + 2]);
                if (hit.VariantType == Variant.Type.Vector3) return point.Y - hit.AsVector3().Y;
            }
            return float.PositiveInfinity;
        }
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
