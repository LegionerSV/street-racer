using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class StreamCityDetailsCheck : Node3D
{
    private sealed record Sample(CityStream Stream, Vector3 Point, SurfaceData Mesh);
    private readonly List<Sample> samples = [];
    private const float WallRayReach = .4f;
    private MapTileCache? cache;
    private int failures, settled;
    private ulong began;
    private PlayerCar? car;
    private Vector3 driveStart, driveDirection;
    private int driveTicks;
    private bool droveOnJunction;
    private const float DriveLength = 16;

    public override void _Ready()
    {
        var city = CityData.Read();
        var arg = OS.GetCmdlineUserArgs().Single(a => a.StartsWith("--map-cache=", StringComparison.Ordinal));
        city.TileCache = cache = new MapTileCache(arg[12..], city.Center);
        var builder = new StreetMapBuilder(cache, city);

        var (park, avenue) = Build(59.86568, 30.32072);
        var wall = park.Surfaces.FirstOrDefault(item => StreamFacades.Texture(item.Key) is { } name && !name.StartsWith("bare-")).Value;
        Check(wall?.UV?.Length == wall?.Vertices.Length && wall?.UV?.Distinct().Count() > 4 &&
            park.Surfaces.ContainsKey(MapSurface.FacadeTrim),
            "Московский проспект: текстурированные фасады и объёмные карнизы");
        Check(park.Surfaces.Values.Any(surface => surface.CollisionVertices is { Length: > 0 } hull &&
                hull.Length < surface.Vertices.Length) && park.Surfaces.ContainsKey(MapSurface.FacadeGlass),
            "Московский проспект: окна рисуются отдельной геометрией");
        Check(park.Surfaces.TryGetValue(MapSurface.FacadeWindowTrim, out var trim) &&
            trim.Indices is { } indices && trim.Vertices.Length < indices.Length,
            "Московский проспект: общие вершины окон используются повторно");
        var (bank, embankment) = Build(59.9160078, 30.4139238);
        bank.Surfaces.TryGetValue(MapSurface.Quay, out var wallAtWater);
        Check(wallAtWater?.Normals.All(n => Math.Abs(n.Y) < .001f) == true &&
            bank.Surfaces.TryGetValue(MapSurface.Water, out var water) &&
            wallAtWater.Vertices.Max(p => p.Y) > water.Vertices.Max(p => p.Y) &&
            wallAtWater.Vertices.Max(p => p.Y) - water.Vertices.Min(p => p.Y) < 6 &&
            wallAtWater.Vertices.Min(p => p.Y) < water.Vertices.Min(p => p.Y),
            "Октябрьская набережная: вертикальная стена пересекает воду на местной отметке высоты");
        Check(wallAtWater?.UV is { } shoreUv && shoreUv.Length == wallAtWater.Vertices.Length &&
            shoreUv.Min(uv => uv.Y) < 0 && shoreUv.Max(uv => uv.Y) > 0,
            "Камень набережной получает высоту относительно местной воды");
        var (crossing, square) = Build(59.8616838, 30.3186354);
        crossing.Surfaces.TryGetValue(MapSurface.Junction, out var tarmac);
        Check(tarmac?.Normals.All(n => n.Y > .99f) == true,
            "Площадь Братьев Стругацких: единая площадка перекрёстка с опорой сверху");

        CheckFacadePolicy();
        CheckLandmarkColour();
        CheckJunctionRules();
        CheckWaterfrontRules();
        if (OS.GetCmdlineUserArgs().Contains("--osm-monument-check"))
        {
            CheckColumnShell(Build(59.94467, 30.3050313), "Северная Ростральная колонна");
            CheckColumnShell(Build(59.9431034, 30.3068997), "Южная Ростральная колонна");
            var (monument, position) = Build(59.9390433, 30.3158163);
            Check(monument.Surfaces.TryGetValue(MapSurface.MonumentStone, out var stone) &&
                stone.Vertices.Any(p => Near(p, position, 8)) &&
                (monument.Surfaces.GetValueOrDefault(MapSurface.FacadeGlass)?.Vertices.All(p => !Near(p, position, 8)) ?? true),
                "Александровская колонна и её постамент собраны из тайла без фасадного стекла");
        }
        if (wall == null || wallAtWater == null || tarmac == null)
        {
            GetTree().Quit(1);
            return;
        }
        Add(avenue, wall);
        Add(embankment, wallAtWater);
        Add(square, tarmac);
        began = Time.GetTicksMsec();

        (StreamGeometry Geometry, Vector3 Point) Build(double lat, double lon)
        {
            var point = city.ToLocal(lat, lon);
            var cell = new Vector2I(Mathf.FloorToInt(point.X / city.Size), Mathf.FloorToInt(-point.Z / city.Size));
            GD.Print(FormattableString.Invariant($"{lat}, {lon}: {cell}"));
            return (builder.Build(cell, CancellationToken.None), point);
        }

        void Add(Vector3 point, SurfaceData mesh)
        {
            var stream = new CityStream(city) { Radius = 0 };
            AddChild(stream);
            samples.Add(new Sample(stream, point, mesh));
        }

        void CheckColumnShell((StreamGeometry Geometry, Vector3 Point) sample, string name)
        {
            var wall = sample.Geometry.Surfaces.GetValueOrDefault(MapSurface.MonumentPlaster);
            var facets = wall?.Vertices.Chunk(3).Where(face => face.All(p => Near(p, sample.Point, 2.2f)) &&
                Mathf.IsEqualApprox(face.Max(p => p.Y) - face.Min(p => p.Y), 19.7f)).ToArray() ?? [];
            var heights = facets.SelectMany(face => face).Select(p => p.Y).Distinct().Count();
            Check(facets.Length == 40 && heights == 2, name + " собрана из 40 граней на двух общих уровнях");
        }

        static bool Near(Vector3 a, Vector3 b, float radius) =>
            new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared() < radius * radius;
    }

    private void CheckIndexedTrim(SurfaceData original, SurfaceData indexed)
    {
        Check(indexed.Indices is { } indices && indices.Length == original.Vertices.Length &&
            indexed.Vertices.Length < original.Vertices.Length &&
            indices.Select((index, source) => indexed.Vertices[index] == original.Vertices[source] &&
                indexed.Normals[index] == original.Normals[source] && indexed.Colors?[index] == original.Colors?[source] &&
                indexed.UV?[index] == original.UV?[source]).All(matches => matches),
            "Общие вершины сохраняют порядок треугольников, нормали, цвета и координаты текстур");
    }

    private void CheckLandmarkColour()
    {
        var church = new MapArea("way/870663628", 870663628, new() { ["wikidata"] = "Q1636756" },
            [new(-12, 0, -12), new(12, 0, -12), new(12, 0, 12), new(-12, 0, 12)], []);
        var parts = StreamLandmarks.Refine([church]).ToArray();
        Check(parts[0].Tag("building:colour") == "#af777b" && parts.Count(p => p.Tag("roof:shape") == "cone") == 5,
            "Чесменская церковь: исходный контур, розовый корпус и пять шатров");
        var dome = church with { Tags = new() { ["roof:material"] = "gold" } };
        Check(StreamFacades.RoofColour(dome, Colors.Black) == new Color("#bf9b49") &&
            StreamFacades.RoofColour(dome with { Tags = new(dome.Tags) { ["roof:colour"] = "unknown; #abc" } },
                Colors.Black) == new Color("#aabbcc"), "Материал и первый распознанный цвет кровли берутся из OSM");
        var monument = church with { Tags = new() { ["historic"] = "monument", ["building"] = "yes" } };
        var beacon = monument with { Tags = new() { ["building"] = "yes", ["man_made"] = "beacon", ["building:parts"] = "vertical" } };
        var part = monument with { Tags = new() { ["building:part"] = "yes", ["building"] = "yes" } };
        Check(!StreamFacades.HasWindows(monument) && !StreamFacades.HasWindows(beacon) &&
            !StreamFacades.HasWindows(part, monument) && !StreamFacades.HasWindows(part, beacon) &&
            !StreamFacades.HasWindows(monument with { Tags = new(monument.Tags) { ["windows"] = "unknown" } }) &&
            StreamFacades.HasWindows(part with { Tags = new(part.Tags) { ["windows"] = "2" } }, monument),
            "Разметка памятника и вертикального маяка наследуется частями. Явно отмеченные окна сохраняются");
        Check(StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "yes" } }) &&
            StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "church", ["historic"] = "monument" } }) &&
            StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "yes", ["historic"] = "memorial", ["memorial"] = "plaque" } }) &&
            !StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "yes", ["historic"] = "memorial", ["memorial"] = "statue" } }) &&
            !StreamFacades.HasWindows(part with { Tags = new(part.Tags) { ["window"] = "no", ["windows"] = "yes" } }, monument),
            "Обычные здания и здания с памятной табличкой сохраняют окна. Статуя и явный запрет окон дают глухой фасад");
        var roofTags = new Dictionary<string, string> { ["roof:material"] = "copper" };
        Check(StreamMaterials.Roof(dome) == MapSurface.RoofGold &&
            StreamMaterials.Roof(dome with { Tags = roofTags }) == MapSurface.RoofCopper &&
            StreamMaterials.Roof(church) == MapSurface.Buildings &&
            StreamMaterials.Paving("sett") == MapSurface.Sett && StreamMaterials.Paving("paving_stones") == MapSurface.PavingSlab &&
            StreamMaterials.Paving("asphalt") == MapSurface.Paved && StreamMaterials.Paving("") == MapSurface.Paved,
            "Тип кровли и мощения определяется по известному тегу с запасным материалом для незнакомого");
        CheckRoofShell();
    }

    private void CheckRoofShell()
    {
        const int sides = 12;
        var shell = new List<MapArea>();
        var lower = Enumerable.Range(0, sides).Select(i => Ring(i, 2)).ToArray();
        var upper = Enumerable.Range(0, sides).Select(i => Ring(i + .5f, 1.5f)).ToArray();
        for (var i = 0; i < sides; i++)
        {
            var next = (i + 1) % sides;
            AddFace($"left-{i}", [lower[i], lower[next], upper[i]], (lower[i] + lower[next]) / 2 - upper[i]);
            AddFace($"right-{i}", [upper[i], lower[next], upper[next]], lower[next] - (upper[i] + upper[next]) / 2);
        }
        var shells = StreamRoofShells.Assemble(shell);
        var incomplete = StreamRoofShells.Assemble(shell.SkipLast(1));
        var missingDirection = shell.Take(1).Select(area => area with { Tags = new(area.Tags) { ["roof:direction"] = "unknown" } })
            .Concat(shell.Skip(1));
        var conflicting = shell.Take(1).Select(area => area with { Tags = new(area.Tags) { ["roof:direction"] = "S" } })
            .Concat(shell.Skip(1));
        var otherShell = shell.Select(area => new MapArea("other/" + area.Key, area.Id, area.Tags,
            area.Outer.Select(point => point + Vector3.Right * 10).ToArray(), []));
        var mesh = new MeshTriangles();
        foreach (var roofShell in shells) roofShell.Draw(_ => mesh, 2);
        var surface = mesh.Finish();
        Check(shells.Length == 1 && surface.Vertices.Length > sides * 6 &&
            surface.Vertices.All(p => Mathf.IsEqualApprox(p.Y, 8.8f) || Mathf.IsEqualApprox(p.Y, 28.5f)) &&
            surface.Normals.Any(normal => normal.Y > .99f) && surface.Normals.Any(normal => normal.Y < -.99f),
            "По высотам и направлениям граней замыкается безымянная оболочка без идентификатора памятника");
        Check(incomplete.Length == 0 && StreamRoofShells.Assemble(missingDirection).Length == 0 &&
            StreamRoofShells.Assemble(conflicting).Length == 0 &&
            StreamRoofShells.Assemble(shell.Concat(otherShell)).Length == 2 &&
            StreamRoofShells.Assemble(shell.SkipLast(1).Concat(otherShell)).Length == 1,
            "Неполная или противоречивая разметка сохраняет старую геометрию. Соседние оболочки собираются раздельно");

        void AddFace(string key, Vector3[] points, Vector3 downhill)
        {
            var bearing = (Mathf.RadToDeg(Mathf.Atan2(downhill.X, -downhill.Z)) + 360) % 360;
            var tags = new Dictionary<string, string> { ["building:part"] = "yes", ["building:material"] = "metal",
                ["roof:shape"] = "skillion", ["min_height"] = "6.8", ["height"] = "26.5", ["roof:height"] = "19.7",
                ["roof:direction"] = FormattableString.Invariant($"{bearing:F3}") };
            shell.Add(new MapArea(key, shell.Count, tags, points, []));
        }

        static Vector3 Ring(float i, float radius)
        {
            var angle = i * Mathf.Tau / sides;
            return new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (samples.Count != 3) return;
        if (car != null)
        {
            CheckDrive();
            return;
        }
        foreach (var sample in samples) sample.Stream.UpdateAround(sample.Point, sample.Point);
        var error = samples.Select(sample => sample.Stream.ErrorMessage).FirstOrDefault(message => message != null);
        if (error != null || Time.GetTicksMsec() - began > 18000)
        {
            Check(false, error ?? "Три контрольных квартала не загрузились");
            GetTree().Quit(1);
            return;
        }
        if (!samples.All(sample => sample.Stream.IsReady(sample.Point)) || ++settled < 10) return;
        var facade = samples[0].Stream.FindChildren("facade-*", "MeshInstance3D", true, false).OfType<MeshInstance3D>();
        Check(facade.Any(mesh => mesh.MaterialOverride is StandardMaterial3D { AlbedoTexture: not null }) &&
            Hits(samples[0].Mesh, name => name.StartsWith("facade-", StringComparison.Ordinal), WallRayReach),
            "Фасад виден с исходной текстурой и участвует в физике");
        Check(Hits(samples[1].Mesh, name => name == "quay", WallRayReach),
            "Луч в сторону набережной попадает в стену");
        Check(Hits(samples[2].Mesh, name => name == "junction", .8f),
            "Асфальт в промежутке между улицами даёт физическую опору");
        if (!TryPlanDrive())
        {
            FinishDrive(false);
            return;
        }
        CallDeferred(nameof(SpawnDriveCar));
    }

    public override void _ExitTree() => cache?.Dispose();

    private bool Hits(SurfaceData mesh, Func<string, bool> accepts, float reach)
    {
        for (var i = 0; i < mesh.Vertices.Length; i += 3)
        {
            var center = (mesh.Vertices[i] + mesh.Vertices[i + 1] + mesh.Vertices[i + 2]) / 3;
            var offset = mesh.Normals[i] * reach;
            if (accepts(Hit(center + offset, center - offset).Name) || accepts(Hit(center - offset, center + offset).Name)) return true;
        }
        return false;
    }

    private (string Name, Vector3 Point) Hit(Vector3 from, Vector3 to)
    {
        using var ray = PhysicsRayQueryParameters3D.Create(from, to, 1);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.TryGetValue("collider", out var item) && item.AsGodotObject() is Node node &&
            node.GetParent() is { } parent ? (parent.Name, hit["position"].AsVector3()) : ("", Vector3.Inf);
    }

    private (string Name, Vector3 Point) Surface(Vector3 point) =>
        Hit(point + Vector3.Up * 2, point - Vector3.Up * 1.5f);

    private bool TryPlanDrive()
    {
        var mesh = samples[2].Mesh;
        for (var i = 0; i < mesh.Vertices.Length; i += 3)
        {
            var center = (mesh.Vertices[i] + mesh.Vertices[i + 1] + mesh.Vertices[i + 2]) / 3;
            if (Surface(center).Name != "junction") continue;
            foreach (var direction in new[] { Vector3.Forward, Vector3.Right, new Vector3(1, 0, 1).Normalized(), new Vector3(1, 0, -1).Normalized() })
            {
                // Both wheel tracks must stay on the road throughout the maneuver.
                var side = direction.Cross(Vector3.Up) * .95f;
                if (Enumerable.Range(-10, 21).Any(step => !OnRoad(center + direction * step + side) ||
                    !OnRoad(center + direction * step - side))) continue;
                var support = Surface(center - direction * (DriveLength / 2));
                driveStart = support.Point + Vector3.Up * .85f;
                driveDirection = direction;
                return true;
            }
        }
        return false;

        bool OnRoad(Vector3 point)
        {
            var surface = Surface(point);
            return surface.Name is "road" or "junction" && Math.Abs(point.Y - surface.Point.Y) < .25f;
        }
    }

    private void SpawnDriveCar()
    {
        foreach (var action in new[] { "accelerate", "brake", "left", "right", "handbrake", "boost" })
            if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        car = new PlayerCar { Name = "JunctionCar", StreetMode = true };
        var player = GD.Load<PackedScene>("res://assets/traffic/player.glb");
        car.AddChild(player.Instantiate<Node3D>());
        AddChild(car);
        car.ResetPose(driveStart, Mathf.Atan2(-driveDirection.X, -driveDirection.Z));
    }

    private void CheckDrive()
    {
        var player = car!;
        driveTicks++;
        if (driveTicks == 30) Input.ActionPress("accelerate");
        var distance = (player.Position - driveStart).Dot(driveDirection);
        if (driveTicks > 30)
        {
            droveOnJunction |= player.Grounded && Surface(player.Position).Name == "junction";
            if (!player.Grounded || player.BodyContact)
            {
                FinishDrive(false);
                return;
            }
        }
        if (distance >= DriveLength) FinishDrive(droveOnJunction);
        else if (driveTicks > 240) FinishDrive(false);
    }

    private void FinishDrive(bool passed)
    {
        Input.ActionRelease("accelerate");
        SetPhysicsProcess(false);
        Check(passed, "Машина проехала 16 м через площадку с опорой на колёса и без контакта кузова");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private void CheckFacadePolicy()
    {
        Vector3[] footprint = [new(0, 0, 0), new(7.2f, 0, 0), new(7.2f, 0, 4), new(0, 0, 4)];
        var area = new MapArea("test", 1, new() { ["building:part"] = "yes" }, footprint, []);
        var apartments = area with { Tags = new() { ["building"] = "apartments" } };
        Check(!StreamFacades.HasWindows(area) && StreamFacades.HasWindows(area, apartments) &&
            StreamFacades.HasWindows(area with { Tags = new() { ["building:part"] = "yes", ["windows"] = "yes" } }),
            "Неизвестная часть здания получает глухой фасад; жилой или явно размеченной части доступны окна");
        Check(!StreamFacades.HasWindows(area with { Tags = new() { ["building"] = "apartments", ["window"] = "no", ["windows"] = "yes" } }) &&
            !StreamFacades.HasWindows(area with { Tags = new() { ["building:part"] = "roof" } }, apartments),
            "Явный запрет окон и секция крыши сохраняются");
        var mesh = new MeshTriangles();
        StreamFacades.AddWall(mesh, footprint[0], footprint[1], 3, 9.2f, 9.2f, 0, 7.2f, 3, 3.1f);
        var uv = mesh.Finish().UV;
        Check(uv is { Length: 6 } && Mathf.IsEqualApprox(uv.Max(v => v.X), 1) && Mathf.IsEqualApprox(uv.Max(v => v.Y), 1),
            "Одна текстура покрывает две секции шириной 3,6 м и два этажа");

        var classical = area with { Tags = new() { ["building:architecture"] = " Stalinist neoclassicism; modern" } };
        var mixed = area with { Tags = new() { ["building:architecture"] = "modern;classicISm" } };
        var empty = area with { Tags = new() { ["building:architecture"] = "" } };
        Check(StreamFacades.HasClassicalDetails(classical, null) && StreamFacades.HasClassicalDetails(area, classical) &&
            !StreamFacades.HasClassicalDetails(mixed, classical) && !StreamFacades.HasClassicalDetails(empty, classical) &&
            !StreamFacades.HasClassicalDetails(area, null), "Классический декор определяется явным основным стилем OSM");
        var clad = area with { Tags = new() { ["building:cladding"] = "plaster" } };
        var unknown = area with { Tags = new() { ["building:cladding"] = "mixed" } };
        Check(StreamFacades.VisibleMaterial(clad, "brick") == "plaster" && StreamFacades.VisibleMaterial(unknown, "stone") == "stone" &&
            StreamFacades.Recessed(MapSurface.StoneFacade, "plaster") == MapSurface.PlasterRecessedFacade &&
            StreamFacades.Recessed(MapSurface.StoneFacade, "stone") == MapSurface.StoneRecessedFacade,
            "Разметка внешней отделки отличает штукатурку от камня и сохраняет запасной материал при неизвестном значении");
        var officeFinish = StreamFacades.VisibleMaterial(clad, "brick");
        Check(StreamFacades.Recessed(StreamFacades.Surface(officeFinish, "office", true), officeFinish) ==
            MapSurface.PlasterRecessedFacade && StreamFacades.Surface(officeFinish, "office", false) == MapSurface.BarePlasterFacade &&
            StreamFacades.Surface("stone", "office", true) == MapSurface.StoneFacade &&
            StreamFacades.Surface("", "office", true) == MapSurface.ModernFacade,
            "Явная облицовка офиса имеет приоритет над назначением здания на стенах с окнами и без окон");

        var wall = new MeshTriangles();
        var trim = new MeshTriangles();
        var glass = new MeshTriangles();
        var ornaments = new MeshTriangles();
        var a = footprint[1];
        var b = footprint[0];
        var painted = StreamFacadeWindows.TryAdd(area, a, b, 0, 6.2f, 3.1f, Colors.White, false, wall, trim, glass, ornaments);
        Check(painted && wall.Count > 6 && trim.Count > 0 && ornaments.Count == 0 && glass.Count == 24 &&
            glass.Finish().Vertices.All(p => Mathf.IsEqualApprox(p.Z, .2f)) && wall.Finish().Vertices.All(p => p.Z == 0),
            "Два этажа с двумя секциями: стекло на 20 см глубже стены без архитектурного декора");
        var indexedTrim = new MeshTriangles(indexQuads: true);
        StreamFacadeWindows.TryAdd(area, a, b, 0, 6.2f, 3.1f, Colors.White, false,
            new MeshTriangles(), indexedTrim, new MeshTriangles(), new MeshTriangles());
        var folded = new Vector3(1, 1, 1);
        trim.Quad(Vector3.Zero, Vector3.Right, folded, Vector3.Back, true);
        indexedTrim.Quad(Vector3.Zero, Vector3.Right, folded, Vector3.Back, true);
        CheckIndexedTrim(trim.Finish(), indexedTrim.Finish());
        painted = StreamFacadeWindows.TryAdd(area, a, b, 0, 6.2f, 3.1f, Colors.White, true, wall, trim, glass, ornaments);
        Check(painted && ornaments.Count > 0 && ornaments.Finish().Vertices.Any(p => p.Z < -.2f),
            "Явный классический стиль даёт выступающие наличники и межэтажные пояса");

        var before = (wall.Count, trim.Count, glass.Count, ornaments.Count);
        var shortEdge = StreamFacadeWindows.TryAdd(area, a, a.Lerp(b, .1f), 0, 6.2f, 3.1f, Colors.White, true, wall, trim, glass, ornaments);
        var low = StreamFacadeWindows.TryAdd(area, a, b, 0, 2, 2, Colors.White, true, wall, trim, glass, ornaments);
        var outside = StreamFacadeWindows.TryAdd(area, b, a, 0, 6.2f, 3.1f, Colors.White, true, wall, trim, glass, ornaments);
        Check(!shortEdge && !low && !outside && before == (wall.Count, trim.Count, glass.Count, ornaments.Count),
            "Узкая, низкая и выходящая за контур ниша оставляют фасад без новых деталей");

        var masks = new StreamBuildingCuts();
        var passage = new StreamBuildingCuts.Passage(new Vector3(3.6f, 0, -2), new Vector3(3.6f, 0, 5), 2);
        Check(!masks.TouchesFacade(a, b, 0, 6.2f), "Свободная стена доступна для оконных ниш");
        masks.AddPassage(passage);
        Check(masks.TouchesFacade(a, b, 0, 6.2f) && !masks.TouchesFacade(a, b, 6, 9.1f) &&
            !masks.TouchesFacade(a, a.Lerp(b, .15f), 0, 6.2f), "Проезд блокирует ниши только на пересекающейся стене и высоте");
        var diagonal = new StreamBuildingCuts();
        diagonal.AddPassage(new StreamBuildingCuts.Passage(new Vector3(0, 0, 0), new Vector3(10, 0, 10), 2));
        Check(diagonal.TouchesFacade(new Vector3(0, 0, 1), new Vector3(10, 0, 11), 0, 6) &&
            !diagonal.TouchesFacade(new Vector3(0, 0, 4), new Vector3(10, 0, 14), 0, 6),
            "Диагональная дорога возле стены не убирает окна, когда проезд проходит в стороне");
        var partial = new StreamBuildingCuts();
        partial.AddPassage(passage with { A = passage.A with { X = 1.8f }, B = passage.B with { X = 1.8f } }, 4.5f);
        var remaining = new MeshTriangles();
        painted = StreamFacadeWindows.TryAdd(area, a, b, 0, 9.3f, 3.1f, Colors.White, false,
            new MeshTriangles(), new MeshTriangles(), remaining, new MeshTriangles(), partial);
        Check(painted && remaining.Count == 24 && remaining.Finish().Vertices.Where(p => p.Y < 4.5f).All(p => p.X > 3.6f),
            "У проезда остаются свободные окна сбоку и над ним");
    }

    private void CheckJunctionRules()
    {
        Vector3[] corners = [new(0, 0, 0), new(14, 0, 0), new(14, 0, 14), new(0, 0, 14)];
        var roads = corners.SelectMany((p, i) =>
        {
            var next = (i + 1) % 4;
            return new[]
            {
                new StreamJunctions.Link(i, next, p, corners[next], 10, 14),
                new StreamJunctions.Link(i, i + 4, p, p + Vector3.Right * 100, 10, 100)
            };
        }).ToArray();
        var complete = StreamJunctions.Build(roads);
        Check(complete is { Length: 1 } && complete[0].Covers(new Vector3(7, 0, 7), .01f),
            "Компактный цикл из четырёх узлов закрывает середину");
        Check(StreamJunctions.Build([]).Length == 0 && StreamJunctions.Build(roads.Skip(1).ToArray()).Length == 0 &&
            StreamJunctions.Build(roads.Select(r => r with { Length = r.Length * 5 }).ToArray()).Length == 0 &&
            StreamJunctions.Build(roads.Select(r => r with { A = Raised(r.A), B = Raised(r.B) }).ToArray()).Length == 0 &&
            StreamJunctions.Build(roads.Select(r => r with { A = r.A with { Y = float.NaN } }).ToArray()).Length == 0,
            "Пустой, неполный, широкий, разноуровневый и неизвестный узел не перекрываются асфальтом");
        var atGrade = new MeshTriangles();
        var bridge = new MeshTriangles();
        var block = new Rect2(-30, -30, 60, 60);
        StreamJunctions.AddOutside(atGrade, Sidewalk(0), block, complete);
        StreamJunctions.AddOutside(bridge, Sidewalk(5), block, complete);
        Check(atGrade.Count == 0 && bridge.Count == 6, "Тротуар убирается в пределах площадки только на её уровне");

        static Vector3 Raised(Vector3 p) => p with { Y = p.X > 0 ? 5 : 0 };
        static List<Vector3> Sidewalk(float y) => [new(6, y, 6), new(8, y, 6), new(8, y, 8), new(6, y, 8)];
    }

    private void CheckWaterfrontRules()
    {
        Vector3[] polygon = [new(-10, 0, 2), new(10, 0, 2), new(10, 0, 14), new(-10, 0, 14)];
        var area = new MapArea("water", 1, new() { ["water"] = "river" }, polygon, []);
        var west = new Rect2(-20, -1, 20, 8);
        var east = new Rect2(0, -1, 20, 8);
        var roads = new StreamRoadside();
        static float WaterLevel(Vector3 p) => 1;
        var unavailable = new MeshTriangles();
        var overpass = new MeshTriangles();
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, _ => 4, unavailable);
        var road = new StreamRoadside.Road(new Vector3(-10, 5, 0), new Vector3(10, 5, 0), 4, 1, true, false, false, false);
        roads.Add(road);
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, _ => 4, overpass);
        roads.Add(road with { Bridge = false });
        var left = new MeshTriangles();
        var right = new MeshTriangles();
        var invalid = new MeshTriangles();
        StreamWaterfront.Add(area, WaterLevel, west, 5, roads, p => 4 + p.X / 20, left);
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, p => 4 + p.X / 20, right);
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, _ => float.NaN, invalid);
        Check(unavailable.Count == 0 && overpass.Count == 0 && invalid.Count == 0 &&
            !StreamWaterfront.IsRiver(area with { Tags = new() { ["water"] = "pond" } }),
            "Пруд, неподтверждённая отметка берега и один мост над берегом не создают стену");
        var seamA = left.Finish().Vertices.Where(p => Mathf.IsZeroApprox(p.X)).Distinct().ToHashSet();
        var seamB = right.Finish().Vertices.Where(p => Mathf.IsZeroApprox(p.X)).Distinct().ToHashSet();
        Check(seamA.Count == 2 && seamA.SetEquals(seamB), "Две секции подпорной стены совпадают по высоте на шве");
        var terrain = new StreamShoreTerrain(new Rect2(0, 0, 5, 5), 5, [area]);
        terrain.Add(area, WaterLevel, [new Rect2(0, 1.9f, 5, .2f)]);
        var cell = new MeshTriangles();
        terrain.AddCell(cell, Vector2I.Zero, new Vector3(0, 4, 0), new Vector3(5, 4, 0),
            new Vector3(5, 4, 5), new Vector3(0, 4, 5));
        var ground = cell.Finish().Vertices;
        Check(ground.Any(p => Mathf.IsEqualApprox(p.Z, 2) && Mathf.IsEqualApprox(p.Y, 4)) &&
            ground.Where(p => p.Z > 2.001f).All(p => p.Y < .11f),
            "Сухой берег доходит до верха стены, рельеф со стороны воды уходит под поверхность");
    }

    private void Check(bool ok, string description)
    {
        if (!ok) failures++;
        GD.Print((ok ? "PASS: " : "FAIL: ") + description);
    }
}
