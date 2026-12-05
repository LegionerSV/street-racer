using System;
using System.Linq;
using System.Threading;
using Godot;

public partial class RoadStructuresCheck : Node3D
{
    private int failures;
    private MapTileCache cache = null!;
    private CityStream stream = null!;
    private TravelPath portalPath = null!;
    private Vector3 portalPoint;
    private float portalStation, approachHalfWidth;
    private int settled;
    private ulong deadline;

    public override void _Ready()
    {
        var city = CityData.Read();
        var path = OS.GetCmdlineUserArgs().Single(arg => arg.StartsWith("--map-cache=", StringComparison.Ordinal))[12..];
        city.TileCache = cache = new MapTileCache(path, city.Center);
        var builder = new StreetMapBuilder(cache, city);

        CheckRampFenceClipping();
        CheckRampContinuation("Большой Обуховский мост, стык с КАД", 59.8536055, 30.4877705, 890618277, 1244744475, 31396432, 1400);
        CheckRampContinuation("ЗСД, ответвление от эстакады к Канонерскому острову", 59.93163, 30.2114785, 1838328929, 688149995, 172999969);
        CheckRampContinuation("Володарский, съезд на Октябрьскую набережную", 59.87849, 30.45613, 1677903999, 23236533, 1047372247);
        CheckRampContinuation("Мост Александра Невского, съезд на Синопскую", 59.9241414, 30.3910316, 244409, 495749960, 172546979);
        CheckCrossing("Тульская и Синопская", 59.9428388, 30.397636, 172505394, 23093985, 5.2f);
        CheckCrossing("Малоохтинский мост и съезд", 59.9470112, 30.406468, 24300179, 695014485, 4.05f);
        CheckCrossing("Херсонская и Синопская", 59.926549, 30.3894352, 4457760, 495749961, 5.2f);
        CheckCrossing("Мост Александра Невского и Малоохтинский проспект", 59.9265833, 30.4003197,
            143868613, 330184547, 4.85f);
        CheckSharedStreet("Дворцовый мост", 59.94112, 30.30816, 362796524, 362796525);
        CheckSharedStreet("Дворцовая набережная", 59.94147, 30.31345, 237296235, 1110136096);
        CheckSharedStreet("Набережная перед мостом", 59.9404, 30.31062, 325785112, 1110136097);
        CheckSharedStreet("Южный подход к Дворцовому мосту", 59.940166, 30.30955, 362796527, 362796528);
        CheckQuay();
        CheckParkFence("Летний сад", 59.9418935, 30.337025, 197658145, 59.9461369, 30.3369868);
        CheckParkFence("Московский парк Победы", 59.866532, 30.322110, 437865705, 59.8676354, 30.3199608);
        CheckRaisedBridgeParapet();
        CheckTunnelPortal(59.9027121, 30.2304656, 6299756, 23037042, 31386294);
        CheckRail(59.91382, 30.33460, 23209563, "Боровая, мост через Обводный", MapSurface.BridgeStone);
        CheckRail(59.914010, 30.3674, 32748862, "Американские мосты", MapSurface.BridgeStone);
        CheckRail(59.904647, 30.33902, 0, "Подход у Боровой", MapSurface.RailEmbankment);
        CheckPassage();

        AddChild(stream = new CityStream(city) { Radius = 1 });
        deadline = Time.GetTicksMsec() + 30000;

        void CheckRampFenceClipping()
        {
            var roadside = new StreamRoadside();
            var ramp = new StreamRoadside.Road(new Vector3(0, 3, 0), new Vector3(20, 3, 0), 5.5f,
                2, true, false, false, false, LeftA: new Vector3(0, 0, -3), LeftB: new Vector3(0, 0, -8));
            roadside.Add(ramp);
            var openCut = new StreamRoadside();
            openCut.Add(ramp with { Bridge = false, Tunnel = true, OpenCut = true });
            var a = new Vector3(0, 3, -6);
            var b = new Vector3(20, 3, -6);

            var sameLevel = roadside.FreeSpans(a, b, 1, bridge: true).ToArray();
            var below = roadside.FreeSpans(a + Vector3.Down * 3, b + Vector3.Down * 3, 1, bridge: true).ToArray();
            var open = openCut.FreeSpans(a, b, 1).ToArray();

            Check(sameLevel.Length == 1 && sameLevel[0].A.IsEqualApprox(a) && sameLevel[0].B.X is > 10 and < 12,
                "Ограждение заканчивается перед расширением съезда");
            Check(below.Length == 1 && below[0].B.IsEqualApprox(b + Vector3.Down * 3),
                "Ограждение на нижнем уровне сохраняется под съездом");
            Check(open.Length == 1 && sameLevel.Length == 1 && open[0].B.IsEqualApprox(sameLevel[0].B),
                "Открытый спуск освобождается от ограждений по всей ширине");
        }

        void CheckRampContinuation(string label, double lat, double lon, long node, long fromWay, long toWay, float radius = 480)
        {
            var point = city.ToLocal(lat, lon);
            var (network, _) = builder.RoadNetwork(point, radius, CancellationToken.None);
            CheckStitch(network, "маршрут");
            CheckStitch(builder.Build(Cell(point), CancellationToken.None).Roads, "в сцене");

            void CheckStitch(RoadInfo[] roads, string source)
            {
                var from = roads.FirstOrDefault(road => road.Way == fromWay && road.To == node);
                var to = roads.FirstOrDefault(road => road.Way == toWay && road.From == node);
                if (from == null || to == null)
                {
                    Check(false, $"{label}, {source}: обе дороги должны быть в графе");
                    return;
                }
                var step = Math.Abs(from.Points[^1][1] - to.Points[0][1]);
                Check(step < .02f && from.Next.Contains(to.Id), $"{label}, {source}: ступенька {step:F2} м и доступность съезда");
            }
        }

        void CheckCrossing(string label, double lat, double lon, long upperWay, long lowerWay, float clearance)
        {
            var point = city.ToLocal(lat, lon);
            var (network, _) = builder.RoadNetwork(point, 850, CancellationToken.None);
            var streamed = builder.Build(Cell(point), CancellationToken.None).Roads;
            var upper = Height(network, point, upperWay);
            var lower = Height(network, point, lowerWay);
            var gap = upper - lower;
            Check(gap >= clearance - .06f, $"{label}: между покрытиями {gap:F2} м, требуется {clearance:F2} м");
            Check(Math.Abs(upper - Height(streamed, point, upperWay)) < .07f &&
                Math.Abs(lower - Height(streamed, point, lowerWay)) < .07f,
                $"{label}: потоковые дороги совпадают с маршрутной сетью");
            var upperIds = streamed.Where(road => road.Way == upperWay).Select(road => road.Id).ToHashSet();
            Check(upperIds.Count > 0 && streamed.Where(road => road.Way == lowerWay).All(road =>
                road.Next.All(id => !upperIds.Contains(id))),
                $"{label}: между уровнями нет ложного поворота");
        }

        void CheckTunnelPortal(double lat, double lon, long portal, long tunnelWay, long approachWay)
        {
            var point = city.ToLocal(lat, lon);
            var (network, _) = builder.RoadNetwork(point, 850, CancellationToken.None);
            var approach = network.First(road => road.Way == approachWay && road.To == portal);
            var exit = network.First(road => road.Way == tunnelWay && road.From == portal);
            var entrance = CityData.Point(exit.Points[0]);
            var endOfApproach = CityData.Point(approach.Points[^1]);
            var ground = cache.Terrain!.At(point.X, point.Z, true) - cache.Datum;
            Check(ground - entrance.Y >= 5.7f && entrance.DistanceTo(endOfApproach) < .02f && approach.Next.Contains(exit.Id),
                $"Канонерский тоннель: глубина портала {ground - entrance.Y:F2} м, стык {entrance.DistanceTo(endOfApproach):F2} м");
            portalPath = new TravelPath(approach.Points.Concat(exit.Points.Skip(1)).ToArray());
            portalPoint = entrance;
            portalStation = portalPath.DistanceAt(approach.Points.Length - 1);
            approachHalfWidth = approach.Width / 2;
        }

        void CheckSharedStreet(string label, double lat, double lon, long firstWay, long secondWay)
        {
            var target = city.ToLocal(lat, lon);
            var (network, _) = builder.RoadNetwork(target, 500, CancellationToken.None);
            var first = Closest(network, target, firstWay);
            var second = Closest(network, target, secondWay);
            var middle = (first + second) / 2;
            var across = Horizontal(second - first);
            var link = new Vector3(-across.Y, 0, across.X).Normalized();
            var samples = Enumerable.Range(-4, 9).Select(i => middle + link * (i * 3f)).ToArray();
            var cells = samples.Concat([middle + link * 48, middle - link * 48]).Select(Cell).Distinct().ToArray();
            var blocks = cells.ToDictionary(key => key, key => builder.Build(key, CancellationToken.None, withPalaceLook: true));
            var pavement = samples.Count(point => Covers(blocks[Cell(point)], MapSurface.Road, point) ||
                Covers(blocks[Cell(point)], MapSurface.Junction, point));
            var sidewalks = samples.Count(point => Covers(blocks[Cell(point)], MapSurface.Sidewalk, point) ||
                Covers(blocks[Cell(point)], MapSurface.Curb, point) || Covers(blocks[Cell(point)], MapSurface.PalaceSlabs, point));
            var innerProps = blocks.Values.SelectMany(block => block.Props)
                .Where(prop => prop.Kind == "pole" || prop.Fence is "bridge" or "embankment")
                .Where(prop =>
                {
                    var p = CityData.Point(prop.Point);
                    var u = Horizontal(p - first).Dot(across) / across.LengthSquared();
                    return u is > .16f and < .84f && Math.Abs((p - middle).Dot(link)) < 32 && Math.Abs(p.Y - middle.Y) < 1;
                }).ToArray();
            Check(pavement == samples.Length && sidewalks == 0 && innerProps.Length == 0,
                $"{label}: асфальт в {pavement}/{samples.Length} точках, тротуар в {sidewalks}, фонарей и ограждений между полосами {innerProps.Length}");

            if (label == "Дворцовый мост")
            {
                var axis = new Vector3(across.X, 0, across.Y).Normalized();
                var strips = samples.Count(point => Covers(blocks[Cell(point + axis * .15f)], MapSurface.Markings, point + axis * .15f) &&
                    Covers(blocks[Cell(point - axis * .15f)], MapSurface.Markings, point - axis * .15f));
                Check(strips >= 7, $"Дворцовый мост: две непрерывные линии в {strips}/{samples.Length} сечениях");
            }

            static bool Covers(StreamGeometry block, MapSurface surface, Vector3 point) =>
                block.Surfaces.TryGetValue(surface, out var data) && data.Vertices.Chunk(3).Any(face =>
                    Geometry2D.IsPointInPolygon(Horizontal(point), face.Select(Horizontal).ToArray()));
        }

        void CheckRail(double lat, double lon, long way, string label, MapSurface surface)
        {
            var point = city.ToLocal(lat, lon);
            var block = builder.Build(Cell(point), CancellationToken.None);
            var rail = block.Rails.Where(track => way == 0 || track.Id == way)
                .SelectMany(track => track.Points).Select(CityData.Point)
                .MinBy(p => Horizontal(p - point).LengthSquared());
            var hasSupport = block.Surfaces.TryGetValue(surface, out var support) &&
                support.Vertices.Any(p => Horizontal(p - rail).LengthSquared() < 30 * 30 && p.Y < rail.Y - 1.2f);
            Check(Horizontal(rail - point).LengthSquared() < 18 * 18 && hasSupport,
                $"{label}: под рельсами есть опорная геометрия");
        }

        void CheckQuay()
        {
            var point = city.ToLocal(59.9411, 30.3108);
            var block = builder.Build(Cell(point), CancellationToken.None, withPalaceLook: true);
            var parapets = block.Props.Where(prop => prop.Fence == "embankment" &&
                Horizontal(CityData.Point(prop.Point) - point).LengthSquared() < 90 * 90).ToArray();
            var granite = block.Surfaces.TryGetValue(MapSurface.PalaceQuay, out var quay) ? quay.Vertices : [];
            var atBank = parapets.Count(prop => granite.Any(p =>
                Horizontal(p - CityData.Point(prop.Point)).LengthSquared() < 3 * 3));
            Check(atBank >= 4 && atBank == parapets.Length,
                $"Зимний дворец: {atBank}/{parapets.Length} секций парапета стоят на гранитной кромке");

            var seam = city.ToLocal(59.940653, 30.3094805);
            var seamBlock = builder.Build(Cell(seam), CancellationToken.None, withPalaceLook: true);
            var wallInRiver = seamBlock.Surfaces.Where(pair => pair.Key is MapSurface.PalaceQuay or MapSurface.Quay)
                .SelectMany(pair => pair.Value.Vertices.Chunk(3)).Any(face =>
                    Enumerable.Range(0, 3).Any(i => Geometry2D.GetClosestPointToSegment(Horizontal(seam),
                        Horizontal(face[i]), Horizontal(face[(i + 1) % 3])).DistanceSquaredTo(Horizontal(seam)) < .35f * .35f));
            var railingInRiver = seamBlock.Props.Any(prop => prop.Fence == "embankment" &&
                Horizontal(CityData.Point(prop.Point) - seam).LengthSquared() < 3 * 3);
            Check(!wallInRiver && !railingInRiver,
                $"Нева у Дворцового моста: стенка на границе водных полигонов {wallInRiver}, парапет {railingInRiver}");
        }

        void CheckParkFence(string label, double lat, double lon, long fenceWay, double gateLat, double gateLon)
        {
            var position = city.ToLocal(lat, lon);
            var block = builder.Build(Cell(position), CancellationToken.None);
            var exact = block.Props.Where(prop => prop.Fence == "park" &&
                prop.Id.StartsWith($"osm-fence/{fenceWay}/", StringComparison.Ordinal))
                .Select(prop => FenceDistance(prop, position)).DefaultIfEmpty(float.PositiveInfinity).Min();
            var gate = city.ToLocal(gateLat, gateLon);
            var blocked = new[] { -3, 3 }.SelectMany(x => new[] { -3, 3 }.Select(z => Cell(gate + new Vector3(x, 0, z))))
                .Distinct().SelectMany(cell => builder.Build(cell, CancellationToken.None).Props)
                .Count(prop => prop.Fence == "park" && FenceDistance(prop, gate) < 1.15f);
            Check(exact < .25f && blocked == 0,
                $"{label}: отклонение ограды от линии OSM {exact:F2} м, секций в проёме ворот {blocked}");

            static float FenceDistance(StreetProp prop, Vector3 target)
            {
                var axis = new Vector2(Mathf.Sin(prop.Heading), Mathf.Cos(prop.Heading));
                var offset = Horizontal(target - CityData.Point(prop.Point));
                return (offset - axis * Mathf.Clamp(offset.Dot(axis), -prop.Length / 2, prop.Length / 2)).Length();
            }
        }

        void CheckRaisedBridgeParapet()
        {
            var crossing = new StreamRoadside();
            crossing.Add(new StreamRoadside.Road(new(-8, 8, 0), new(8, 8, 0), 2, 1, true, false, false, false));
            var a = new Vector3(0, 0, -8);
            var b = new Vector3(0, 0, 8);
            Check(crossing.FreeSpans(a, b, embankment: true).Count() == 2 && crossing.FreeSpans(a, b).Count() == 1,
                "Парапет прерывается у мостового пролёта, обычная ограда сохраняется на отдельном уровне");
        }

        void CheckPassage()
        {
            var point = city.ToLocal(59.94429585, 30.3953973);
            var block = builder.Build(Cell(point), CancellationToken.None);
            var hasLining = block.Surfaces.TryGetValue(MapSurface.BuildingPassage, out var lining) &&
                lining.Vertices.Chunk(3).Zip(lining.Normals.Chunk(3)).Where(face =>
                    Horizontal(face.First[0] - point).LengthSquared() < 12 * 12)
                    .Any(face => face.Second[0].Y < -.8f);
            var hasPaving = block.Surfaces.TryGetValue(MapSurface.Paved, out var paving) &&
                paving.Vertices.Chunk(3).Any(face => Geometry2D.IsPointInPolygon(Horizontal(point),
                    face.Select(Horizontal).ToArray()));
            Check(hasLining && hasPaving && !block.Roads.Any(road => road.Way == 654797761),
                "Проезд у Тульской: есть потолок и покрытие, частный проезд исключён из маршрутизации");
        }

        Vector2I Cell(Vector3 point) =>
            new(Mathf.FloorToInt(point.X / city.Size), Mathf.FloorToInt(-point.Z / city.Size));
    }

