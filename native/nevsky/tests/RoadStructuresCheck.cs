using System;
using System.Collections.Generic;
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
        if (OS.GetCmdlineUserArgs().Contains("--neva-grade-only"))
        {
            SetPhysicsProcess(false);
            CheckNevaGrades();
            GetTree().Quit(failures == 0 ? 0 : 1);
            return;
        }

        CheckRampFenceClipping();
        CheckUnderBridgeGround();
        CheckRampContinuation("Большой Обуховский мост, стык с КАД", 59.8536055, 30.4877705, 890618277, 1244744475, 31396432, 1400);
        CheckRampContinuation("ЗСД, ответвление от эстакады к Канонерскому острову", 59.93163, 30.2114785, 1838328929, 688149995, 172999969);
        CheckRampContinuation("Володарский, съезд на Октябрьскую набережную", 59.87849, 30.45613, 1677903999, 23236533, 1047372247);
        CheckRampContinuation("Мост Александра Невского, съезд на Синопскую", 59.9241414, 30.3910316, 244409, 495749960, 172546979);
        CheckCrossing("Тульская и Синопская", 59.9428388, 30.397636, 172505394, 23093985, 5.2f);
        CheckCrossing("Малоохтинский мост и съезд", 59.9470112, 30.406468, 24300179, 695014485, 4.05f);
        CheckCrossing("Херсонская и Синопская", 59.926549, 30.3894352, 4457760, 495749961, 5.2f);
        CheckCrossing("Мост Александра Невского и Малоохтинский проспект", 59.9265833, 30.4003197,
            143868613, 330184547, 4.85f);
        if (OS.GetCmdlineUserArgs().Contains("--neva-bridge-check"))
        {
            CheckNevskyBridge();
            CheckLiteynyBridge();
            CheckVolodarskyBridge();
            CheckPalaceBridge();
            CheckBlagoveshchenskyBridge();
            CheckTrinityBridge();
            CheckBolsheokhtinskyBridge();
            CheckObukhovskyBridge();
            CheckSharedStreet("Мост Александра Невского", 59.925753, 30.395821, 143868613, 143874150);
            CheckSharedStreet("Литейный мост", 59.951794, 30.349469, 305097475, 325785114);
            CheckSharedStreet("Литейный мост, южные пролёты", 59.951047, 30.349343, 305097475, 775822956);
            CheckSharedStreet("Литейный мост, северные пролёты", 59.952915, 30.349773, 775822957, 325785114);
            CheckSharedStreet("Володарский мост", 59.877677, 30.453003, 23084534, 361733103);
            CheckSharedStreet("Благовещенский мост", 59.934780, 30.289604, 117802271, 117802278);
            CheckSharedStreet("Троицкий мост", 59.948756, 30.327474, 142545019, 142545020);
            CheckSharedStreet("Троицкий мост, южный пролёт", 59.947110, 30.328860, 142545019, 142545020);
            CheckSharedStreet("Троицкий мост, северная аркада", 59.950460, 30.325985, 142545019, 142545020);
            CheckSharedStreet("Большеохтинский мост", 59.942659, 30.401209, 396198511, 396198518);
            CheckSharedStreet("Большой Обуховский мост", 59.854167, 30.493611, 31396432, 177042611, sharedDeck: false);
        }
        if (OS.GetCmdlineUserArgs().Contains("--neva-grade-check")) CheckNevaGrades();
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

        void CheckNevskyBridge()
        {
            var start = city.ToLocal(59.9247104, 30.3907101);
            var end = city.ToLocal(59.9267936, 30.4009325);
            var along = (end - start).Normalized();
            var across = along.Cross(Vector3.Up);
            var blocks = new Dictionary<Vector2I, StreamGeometry>();
            var visiblePiers = 0;
            foreach (var station in new[] { .0805f, .2583f, .4580f, .5420f, .7417f, .9195f })
            {
                var axis = start.Lerp(end, station);
                var geometry = At(axis);
                var deck = Closest(geometry.Roads, axis, 143868613);
                if (!deck.IsFinite()) continue;
                var pier = geometry.Surfaces.GetValueOrDefault(MapSurface.BridgeStone);
                if (pier?.Colors is { } colors && pier.Vertices.Where((p, index) => colors[index] == new Color("#817e73") &&
                    Math.Abs((p - axis).Dot(along)) < 7 && Math.Abs((p - axis).Dot(across)) < 19 &&
                    p.Y < deck.Y - 1.5f).Any())
                    visiblePiers++;
            }
            Check(visiblePiers == 6, $"Мост Александра Невского: {visiblePiers}/6 опор по пикетам проектной схемы");

            var middle = start.Lerp(end, .5f);
            var sample = At(middle);
            var roadway = Closest(sample.Roads, middle, 143868613);
            var leaves = sample.Surfaces.GetValueOrDefault(MapSurface.BridgeIron)?.Vertices
                .Where(p => Horizontal(p - middle).LengthSquared() < 22 * 22).ToArray() ?? [];
            Check(roadway.IsFinite() && leaves.Length > 50 && leaves.Max(p => p.Y) < roadway.Y + .15f,
                "Мост Александра Невского: стальные балки сведённого пролёта проходят под полотном");

            var crossing = city.ToLocal(59.9265833, 30.4003197);
            var crossingBlock = At(crossing);
            var lowerRoad = Closest(crossingBlock.Roads, crossing, 330184547);
            var upperRoad = Closest(crossingBlock.Roads, crossing, 143868613);
            var ceiling = upperRoad.Y - .55f;
            foreach (var surface in new[] { MapSurface.BridgeStone, MapSurface.BridgeIron, MapSurface.Structures })
            {
                var vertices = crossingBlock.Surfaces.GetValueOrDefault(surface)?.Vertices ?? [];
                for (var i = 0; i + 2 < vertices.Length; i += 3)
                {
                    var a = vertices[i];
                    var b = vertices[i + 1];
                    var c = vertices[i + 2];
                    var ab = Horizontal(b - a);
                    var ac = Horizontal(c - a);
                    var offset = Horizontal(crossing - a);
                    var determinant = ab.Cross(ac);
                    if (Math.Abs(determinant) < .001f) continue;
                    var u = offset.Cross(ac) / determinant;
                    var v = ab.Cross(offset) / determinant;
                    if (u < -.001f || v < -.001f || u + v > 1.001f) continue;
                    var y = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
                    if (y > lowerRoad.Y + .15f) ceiling = Math.Min(ceiling, y);
                }
            }
            Check(lowerRoad.IsFinite() && upperRoad.IsFinite() && ceiling - lowerRoad.Y >= 4.85f,
                $"Мост Александра Невского: фактический просвет над Малоохтинским проспектом {ceiling - lowerRoad.Y:F2} м");

            StreamGeometry At(Vector3 point)
            {
                var key = Cell(point);
                if (!blocks.TryGetValue(key, out var geometry))
                    blocks.Add(key, geometry = builder.Build(key, CancellationToken.None));
                return geometry;
            }
        }

        void CheckLiteynyBridge()
        {
            var from = city.ToLocal(59.9501245, 30.3490690);
            var to = city.ToLocal(59.9534643, 30.3498691);
            var along = (to - from).Normalized();
            var across = along.Cross(Vector3.Up);
            var blocks = new Dictionary<Vector2I, StreamGeometry>();
            var piers = 0;
            foreach (var station in new[] { .1405f, .2888f, .4694f, .6708f, .8511f })
            {
                var axis = from.Lerp(to, station);
                var key = Cell(axis);
                if (!blocks.TryGetValue(key, out var geometry))
                    blocks.Add(key, geometry = builder.Build(key, CancellationToken.None));
                var pier = geometry.Surfaces.GetValueOrDefault(MapSurface.BridgeStone);
                if (pier?.Colors is { } colors && pier.Vertices.Where((p, index) => colors[index] == new Color("#817f73") &&
                    Math.Abs((p - axis).Dot(along)) < 8 && Math.Abs((p - axis).Dot(across)) < 23).Any()) piers++;
            }
            Check(piers == 5, $"Литейный мост: {piers}/5 опор в заданных пролётах");
            var railings = blocks.Values.SelectMany(geometry => geometry.Props)
                .Count(prop => prop.Fence == "bridge" && prop.CustomVisual);
            Check(railings > 40, $"Литейный мост: {railings} секций авторской решётки с сохранённым ограждением");
        }

        void CheckVolodarskyBridge()
        {
            var from = city.ToLocal(59.8769078, 30.4498655);
            var to = city.ToLocal(59.8784468, 30.4561402);
            var along = (to - from).Normalized();
            var across = along.Cross(Vector3.Up);
            var blocks = new Dictionary<Vector2I, StreamGeometry>();
            var missing = new List<float>();
            foreach (var station in new[] { .20f, .427f, .571f, .888f })
            {
                var axis = from.Lerp(to, station);
                if (!GeometryNear(axis).Any(stone => stone.Colors is { } colors && stone.Vertices.Where((p, index) =>
                    colors[index] == new Color("#817f73") && Math.Abs((p - axis).Dot(along)) < 8 &&
                    Math.Abs((p - axis).Dot(across)) < 26).Any())) missing.Add(station);
            }
            Check(missing.Count == 0, $"Володарский мост: {4 - missing.Count}/4 опор под современными балками" +
                (missing.Count == 0 ? "" : $" · пикеты {string.Join(", ", missing)}"));
            var obelisks = new List<Vector3>();
            foreach (var point in new[] { from, to })
            foreach (var stone in GeometryNear(point))
            {
                if (stone.Colors is not { } colors) continue;
                foreach (var candidate in stone.Vertices.Where((p, index) => colors[index] == new Color("#9f998a") &&
                    Horizontal(p - point).LengthSquared() < 36 * 36))
                    if (obelisks.All(other => Horizontal(candidate - other).LengthSquared() > 5 * 5)) obelisks.Add(candidate);
            }
            Check(obelisks.Count == 4, $"Володарский мост: {obelisks.Count}/4 обелисков у въездов");

            IEnumerable<SurfaceData> GeometryNear(Vector3 axis)
            {
                var cells = new[] { axis, axis + Vector3.Right * 24 + Vector3.Back * 24, axis + Vector3.Right * 24 -
                    Vector3.Back * 24, axis - Vector3.Right * 24 + Vector3.Back * 24, axis - Vector3.Right * 24 - Vector3.Back * 24 }
                    .Select(Cell).Distinct();
                foreach (var cell in cells)
                {
                    if (!blocks.TryGetValue(cell, out var geometry))
                        blocks.Add(cell, geometry = builder.Build(cell, CancellationToken.None));
                    if (geometry.Surfaces.GetValueOrDefault(MapSurface.BridgeStone) is { } stone) yield return stone;
                }
            }
        }

        void CheckPalaceBridge()
        {
            var start = city.ToLocal(59.9402750, 30.3094407);
            var end = city.ToLocal(59.9421089, 30.3067344);
            var along = (end - start).Normalized();
            var across = along.Cross(Vector3.Up);
            var piers = 0;
            foreach (var station in new[] { .1694f, .3759f, .6241f, .8306f })
            {
                var axis = start.Lerp(end, station);
                var block = builder.Build(Cell(axis), CancellationToken.None);
                var stone = block.Surfaces.GetValueOrDefault(MapSurface.BridgeStone);
                if (stone?.Colors is { } colors && stone.Vertices.Where((p, index) => colors[index] == new Color("#817f73") &&
                    Math.Abs((p - axis).Dot(along)) < 8 && Math.Abs((p - axis).Dot(across)) < 22).Any())
                    piers++;
            }
            Check(piers == 4, $"Дворцовый мост: {piers}/4 гранитных опор пятипролётной схемы");

            var middle = start.Lerp(end, .5f);
            var deck = builder.Build(Cell(middle), CancellationToken.None);
            var crossing = Closest(deck.Roads, middle, 362796524);
            var steel = deck.Surfaces.GetValueOrDefault(MapSurface.BridgeIron);
            var metal = steel?.Colors is { } paints ? steel.Vertices.Where((p, index) => paints[index] == new Color("#485960") &&
                Math.Abs((p - middle).Dot(across)) < 22).ToArray() : [];
            Check(metal.Any(p => (p - middle).Dot(along) is > 1 and < 28) &&
                metal.Any(p => (p - middle).Dot(along) is < -1 and > -28) &&
                crossing.IsFinite() && metal.Max(p => p.Y) < crossing.Y + .25f,
                "Дворцовый мост: два сведённых крыла и фермы ниже проезжей части");
        }

        void CheckBlagoveshchenskyBridge()
        {
            var start = city.ToLocal(59.9334346, 30.2908935);
            var end = city.ToLocal(59.9361252, 30.2883154);
            var along = (end - start).Normalized();
            var across = along.Cross(Vector3.Up);
            var piers = 0;
            var pavilions = new List<Vector3>();
            var surfaces = new Dictionary<Vector2I, SurfaceData?>();
            foreach (var station in new[] { .108f, .235f, .380f, .537f, .682f, .808f, .924f })
            {
                var axis = start.Lerp(end, station);
                var present = false;
                foreach (var key in new[] { axis, axis - across * 23, axis + across * 23 }.Select(Cell).Distinct())
                {
                    if (!surfaces.TryGetValue(key, out var stone))
                        surfaces.Add(key, stone = builder.Build(key, CancellationToken.None).Surfaces.GetValueOrDefault(MapSurface.BridgeStone));
                    if (stone?.Colors is not { } paints) continue;
                    present |= stone.Vertices.Where((p, index) => paints[index] == new Color("#817f73") &&
                        Math.Abs((p - axis).Dot(along)) < 8 && Math.Abs((p - axis).Dot(across)) < 24).Any();
                    foreach (var p in stone.Vertices.Where((p, index) => paints[index] == new Color("#c1b6a1")))
                        if (pavilions.All(other => Horizontal(p - other).LengthSquared() > 8 * 8)) pavilions.Add(p);
                }
                if (present) piers++;
            }
            Check(piers == 7, $"Благовещенский мост: {piers}/7 опор под восьмью пролётами");
            Check(pavilions.Count == 2, $"Благовещенский мост: {pavilions.Count}/2 павильонов у разводной части");
        }

        void CheckTrinityBridge()
        {
            var start = city.ToLocal(59.9464677, 30.3294119);
            var end = city.ToLocal(59.9510448, 30.3255376);
            var along = (end - start).Normalized();
            var across = along.Cross(Vector3.Up);
            var blocks = new Dictionary<Vector2I, StreamGeometry>();
            var missing = new List<float>();
            foreach (var station in new[] { .024f, .116f, .229f, .392f, .597f, .759f, .872f, .919f, .962f })
            {
                var axis = start.Lerp(end, station);
                var nearby = new[] { axis, axis - across * 19, axis + across * 19 };
                if (!nearby.Select(Field).Any(block => block.Surfaces.GetValueOrDefault(MapSurface.BridgeStone) is { Colors: { } colors } stone &&
                    stone.Vertices.Where((p, index) => colors[index] == new Color("#817f73") &&
                        Math.Abs((p - axis).Dot(along)) < 8 && Math.Abs((p - axis).Dot(across)) < 22).Any()))
                    missing.Add(station);
            }
            Check(missing.Count == 0, $"Троицкий мост: {9 - missing.Count}/9 опор" +
                (missing.Count == 0 ? "" : $" · пикеты {string.Join(", ", missing)}"));
            var rightBank = Field(start.Lerp(end, .943f));
            var masonry = rightBank.Surfaces.GetValueOrDefault(MapSurface.BridgeStone)?.Colors;
            var lamps = blocks.Values.SelectMany(block => block.Props).Where(prop => prop.LampModel == BridgeLamp.Trinity).ToArray();
            Check(masonry?.Contains(new Color("#bead93")) == true && lamps.Length >= 8,
                $"Троицкий мост: каменная береговая аркада и {lamps.Length} фигурных фонарей");
            if (lamps.Length >= 2) CheckBridgeLampDamage(lamps[0], lamps[1]);

            StreamGeometry Field(Vector3 point)
            {
                var cell = Cell(point);
                if (!blocks.TryGetValue(cell, out var block))
                    blocks.Add(cell, block = builder.Build(cell, CancellationToken.None));
                return block;
            }
        }

        void CheckBolsheokhtinskyBridge()
        {
            var start = city.ToLocal(59.9427443, 30.3981798);
            var end = city.ToLocal(59.9425736, 30.4042374);
            var across = (end - start).Normalized().Cross(Vector3.Up);
            var towers = new List<Vector3>();
            foreach (var station in new[] { .424f, .576f })
            {
                var axis = start.Lerp(end, station);
                foreach (var cell in new[] { axis, axis + across * 20 }.Select(Cell).Distinct())
                {
                    var block = builder.Build(cell, CancellationToken.None);
                    var iron = block.Surfaces.GetValueOrDefault(MapSurface.BridgeIron);
                    if (iron?.Colors is not { } paints) continue;
                    foreach (var p in iron.Vertices.Where((p, index) => paints[index] == new Color("#627170") &&
                        Horizontal(p - axis).LengthSquared() < 26 * 26))
                        if (towers.All(other => Horizontal(other - p).LengthSquared() > 10 * 10)) towers.Add(p);
                }
            }
            Check(towers.Count == 2, $"Большеохтинский мост: {towers.Count}/2 башен-маяков");

            var arches = 0;
            foreach (var station in new[] { .20f, .80f })
            {
                var point = start.Lerp(end, station);
                var block = builder.Build(Cell(point), CancellationToken.None);
                var road = Closest(block.Roads, point, 396198511);
                var steel = block.Surfaces.GetValueOrDefault(MapSurface.BridgeIron);
                if (road.IsFinite() && steel?.Colors is { } paints && steel.Vertices.Where((p, index) =>
                    paints[index] == new Color("#4d6162") && Horizontal(p - point).LengthSquared() < 38 * 38 &&
                    p.Y - road.Y > 21).Any()) arches++;
            }
            Check(arches == 2, $"Большеохтинский мост: {arches}/2 сквозных арок над полосами");
        }

        void CheckObukhovskyBridge()
        {
            var middle = city.ToLocal(59.8541667, 30.4936111);
            var along = (city.ToLocal(59.8553903, 30.5072375) - city.ToLocal(59.8536441, 30.4847726)).Normalized();
            var across = along.Cross(Vector3.Up);
            var peaks = new List<Vector3>();
            var cables = 0;
            foreach (var sign in new[] { -1, 1 })
            {
                var axis = middle + along * (sign * 191);
                var tiles = new[] { axis, axis - across * 54, axis + across * 54 }
                    .SelectMany(p => new[] { p, p + along * 42, p - along * 42 }).Select(Cell).Distinct();
                var vertices = tiles.Where(city.HasSourceCell)
                    .Select(key => builder.Build(key, CancellationToken.None)).ToArray();
                foreach (var block in vertices)
                {
                    if (block.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture) is { Colors: { } trim })
                        cables += trim.Count(color => color == new Color("#a7aeb0"));
                    var pylons = block.Surfaces.GetValueOrDefault(MapSurface.BridgeIron);
                    if (pylons?.Colors is not { } paints) continue;
                    foreach (var p in pylons.Vertices.Where((p, index) => paints[index] == new Color("#aeb6b4") &&
                        p.Y > 100 && Math.Abs((p - axis).Dot(along)) < 16 && Math.Abs((p - axis).Dot(across)) < 62))
                        if (peaks.All(other => Horizontal(other - p).LengthSquared() > 19 * 19)) peaks.Add(p);
                }
            }
            Check(peaks.Count == 4 && cables > 300,
                $"Большой Обуховский мост: {peaks.Count}/4 верхушек пилонов и ванты над обоими полотнами");
        }

        void CheckNevaGrades()
        {
            foreach (var (name, lat, lon, firstWay, secondWay, minAboveWater, radius) in new[]
            {
                ("Александра Невского", 59.925753, 30.395821, 143868613L, 143874150L, 13.1f, 900),
                ("Литейный", 59.951794, 30.349469, 305097475L, 775822956L, 9.4f, 620),
                ("Володарский", 59.877677, 30.453003, 23084534L, 361733103L, 13.65f, 680),
                ("Дворцовый", 59.941192, 30.308088, 362796524L, 362796525L, 7.1f, 480),
                ("Благовещенский", 59.934780, 30.289604, 117802271L, 117802278L, 6.9f, 600),
                ("Троицкий", 59.948756, 30.327474, 142545019L, 142545020L, 7.7f, 750),
                ("Большеохтинский", 59.942659, 30.401209, 396198511L, 396198518L, 9.45f, 540),
                ("Большой Обуховский", 59.854167, 30.493611, 31396432L, 177042611L, 32.10f, 1460)
            })
            {
                var point = city.ToLocal(lat, lon);
                var (network, _) = builder.RoadNetwork(point, radius, CancellationToken.None);
                var first = Closest(network, point, firstWay);
                var second = Closest(network, point, secondWay);
                if (!first.IsFinite() || !second.IsFinite() || cache.Terrain is not { } terrain)
                {
                    Check(false, $"{name}: обе проезжие части и русло есть в кэше");
                    continue;
                }
                var water = terrain.At(point.X, point.Z) - cache.Datum - .4f;
                var measure = Math.Min(first.Y, second.Y) - water;
                var steepest = network.Where(road => road.Way == firstWay || road.Way == secondWay)
                    .SelectMany(road => road.Points.Zip(road.Points.Skip(1), (a, b) =>
                        (At: CityData.Point(a), Slope: CityData.Point(b) - CityData.Point(a), road.Way)))
                    .Where(item => Horizontal(item.Slope).Length() > .2f)
                    .MaxBy(item => Math.Abs(item.Slope.Y) / Horizontal(item.Slope).Length());
                var maximumGrade = Math.Abs(steepest.Slope.Y) / Horizontal(steepest.Slope).Length();
                var peak = steepest.At;
                var location = FormattableString.Invariant($"{peak.X:F2},{peak.Z:F2} · {steepest.Way}");
                Check(measure >= minAboveWater && maximumGrade < .095f,
                    $"{name}: полотно над водой {measure:F2} м, уклон {maximumGrade:P1} ({location}), целевая отметка от {minAboveWater:F2} м");
            }
        }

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
            var junction = new StreamJunctions.Crossing([new(5, 0, -8), new(15, 0, -8), new(15, 0, -4), new(5, 0, -4)]);
            var (levelWithJunction, levelMesh) = JunctionFence(0);
            var (overJunction, upperMesh) = JunctionFence(1);

            Check(sameLevel.Length == 1 && sameLevel[0].A.IsEqualApprox(a) && sameLevel[0].B.X is > 10 and < 12,
                "Ограждение заканчивается перед расширением съезда");
            Check(below.Length == 1 && below[0].B.IsEqualApprox(b + Vector3.Down * 3),
                "Ограждение на нижнем уровне сохраняется под съездом");
            Check(open.Length == 1 && sameLevel.Length == 1 && open[0].B.IsEqualApprox(sameLevel[0].B),
                "Открытый спуск освобождается от ограждений по всей ширине");
            Check(levelWithJunction.Length == 2 && levelMesh > 0 && overJunction.Length == 1 &&
                overJunction[0].CustomVisual && Mathf.IsEqualApprox(overJunction[0].Length, b.X - a.X) && upperMesh > 0,
                "Модель и коллизия мостового ограждения над перекрёстком сохраняются, на уровне перекрёстка прерываются");

            (StreetProp[] Props, int Vertices) JunctionFence(float height)
            {
                var props = new List<StreetProp>();
                var art = new MeshTriangles();
                StreetMapBuilder.AddFences([], [], [], [("test-bridge", 142545019, a with { Y = height }, b with { Y = height })],
                    new StreamRoadside(), new Dictionary<StreamRoadside.Road, StreamRoadside.Join>(), new Rect2(-1, -9, 22, 6),
                    point => point.Y, props, [junction], [], _ => false, [], default, art, CancellationToken.None);
                return (props.ToArray(), art.Count);
            }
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

        void CheckSharedStreet(string label, double lat, double lon, long firstWay, long secondWay, bool sharedDeck = true)
        {
            var target = city.ToLocal(lat, lon);
            var (network, _) = builder.RoadNetwork(target, 500, CancellationToken.None);
            var first = Closest(network, target, firstWay);
            var second = Closest(network, target, secondWay);
            if (!first.IsFinite() || !second.IsFinite())
            {
                Check(false, $"{label}: отсутствует одно из направлений");
                return;
            }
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
            Check(sharedDeck ? pavement == samples.Length && sidewalks == 0 && innerProps.Length == 0 : pavement == 0,
                $"{label}: асфальт в {pavement}/{samples.Length} точках, тротуар в {sidewalks}, фонарей и ограждений между полосами {innerProps.Length}" +
                (sharedDeck && innerProps.Length > 0 ? $" · {string.Join(", ", innerProps.Take(4).Select(DescribeProp))}" : ""));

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

            string DescribeProp(StreetProp prop)
            {
                var p = CityData.Point(prop.Point);
                var a = Closest(network, p, firstWay);
                var b = Closest(network, p, secondWay);
                return $"{prop.Id} {p}, проезды Y={a.Y:F2}/{b.Y:F2}";
            }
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
            var building = new MapArea("passage-fixture", 1, new(),
                [new(-2, 0, -4), new(4, 0, -4), new(8, 0, 4), new(2, 0, 4)], []);
            var walls = new MeshTriangles();
            var edges = new MeshTriangles();
            var passage = new StreamBuildingCuts.Passage(Vector3.Zero, new Vector3(6, .06f, 0), 5, 3.2f,
                FitA: true, FitB: true);
            Check(passage.CoversApproach(new Vector3(-4, 0, 0), new Vector3(.3f, 0, 0)) &&
                !passage.CoversApproach(new Vector3(-4, 0, 4), new Vector3(.3f, 0, 4)) &&
                !passage.CoversApproach(new Vector3(-4, 5, 0), new Vector3(.3f, 5, 0)),
                "У входа в арку повторный вырез не захватывает фасад шире облицовки; соседний и верхний проезды независимы");
            StreamBuildingCuts.AddLining(passage.FitToFacades(building), building, 0, 5, walls, edges, _ => 0);
            var liningPoints = walls.Finish().Vertices;
            var floorEdges = edges.Finish().Vertices;
            Check(liningPoints.Any(p => p.X < -1.24f && p.Y > 3) && liningPoints.Any(p => p.X > 7.24f && p.Y > 3) &&
                floorEdges.Any(p => p.Z > 2.49f) && floorEdges.Any(p => p.Z < -2.49f),
                "Облицовка доходит до обеих плоскостей фасада, покрытие под ней доходит до боковых стен");
        }

        Vector2I Cell(Vector3 point) =>
            new(Mathf.FloorToInt(point.X / city.Size), Mathf.FloorToInt(-point.Z / city.Size));
    }

    private void CheckUnderBridgeGround()
    {
        var roadside = new StreamRoadside();
        var surface = new StreamRoadside.Road(new(-18, 0, 0), new(18, 0, 0), 4, 1, false, false, true, true,
            LeftA: Vector3.Back * 4, LeftB: Vector3.Back * 4);
        var bridge = new StreamRoadside.Road(new(0, 6, 18), new(0, 6, -18), 4, 2, true, false, false, false,
            LeftA: Vector3.Left * 4, LeftB: Vector3.Left * 4);
        roadside.Add(surface);
        var beforeBridge = roadside.ClearGroundUnderBridge(new Vector3(0, 0, 5), 4);
        roadside.Add(bridge);
        var under = roadside.ClearGroundUnderBridge(new Vector3(0, 0, 5), 4);
        var beyond = roadside.ClearGroundUnderBridge(new Vector3(15, 0, 5), 4);
        var offWalk = roadside.ClearGroundUnderBridge(new Vector3(0, 0, 11), 4);
        Check(beforeBridge == 4 && Math.Abs(under - .08f) < .001f && beyond == 4 && offWalk == 4,
            "Под настилом грунт остаётся на уровне нижнего тротуара, соседний склон сохраняется");
        var covered = new StreamRoadside();
        covered.Add(surface with { Covered = true, OpenCut = true, Tunnel = true });
        var median = covered.ClearGroundUnderBridge(new Vector3(0, 0, 11), 4);
        var outer = covered.ClearGroundUnderBridge(new Vector3(0, 0, 21), 4);
        Check(Math.Abs(median - .08f) < .001f && outer == 4,
            "У размеченного крытого проезда выровнена полоса у проезжей части, дальний склон сохраняется");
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

    private void CheckBridgeLampDamage(StreetProp broken, StreetProp standing)
    {
        var decoration = new CityDecoration();
        var tile = new Node3D();
        AddChild(tile);
        decoration.Populate(tile, [broken, standing]);
        var body = tile.GetChildren().OfType<CityObstacle>().Single(pole => pole.Prop.Id == broken.Id);
        var batch = tile.GetChildren().OfType<MultiMeshInstance3D>().SingleOrDefault()?.Multimesh;
        Check(batch?.VisibleInstanceCount == 2, "Троицкий мост: оба фигурных фонаря видны перед ударом");
        body.Hit(499, 12, Vector3.Forward * 12);
        Check(batch?.VisibleInstanceCount == 2 && body.CollisionLayer == 1, "Троицкий мост: слабый удар оставляет фонарь на месте");
        body.Hit(550, 12, Vector3.Forward * 12);
        var debris = tile.GetNodeOrNull<RigidBody3D>("StreetDebris");
        var visual = debris?.GetNodeOrNull<Node3D>("Visual")?.GetChildren().OfType<MeshInstance3D>().ToArray();
        Check(batch?.VisibleInstanceCount == 1 && body.CollisionLayer == 0 && visual?.Length == 1 && visual[0].Mesh == batch.Mesh,
            "Троицкий мост: исчезает одна стойка, коллизия уходит с полотна, обломок сохраняет исходную модель");
        if (DisplayServer.GetName() != "headless")
            Check(batch?.GetInstanceTransform(0).Origin.IsEqualApprox(CityData.Point(standing.Point)) == true,
                "Троицкий мост: соседний фонарь остаётся на прежнем месте");
        RemoveChild(tile);
        tile.QueueFree();

        var reloaded = new Node3D();
        AddChild(reloaded);
        decoration.Populate(reloaded, [broken, standing]);
        var poles = reloaded.GetChildren().OfType<CityObstacle>().ToArray();
        Check(poles.Length == 1 && poles[0].Prop.Id == standing.Id &&
            reloaded.GetChildren().OfType<MultiMeshInstance3D>().SingleOrDefault()?.Multimesh.VisibleInstanceCount == 1,
            "Троицкий мост: сбитый фонарь не возвращается при загрузке квартала");
        reloaded.QueueFree();
    }

    private void Check(bool success, string message)
    {
        if (!success) failures++;
        GD.Print($"{(success ? "PASS" : "FAIL")} {message}");
    }

    private static Vector2 Horizontal(Vector3 value) => new(value.X, value.Z);
}
