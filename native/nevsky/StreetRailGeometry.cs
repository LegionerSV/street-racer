using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial class StreetMapBuilder
{
    private static bool IsRailway(MapWay way) => way.Tag("railway") is "rail" or "narrow_gauge" or "tram" &&
        way.Tag("tunnel") is "" or "no" && way.Tag("location") != "underground" &&
        way.Tag("usage") != "disused" && way.Tag("access") != "no";

    private static RailTrack[] BuildRailways(List<(MapWay Way, MapPoint[] Points)> railways, IEnumerable<Vector3> stations,
        Rect2 block, Func<Vector3, Vector3> ground, Func<Vector3, float> terrain, Func<Vector3, float?> waterLevel,
        StreamRoadside roads, Dictionary<MapSurface, MeshTriangles> meshes,
        Func<Vector3, bool, Vector3?, float, float?> tramSurface)
    {
        if (railways.Count == 0) return [];
        var links = new Dictionary<long, List<(long Node, float Length)>>();
        var distances = new Dictionary<long, float>();
        var nearbyBridges = new PriorityQueue<long, float>();
        var tracks = new List<RailTrack>();
        var positions = new Dictionary<long, Vector3>();
        foreach (var (way, nodes) in railways)
        {
            foreach (var node in nodes) positions.TryAdd(node.Id, node.Position);
            if (way.Tag("bridge") is not ("" or "no"))
                foreach (var node in nodes)
                    if (distances.TryAdd(node.Id, 0)) nearbyBridges.Enqueue(node.Id, 0);
            for (var i = 1; i < nodes.Length; i++)
            {
                var a = nodes[i - 1]; var b = nodes[i];
                var length = Flat(a.Position).DistanceTo(Flat(b.Position));
                if (!links.TryGetValue(a.Id, out var from)) links[a.Id] = from = [];
                if (!links.TryGetValue(b.Id, out var to)) links[b.Id] = to = [];
                from.Add((b.Id, length)); to.Add((a.Id, length));
            }
        }
        while (nearbyBridges.TryDequeue(out var node, out var distance))
        {
            if (distance != distances[node] || !links.TryGetValue(node, out var neighbors)) continue;
            foreach (var (target, length) in neighbors)
            {
                var next = distance + length;
                if (next > 350 || next >= distances.GetValueOrDefault(target, float.PositiveInfinity)) continue;
                distances[target] = next;
                nearbyBridges.Enqueue(target, next);
            }
        }

        foreach (var (way, nodes) in railways)
        {
            var points = new List<Vector3>();
            var bridge = way.Tag("bridge") is not ("" or "no");
            var finlandBridge = bridge && way.Tag("wikidata") == "Q3562936";
            var bridgeLength = bridge ? nodes.Zip(nodes.Skip(1),
                (a, b) => Flat(a.Position).DistanceTo(Flat(b.Position))).Sum() : 0;
            var firstBank = bridge ? ground(nodes[0].Position).Y : 0;
            var lastBank = bridge ? ground(nodes[^1].Position).Y : 0;
            var tram = way.Tag("railway") == "tram";
            var stops = new List<int>();
            if (tram && nodes[0].TramStop) stops.Add(0);
            var railHalfWidth = Math.Clamp(Number(way.Tag("gauge"), way.Tag("railway") == "narrow_gauge" ? 750 : 1520), 500, 2200) / 2000;
            var station = 0f;
            for (var i = 1; i < nodes.Length; i++)
            {
                var a = nodes[i - 1]; var b = nodes[i];
                var length = Flat(a.Position).DistanceTo(Flat(b.Position));
                if (length < .05f) continue;
                var count = Math.Clamp(Mathf.CeilToInt(length / 8), 1, 512);
                var heading = ((b.Position - a.Position) with { Y = 0 }).Normalized();
                var normalA = RailNormal(i - 1);
                var normalB = RailNormal(i);
                if (points.Count == 0) points.Add(PointAt(0));
                for (var j = 1; j <= count; j++)
                {
                    var sample = PointAt(j / (float)count);
                    var prev = points[^1];
                    points.Add(sample);
                    var from = station + length * (j - 1) / count;
                    var to = station + length * j / count;
                    DrawTrack(prev, sample, railHalfWidth, from, tram, bridge);
                    var center = prev.Lerp(sample, .5f);
                    var sharedTramDeck = tram && tramSurface(center, bridge, bridge ? heading : null, bridge ? 12 : .04f).HasValue;
                    if (bridge && !sharedTramDeck)
                    {
                        DrawDeck(prev, sample, railHalfWidth + 1.25f, from, to, finlandBridge ? bridgeLength : 0);
                        if (!finlandBridge) DrawSupports(prev, sample, railHalfWidth + 1.25f, from, to, bridgeLength);
                    }
                    else if (tram && !bridge && !sharedTramDeck)
                    {
                        var baseOffset = Vector3.Down * .026f;
                        var side = Lateral(prev, sample) * (railHalfWidth + .73f);
                        var bed = meshes[MapSurface.Paved];
                        bed.Paint(new Color("#777b7e"));
                        bed.ClipQuad(prev + baseOffset - side, prev + baseOffset + side,
                            sample + baseOffset + side, sample + baseOffset - side, block);
                    }
                    else if (!tram)
                        DrawEmbankment(prev, sample, normalA.Lerp(normalB, (j - 1f) / count), normalA.Lerp(normalB, j / (float)count),
                            railHalfWidth + .5f);
                }
                station += length;
                if (tram && b.TramStop) stops.Add(points.Count - 1);

                Vector3 PointAt(float t)
                {
                    var p = ground(a.Position.Lerp(b.Position, t));
                    if (tram)
                    {
                        var road = tramSurface(p, bridge, null, .04f);
                        if (!road.HasValue && bridge) road = tramSurface(p, true, heading, 12) ?? tramSurface(p, false, heading, 9);
                        if (road is { } surface) return p with { Y = surface + .028f };
                        if (!bridge) return p with { Y = terrain(p) + .115f };
                    }
                    if (bridgeLength > .05f) p.Y = Mathf.Lerp(firstBank, lastBank, (station + t * length) / bridgeLength);
                    var approach = Math.Min(distances.GetValueOrDefault(a.Id, float.PositiveInfinity) + t * length,
                        distances.GetValueOrDefault(b.Id, float.PositiveInfinity) + (1 - t) * length);
                    p.Y += (bridge ? 5 : 5 * Smoother(1 - approach / 350)) + .16f;
                    return p;
                }
            }
            if (points.Count >= 2)
            {
                var data = points.Select(ArrayPoint).ToArray();
                var path = tram && stops.Count > 0 ? new TravelPath(data) : null;
                var oneWay = way.Tag("oneway") switch { "yes" or "1" or "true" => 1, "-1" => -1, _ => 0 };
                tracks.Add(new RailTrack(way.Id, data, way.Tag("service"), way.Nodes, tram, oneWay,
                    path == null ? null : stops.Select(path.DistanceAt).Distinct().ToArray()));
            }

            Vector3 RailNormal(int i)
            {
                var point = nodes[i].Position;
                var other = i == 0 ? nodes[1].Id : nodes[i - 1].Id;
                var next = i < nodes.Length - 1 ? nodes[i + 1].Position : point;
                var previous = i > 0 ? nodes[i - 1].Position : point;
                if (i == 0 || i == nodes.Length - 1)
                {
                    var neighbor = links[nodes[i].Id].Where(link => link.Node != other)
                        .Select(link => link.Node).Distinct().Take(2).ToArray();
                    if (neighbor.Length == 1)
                    {
                        if (i == 0) previous = positions[neighbor[0]];
                        else next = positions[neighbor[0]];
                    }
                }
                var side = Lateral(previous, next);
                var direction = previous == point ? Lateral(point, next) : Lateral(previous, point);
                return side / Math.Max(.7f, side.Dot(direction));
            }
        }
        var sidings = tracks.Where(t => t.Service is "siding" or "yard" or "spur")
            .Select(track => (Track: track, Path: new TravelPath(track.Points))).Where(t => t.Path.Length >= 85).ToArray();
        var used = new HashSet<long>();
        foreach (var station in stations.Where(s => Own(block.Grow(300), s)).OrderBy(s => s.X).ThenBy(s => s.Z))
        {
            var best = 250f * 250;
            TravelPath? found = null;
            float along = 0;
            long id = 0;
            foreach (var (track, path) in sidings)
            {
                if (used.Contains(track.Id)) continue;
                for (var i = 1; i < track.Points.Length; i++)
                {
                    var a = CityData.Point(track.Points[i - 1]); var b = CityData.Point(track.Points[i]);
                    var d = Flat(b - a);
                    if (d.LengthSquared() <= .01f) continue;
                    var t = Mathf.Clamp(Flat(station - a).Dot(d) / d.LengthSquared(), 0, 1);
                    var distance = Flat(a.Lerp(b, t) - station).LengthSquared();
                    if (distance >= best) continue;
                    found = path; id = track.Id; best = distance;
                    along = path.DistanceAt(i - 1) + a.DistanceTo(b) * t;
                }
            }
            if (found == null) continue;
            used.Add(id);
            var count = Math.Clamp(Mathf.FloorToInt((found.Length - 35) / 20), 2, 4);
            var first = Math.Clamp(along - (count - 1) * 10, 15, found.Length - 15 - (count - 1) * 20);
            for (var i = 0; i < count; i++)
            {
                var model = found.Sample(first + i * 20);
                if (!Own(block, model.Point) || new[] { -7, 0, 7 }.Any(m => roads.Occupied(model.Point + model.Forward * m, 1.6f))) continue;
                AddWagon(model.Point, model.Forward, meshes[MapSurface.Wagons]);
            }
        }
        return tracks.ToArray();

        void DrawEmbankment(Vector3 a, Vector3 b, Vector3 normalA, Vector3 normalB, float width)
        {
            var middle = a.Lerp(b, .5f);
            if (!new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(13).Intersects(block)) return;
            if (waterLevel(a) != null || waterLevel(b) != null || waterLevel(middle) != null) return;
            var depth = Math.Max(a.Y - terrain(a), b.Y - terrain(b));
            if (depth < .28f) return;
            var length = Flat(a).DistanceTo(Flat(b));
            var mesh = meshes[MapSurface.RailEmbankment];
            var halfWidth = Math.Max(2.1f, width);
            foreach (var (from, to) in roads.FreeSpans(a with { Y = terrain(a) }, b with { Y = terrain(b) },
                margin: halfWidth + Math.Min(9, depth * 1.7f)))
            {
                var u = Flat(a).DistanceTo(Flat(from)) / length;
                var v = Flat(a).DistanceTo(Flat(to)) / length;
                var start = a.Lerp(b, u); var end = a.Lerp(b, v);
                var left = normalA.Lerp(normalB, u); var right = normalA.Lerp(normalB, v);
                var (topLeft, footLeft) = Section(start, left);
                var (topRight, footRight) = Section(end, right);
                var (topFarLeft, footFarLeft) = Section(start, -left);
                var (topFarRight, footFarRight) = Section(end, -right);
                mesh.Paint(new Color("#696355"));
                mesh.ClipQuad(topFarLeft, topLeft, topRight, topFarRight, block);
                mesh.Paint(new Color("#62674e"));
                mesh.ClipQuad(footLeft, topLeft, topRight, footRight, block);
                mesh.ClipQuad(topFarLeft, footFarLeft, footFarRight, topFarRight, block);
                if (u > .01f) mesh.ClipPolygon([footFarLeft, footLeft, topLeft, topFarLeft], block, top: false);
                if (v < .99f) mesh.ClipPolygon([footRight, footFarRight, topFarRight, topRight], block, top: false);
            }

            (Vector3 Top, Vector3 Foot) Section(Vector3 point, Vector3 normal)
            {
                var top = point + normal * halfWidth + Vector3.Down * .115f;
                var spread = Math.Clamp((top.Y - terrain(top)) * 1.7f, .1f, 9);
                var foot = top + normal * spread;
                foot.Y = Math.Min(top.Y, terrain(foot)) - .25f;
                return (top, foot);
            }
        }

        void DrawSupports(Vector3 a, Vector3 b, float width, float from, float to, float total)
        {
            SupportAt(1.25f, abutment: true);
            SupportAt(total - 1.25f, abutment: true);
            var firstPier = 15 + Math.Max(0, Mathf.Ceil((from - 15) / 30)) * 30;
            for (var station = firstPier; total >= 42 && station < Math.Min(to, total - 8); station += 30)
                SupportAt(station, abutment: false);

            void SupportAt(float station, bool abutment)
            {
                if (station < from || station >= to) return;
                var center = a.Lerp(b, (station - from) / (to - from));
                if (!Own(block, center)) return;
                var top = center.Y - .79f;
                var bottom = terrain(center) - .45f;
                if (waterLevel(center) is { } level) bottom = Math.Min(bottom, level - 3);
                if (top - bottom < 1.2f || roads.At(center).Any(road =>
                {
                    if (road.Tunnel && !road.OpenCut) return false;
                    var nearest = road.Nearest(center);
                    return nearest.Y >= bottom - .5f && nearest.Y < top + 1 &&
                        Flat(nearest - center).Length() < road.HalfWidth + (abutment ? width : 1.3f) + 1.5f;
                })) return;
                var stone = meshes[MapSurface.BridgeStone];
                stone.Paint(new Color("#838077"));
                var along = new Vector3(b.X - a.X, 0, b.Z - a.Z).Normalized();
                stone.Box(center with { Y = bottom }, along * (abutment ? .8f : .65f),
                    Lateral(a, b) * (abutment ? width : width * .8f), top - bottom);
            }
        }

        void DrawDeck(Vector3 a, Vector3 b, float width, float from, float to, float total)
        {
            if (!new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(width).Intersects(block)) return;
            var mesh = meshes[MapSurface.Structures];
            var steel = meshes[MapSurface.BridgeIron];
            var side = Lateral(a, b) * width;
            var surface = Vector3.Down * .18f;
            var baseA = a + surface;
            var baseB = b + surface;
            var thickness = Vector3.Down * .65f;
            mesh.Paint(new Color("#666968"));
            mesh.ClipQuad(baseA - side, baseA + side, baseB + side, baseB - side, block);
            mesh.ClipPolygon([baseA - side + thickness, baseB - side + thickness,
                baseB + side + thickness, baseA + side + thickness], block, top: false);
            foreach (var shift in new[] { side, -side })
            {
                var u = baseA + shift;
                var v = baseB + shift;
                mesh.ClipPolygon([u + thickness, v + thickness, v, u], block, top: false);
                if (total <= .05f) continue;
                var upA = Vector3.Up * Arch(from, total);
                var upB = Vector3.Up * Arch(to, total);
                var band = Vector3.Up * .36f;
                steel.Paint(new Color("#485655"));
                steel.ClipPolygon([u + upA, v + upB, v + upB + band, u + upA + band], block, top: false);
                var upright = (v - u).Normalized() * .23f;
                steel.ClipPolygon([u, u + upright, u + upright + upA, u + upA], block, top: false);
            }
            if (total > .05f)
            {
                for (var span = 1; span <= 4; span++)
                {
                    var joint = total * span / 5;
                    if (joint < from || joint >= to) continue;
                    var center = baseA.Lerp(baseB, (joint - from) / (to - from));
                    if (!Own(block, center)) continue;
                    var direction = (baseB - baseA).Normalized();
                    var pier = meshes[MapSurface.BridgeStone];
                    pier.Paint(new Color("#858580"));
                    pier.Box(center + Vector3.Down * 11, direction * 1.6f, side * 1.3f, 10.4f);
                    if (span is not (2 or 3)) continue;
                    steel.Paint(new Color("#536361"));
                    foreach (var shift in new[] { side, -side })
                        steel.Box(center + shift, direction * .53f, side.Normalized() * .42f, 12);
                }
            }

            static float Arch(float station, float total)
            {
                var span = Math.Clamp(station / total * 5, 0, 5);
                var fraction = span % 1;
                if (span is >= 2 and < 3) return 1.1f;
                return 1.1f + 9 * Mathf.Sin(fraction * Mathf.Pi);
            }
        }

        void DrawTrack(Vector3 a, Vector3 b, float gauge, float start, bool tram, bool bridge)
        {
            if (!new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(3).Intersects(block)) return;
            var side = Lateral(a, b);
            foreach (var offset in new[] { -gauge, gauge })
                meshes[MapSurface.Rail].ClipQuad(a + side * (offset - .05f), a + side * (offset + .05f),
                    b + side * (offset + .05f), b + side * (offset - .05f), block);
            if (tram) return;
            var shoulder = side * (gauge + .43f);
            var baseOffset = Vector3.Down * .10f;
            foreach (var (from, to) in roads.FreeSpans(a, b, bridge: bridge, margin: shoulder.Length()))
                meshes[MapSurface.Ballast].ClipQuad(from + baseOffset - shoulder, from + baseOffset + shoulder,
                    to + baseOffset + shoulder, to + baseOffset - shoulder, block);
            var length = Flat(a).DistanceTo(Flat(b));
            var heading = (b - a).Normalized() * .12f;
            for (var at = (1.1f - start % 1.1f) % 1.1f; at < length; at += 1.1f)
            {
                var p = a.Lerp(b, at / length) - Vector3.Up * .025f;
                var cross = side * (gauge + .45f);
                if (roads.Occupied(p, .20f)) continue;
                meshes[MapSurface.Sleepers].ClipQuad(p - cross - heading, p + cross - heading,
                    p + cross + heading, p - cross + heading, block);
            }
        }
    }

    private static void AddWagon(Vector3 point, Vector3 forward, MeshTriangles mesh)
    {
        var cross = forward.Cross(Vector3.Up);
        Box(point + Vector3.Up * .30f, 7.5f, 1.28f, .40f);
        Box(point + Vector3.Up * .70f, 7.2f, 1.46f, 2.3f);
        Box(point + Vector3.Up * 3, 7.14f, 1.52f, .16f);
        for (var i = -6; i <= 6; i += 2)
            foreach (var r in new[] { -1, 1 }) Box(point + forward * i + cross * (r * 1.48f) + Vector3.Up * .72f, .08f, .09f, 2.25f);

        void Box(Vector3 p, float halfLength, float halfWidth, float h) =>
            mesh.Box(p, forward * halfLength, cross * halfWidth, h);
    }
}