    public override void _PhysicsProcess(double delta)
    {
        stream.UpdateAround(portalPoint, portalPoint);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            Check(false, stream.ErrorMessage ?? "Коллизии у Канонерского тоннеля не загрузились");
            GetTree().Quit(1);
            return;
        }
        if (!stream.IsReady(portalPoint) || stream.SolidCount < 9 || ++settled < 12) return;

        var space = GetWorld3D().DirectSpaceState;
        var blocked = 0;
        var grounded = 0;
        var count = 0;
        for (float distance = 1; distance + 2 < portalPath.Length; distance += 2)
        {
            var a = portalPath.Sample(distance).Point;
            var b = portalPath.Sample(distance + 2).Point;
            using var down = PhysicsRayQueryParameters3D.Create(a + Vector3.Up, a + Vector3.Down, 1);
            var hit = space.IntersectRay(down);
            if (hit.Count > 0 && ((Node)hit["collider"]).GetParent().Name == "road") grounded++;
            using var forward = PhysicsRayQueryParameters3D.Create(a + Vector3.Up * 1.8f, b + Vector3.Up * 1.8f, 1);
            if (space.IntersectRay(forward).Count > 0) blocked++;
            count++;
        }
        Check(grounded == count && blocked == 0,
            $"Канонерский тоннель: опора на {grounded}/{count} срезах подхода и входа, препятствий в проезде {blocked}");
        CheckPortalSurfaces(space);
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private void CheckPortalSurfaces(PhysicsDirectSpaceState3D space)
    {
        var worstGap = 0f;
        foreach (var side in new[] { -1, 1 })
        foreach (var distance in new[] { 4f, 9f, 15f, 20f })
        {
            var sample = portalPath.Sample(portalStation - distance);
            var lateral = sample.Forward.Cross(Vector3.Up).Normalized();
            var outside = sample.Point + lateral * (side * (approachHalfWidth + .8f));
            var expected = cache.Terrain!.At(outside.X, outside.Z) - cache.Datum;
            var ground = Ray(outside with { Y = expected + 1 }, outside with { Y = expected - 8 });
            worstGap = Math.Max(worstGap, expected - ground.Height);
        }
        Check(worstGap < .75f, $"Канонерский тоннель: грунт у обеих стен, наибольшая просадка {worstGap:F2} м");

        var direction = portalPath.Sample(portalStation + 3).Forward with { Y = 0 };
        direction = direction.Normalized();
        var crown = portalPoint + Vector3.Up * (StreetMapBuilder.TunnelClearance + .4f);
        var front = Ray(crown - direction * 2, crown + direction * 2);
        Check(front.Surface == "structures", $"Канонерский тоннель: над въездом есть оголовок, попадание в {front.Surface}");

        var inside = portalPath.Sample(portalStation + 4).Point;
        var ceiling = Ray(inside + Vector3.Up, inside + Vector3.Up * 7);
        Check(ceiling.Surface == "structures" && Math.Abs(ceiling.Height - inside.Y - StreetMapBuilder.TunnelClearance) < .15f,
            $"Канонерский тоннель: перекрытие закрытой части на высоте {ceiling.Height - inside.Y:F2} м");

        var approach = portalPath.Sample(portalStation - 9).Point;
        Check(Ray(approach + Vector3.Up * 12, approach - Vector3.Up).Surface == "road",
            "Канонерский тоннель: над открытым спуском нет перекрытия");

        (string Surface, float Height) Ray(Vector3 from, Vector3 to)
        {
            using var query = PhysicsRayQueryParameters3D.Create(from, to, 1);
            var hit = space.IntersectRay(query);
            return hit.Count == 0 ? ("нет поверхности", float.NegativeInfinity) :
                (((Node)hit["collider"]).GetParent().Name, ((Vector3)hit["position"]).Y);
        }
    }

