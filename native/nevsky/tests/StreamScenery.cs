using System;
using System.Linq;
using System.Threading;
using Godot;

public partial class StreamScenery : Node3D
{
    private static readonly Vector2I HistoricCell = new(-1, 5);
    private static readonly Vector2I ParkCell = new(-4, -31);
    private CityStream historic = null!;
    private CityStream park = null!;
    private CityStream marina = null!;
    private MapTileCache cache = null!;
    private StreamTree[] parkTrees = [];
    private Vector3 center, outdoors, mooring, shipRayCenter;
    private int failures;
    private int settled;
    private ulong began;

    public override void _Ready()
    {
        var city = CityData.Read();
        var arg = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--map-cache=", StringComparison.Ordinal));
        city.TileCache = cache = new MapTileCache(arg[12..], city.Center);
        center = CellCenter(HistoricCell, city.Size);
        outdoors = CellCenter(ParkCell, city.Size);
        var raw = new StreetMapBuilder(cache, city).Build(ParkCell, CancellationToken.None);
        parkTrees = raw.Trees;
        Check(raw.Trees.Length > 53 && raw.Props.Any(p => p.Fence == "park"),
            $"Московский парк Победы: {raw.Trees.Length} деревьев и {raw.Props.Count(p => p.Fence == "park")} секций ограды");
        CheckGeometry();
        var station = city.ToLocal(59.7230377, 30.429679);
        var key = new Vector2I(Mathf.FloorToInt(station.X / city.Size), Mathf.FloorToInt(-station.Z / city.Size));
        var railway = new StreetMapBuilder(cache, city).Build(key, CancellationToken.None);
        var track = railway.Rails.SelectMany(line => line.Points).Select(CityData.Point)
            .OrderBy(p => p.DistanceSquaredTo(station)).FirstOrDefault(Vector3.Inf);
        StreamGeometry? railGeometry = null;
        if (track.DistanceTo(station) < 550)
        {
            var railCell = new Vector2I(Mathf.FloorToInt(track.X / city.Size), Mathf.FloorToInt(-track.Z / city.Size));
            railGeometry = new StreetMapBuilder(cache, city).Build(railCell, CancellationToken.None);
        }
        Check(railway.Rails.Length > 1 && railGeometry?.Surfaces.ContainsKey(MapSurface.Rail) == true &&
            railGeometry.Surfaces.ContainsKey(MapSurface.Sleepers),
            $"Царское Село: {railway.Rails.Length} путей, рельсы и шпалы из кэша");
        Check(railGeometry?.Surfaces.TryGetValue(MapSurface.Ballast, out var ballast) == true &&
            ballast.Vertices.Length > 0 && ballast.Normals.All(normal => normal.Y > .65f) &&
            StreamMaterials.Finish(MapSurface.Rail) == CityFinish.Iron && StreamMaterials.Finish(MapSurface.Sleepers) == CityFinish.Timber,
            "Балласт, сталь рельсов и дерево шпал отрисовываются раздельно");
        var platforms = new StreetMapBuilder(cache, city).Build(new Vector2I(-2, -7), CancellationToken.None);
        Check(platforms.Surfaces.ContainsKey(MapSurface.Platform), "Витебский вокзал: открытая платформа из OSM получает геометрию");
        mooring = city.ToLocal(60.030752525, 30.38514195);
        var shipCell = new Vector2I(Mathf.FloorToInt(mooring.X / city.Size), Mathf.FloorToInt(-mooring.Z / city.Size));
        var ship = new StreetMapBuilder(cache, city).Build(shipCell, CancellationToken.None);
        ship.Surfaces.TryGetValue(MapSurface.Vessels, out var vessels);
        Check(vessels?.Colors?.Distinct().Count() >= 3,
            "Корпус, палуба и надстройка пришвартованного дома у Мурино построены из кэша");
        shipRayCenter = mooring with { Y = vessels?.Vertices.Max(p => p.Y) ?? 0 };
        historic = new CityStream(city) { Radius = 0 };
        park = new CityStream(city) { Radius = 0 };
        marina = new CityStream(city) { Radius = 0 };
        AddChild(historic);
        AddChild(park);
        AddChild(marina);
        began = Time.GetTicksMsec();
    }

