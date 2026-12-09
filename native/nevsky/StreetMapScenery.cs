using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Text.RegularExpressions;
using Godot;

internal sealed partial class StreetMapBuilder
{
    private static readonly Regex ParkName = new(@"(^|\s)парк(\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool IsWater(MapArea a) => a.Tag("natural") == "water" || a.Tag("waterway") == "riverbank" ||
        a.Tag("landuse") is "reservoir" or "basin";

    private static bool IsBuilding(MapArea a) => a.Tag("building") is not ("" or "no") || a.Tag("building:part") is not ("" or "no") ||
        a.Tag("man_made") is "tower" or "lighthouse" or "water_tower" or "ship";

    private static bool IsPaved(MapArea a) => a.Tag("indoor") == "" && a.Tag("location") != "underground" &&
        (a.Tag("place") == "square" || a.Tag("area:highway") != "" || a.Tag("highway") == "pedestrian" && a.Tag("area") == "yes");

    private static bool IsPlatform(MapArea a) => (a.Tag("railway") == "platform" ||
        a.Tag("public_transport") == "platform" && a.Tag("train") == "yes") &&
        a.Tag("location") != "underground" && a.Tag("subway") != "yes" && a.Tag("tunnel") is "" or "no";

    internal static bool IsGreen(MapArea a) => a.Tag("landuse") is "grass" or "forest" or "recreation_ground" or "meadow" ||
        a.Tag("leisure") == "park" || a.Tag("natural") == "wood";

    private static string? Barrier(MapWay way) => way.Tag("barrier") switch
    {
        "wall" or "city_wall" or "retaining_wall" => "wall",
        "fence" or "railing" => "park",
        "guard_rail" => "bridge",
        _ when way.Tag("historic") == "citywalls" => "wall",
        _ => null
    };

    private static bool BridgeWalkProtection(MapWay way) =>
        way.Tag("wikidata") == "Q3563213" || way.Tag("bridge:sidewalk:barrier") is "concrete" or "yes";

    private static void ScatterGreenAreaTrees(MapArea area, Vector2I key, Rect2 block, Func<Vector3, float> height,
        StreamRoadside roadside, IReadOnlyList<MapArea> parks, List<StreamTree> trees)
    {
        for (var i = 0; i < 24; i++)
        {
            var p = new Vector3(
                block.Position.X + (float)(Seed(area.Id + key.X * 771L + key.Y * 991L + i * 31L) * block.Size.X), 0,
                block.End.Y - (float)(Seed(area.Id + key.X * 887L + key.Y * 773L + i * 87L) * block.Size.Y));
            if (!area.Contains(p) || parks.Any(park => park.Contains(p))) continue;
            p.Y = height(p);
            if (!roadside.Occupied(p, 3)) trees.Add(new StreamTree(area.Id * 31 + key.X * 771L + key.Y * 991L + i, p, 0));
        }
    }

    internal readonly record struct ParkWalk(Vector2 A, Vector2 B, float Clearance);
    private readonly record struct ParkTreeCandidate(StreamTree Tree, float Priority, float Separation);

    internal static void AddParkTrees(IReadOnlyList<MapArea> parks, Rect2 block, Func<Vector3, float> height,
        StreamRoadside roadside, IReadOnlyList<MapArea> obstacles, IReadOnlyList<ParkWalk> paths,
        IReadOnlyList<Vector3> mappedTrees, List<StreamTree> trees)
    {
        const float cellSize = 5.5f;
        const float maxSeparation = 7.6f;
        var local = block.Grow(maxSeparation);
        var candidates = new Dictionary<Vector2I, ParkTreeCandidate>();
        for (var x = Mathf.FloorToInt(local.Position.X / cellSize); x <= Mathf.FloorToInt(local.End.X / cellSize); x++)
        for (var z = Mathf.FloorToInt(local.Position.Y / cellSize); z <= Mathf.FloorToInt(local.End.Y / cellSize); z++)
        {
            var cell = (long)x * 73856093 ^ (long)z * 19349663;
            var point = new Vector3((x + (float)Seed(cell)) * cellSize, 0, (z + (float)Seed(cell + 1511)) * cellSize);
            if (!local.HasPoint(Flat(point)) || !parks.Any(park => park.Contains(point)) ||
                obstacles.Any(area => area.Contains(point))) continue;
            var cover = ParkCanopy(Flat(point));
            if (Seed(cell + 289) > Mathf.Lerp(.35f, 1, cover) ||
                paths.Any(path => Flat(point).DistanceSquaredTo(Geometry2D.GetClosestPointToSegment(Flat(point), path.A, path.B)) <
                    path.Clearance * path.Clearance) || mappedTrees.Any(tree => Flat(tree - point).LengthSquared() < 5 * 5)) continue;
            point.Y = height(point);
            if (roadside.Occupied(point, 3)) continue;
            candidates.Add(new Vector2I(x, z), new ParkTreeCandidate(new StreamTree(cell, point, 0),
                (float)Seed(cell + 647), Mathf.Lerp(maxSeparation, 4.5f, cover)));
        }
        foreach (var (key, candidate) in candidates)
        {
            if (!Own(block, candidate.Tree.Point) || HasCloserNeighbor(key, candidate)) continue;
            trees.Add(candidate.Tree);
        }

        bool HasCloserNeighbor(Vector2I key, ParkTreeCandidate candidate)
        {
            for (var dx = -2; dx <= 2; dx++)
            for (var dz = -2; dz <= 2; dz++)
            {
                if (!candidates.TryGetValue(key + new Vector2I(dx, dz), out var neighbor) ||
                    neighbor.Priority < candidate.Priority ||
                    neighbor.Priority == candidate.Priority && neighbor.Tree.Id <= candidate.Tree.Id) continue;
                var separation = Mathf.Max(candidate.Separation, neighbor.Separation);
                if (Flat(neighbor.Tree.Point - candidate.Tree.Point).LengthSquared() < separation * separation) return true;
            }
            return false;
        }
    }

    private static float ParkCanopy(Vector2 point)
    {
        var cell = (point / 29).Floor();
        var fraction = point / 29 - cell;
        var x = Mathf.SmoothStep(0, 1, fraction.X);
        var y = Mathf.SmoothStep(0, 1, fraction.Y);
        var first = Mathf.Lerp(Cover(0, 0), Cover(1, 0), x);
        var second = Mathf.Lerp(Cover(0, 1), Cover(1, 1), x);
        return Mathf.SmoothStep(.22f, .72f, Mathf.Lerp(first, second, y));

        float Cover(int dx, int dy) => (float)Seed(9967L + ((long)cell.X + dx) * 73856093 + ((long)cell.Y + dy) * 19349663);
    }

    internal static double Seed(long id)
    {
        var n = unchecked((uint)id);
        n = unchecked((n ^ n >> 16) * 73244475);
        n = unchecked((n ^ n >> 16) * 73244475);
        return (n ^ n >> 16) / 4294967296.0;
    }

    internal static void AddFences(MapArea[] areas, MapArea[] water, List<(MapWay Way, Vector3[] Points)> barriers,
        List<(string Id, long Way, Vector3 A, Vector3 B)> bridges, StreamRoadside roadside,
        IReadOnlyDictionary<StreamRoadside.Road, StreamRoadside.Join> joins, Rect2 block,
        Func<Vector3, float> height, List<StreetProp> props, StreamJunctions.Crossing[] crossings,
        List<(Vector2 A, Vector2 B)> palaceBankEdges, Func<Vector2, bool> onPalaceBank,
        List<(Vector2 A, Vector2 B)> sinopBankEdges, Rect2 sinopBank,
        MeshTriangles bridgeRailings, CancellationToken token, StreamJunctions.Crossing[]? tramClearance = null,
        IReadOnlyDictionary<long, MapWay>? ways = null, IReadOnlySet<long>? pairedTunnelWays = null)
    {
        var explicitFences = new List<(Vector3 A, Vector3 B)>();
        var establishedFences = new StreamRoadside();
        var embankmentCrossings = tramClearance is { Length: > 0 } ? crossings.Concat(tramClearance).ToArray() : crossings;
        foreach (var (a, b) in palaceBankEdges.Concat(sinopBankEdges).Distinct())
        {
            var start = new Vector3(a.X, 0, a.Y);
            var end = new Vector3(b.X, 0, b.Y);
            var prefix = sinopBank.HasPoint(a.Lerp(b, .5f)) ? "sinop-bank" : "palace-bank";
            var id = FormattableString.Invariant($"{prefix}/{a.X:F2}/{a.Y:F2}");
            AddSection(id, start with { Y = height(start) }, end with { Y = height(end) }, "embankment", 0, 0, 0,
                trimToFences: true);
        }
        foreach (var (way, line) in barriers)
        {
            token.ThrowIfCancellationRequested();
            var fence = Barrier(way)!;
            var taggedHeight = Number(way.Tag("height"), fence == "wall" ? 1.7f : fence == "bridge" ? 1.04f : 1.82f);
            var taggedWidth = Number(way.Tag("width"), fence == "wall" ? .65f : .12f);
            for (var i = 1; i < line.Length; i++)
                AddLine($"osm-fence/{way.Id}/{i}", line[i - 1], line[i], fence,
                    Math.Clamp(taggedHeight, .25f, 25), Math.Clamp(taggedWidth, .05f, 6), explicitSource: true);
        }
        foreach (var area in areas)
        {
            if (area.Tag("leisure") != "park") continue;
            var name = area.Tags.GetValueOrDefault("name:ru", area.Tag("name"));
            if (!ParkName.IsMatch(name) || name.Contains("сквер", StringComparison.OrdinalIgnoreCase)) continue;
            for (var i = 0; i < area.Outer.Length; i++)
                AddLine($"park/{area.Key}/{i}", area.Outer[i], area.Outer[(i + 1) % area.Outer.Length],
                    "park", 0, 0, snap: true);
        }
        foreach (var (id, way, a, b) in bridges.OrderBy(edge => edge.Way).ThenBy(edge => edge.Id, StringComparer.Ordinal))
        {
            var roadBarrier = id.StartsWith("bridge-road-barrier/", StringComparison.Ordinal);
            var mapWay = ways?.GetValueOrDefault(way);
            var metal = mapWay is not null && (mapWay.Tag("bridge:railing") is "metal" or "iron" ||
                BridgeWalkProtection(mapWay) || way is 391285894 or 391285905 ||
                id.StartsWith("tunnel-cut/", StringComparison.Ordinal) && pairedTunnelWays?.Contains(way) == true &&
                mapWay.Tag("name").Contains("Обводного канала", StringComparison.OrdinalIgnoreCase));
            var granite = !roadBarrier && !metal && !NevaBridgeArt.UsesCustomRailing(way);
            AddSection(id, a, b, roadBarrier ? "bridge-road-barrier" : "bridge", roadBarrier ? .64f : 1.04f,
                roadBarrier ? .41f : granite ? .60f : .12f, way, trimToFences: true, granite: granite, slender: metal);
        }

        const float reach = 60;
        var banks = water.Where(StreamWaterfront.IsRiver).ToArray();
        if (banks.Length == 0) return;
        var shores = banks.SelectMany(bank => bank.Holes.Prepend(bank.Outer)
            .SelectMany(ring => ring.Select((a, i) => (A: a, B: ring[(i + 1) % ring.Length], Bank: bank))))
            .Where(s => new Rect2(Flat(s.A), Vector2.Zero).Expand(Flat(s.B)).Grow(reach).Intersects(block))
            .ToArray();
        foreach (var road in roadside.Roads.OrderBy(road => road.Way))
        {
            if (road.Bridge || road.Tunnel || !Own(block.Grow(14), road.A.Lerp(road.B, .5f))) continue;
            if (sinopBank.HasPoint(Flat(road.A.Lerp(road.B, .5f)))) continue;
            var normal = new Vector3(road.Line.Y, 0, -road.Line.X).Normalized();
            var innerSide = joins.GetValueOrDefault(road).Side;
            var left = Bank(road.WalkLeft, 1);
            var right = Bank(road.WalkRight, -1);
            var side = left.Score < right.Score ? left : right;
            if (side.Score >= reach || Math.Abs(left.Score - right.Score) <= .2f) continue;
            if (!roadside.FacesWater(side.A.Lerp(side.B, .5f), side.Shore, road.Way)) continue;
            var bankPoint = Flat(side.Shore);
            if (onPalaceBank(bankPoint) && palaceBankEdges.Any(edge => edge.A.Lerp(edge.B, .5f).DistanceSquaredTo(bankPoint) < 10 * 10))
                continue;
            var tag = FormattableString.Invariant($"bank/{road.Way}/{road.A.X:F2}/{road.A.Z:F2}");
            var railing = side.Water?.Id == 3298176;
            AddSection(tag, side.A, side.B, "embankment", railing ? 1.06f : 0, railing ? .38f : 0,
                road.Way, trimToFences: true, slender: railing);

            (Vector3 A, Vector3 B, Vector3 Shore, float Score, MapArea? Water) Bank(bool walk, int sign)
            {
                if (sign == innerSide) return (default, default, default, float.PositiveInfinity, null);
                var a = road.A + Offset(road.LeftA);
                var b = road.B + Offset(road.LeftB);
                var middle = a.Lerp(b, .5f);
                if (banks.FirstOrDefault(bank => bank.Contains(middle)) is { } covered) return (a, b, middle, 0, covered);
                var best = reach * reach;
                var closest = middle;
                MapArea? found = null;
                foreach (var (start, end, bank) in shores)
                {
                    var edge = Flat(end - start);
                    var squared = edge.LengthSquared();
                    if (squared <= .0001f) continue;
                    var nearest = Flat(start) + edge * Math.Clamp(Flat(middle - start).Dot(edge) / squared, 0, 1);
                    var toBank = nearest - Flat(middle);
                    if (toBank.Dot(Flat(normal * sign)) <= 0 || toBank.LengthSquared() >= best ||
                        !StreamWaterfront.SeparatesLand(nearest, edge, water)) continue;
                    best = toBank.LengthSquared();
                    closest = new Vector3(nearest.X, middle.Y, nearest.Y);
                    found = bank;
                }
                return (a, b, closest, Mathf.Sqrt(best), found);

                Vector3 Offset(Vector3 left) => (left + left.Normalized() * (walk ? 1.48f : .35f)) * sign +
                    Vector3.Up * (walk ? .1f : 0);
            }
        }

        void AddLine(string id, Vector3 a, Vector3 b, string fence, float tall, float wide, bool snap = false, bool explicitSource = false)
        {
            var length = Flat(a).DistanceTo(Flat(b));
            var limits = new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b));
            if (length < .25f || !limits.Grow(3).Intersects(block)) return;
            var count = Math.Max(1, Mathf.CeilToInt(length / 10));
            for (var i = 0; i < count; i++)
            {
                var p = a.Lerp(b, i / (float)count); var q = a.Lerp(b, (i + 1) / (float)count);
                if (!Own(block.Grow(5), p.Lerp(q, .5f))) continue;
                p.Y = height(p);
                q.Y = height(q);
                if (snap)
                {
                    var along = q - p;
                    if (explicitFences.Any(pair => NearExplicit(pair, p.Lerp(q, .5f), along))) continue;
                    p = roadside.SnapParkEdge(p, along);
                    q = roadside.SnapParkEdge(q, along);
                }
                AddSection($"{id}/{i}", p, q, fence, tall, wide, 0, snap, explicitSource, trimToFences: explicitSource);
            }
        }