    public override void _ExitTree() => cache?.Dispose();

    private static float Height(RoadInfo[] roads, Vector3 target, long way)
    {
        var point = Closest(roads, target, way);
        return Horizontal(point - target).LengthSquared() < 4 ? point.Y : float.NaN;
    }

    private static Vector3 Closest(RoadInfo[] roads, Vector3 target, long way)
    {
        var nearest = float.PositiveInfinity;
        var point = Vector3.Inf;
        foreach (var road in roads.Where(road => road.Way == way))
        for (var i = 1; i < road.Points.Length; i++)
        {
            var a = CityData.Point(road.Points[i - 1]);
            var b = CityData.Point(road.Points[i]);
            var offset = Horizontal(target - a);
            var line = Horizontal(b - a);
            if (line.LengthSquared() < .001f) continue;
            var t = Mathf.Clamp(offset.Dot(line) / line.LengthSquared(), 0, 1);
            var distance = (offset - line * t).LengthSquared();
            if (distance >= nearest) continue;
            nearest = distance;
            point = a.Lerp(b, t);
        }
        return point;
    }

    private void Check(bool success, string message)
    {
        if (!success) failures++;
        GD.Print($"{(success ? "PASS" : "FAIL")} {message}");
    }

    private static Vector2 Horizontal(Vector3 value) => new(value.X, value.Z);
}
