using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class StreamGrounding : Node
{
    public override void _Ready()
    {
        var city = CityData.Read();
        var arg = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--map-cache="));
        using var cache = new MapTileCache(arg[12..], city.Center);
        var builder = new StreetMapBuilder(cache, city);
        var walkingTagsPass = StreamRoadside.Sidewalks(new MapWay(1, [], [])) == (false, false) &&
            StreamRoadside.Sidewalks(new MapWay(2, [], new() { ["sidewalk"] = "left" })) == (true, false) &&
            StreamRoadside.Sidewalks(new MapWay(3, [], new() { ["sidewalk"] = "both", ["sidewalk:right"] = "separate" })) == (true, false) &&
            StreamRoadside.Sidewalks(new MapWay(4, [], new() { ["sidewalk"] = "separate", ["sidewalk:both"] = "yes" })) == (true, true) &&
            StreamRoadside.Sidewalks(new MapWay(5, [], new() { ["name"] = "Синопская набережная" })) == (true, true);
        GD.Print($"{(walkingTagsPass ? "PASS" : "FAIL")}: разметка сторон тротуара OSM и правило набережных совпадают с браузером");
        float maxGap = 0, maxPoleGap = 0, maxDepth = 0;
        var checkedRoads = 0;
        var checkedLamps = 0;
        var terrainByCell = new Dictionary<Vector2I, SurfaceData>();
        foreach (var key in new[] { new Vector2I(-2, -7), new Vector2I(-1, -7), new Vector2I(-1, -8) })
        {
            var data = builder.Build(key, CancellationToken.None);
            var terrain = data.Surfaces[MapSurface.Terrain];
            terrainByCell.Add(key, terrain);
            var roadSurface = data.Surfaces[MapSurface.Road];
            var bounds = new Rect2(key.X * 250, -(key.Y + 1) * 250, 250, 250).Grow(-1);
            foreach (var road in data.Roads.Where(r => !r.Bridge && !r.Tunnel &&
                (r.Name == "Винокурцевский проезд" || r.Name == "Подъездной переулок")))
            {
                for (int i = 1; i < road.Points.Length; i++)
                {
                    var a = CityData.Point(road.Points[i - 1]);
                    var b = CityData.Point(road.Points[i]);
                    var center = a.Lerp(b, .5f);
                    if (!bounds.HasPoint(new Vector2(center.X, center.Z))) continue;
                    var y = Height(roadSurface, center, center.Y);
                    var soil = Height(terrain, center);
                    if (!float.IsFinite(soil) || !float.IsFinite(y)) continue;
                    var gap = y - soil;
                    if (gap > maxGap)
                    {
                        maxGap = gap;
                        GD.Print($"{road.Name}, {center}: полотно {y:F2}, земля {soil:F2}");
                    }
                    maxDepth = Math.Max(maxDepth, -gap);
                    checkedRoads++;
                }
            }
            foreach (var pole in data.Props.Where(p => p.Kind == "pole"))
            {
                var p = CityData.Point(pole.Point);
                if (!bounds.HasPoint(new Vector2(p.X, p.Z))) continue;
                var way = long.Parse(pole.Id.Split('/')[1]);
                var road = data.Roads.FirstOrDefault(r => r.Way == way);
                if (road == null || road.Bridge || road.Tunnel) continue;
                var y = Height(terrain, p);
                if (!float.IsFinite(y)) continue;
                maxPoleGap = Math.Max(maxPoleGap, Math.Abs(p.Y - y));
                checkedLamps++;
            }
        }
        var seamGap = 0f;
        var seamPoints = 0;
        foreach (var (key, a) in terrainByCell)
        foreach (var shift in new[] { Vector2I.Right, Vector2I.Down })
        {
            if (!terrainByCell.TryGetValue(key + shift, out var b)) continue;
            var size = city.Size;
            var corner = new Vector3((key.X + 1) * size, 0, -(key.Y + 1) * size);
            var direction = shift == Vector2I.Right ? Vector3.Back : Vector3.Left;
            for (var offset = 0; offset <= size; offset += 5)
            {
                var point = corner + offset * direction;
                var left = Height(a, point);
                var right = Height(b, point);
                if (!float.IsFinite(left) || !float.IsFinite(right)) continue;
                seamGap = Math.Max(seamGap, Math.Abs(left - right));
                seamPoints++;
            }
        }
        var moskovsky = new List<float>();
        foreach (var row in new[] { -13, -14 })
        {
            var data = builder.Build(new Vector2I(-4, row), CancellationToken.None);
            var road = data.Surfaces[MapSurface.Road];
            var start = Math.Max(3180, -(row + 1) * city.Size);
            var end = Math.Min(3480, -row * city.Size);
            for (var z = start; z < end; z += 10)
            {
                var x = -962f + Math.Max(0, z - 3159) * .03f;
                var y = Height(road, new Vector3(x, 0, z));
                if (float.IsFinite(y)) moskovsky.Add(y);
            }
        }
        var moskovskyRise = moskovsky.Count > 0 ? moskovsky.Max() - moskovsky.Min() : float.PositiveInfinity;
        var carriagewayParityPass = CheckOppositeCarriageways();
        var streetSurfacePass = CheckRoadSurface("Невский у Большой Конюшенной", 59.93569, 30.32215, 55,
                road => road.Name is "Невский проспект" or "Большая Конюшенная улица") &
            CheckRoadSurface("Подъезды к Казанскому мосту", 59.93535, 30.32635, 115,
                road => road.Name is "Невский проспект" or "Казанский мост") &
            CheckRoadSurface("Подъезд к Аничкову мосту", 59.93321, 30.34286, 100,
                road => road.Name is "Невский проспект" or "Аничков мост") &
            CheckRoadSurface("Подъезды Синопской набережной", 59.92487, 30.39075, 120,
                road => road.Name == "Синопская набережная");
        var crossingsPass = Crossing(59.808168636273834, 30.386594070060095, 23972816, 330775131) &
            Crossing(59.80667273246666, 30.38938707121982, 23972816, 388993107) &
            Crossing(59.81608881853068, 30.38127170122289, 332248822, 332248748) &
            Crossing(59.94260946404433, 30.404756242270167, 242442742, 1253547952, 4.75f, 2.5f) &
            Crossing(59.94251602504102, 30.404477936210718, 242442740, 1253547954, 4.75f, 2.5f);
        var (network, _) = builder.RoadNetwork(city.ToLocal(59.8081, 30.3866), 330, CancellationToken.None);
        var roadLength = network.Where(road => road.Way == 330775131).DistinctBy(road => (Math.Min(road.From, road.To), Math.Max(road.From, road.To)))
            .SelectMany(road => road.Points.Zip(road.Points.Skip(1))).Sum(pair => Horizontal(CityData.Point(pair.First), CityData.Point(pair.Second)));
        (double Lat, double Lon)[] reference = [(59.8067274, 30.3869833), (59.8069251, 30.386962), (59.8073337, 30.3869292),
            (59.8075546, 30.3868709), (59.8077612, 30.3867962), (59.8079707, 30.3867016), (59.8089752, 30.3861559), (59.8095788, 30.3858555)];
        var surveyLength = reference.Zip(reference.Skip(1)).Sum(pair => Geodesic(pair.First, pair.Second));
        var scalePass = Math.Abs(roadLength - surveyLength) < surveyLength * .003;
        var passed = checkedRoads > 12 && checkedLamps > 5 && maxGap <= .65f && maxDepth <= .15f && maxPoleGap <= .24f &&
            seamPoints > 80 && seamGap < .05f && moskovsky.Count > 24 && moskovskyRise < 1f && crossingsPass && scalePass &&
            streetSurfacePass && walkingTagsPass && carriagewayParityPass;
        GD.Print($"{(passed ? "PASS" : "FAIL")}: {checkedRoads} точек дорог, разрыв {maxGap:F2} м, засыпка {maxDepth:F2} м; " +
            $"{checkedLamps} фонарей, разрыв основания {maxPoleGap:F2} м; {seamPoints} точек на стыках, разрыв {seamGap:F2} м");
        GD.Print($"Московский проспект: {moskovsky.Count} отсчётов полотна, перепад {moskovskyRise:F2} м на 300 м");
        GD.Print($"{(scalePass ? "PASS" : "FAIL")}: участок Витебского 330775131: {roadLength:F2} м в игре, {surveyLength:F2} м по координатам OSM");
        GetTree().Quit(passed ? 0 : 1);

        bool CheckOppositeCarriageways()
        {
            var (roads, _) = builder.RoadNetwork(city.ToLocal(59.9358, 30.3939), 170, CancellationToken.None);
            var opposite = roads.Where(road => road.Way == 317407182)
                .SelectMany(road => road.Points.Zip(road.Points.Skip(1)))
                .Select(pair => (A: CityData.Point(pair.First), B: CityData.Point(pair.Second))).ToArray();
            var points = roads.Where(road => road.Way is 1461352095 or 1461352096)
                .SelectMany(road => road.Points).Select(CityData.Point)
                .Where(point => point.Z >= city.ToLocal(59.93608, 30.3939).Z && point.Z <= city.ToLocal(59.93549, 30.3939).Z)
                .Distinct().ToArray();
            var rise = points.Length > 0 && opposite.Length > 0
                ? points.Max(point => Math.Abs(point.Y - opposite.Select(pair =>
                {
                    var d = pair.B - pair.A;
                    d.Y = 0;
                    return pair.A.Lerp(pair.B, Math.Clamp((point - pair.A).Dot(d) / d.LengthSquared(), 0, 1));
                }).MinBy(other => Horizontal(other, point)).Y)) : float.PositiveInfinity;
            var pass = points.Length > 5 && rise < .15f;
            GD.Print($"{(pass ? "PASS" : "FAIL")}: поперечный уровень направлений Синопской, {points.Length} точек, перепад {rise:F2} м");
            return pass;
        }

        bool CheckRoadSurface(string name, double lat, double lon, float radius, Func<RoadInfo, bool> matches)
        {
            var center = city.ToLocal(lat, lon);
            var nw = Key(center - new Vector3(radius, 0, radius));
            var se = Key(center + new Vector3(radius, 0, radius));
            var samples = 0;
            var sidewalkHits = 0;
            var maxCover = 0f;
            var worst = center;
            var worstWay = 0L;
            string? covering = null;
            for (var x = nw.X; x <= se.X; x++)
            for (var z = se.Y; z <= nw.Y; z++)
            {
                var cell = new Vector2I(x, z);
                var data = builder.Build(cell, CancellationToken.None);
                if (!data.Surfaces.TryGetValue(MapSurface.Road, out var asphalt)) continue;
                var terrain = data.Surfaces[MapSurface.Terrain];
                data.Surfaces.TryGetValue(MapSurface.Sidewalk, out var sidewalk);
                data.Surfaces.TryGetValue(MapSurface.Quay, out var quay);
                data.Surfaces.TryGetValue(MapSurface.Paved, out var paved);
                data.Surfaces.TryGetValue(MapSurface.PavingSlab, out var slabs);
                data.Surfaces.TryGetValue(MapSurface.Sett, out var sett);
                foreach (var road in data.Roads.Where(matches)
                    .DistinctBy(r => (r.Way, Math.Min(r.From, r.To), Math.Max(r.From, r.To))))
                for (var i = 1; i < road.Points.Length; i++)
                {
                    var a = CityData.Point(road.Points[i - 1]);
                    var b = CityData.Point(road.Points[i]);
                    var side = (b - a).Cross(Vector3.Up).Normalized();
                    foreach (var t in new[] { .2f, .5f, .8f })
                    foreach (var offset in new[] { -.48f, -.26f, 0f, .26f, .48f })
                    {
                        var p = a.Lerp(b, t) + side * (road.Width * offset);
                        if (Key(p) != cell || Horizontal(p, center) > radius) continue;
                        var y = Height(asphalt, p, p.Y);
                        if (Math.Abs(y - p.Y) > .25f) continue;
                        samples++;
                        if (sidewalk != null && Height(sidewalk, p, y) - y is > .04f and < .17f)
                            sidewalkHits++;
                        foreach (var (surface, label) in new[] { (terrain, "земля"), (quay, "берег"), (paved, "мощение"),
                            (slabs, "плиты"), (sett, "брусчатка") })
                        {
                            if (surface == null) continue;
                            var cover = Height(surface, p) - y;
                            if (cover <= maxCover) continue;
                            maxCover = cover;
                            worst = p;
                            worstWay = road.Way;
                            covering = label;
                        }
                    }
                }
            }
            var pass = samples >= 25 && sidewalkHits == 0 && maxCover <= .18f;
            GD.Print($"{(pass ? "PASS" : "FAIL")}: {name}, {samples} отсчётов, {sidewalkHits} пересечений тротуара, " +
                $"грунт или мощение над дорогой {maxCover:F2} м ({covering ?? "чисто"}, way {worstWay}, {worst})");
            return pass;

            Vector2I Key(Vector3 p) => new(Mathf.FloorToInt(p.X / city.Size), Mathf.FloorToInt(-p.Z / city.Size));
        }

        bool Crossing(double lat, double lon, long bridge, long ground, float minClearance = 3.45f, float maxDeck = float.PositiveInfinity)
        {
            var p = city.ToLocal(lat, lon);
            var key = new Vector2I(Mathf.FloorToInt(p.X / city.Size), Mathf.FloorToInt(-p.Z / city.Size));
            var data = builder.Build(key, CancellationToken.None);
            var top = RouteAt(bridge); var bottom = RouteAt(ground);
            var roadMesh = data.Surfaces[MapSurface.Road];
            var deck = Height(roadMesh, p, top);
            var asphalt = Height(roadMesh, p, bottom);
            var clearance = deck - .55f - asphalt;
            var ok = float.IsFinite(clearance) && clearance >= minClearance && deck <= maxDeck &&
                Math.Abs(top - deck) < .15f && Math.Abs(bottom - asphalt) < .15f;
            GD.Print($"{(ok ? "PASS" : "FAIL")}: {lat:F7},{lon:F7}, мост {bridge} над дорогой {ground}, полотно {deck:F2}/{asphalt:F2} м, просвет {clearance:F2} м");
            return ok;

            float RouteAt(long id) => data.Roads.Where(r => r.Way == id)
                .SelectMany(r => r.Points.Zip(r.Points.Skip(1))).Select(pair =>
                {
                    var a = CityData.Point(pair.First); var b = CityData.Point(pair.Second);
                    var line = new Vector2(b.X - a.X, b.Z - a.Z);
                    return a.Lerp(b, Math.Clamp(new Vector2(p.X - a.X, p.Z - a.Z).Dot(line) / line.LengthSquared(), 0, 1));
                }).OrderBy(q => Horizontal(p, q)).FirstOrDefault(Vector3.Inf).Y;
        }
    }

    private static float Horizontal(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    private static double Geodesic((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        const double radians = Math.PI / 180;
        var lat = Math.Sin((b.Lat - a.Lat) * radians / 2);
        var lon = Math.Sin((b.Lon - a.Lon) * radians / 2);
        return 2 * 6371009 * Math.Asin(Math.Sqrt(lat * lat + Math.Cos(a.Lat * radians) * Math.Cos(b.Lat * radians) * lon * lon));
    }

    internal static float Height(SurfaceData mesh, Vector3 point, float? near = null)
    {
        var p = new Vector2(point.X, point.Z);
        float closest = float.PositiveInfinity, found = float.NegativeInfinity;
        var data = mesh.Vertices;
        for (int i = 0; i < data.Length; i += 3)
        {
            var a = data[i]; var b = data[i + 1]; var c = data[i + 2];
            var origin = new Vector2(a.X, a.Z);
            var ab = new Vector2(b.X - a.X, b.Z - a.Z);
            var ac = new Vector2(c.X - a.X, c.Z - a.Z);
            var det = ab.Cross(ac);
            if (Math.Abs(det) < .0001f) continue;
            var aq = p - origin;
            var u = aq.Cross(ac) / det; var v = ab.Cross(aq) / det;
            if (u < -.0002f || v < -.0002f || u + v > 1.0002f) continue;
            var y = a.Y + (b.Y - a.Y) * u + (c.Y - a.Y) * v;
            if (near is float expected)
            {
                var distance = Math.Abs(y - expected);
                if (distance >= closest) continue;
                closest = distance;
                found = y;
            }
            else found = Math.Max(found, y);
        }
        return found;
    }
}
