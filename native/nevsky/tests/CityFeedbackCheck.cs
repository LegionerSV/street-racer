using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class CityFeedbackCheck : Node3D
{
    private readonly Dictionary<Vector2I, StreamGeometry> blocks = new();
    private CityData city = null!;
    private StreetMapBuilder builder = null!;
    private MapTileCache cache = null!;
    private CityStream stream = null!;
    private Vector3 trafficPoint, trafficHeading;
    private (Vector3 From, Vector3 To)[] ligovskyMedian = [];
    private PlayerCar? car;
    private RivalDriver? gateDriver;
    private MovementStage stage;
    private Vector3 previous;
    private float unsupported;
    private (Vector3 From, Vector3 To)[] sinopLanes = [];
    private Vector3 sinopCenter;
    private int settled;
    private ulong deadline;
    private int failures;
    private enum MovementStage { Traffic, LoadGates, SpawnCar, Drive, Sinop }

    public override void _Ready()
    {
        city = CityData.Read();
        city.TileCache = cache = MapTileCache.OpenForGame(city.Center);
        builder = new StreetMapBuilder(cache, city);
        CheckObvodnyOverview();
        CheckBorovoyRailings();
        CheckLigovskyRailSupports();
        CheckBorovayaFuel();
        CheckTunnel();
        CheckTunnelDivider("Большеохтинский", city.ToLocal(59.94275, 30.39769), 23093985, 23093997, clearSpan: true);
        CheckTunnelDivider("Литейный", city.ToLocal(59.94995, 30.34922), 551694473, 551694474, clearSpan: false);
        CheckTunnelDivider("Гренадерский", city.ToLocal(59.95809, 30.33959), 34785809, 117686706, clearSpan: false);
        CheckNevskyApproach();
        CheckTramways();
        CheckTunnelRims();
        CheckLiteynyApproach();
        CheckQuay();
        CheckLamps();
        AddChild(stream = new CityStream(city) { Radius = 2 });
        deadline = Time.GetTicksMsec() + 45000;
    }

    private void CheckObvodnyOverview()
    {
        var overview = CityMapOverview.Read(cache);
        var canal = city.ToLocal(59.91606, 30.34184);
        var upstream = city.ToLocal(59.91443, 30.356);
        var bank = city.ToLocal(59.91590, 30.34184);
        Check(Filled(canal) && Filled(upstream) && !Filled(bank), "Обзорная карта: Обводный заполнен между берегами");

        bool Filled(Vector3 world)
        {
            var point = new Vector2(world.X, world.Z);
            return overview != null && overview.Water.Any(fill => fill.Bounds.HasPoint(point) &&
                fill.Indices.Chunk(3).Any(triangle => Geometry2D.IsPointInPolygon(point,
                    triangle.Select(index => fill.Vertices[index]).ToArray())));
        }
    }

    private void CheckLigovskyRailSupports()
    {
        var median = city.ToLocal(59.90232, 30.34028);
        var blocks = new[] { median, median + Vector3.Forward * 20, median + Vector3.Back * 20 }
            .Select(GeometryAt).Distinct().ToArray();
        var supportVertices = blocks.Select(block => block.Surfaces.GetValueOrDefault(MapSurface.BridgeStone))
            .OfType<SurfaceData>().Sum(stone => stone.Colors == null ? 0 : stone.Vertices.Where((point, index) =>
                stone.Colors[index] == new Color("#838077") && Horizontal(point - median).LengthSquared() < 15 * 15 &&
                point.Y > 5 && point.Y < 8.7f).Count());
        Check(supportVertices >= 8,
            $"Железнодорожный мост над Лиговским: {supportVertices} вершин опор в разделительной полосе");
        var embankments = blocks.Select(block => block.Surfaces.GetValueOrDefault(MapSurface.RailEmbankment))
            .OfType<SurfaceData>().ToArray();
        var tracks = blocks.SelectMany(block => block.Rails).Where(rail => rail.Id is 23592465 or 128393669)
            .DistinctBy(rail => rail.Id).ToArray();
        var closed = tracks.Sum(rail => (Closed(rail.Points[0], rail.Points[1]) ? 1 : 0) +
            (Closed(rail.Points[^1], rail.Points[^2]) ? 1 : 0));
        Check(closed == 4, $"Железнодорожный мост над Лиговским: {closed}/4 стыков настила с насыпью закрыты по высоте");

        bool Closed(float[] end, float[] next)
        {
            var center = CityData.Point(end);
            var axis = Horizontal(CityData.Point(next) - center).Normalized();
            var faces = embankments.SelectMany(mesh => mesh.Vertices.Where((point, index) =>
                Math.Abs(Horizontal(point - center).Dot(axis)) < .42f && Horizontal(point - center).LengthSquared() < 12 * 12 &&
                Math.Abs(Horizontal(mesh.Normals[index]).Dot(axis)) > .78f)).ToArray();
            return faces.Any(point => point.Y > center.Y - .3f) && faces.Any(point => point.Y < center.Y - 2);
        }
    }

    private void CheckBorovoyRailings()
    {
        var bridge = city.ToLocal(59.91611, 30.34478);
        var props = GeometryAt(bridge).Props.Where(prop =>
            CityData.Point(prop.Point).DistanceSquaredTo(bridge) < 35 * 35).ToArray();
        Check(props.Any(prop => prop.Id.StartsWith("bridge/413021609/", StringComparison.Ordinal) && !prop.GraniteParapet),
            "Боровой мост: внешние металлические перила");
        Check(props.Any(prop => prop.Fence == "bridge-road-barrier"),
            "Боровой мост: проезжая часть отделена от тротуара");
        var junction = city.ToLocal(59.915795, 30.3445637);
        var approach = GeometryAt(junction).Roads.FirstOrDefault(road => road.Way == 552641799 && road.Signal >= 0);
        Check(approach is { SignalSite: { } side, GantrySignalSite: { } upper } && upper.Y - side.Y > 5,
            $"Боровая: боковой и надполосный светофоры привязаны к одному подходу ({approach?.SignalSite} / {approach?.GantrySignalSite})");
    }

    private void CheckBorovayaFuel()
    {
        var station = city.ToLocal(59.9155, 30.34390);
        var geometry = GeometryAt(station);
        Check(geometry.Props.Any(prop => prop.Id.StartsWith("fuel-sign/relation/2424441/", StringComparison.Ordinal) &&
                prop.Text == "Teboil") && geometry.Surfaces.ContainsKey(MapSurface.FuelStation),
            "Боровая, 43: навес отдельного контура распознан как АЗС");
        var pumps = geometry.Surfaces.GetValueOrDefault(MapSurface.FuelStation)?.Colors ?? [];
        Check(pumps.Count(color => color == new Color("#303940")) >= 48, "Боровая, 43: под навесом есть топливные колонки");
        var teboil = StreetMapBuilder.FuelAppearance("Teboil");
        var lukoil = StreetMapBuilder.FuelAppearance("Лукойл");
        var unknown = StreetMapBuilder.FuelAppearance("");
        Check(teboil.Name == "Teboil" && lukoil.Name == "Лукойл" && unknown.Name == "АЗС" &&
            teboil.Fascia != lukoil.Fascia && lukoil.Fascia != unknown.Fascia && teboil.Fascia != unknown.Fascia,
            "АЗС: известные сети оформлены по-разному, станция без марки подписана «АЗС»");
    }

    private void CheckTunnel()
    {
        var center = city.ToLocal(59.9155800, 30.3508200);
        var roads = builder.RoadNetwork(center, 480, CancellationToken.None).Roads;
        CheckRoads(roads, [549589774, 549589775, 549589776, 549589777, 138833022]);
        var west = roads.Single(road => road.Way == 549589775).TrafficPath;
        var east = roads.Single(road => road.Way == 549589777).TrafficPath;
        ligovskyMedian = Enumerable.Range(1, 23).Select(i => i / 24f).Select(t =>
            (west.Sample(west.Length * t).Point + Vector3.Up * 1.4f,
             east.Sample(east.Length * (1 - t)).Point + Vector3.Up * 1.4f)).ToArray();
        sinopCenter = city.ToLocal(59.92443, 30.39086);
        var sinopRoads = builder.RoadNetwork(sinopCenter, 350, CancellationToken.None).Roads;
        long[] sinopWays = [1282039801, 1282039802, 495749960, 199661960];
        CheckRoads(sinopRoads, sinopWays);
        sinopLanes = sinopRoads.Where(road => sinopWays.Contains(road.Way)).SelectMany(LaneRays).ToArray();
        var entry = roads.Where(road => road.Way == 549589776).MinBy(road =>
            CityData.Point(road.Points[0]).DistanceSquaredTo(center))!;
        var path = new TravelPath(entry.Points);
        var (point, heading) = path.Sample(path.Length * .4f);
        trafficPoint = point + heading.Cross(Vector3.Up) * entry.NominalLaneOffset(0);
        trafficHeading = heading;

        static IEnumerable<(Vector3 From, Vector3 To)> LaneRays(RoadInfo road)
        {
            var path = new TravelPath(road.Points);
            for (float distance = 1; distance < path.Length - 1; distance += 3)
            {
                var (a, forward) = path.Sample(distance);
                var (b, next) = path.Sample(Math.Min(path.Length - .25f, distance + 3));
                for (var lane = 0; lane < road.Offsets.Length; lane++)
                {
                    var offset = road.NominalLaneOffset(lane);
                    foreach (var side in new[] { -.65f, .65f })
                        yield return (a + forward.Cross(Vector3.Up) * (offset + side) + Vector3.Up,
                            b + next.Cross(Vector3.Up) * (offset + side) + Vector3.Up);
                }
            }
        }
    }

    private void CheckRoads(RoadInfo[] roads, long[] ways)
    {
        foreach (var way in ways)
        {
            var samples = roads.Where(road => road.Way == way).SelectMany(Lanes).ToArray();
            var gap = samples.Select(p => Math.Abs(p.Y - RoadHeight(p))).DefaultIfEmpty(float.PositiveInfinity).Max();
            Check(gap < .35f, $"Подъезды и тоннели, путь {way}: расхождение направляющей с покрытием {gap:F2} м");
        }

        static IEnumerable<Vector3> Lanes(RoadInfo road)
        {
            var path = new TravelPath(road.Points);
            for (float distance = 3; distance < path.Length - 3; distance += 7)
            {
                var (point, direction) = path.Sample(distance);
                for (var lane = 0; lane < road.Offsets.Length; lane++)
                    yield return point + direction.Cross(Vector3.Up) * road.LaneOffset(path, distance, lane);
            }
        }
    }

    private void CheckTunnelDivider(string bridge, Vector3 center, long firstWay, long secondWay, bool clearSpan)
    {
        var roads = builder.RoadNetwork(center, 300, CancellationToken.None).Roads;
        var first = roads.FirstOrDefault(road => road.Way == firstWay);
        var second = roads.FirstOrDefault(road => road.Way == secondWay);
        if (first == null || second == null)
        {
            Check(false, $"{bridge}: оба направления есть в дорожных данных");
            return;
        }

        var along = first.TrafficPath;
        var opposite = second.TrafficPath;
        var stations = clearSpan
            ? new[] { .004f, .018f, .18f, .34f, .50f, .66f, .82f, .982f, .996f }
            : new[] { .18f, .34f, .50f, .66f, .82f };
        var sections = stations.Select(t =>
        {
            var a = along.Sample(along.Length * t).Point;
            var b = opposite.Sample(opposite.Length * (1 - t)).Point;
            return (A: a, B: b, Median: a.Lerp(b, .5f));
        }).ToArray();
        var meshes = sections.SelectMany(section => new[] { section.A, section.B, section.Median })
            .Select(GeometryAt).Distinct()
            .Select(block => block.Surfaces.GetValueOrDefault(MapSurface.Structures)).OfType<SurfaceData>()
            .SelectMany(mesh => (mesh.CollisionVertices ?? mesh.Vertices).Chunk(3)).ToArray();
        var eye = Vector3.Up * 1.4f;
        var blocked = sections.Count(section => Hit(section.A + eye, section.B + eye));
        if (!clearSpan)
        {
            Check(blocked == sections.Length, $"{bridge}: стена разделяет проезжие части в {blocked}/{sections.Length} сечениях");
            return;
        }

        var centerClear = !Hit(sections[0].Median + eye, sections[^1].Median + eye);
        // У скошенных порталов ось разделителя входит под перекрытие позже осей полос.
        var continuousRoof = sections.Skip(1).SkipLast(1).All(section => Hit(section.Median + Vector3.Up * 4.7f,
            section.Median + Vector3.Up * 6.7f));
        var approachesClear = ApproachClear(0, opposite.Length, -1) && ApproachClear(along.Length, 0, 1);
        var outerWalls = sections.All(section =>
        {
            var across = ((section.B - section.A) with { Y = 0 }).Normalized();
            return Hit(section.A + eye, section.A + eye - across * (first.Width / 2 + 2)) &&
                Hit(section.B + eye, section.B + eye + across * (second.Width / 2 + 2));
        });
        Check(blocked == 0 && centerClear && continuousRoof && outerWalls && approachesClear,
            $"{bridge}: препятствий между направлениями {blocked}/{sections.Length}, ось свободна {centerClear}, " +
            $"перекрытие над разделителем {continuousRoof}, внешние стены {outerWalls}, подходы свободны {approachesClear}");

        bool ApproachClear(float startA, float startB, int side)
        {
            var (pointA, directionA) = along.Sample(startA);
            var (pointB, directionB) = opposite.Sample(startB);
            return new[] { .25f, .75f, 1.25f }.All(distance =>
                !Hit(pointA + eye + directionA * (side * distance), pointB + eye - directionB * (side * distance)));
        }

        bool Hit(Vector3 from, Vector3 to) => meshes.Any(face =>
            Geometry3D.SegmentIntersectsTriangle(from, to, face[0], face[1], face[2]).VariantType != Variant.Type.Nil);
    }

    private void CheckNevskyApproach()
    {
        var center = city.ToLocal(59.9246550, 30.3902900);
        var roads = builder.RoadNetwork(center, 480, CancellationToken.None).Roads;
        var rising = roads.Single(road => road.Way == 1424478414);
        var descending = roads.Single(road => road.Way == 1424478418);
        var a = new TravelPath(rising.Points);
        var b = new TravelPath(descending.Points);
        foreach (var position in new[] { .54f, .72f, .90f })
        {
            var first = a.Sample(a.Length * position).Point;
            var second = b.Sample(b.Length * (1 - position)).Point;
            var middle = (first + second) / 2;
            var surface = RoadHeight(middle);
            Check(Math.Abs(surface - middle.Y) < .40f, $"Подъезд к мосту Александра Невского: середина {middle}, полотно {surface:F2}");
        }
    }

    private void CheckTramways()
    {
        CheckRails("Ново-Каменный мост", city.ToLocal(59.915265, 30.350627));
        CheckRails("Троицкий мост", city.ToLocal(59.948756, 30.327474));
        var entrance = city.ToLocal(59.94646, 30.32941);
        var blocks = new[] { entrance, entrance + Vector3.Back * 14, entrance + Vector3.Forward * 14 }
            .Select(GeometryAt).Distinct().ToArray();
        var heads = blocks.SelectMany(block => block.Surfaces.GetValueOrDefault(MapSurface.Rail)?.Vertices ?? [])
            .Where(p => Horizontal(p - entrance).LengthSquared() < 18 * 18).ToArray();
        var walls = blocks.SelectMany(block => block.Props).Where(prop => prop.Fence == "embankment" &&
            Horizontal(CityData.Point(prop.Point) - entrance).LengthSquared() < 24 * 24);
        var intersections = walls.Count(wall => heads.Any(p => WallCoversRail(wall, p)));
        Check(heads.Length > 0 && intersections == 0,
            $"Южный въезд на Троицкий мост: {heads.Length} вершин рельсов, парапетов поперёк пути {intersections}");

        void CheckRails(string label, Vector3 center)
        {
            var rail = GeometryAt(center).Surfaces.GetValueOrDefault(MapSurface.Rail);
            var nearby = rail?.Vertices.Where(point => Horizontal(point - center).LengthSquared() < 12 * 12).ToArray() ?? [];
            var supported = nearby.Count(point => Math.Abs(point.Y - RoadHeight(point) - .028f) < .24f);
            Check(nearby.Length >= 36 && supported == nearby.Length,
                $"{label}: {supported}/{nearby.Length} точек трамвайных рельсов на общем настиле");
        }

        static bool WallCoversRail(StreetProp wall, Vector3 point)
        {
            var delta = point - CityData.Point(wall.Point);
            var axis = new Vector3(Mathf.Sin(wall.Heading), 0, Mathf.Cos(wall.Heading));
            return Math.Abs(delta.Y) < .75f && Math.Abs(delta.Dot(axis)) < wall.Length / 2 &&
                Math.Abs(delta.Dot(axis.Cross(Vector3.Up))) < (wall.Width > 0 ? wall.Width : .60f) / 2 + .12f;
        }
    }

    private void CheckTunnelRims()
    {
        var ligovsky = city.ToLocal(59.915265, 30.350627);
        var guards = GeometryAt(ligovsky).Props.Count(prop => prop.Id.StartsWith("tunnel-cut/", StringComparison.Ordinal));
        Check(guards > 0, $"Лиговский у Обводного: {guards} секций ограждения по краям спусков");
        var liteyny = city.ToLocal(59.95017, 30.34940);
        var nearby = new[] { liteyny, liteyny + Vector3.Left * 140, liteyny + Vector3.Right * 140 }.Select(GeometryAt)
            .Distinct().SelectMany(block => block.Props)
            .Where(prop => prop.Id.StartsWith("tunnel-cut/", StringComparison.Ordinal) &&
                Horizontal(CityData.Point(prop.Point) - liteyny).LengthSquared() < 220 * 220).ToArray();
        Check(nearby.Length > 0 && nearby.All(prop => prop.Fence == "bridge" && prop.GraniteParapet &&
            prop.Height >= 1 && prop.Width >= .5f),
            $"Воскресенская набережная у Литейного моста: {nearby.Length} секций гранитного парапета у открытой выемки");
    }

    private void CheckLiteynyApproach()
    {
        var anchor = city.ToLocal(59.94991, 30.34905);
        var roads = builder.RoadNetwork(anchor, 200, CancellationToken.None).Roads;
        var tunnel = roads.Single(road => road.Way == 551694473);
        var approach = roads.Single(road => road.Way == 240691032 && road.To == tunnel.From);
        var entryPath = approach.TrafficPath;
        var tunnelPath = tunnel.TrafficPath;
        var sections = new[] { -15f, -10f, -6f, -3f, -1f, 1f, 3f };
        var onPavement = sections.Count(distance =>
        {
            var (point, heading) = distance < 0 ? entryPath.Sample(entryPath.Length + distance) : tunnelPath.Sample(distance);
            var right = heading.Cross(Vector3.Up) * 2.85f;
            return Math.Abs(point.Y - RoadHeight(point + right)) < .35f;
        });
        Check(approach.Next.Contains(tunnel.Id) && approach.Offsets.Length == 1 && approach.Width >= 6.7f && onPavement == sections.Length,
            $"Литейный мост: ширина подхода {approach.Width:F2} м · боковая часть полотна в {onPavement}/{sections.Length} сечениях у портала");
    }

    private void CheckQuay()
    {
        var center = city.ToLocal(59.941755, 30.397720);
        var roads = builder.RoadNetwork(center, 220, CancellationToken.None).Roads;
        var first = roads.First(road => road.Way == 23093979);
        var east = roads.Where(road => road.Way == 240315782).Select(road => new TravelPath(road.Points)).ToArray();
        var west = new TravelPath(first.Points);
        var supported = 0;
        var checkedSections = 0;
        for (var distance = 62f; distance < west.Length - 6; distance += 5)
        {
            var (point, _) = west.Sample(distance);
            var other = east.SelectMany(path => Enumerable.Range(0, 60).Select(i => path.Sample(path.Length * i / 59).Point))
                .MinBy(candidate => Horizontal(candidate - point).LengthSquared());
            if (Math.Abs(other.Y - point.Y) > .4f) continue;
            var middle = (point + other) / 2;
            checkedSections++;
            if (Math.Abs(RoadHeight(middle) - middle.Y) < .28f) supported++;
        }
        Check(checkedSections > 0 && supported == checkedSections,
            $"Синопская, общий участок: покрытие в {supported}/{checkedSections} центральных сечений");
        var fences = GeometryAt(center).Props.Where(prop => prop.Fence == "embankment" &&
            Horizontal(CityData.Point(prop.Point) - center).LengthSquared() < 85 * 85).ToArray();
        Check(fences.Any(prop => prop.Id.StartsWith("sinop-bank/", StringComparison.Ordinal)) &&
            !fences.Any(prop => prop.Id.StartsWith("bank/", StringComparison.Ordinal)),
            $"Синопская: {fences.Length} прибрежных секций, без второго парапета у проезжей части");
    }

    private void CheckLamps()
    {
        var center = city.ToLocal(59.919660, 30.397150);
        var props = new[] { center, center + Vector3.Left * 120, center + Vector3.Forward * 100 }
            .Select(GeometryAt).Distinct().SelectMany(block => block.Props).Where(prop => prop.Kind == "pole");
        var lamps = props.Select(prop => CityData.Point(prop.Point))
            .Where(point => Horizontal(point - center).LengthSquared() < 170 * 170).ToArray();
        var intrusions = lamps.Count(point =>
        {
            var probe = point + Vector3.Up * 2.8f;
            var height = RoadHeight(probe);
            return height >= point.Y - .08f && height < point.Y + CityDecoration.LampHeight - .08f;
        });
        Check(lamps.Length > 0 && intrusions == 0,
            $"Эстакада у Шлиссельбургского моста: {lamps.Length} фонарей, пересечений полотна {intrusions}");
    }

    public override void _PhysicsProcess(double delta)
    {
        if (stage == MovementStage.Sinop)
        {
            CheckSinopPassage();
            return;
        }
        if (stage != MovementStage.Traffic)
        {
            CheckGateDrive((float)delta);
            return;
        }
        stream.UpdateAround(trafficPoint, trafficPoint);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            Check(false, stream.ErrorMessage ?? "Подъезд к тоннелю у Лиговского не загрузился");
            GetTree().Quit(1);
            return;
        }
        if (!stream.IsReady(trafficPoint) || ++settled < 8) return;
        var clearMedian = ligovskyMedian.Count(ray =>
        {
            using var query = PhysicsRayQueryParameters3D.Create(ray.From, ray.To, 1);
            return GetWorld3D().DirectSpaceState.IntersectRay(query).Count == 0;
        });
        Check(clearMedian >= 15 && clearMedian < ligovskyMedian.Length,
            $"Лиговский под мостом: {clearMedian}/{ligovskyMedian.Length} проёмов между проезжими частями, отдельные опоры");
        var vehicle = NativeFleet.Instance.Create(1, true);
        AddChild(vehicle);
        var highGuide = trafficPoint + Vector3.Up * 1.15f;
        vehicle.Follow(highGuide, trafficHeading, 8, true, trafficPoint + Vector3.Up * 90, 0);
        var virtualPosition = vehicle.Position;
        Check(vehicle.Visible && vehicle.Freeze && virtualPosition.Y > trafficPoint.Y + vehicle.Spec.RideHeight + 1,
            "Трафик: виртуальная машина находится выше коллизионного покрытия на тестовой отметке");
        vehicle.Follow(highGuide, trafficHeading, 8, true, trafficPoint, (float)delta);
        Check(vehicle.Visible && !vehicle.Freeze && Math.Abs(vehicle.Position.Y - trafficPoint.Y - vehicle.Spec.RideHeight) < .2f,
            $"Трафик у портала: машина включается на покрытии, ошибка высоты {vehicle.Position.Y - trafficPoint.Y - vehicle.Spec.RideHeight:F2} м");
        vehicle.Park();
        vehicle.DeferVisuals = true;
        var displacedGuide = trafficPoint + Vector3.Up * 1.45f;
        var viewer = trafficPoint + trafficHeading * 73;
        vehicle.Follow(displacedGuide, trafficHeading, 8, true, viewer, (float)delta, collidable: false);
        vehicle.FlushVisuals(.05f);
        var previewError = Math.Abs(vehicle.Position.Y - trafficPoint.Y - vehicle.Spec.RideHeight);
        vehicle.Follow(displacedGuide, trafficHeading, 8, true, viewer, (float)delta);
        var approachError = Math.Abs(vehicle.Position.Y - trafficPoint.Y - vehicle.Spec.RideHeight);
        Check(vehicle.Visible && previewError < .25f && approachError < .25f,
            $"Трафик на спуске: ошибка высоты до и после включения коллизий {previewError:F2} / {approachError:F2} м");
        vehicle.QueueFree();
        stream.QueueFree();
        stage = MovementStage.LoadGates;
        CallDeferred(nameof(LoadGates));
    }

    private void LoadGates()
    {
        var access = FortressWallsArt.AccessPoints(city, (x, z) => cache.Terrain!.At(x, z, road: true) - cache.Datum);
        var path = new StationPath(access.Reverse(), 2.6f);
        gateDriver = new RivalDriver(path, 1, new RacerTraits(.9f, .4f, .85f), 5);
        settled = 0;
        deadline = Time.GetTicksMsec() + 55000;
        AddChild(stream = new CityStream(city) { Radius = 2 });
    }

    private void CheckGateDrive(float delta)
    {
        if (gateDriver == null || stage == MovementStage.SpawnCar) return;
        var (point, _) = gateDriver.Sample(gateDriver.Distance);
        var (ahead, _) = gateDriver.Sample(gateDriver.Distance + 80);
        stream.UpdateAround(car?.Position ?? point, ahead);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            var detail = "";
            if (car != null)
            {
                var axis = gateDriver.Sample(gateDriver.Distance).Forward;
                var space = GetWorld3D().DirectSpaceState;
                var origin = car.Position + Vector3.Up * .18f;
                using var ray = PhysicsRayQueryParameters3D.Create(origin, origin + axis * 10, 1);
                var hit = space.IntersectRay(ray);
                var surface = hit.Count == 0 ? "нет препятствия по оси" :
                    $"{((Node)hit["collider"]).GetParent().Name} в {hit["position"]}";
                detail = $", машина {car.Position}, скорость {car.LinearVelocity.Length():F2} м/с, {surface}";
            }
            Finish(false, stream.ErrorMessage ?? $"Петропавловская крепость: проезд прерван на отметке {gateDriver.Distance:F1} м{detail}");
            return;
        }
        if (stage == MovementStage.LoadGates)
        {
            if (!stream.IsReady(point) || !stream.IsReady(ahead) || ++settled < 8) return;
            stage = MovementStage.SpawnCar;
            CallDeferred(nameof(SpawnGateCar));
            return;
        }
        if (car == null) return;
        if (++settled <= 40) return;
        unsupported = car.Grounded ? 0 : unsupported + delta;
        if (settled > 41 && previous.DistanceTo(car.Position) > 3.5f || unsupported > .85f || car.Position.Y < point.Y - 1.4f)
        {
            Finish(false, $"Петропавловская крепость: потеря опоры или сброс на отметке {gateDriver.Distance:F1} м, " +
                $"машина {car.Position}, направляющая {point}");
            return;
        }
        if (gateDriver.Sample(gateDriver.Distance + 7).Point.DistanceTo(point) < .2f)
        {
            Check(true, $"Петропавловская крепость: {gateDriver.Distance - 5:F0} м через мост и двое ворот");
            car.QueueFree();
            stream.QueueFree();
            stage = MovementStage.Sinop;
            CallDeferred(nameof(LoadSinop));
            return;
        }
        previous = car.Position;
        gateDriver.Step(car, 0, stream.IsReady(ahead) ? 13 : 4, delta);
    }


    private void SpawnGateCar()
    {
        car = new PlayerCar { Name = "FortressTestCar", StreetMode = true, ComputerControls = default(DriverControls) };
        car.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
        AddChild(car);
        gateDriver!.Place(car, 0);
        previous = car.Position;
        settled = 0;
        stage = MovementStage.Drive;
    }

    private void LoadSinop()
    {
        settled = 0;
        deadline = Time.GetTicksMsec() + 45000;
        AddChild(stream = new CityStream(city) { Radius = 2 });
    }

    private void CheckSinopPassage()
    {
        stream.UpdateAround(sinopCenter, sinopCenter);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            Finish(false, stream.ErrorMessage ?? "Синопская: коллизии подпорной стены не загрузились");
            return;
        }
        if (sinopLanes.Any(ray => !stream.IsReady(ray.From) || !stream.IsReady(ray.To)) || ++settled < 8) return;
        var space = GetWorld3D().DirectSpaceState;
        var blocked = 0;
        foreach (var (from, to) in sinopLanes)
        {
            using var ray = PhysicsRayQueryParameters3D.Create(from, to, 1);
            if (space.IntersectRay(ray).Count > 0) blocked++;
        }
        Finish(sinopLanes.Length > 0 && blocked == 0,
            $"Синопская под мостом Александра Невского: {sinopLanes.Length} лучей по полосам, препятствий {blocked}");
    }

    private void Finish(bool pass, string message)
    {
        Check(pass, message);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetPhysicsProcess(false);
    }

    private StreamGeometry GeometryAt(Vector3 sample)
    {
        var size = city.Size;
        var cell = new Vector2I(Mathf.FloorToInt(sample.X / size), Mathf.FloorToInt(-sample.Z / size));
        if (!blocks.TryGetValue(cell, out var block))
            blocks.Add(cell, block = builder.Build(cell, CancellationToken.None));
        return block;
    }

    private float RoadHeight(Vector3 sample)
    {
        var block = GeometryAt(sample);
        var highestMatch = float.PositiveInfinity;
        foreach (var surface in new[] { MapSurface.Road, MapSurface.Junction })
        {
            if (!block.Surfaces.TryGetValue(surface, out var data)) continue;
            for (var i = 0; i + 2 < data.Vertices.Length; i += 3)
            {
                var a = data.Vertices[i];
                var b = data.Vertices[i + 1];
                var c = data.Vertices[i + 2];
                var ab = Horizontal(b - a);
                var ac = Horizontal(c - a);
                var ap = Horizontal(sample - a);
                var area = ab.Cross(ac);
                if (Math.Abs(area) < .000001f) continue;
                var u = ap.Cross(ac) / area;
                var v = ab.Cross(ap) / area;
                if (u < -.001f || v < -.001f || u + v > 1.001f) continue;
                var height = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
                if (Math.Abs(sample.Y - height) < Math.Abs(sample.Y - highestMatch)) highestMatch = height;
            }
        }
        return highestMatch;
    }

    private static Vector2 Horizontal(Vector3 p) => new(p.X, p.Z);

    public override void _ExitTree() => cache?.Dispose();

    private void Check(bool success, string message)
    {
        GD.Print($"{(success ? "PASS" : "FAIL")} {message}");
        if (!success) failures++;
    }
}