    public override void _PhysicsProcess(double delta)
    {
        historic.UpdateAround(center, center);
        park.UpdateAround(outdoors, outdoors);
        marina.UpdateAround(mooring, mooring);
        var error = historic.ErrorMessage ?? park.ErrorMessage ?? marina.ErrorMessage;
        if (error != null || Time.GetTicksMsec() - began > 15000)
        {
            Check(false, error ?? "Кварталы не готовы");
            GetTree().Quit(1);
            return;
        }
        if (!historic.IsReady(center) || !park.IsReady(outdoors) || !marina.IsReady(mooring) || ++settled < 15) return;
        var centralTrees = CityTreeCheck.CountTreeInstances(historic);
        var centralFences = Obstacles(historic).Count(p => p.Prop.Fence == "embankment" && p.CollisionLayer == 1);
        Check(historic.IsGeneratedAt(center) && centralTrees > 0 && centralFences > 0,
            $"Летний сад: {centralTrees} стволов из тайлов, {centralFences} парапетов с физикой");
        Check(park.IsGeneratedAt(outdoors) && CityTreeCheck.CountTreeInstances(park) == parkTrees.Length && parkTrees.Length > 0 &&
            Obstacles(park).Any(p => p.Prop.Fence == "park" && p.CollisionLayer == 1),
            "Подгруженный квартал парка публикует кроны и физические ограды");
        Check(parkTrees.Any(t => Ray(t.Point + Vector3.Up * .9f, Vector3.Right) is Node { Name: var name } && name == "TreeCollision"),
            "Физический луч упирается в ствол подгруженного дерева");
        Check(Obstacles(park).Any(p => p.Prop.Fence == "park" && p.CollisionLayer == 1 &&
            Ray(p.GlobalPosition + Vector3.Up * .9f, p.GlobalBasis.X) == p),
            "Физический луч упирается в ограду подгруженного парка");
        Check(Ray(shipRayCenter, Vector3.Up * 15) is StaticBody3D body && body.GetParent().Name == "ships",
            "Физический луч упирается в пришвартованное судно");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private GodotObject? Ray(Vector3 center, Vector3 direction)
    {
        var ray = PhysicsRayQueryParameters3D.Create(center - direction, center + direction, 1);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.TryGetValue("collider", out var collider) ? collider.AsGodotObject() : null;
    }

    private void CheckGeometry()
    {
        Vector3[] Square(float a, float b) => [new(a, 0, a), new(b, 0, a), new(b, 0, b), new(a, 0, b)];
        var area = new MapArea("test", 1, new(), Square(0, 10), [Square(3, 7)]);
        var slices = MapAreas.GroundSlices(area, area.Bounds).ToArray();
        var covered = slices.Sum(quad => (quad.D.Z - quad.A.Z) * ((quad.B.X - quad.A.X) + (quad.C.X - quad.D.X)) / 2);
        Check(Mathf.IsEqualApprox(covered, 84), "Мощение и вода оставляют отверстие внутреннего контура OSM");
        var areaPoints = Square(0, 10).Concat(Square(3, 7)).Select((p, i) => new MapPoint(i + 1, p, null, null))
            .ToDictionary(p => p.Id);
        var squareWays = new[] { new MapWay(20, [1, 2, 3, 4, 1], new()),
            new MapWay(21, [5, 6, 7, 8, 5], new() { ["building"] = "church" }) }.ToDictionary(w => w.Id);
        var plaza = new MapRelation(22, [new("way", 20, "outer"), new("way", 21, "inner")],
            new() { ["type"] = "multipolygon", ["area:highway"] = "pedestrian" });
        var independent = MapAreas.Read(areaPoints, squareWays, [plaza]).ToArray();
        Check(independent.Length == 2 && independent.Any(a => a.Id == 21) &&
            independent.Single(a => a.Id == 22).Holes.Length == 1, "Храм во внутреннем контуре площади сохраняет собственный объём");
        var roof = StreamRoof.Read(area with { Tags = new() { ["roof:shape"] = "gabled" } }, 8, 8, 2, -1);
        var mesh = new MeshTriangles();
        roof.Add(area, mesh);
        Check(Mathf.IsEqualApprox(mesh.Finish().Vertices.Max(p => p.Y), 8) && Mathf.IsEqualApprox(roof.At(new Vector3(5, 0, 0)), 6),
            "Двускатная крыша сохраняет высоту конька и карниза");
        var cupola = area with { Holes = [], Tags = new() { ["roof:shape"] = "onion" } };
        var dome = StreamRoof.Read(cupola, 12, 12, 6, -1);
        var domeMesh = new MeshTriangles();
        dome.Add(cupola, domeMesh);
        var vertices = domeMesh.Finish().Vertices;
        Check(vertices.Max(p => p.Y) == 12 && vertices.Min(p => p.X) < 0 &&
            new[] { new Vector3(0, 0, 5), new Vector3(10, 0, 5) }.All(p => dome.At(p) == dome.Eaves),
            "Луковичная глава имеет плавные ярусы и единый карниз по контуру");
        var road = new StreamRoadside();
        road.Add(new StreamRoadside.Road(new Vector3(-10, 0, 0), new Vector3(10, 0, 0), 3, 77, false, false, false, false));
        var fence = road.FreeSpans(new Vector3(0, 0, -7), new Vector3(0, 0, 7)).ToArray();
        var higher = road.FreeSpans(new Vector3(0, 6, -7), new Vector3(0, 6, 7), bridge: true).ToArray();
        Check(!road.FacesWater(new Vector3(0, 0, -7), new Vector3(0, 0, 7), 0) &&
            road.FacesWater(new Vector3(0, 6, -7), new Vector3(0, 6, 7), 0) &&
            road.FacesWater(new Vector3(0, 0, -7), new Vector3(0, 0, -8), 0),
            "Парапет ставится со стороны воды, если путь к берегу свободен на том же уровне");
        Check(fence.Length == 2 && fence[0].B.Z < -3 && fence[1].A.Z > 3 && higher.Length == 1,
            "Ограда пропускает движение по пересекающей улице и сохраняется на другом уровне");
        var bow = new Vector3(19, 0, 0);
        var stern = new Vector3(-19, 0, 0);
        var left = new Vector3(0, 0, 4);
        var right = -left;
        var points = new[] { bow, left, stern, right }.Select((p, i) => new MapPoint(i + 1, p, null, null))
            .ToDictionary(p => p.Id);
        var ways = new[] { new MapWay(1, [1, 2, 3, 4, 1], new() { ["historic"] = "ship" }) }.ToDictionary(w => w.Id);
        var ship = MapAreas.Read(points, ways, []).SingleOrDefault();
        var shipMesh = new MeshTriangles();
        Check(ship != null && StreamShips.Add(ship, Vector3.Zero, 2, shipMesh), "Историческое судно без тега building загружается из OSM");
        var geometry = shipMesh.Finish();
        Check(geometry.Vertices.Length > 0 && Mathf.IsEqualApprox(geometry.Vertices.Min(p => p.Y), 1.3f) &&
            geometry.Vertices.Max(p => p.Y) > 8 && geometry.Colors?.Distinct().Count() >= 4,
            "У судна есть нижняя часть корпуса, палуба, рубка и мачты над водой");
        Check(ship != null && !StreamShips.Add(ship with { Outer = Square(0, .5f) }, Vector3.Zero, 2, new MeshTriangles()),
            "Неполная геометрия без размеров судна пропускается");

        var aurora = new MapArea("relation/3272566/0", 3272566, new() { ["historic"] = "ship", ["wikidata"] = "Q168713" },
            [new(63, 0, 0), new(30, 0, 8), new(-48, 0, 8), new(-63, 0, 0), new(-48, 0, -8), new(30, 0, -8)], []);
        var cruiser = new MeshTriangles();
        var built = StreamShips.Add(aurora, Vector3.Zero, 0, cruiser);
        var cruiserGeometry = cruiser.Finish();
        var funnels = cruiserGeometry.Colors is { } colors ? cruiserGeometry.Vertices
            .Where((point, index) => colors[index] == new Color("#333b3d") && point.Y > 16)
            .Select(point => point.X).Order().ToArray() : [];
        Check(built && funnels.Zip(funnels.Skip(1), (a, b) => b - a).Count(gap => gap > 4) == 2 &&
            cruiserGeometry.Vertices.Max(point => point.Y) > 28,
            "Крейсер «Аврора»: три раздельные дымовые трубы и высокие мачты над корпусом");
    }

    private static System.Collections.Generic.IEnumerable<CityObstacle> Obstacles(Node root) =>
        root.FindChildren("*", "StaticBody3D", true, false).OfType<CityObstacle>();
    private static Vector3 CellCenter(Vector2I key, int size) => new((key.X + .5f) * size, 0, -(key.Y + .5f) * size);
    public override void _ExitTree() => cache?.Dispose();

    private void Check(bool passed, string description)
    {
        if (!passed) failures++;
        GD.Print((passed ? "PASS: " : "FAIL: ") + description);
    }
}