        void AddSection(string id, Vector3 a, Vector3 b, string fence, float tall, float wide, long skip,
            bool fallback = false, bool explicitSource = false, bool trimToFences = false, bool granite = false,
            bool slender = false)
        {
            if (!new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(3).Intersects(block)) return;
            var part = 0;
            var width = wide > 0 ? wide : .60f;
            foreach (var (p, q) in roadside.FreeSpans(a, b, skip, bridge: fence is "bridge" or "bridge-road-barrier",
                crossings: fence == "embankment" ? embankmentCrossings : crossings,
                margin: fence == "embankment" ? .62f : Math.Max(.22f, wide / 2 + .12f), embankment: fence == "embankment",
                wallTop: fence == "wall" ? (a.Y + tall, b.Y + tall) : null, keepShoulderFence: explicitSource))
            foreach (var (start, end) in trimToFences ? establishedFences.FreeSpans(p, q, explicitSource ? -1 : skip, margin: width / 2) : [(p, q)])
            {
                var piece = part++;
                var center = start.Lerp(end, .5f);
                if (fallback && explicitFences.Any(pair => NearExplicit(pair, center, end - start))) continue;
                var length = Flat(start).DistanceTo(Flat(end));
                if (explicitSource || trimToFences)
                {
                    var left = new Vector3(end.Z - start.Z, 0, start.X - end.X).Normalized() * width / 2;
                    establishedFences.Add(new StreamRoadside.Road(start, end, width / 2, explicitSource ? -1 : skip,
                        false, false, false, false, LeftA: left, LeftB: left));
                }
                if (!Own(block, center)) continue;
                if (explicitSource) explicitFences.Add((start, end));
                var heading = Mathf.Atan2(start.X - end.X, start.Z - end.Z);
                var artisticRailing = fence == "bridge" && !granite && NevaBridgeArt.AddRailing(skip, start, end, tall, bridgeRailings);
                if (!artisticRailing && crossings.Any(crossing => crossing.Covers(center, 1.5f))) continue;
                props.Add(new StreetProp($"{id}/{piece}", fence == "wall" ? "wall" : "fence", fence,
                    ArrayPoint(center), heading, length, end.Y - start.Y, tall, wide, artisticRailing,
                    GraniteParapet: granite, SlenderRailing: slender));
            }
        }
    }

    private static bool NearExplicit((Vector3 A, Vector3 B) line, Vector3 point, Vector3 direction)
    {
        var axis = Flat(line.B - line.A); var offset = Flat(point - line.A);
        if (axis.LengthSquared() < .01f || Math.Abs(axis.Normalized().Dot(Flat(direction).Normalized())) < .85f) return false;
        var t = offset.Dot(axis) / axis.LengthSquared();
        return t >= -.15f && t <= 1.15f && offset.DistanceSquaredTo(axis * Mathf.Clamp(t, 0, 1)) < .85f * .85f;
    }
}
