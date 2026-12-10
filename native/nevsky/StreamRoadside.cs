using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class StreamRoadside
{
    private const float CellSize = 24;
    private const float BridgeSeamOverlap = .10f;
    private const float SharedPortalOffset = 1.5f;
    private static readonly long[] NovoKamennyDeck = [391285894, 391285905];
    private static readonly long[] SinopQuayRoadway = [23093979, 240315782, 366014218];
    private static readonly Dictionary<(long, long), float> ClearSpanMedianWidths = new()
    {
        // Проезд под Большеохтинским мостом и подходы к обоим порталам.
        [(23093985, 23093997)] = 4.5f,
        [(23093979, 240315782)] = 4.5f,
        [(122282658, 122282659)] = 4.5f
    };
    internal static bool IsSinopQuayRoadway(long way) => Array.IndexOf(SinopQuayRoadway, way) >= 0;
    private readonly Dictionary<Vector2I, List<Road>> cells = new();
    internal List<Road> Roads { get; } = [];

    internal readonly record struct Road(Vector3 A, Vector3 B, float HalfWidth, long Way, bool Bridge, bool Tunnel,
        bool WalkLeft, bool WalkRight, bool OpenCut = false, Vector3 LeftA = default, Vector3 LeftB = default,
        float Station = 0, float LaneHalfWidth = -1, bool Covered = false, bool PortalA = false, bool PortalB = false)
    {
        internal Vector2 Line => Flat(B - A);
        internal Road Slice(float start, float end) => this with
        {
            A = A.Lerp(B, start), B = A.Lerp(B, end),
            LeftA = LeftA.Lerp(LeftB, start), LeftB = LeftA.Lerp(LeftB, end)
        };
        internal Vector3 Nearest(Vector3 point) => A.Lerp(B, Mathf.Clamp(Flat(point - A).Dot(Line) / Line.LengthSquared(), 0, 1));
        internal float HeightOffset(Vector3 point) => point.Y - Mathf.Lerp(A.Y, B.Y, Flat(point - A).Dot(Line) / Line.LengthSquared());
        internal Vector3[] Footprint(float margin)
        {
            var a = LeftA + LeftA.Normalized() * margin;
            var b = LeftB + LeftB.Normalized() * margin;
            return [A - a, A + a, B + b, B - b];
        }
    }

    internal readonly record struct Join(long Other, int Side, Vector3 NearA, Vector3 NearB, Vector3 FarA, Vector3 FarB, bool HasGap);
    internal readonly record struct JoinedSpan(float Start, float End, int Side);
    internal readonly record struct BridgeJoin(Road Near, Road Far, JoinedSpan NearSpan, JoinedSpan FarSpan,
        Vector3 NearA, Vector3 NearB, Vector3 FarA, Vector3 FarB);

    internal static (bool Left, bool Right) Sidewalks(MapWay way)
    {
        var sidewalk = way.Tag("sidewalk");
        var left = sidewalk is "yes" or "both" or "left";
        var right = sidewalk is "yes" or "both" or "right";
        var both = way.Tag("sidewalk:both");
        if (both.Length != 0) left = right = Walkable(both);
        var leftTag = way.Tag("sidewalk:left");
        var rightTag = way.Tag("sidewalk:right");
        if (leftTag.Length != 0) left = Walkable(leftTag);
        if (rightTag.Length != 0) right = Walkable(rightTag);
        var embankment = way.Tag("name").Contains("набережн", StringComparison.OrdinalIgnoreCase);
        return (left || embankment, right || embankment);

        static bool Walkable(string value) => value is not ("no" or "none" or "separate");
    }

    internal static bool Shoulder(MapWay way, bool left)
    {
        var side = way.Tag(left ? "shoulder:left" : "shoulder:right");
        if (side.Length != 0) return side is not ("no" or "none");
        var both = way.Tag("shoulder:both");
        if (both.Length != 0) return both is not ("no" or "none");
        return way.Tag("shoulder") switch
        {
            "left" => left,
            "right" => !left,
            "no" or "none" => false,
            "" => way.Tag("highway") is not ("motorway" or "motorway_link"),
            _ => true
        };
    }

    internal Join? JoinCarriageways(Road road, IReadOnlyDictionary<long, MapWay> ways)
    {
        var way = ways[road.Way];
        var name = way.Tag("name");
        var category = way.Tag("highway");
        var direction = Direction(way);
        if (road.Bridge || road.Tunnel || direction == 0 || name.Length == 0 ||
            category.EndsWith("_link", StringComparison.Ordinal) || way.Tag("tunnel") == "building_passage" ||
            HasDivider(way)) return null;
        var quay = name.Contains("набережн", StringComparison.OrdinalIgnoreCase);
        var pairedEdges = quay || way.Tag("sidewalk:left") == "no" && way.Tag("sidewalk:right") == "separate";
        var maxGap = pairedEdges ? 4.5f : 2;
        var along = road.Line.Normalized() * direction;
        var normal = new Vector2(along.Y, -along.X);
        var nearest = float.PositiveInfinity;
        Join? result = null;
        foreach (var group in Around(road.A.Lerp(road.B, .5f), road.Line.Length() / 2 + road.HalfWidth + 22)
            .Where(other => other.Way != road.Way && other.Bridge == road.Bridge && !other.Tunnel).GroupBy(other => other.Way))
        {
            var otherWay = ways[group.Key];
            var opposite = Direction(otherWay);
            if (opposite == 0 || otherWay.Tag("name") != name || otherWay.Tag("highway") != category ||
                Layer(otherWay) != Layer(way) || otherWay.Tag("tunnel") == "building_passage" || HasDivider(otherWay)) continue;
            var a = Across(road.A);
            var b = Across(road.B);
            if (a == null || b == null) continue;
            var gap = Math.Max(a.Value.Gap, b.Value.Gap);
            if (gap >= nearest) continue;
            nearest = gap;
            result = new Join(group.Key, direction, road.A + road.LeftA * direction, road.B + road.LeftB * direction,
                a.Value.Edge, b.Value.Edge, gap > .01f);

            (Vector3 Edge, float Gap)? Across(Vector3 point)
            {
                (Vector3 Edge, float Gap)? best = null;
                foreach (var other in group)
                {
                    if (other.Line.Normalized().Dot(along) * opposite > (pairedEdges ? -.96f : -.985f)) continue;
                    var t = Mathf.Clamp(Flat(point - other.A).Dot(along) / other.Line.Dot(along), 0, 1);
                    var center = other.A.Lerp(other.B, t);
                    var offset = Flat(center - point);
                    var clearance = offset.Dot(normal) - road.HalfWidth - other.HalfWidth;
                    if (Math.Abs(offset.Dot(along)) > (pairedEdges ? .8f : .25f) ||
                        Math.Abs(center.Y - point.Y) > .25f || clearance < -1.6f || clearance > maxGap ||
                        clearance >= (best?.Gap ?? float.PositiveInfinity)) continue;
                    best = (center + other.LeftA.Lerp(other.LeftB, t) * opposite, clearance);
                }
                return best;
            }
        }
        return result;
    }

    internal IEnumerable<BridgeJoin> BridgeJoins(Road road, IReadOnlyDictionary<long, MapWay> ways,
        IReadOnlyDictionary<long, MapPoint> points, IReadOnlySet<long> bridgeApproaches)
    {
        var way = ways[road.Way];
        var name = way.Tag("name");
        var category = way.Tag("highway");
        var side = Direction(way);
        var quay = IsSinopQuayRoadway(road.Way);
        var sharedDeck = quay ? SinopQuayRoadway :
            Array.IndexOf(NovoKamennyDeck, road.Way) >= 0 ? NovoKamennyDeck : NevaBridgeArt.SharedDeck(road.Way);
        if (road.Tunnel && !(quay && road.OpenCut) || side == 0 || sharedDeck == null && (name.Length == 0 ||
            category.EndsWith("_link", StringComparison.Ordinal) || HasDivider(way))) yield break;

        var along = road.Line.Normalized() * side;
        var normal = new Vector2(along.Y, -along.X);
        var axis = Math.Abs(along.X) > Math.Abs(along.Y) ? Vector2.Right : Vector2.Down;
        var nearA = road.A + road.LeftA * side;
        var nearB = road.B + road.LeftB * side;
        var nearLength = Flat(nearB - nearA).Dot(axis);
        if (Math.Abs(nearLength) < .01f) yield break;
        foreach (var other in Around(road.A.Lerp(road.B, .5f), road.Line.Length() / 2 + road.HalfWidth + 22))
        {
            if (other.Tunnel && !(quay && other.OpenCut) || other.Way == road.Way) continue;
            var otherWay = ways[other.Way];
            var opposite = Direction(otherWay);
            var commonStructure = sharedDeck != null && Array.IndexOf(sharedDeck, other.Way) >= 0 &&
                (other.Bridge || quay || NevaBridgeArt.IsNevskyApproach(other.Way));
            if (commonStructure ? other.Way < road.Way :
                !road.Bridge || (other.Bridge ? other.Way < road.Way : !bridgeApproaches.Contains(other.Way))) continue;
            if (opposite == 0 || other.Line.Normalized().Dot(along) * opposite > -.96f) continue;
            if (!commonStructure && (otherWay.Tag("name") != name || otherWay.Tag("highway") != category ||
                other.Bridge && Layer(otherWay) != Layer(way) || HasDivider(way) || HasDivider(otherWay))) continue;
            if (Flat(other.A - road.A).Dot(normal) <= 0) continue;

            var farA = other.A + other.LeftA * opposite;
            var farB = other.B + other.LeftB * opposite;
            var farStart = Flat(farA - nearA).Dot(axis);
            var farLength = Flat(farB - farA).Dot(axis);
            if (Math.Abs(farLength) < .01f) continue;
            var offset = -farStart / farLength;
            var scale = nearLength / farLength;
            var farOffset = farA.Lerp(farB, offset) - nearA;
            var change = (farB - farA) * scale - (nearB - nearA);
            var start = other.Bridge ? -SeamOverlap(road.A, way.Nodes[0], nearLength) : 0;
            var end = other.Bridge ? 1 + SeamOverlap(road.B, way.Nodes[^1], nearLength) : 1;
            var farMin = other.Bridge ? -SeamOverlap(other.A, otherWay.Nodes[0], farLength) : 0;
            var farMax = other.Bridge ? 1 + SeamOverlap(other.B, otherWay.Nodes[^1], farLength) : 1;
            var heightTolerance = quay ? .45f : commonStructure ? 1.15f : other.Bridge ? .9f : .45f;
            var maxGap = quay ? 8.5f : commonStructure ? 14f : 4.5f;
            if (!Clip(offset, scale, farMin, farMax, ref start, ref end) ||
                !Clip(Flat(farOffset).Dot(normal), Flat(change).Dot(normal), -1.6f, maxGap, ref start, ref end) ||
                !Clip(farOffset.Y, change.Y, -heightTolerance, heightTolerance, ref start, ref end) ||
                (end - start) * Math.Abs(nearLength) < .0001f) continue;

            var farFrom = offset + scale * start;
            var farTo = offset + scale * end;
            yield return new BridgeJoin(road, other,
                new JoinedSpan(Math.Clamp(start, 0, 1), Math.Clamp(end, 0, 1), side),
                new JoinedSpan(Math.Clamp(Math.Min(farFrom, farTo), 0, 1), Math.Clamp(Math.Max(farFrom, farTo), 0, 1), opposite),
                nearA.Lerp(nearB, start), nearA.Lerp(nearB, end), farA.Lerp(farB, farFrom), farA.Lerp(farB, farTo));
        }

        float SeamOverlap(Vector3 end, long node, float length) => Flat(end).DistanceSquaredTo(Flat(points[node].Position)) < .0001f
            ? BridgeSeamOverlap / Math.Abs(length) : 0;
    }

    internal IEnumerable<(BridgeJoin Join, bool ClearSpan)> TunnelJoins(Road road, IReadOnlyDictionary<long, MapWay> ways)
    {
        if (!road.Tunnel || road.Bridge || road.Way == 0) yield break;
        var way = ways[road.Way];
        var side = Direction(way);
        var name = way.Tag("name");
        var category = way.Tag("highway");
        if (side == 0 || name.Length == 0 || category.EndsWith("_link", StringComparison.Ordinal) ||
            way.Tag("tunnel") == "building_passage") yield break;

        var along = road.Line.Normalized();
        var normal = new Vector2(along.Y, -along.X) * side;
        var start = road.A + road.LeftA * side;
        var finish = road.B + road.LeftB * side;
        var length = Flat(finish - start).Dot(along);
        if (length < .02f) yield break;
        foreach (var other in Around(road.A.Lerp(road.B, .5f), length / 2 + road.HalfWidth + 18))
        {
            if (!other.Tunnel || other.Bridge || other.Way <= road.Way || road.OpenCut != other.OpenCut) continue;
            var oppositeWay = ways[other.Way];
            var opposite = Direction(oppositeWay);
            if (opposite == 0 || along.Dot(other.Line.Normalized()) * side * opposite > -.98f ||
                oppositeWay.Tag("name") != name || oppositeWay.Tag("highway") != category ||
                Layer(oppositeWay) != Layer(way) || oppositeWay.Tag("tunnel") == "building_passage") continue;
            if (Flat(other.A - road.A).Dot(normal) < road.HalfWidth) continue;
            var farStart = other.A + other.LeftA * opposite;
            var farFinish = other.B + other.LeftB * opposite;
            var farStationA = Flat(farStart - start).Dot(along);
            var farStationB = Flat(farFinish - start).Dot(along);
            var clearSpan = ClearSpanMedianWidths.TryGetValue((road.Way, other.Way), out var maxGap);
            if (!clearSpan) maxGap = 3.2f;
            var farReversed = farStationA > farStationB;
            var farFrom = Math.Min(farStationA, farStationB);
            var farTo = Math.Max(farStationA, farStationB);
            var sharedStart = clearSpan && road.PortalA && (farReversed ? other.PortalB : other.PortalA) &&
                Math.Abs(farFrom) <= SharedPortalOffset;
            var sharedEnd = clearSpan && road.PortalB && (farReversed ? other.PortalA : other.PortalB) &&
                Math.Abs(farTo - length) <= SharedPortalOffset;
            var from = sharedStart ? 0 : Math.Max(0, farFrom);
            var to = sharedEnd ? length : Math.Min(length, farTo);
            if (to - from < (clearSpan ? .001f : .025f)) continue;
            var nearA = start.Lerp(finish, from / length);
            var nearB = start.Lerp(finish, to / length);
            var t0 = sharedStart ? (farReversed ? 1f : 0f) : FarFraction(from);
            var t1 = sharedEnd ? (farReversed ? 0f : 1f) : FarFraction(to);
            var farA = farStart.Lerp(farFinish, t0);
            var farB = farStart.Lerp(farFinish, t1);
            if (!Fits(nearA, farA, maxGap) || !Fits(nearB, farB, maxGap)) continue;
            yield return (new BridgeJoin(road, other, new JoinedSpan(from / length, to / length, side),
                new JoinedSpan(Math.Min(t0, t1), Math.Max(t0, t1), opposite), nearA, nearB, farA, farB), clearSpan);

            float FarFraction(float station) => Math.Clamp((station - farStationA) / (farStationB - farStationA), 0, 1);
        }

        bool Fits(Vector3 a, Vector3 b, float maxGap)
        {
            var gap = Flat(b - a).Dot(normal);
            return gap >= -.15f && gap <= maxGap && Math.Abs(b.Y - a.Y) <= .63f;
        }
    }

    private static int Direction(MapWay way) => way.Tag("oneway") switch
    {
        "yes" or "1" or "true" => 1,
        "-1" => -1,
        _ => 0
    };
    private static string Layer(MapWay way) => way.Tag("layer") is "" ? "0" : way.Tag("layer");
    private static bool HasDivider(MapWay way) => way.Tag("divider") is "yes" or "median" or "grass" or "barrier";

    internal void Add(Road road)
    {
        if (road.Line.LengthSquared() < .01f) return;
        Roads.Add(road);
        var margin = Vector2.One * (road.HalfWidth + 18);
        var a = Flat(road.A); var b = Flat(road.B);
        var min = Key(a.Min(b) - margin); var max = Key(a.Max(b) + margin);
        for (var x = min.X; x <= max.X; x++)
        for (var z = min.Y; z <= max.Y; z++)
        {
            var key = new Vector2I(x, z);
            if (!cells.TryGetValue(key, out var roads)) cells[key] = roads = [];
            roads.Add(road);
        }
    }

    internal IReadOnlyList<Road> At(Vector3 point) => cells.TryGetValue(Key(Flat(point)), out var roads) ? roads : [];

    internal float ClearGroundUnderBridge(Vector3 point, float ground)
    {
        var roads = At(point);
        var overhead = float.PositiveInfinity;
        foreach (var road in roads)
        {
            if (!road.Bridge) continue;
            var nearest = road.Nearest(point);
            var reach = road.HalfWidth + 6;
            if (Flat(point - nearest).LengthSquared() > reach * reach) continue;
            overhead = Math.Min(overhead, nearest.Y);
        }
        var result = ground;
        foreach (var road in roads)
        {
            if (road.Bridge || road.Tunnel && !road.OpenCut) continue;
            if (!road.Covered && !float.IsFinite(overhead)) continue;
            var nearest = road.Nearest(point);
            if (overhead - nearest.Y < 3.4f || nearest.Y >= ground) continue;
            var distance = Flat(point - nearest).Length();
            var edge = road.HalfWidth + (road.Covered ? 9f : road.WalkLeft || road.WalkRight ? 3.8f : 1.6f);
            var slope = road.Covered ? 7f : 3f;
            if (distance > edge + slope) continue;
            result = Math.Min(result, Mathf.Lerp(nearest.Y + .08f, ground, Mathf.SmoothStep(edge, edge + slope, distance)));
        }
        return result;
    }

    internal void AddTerrain(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c)
    {
        var roads = At((a + b + c) / 3);
        var bounds = new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Expand(Flat(c));
        var low = Math.Min(a.Y, Math.Min(b.Y, c.Y));
        var high = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        List<List<Vector3>>? polygons = null;
        foreach (var road in roads)
        {
            var below = road.Bridge ? .57f : road.Tunnel ? .28f : .07f;
            var ceiling = road.Tunnel && !road.OpenCut ? StreetMapBuilder.TunnelClearance - .05f : float.PositiveInfinity;
            if (high < Math.Min(road.A.Y, road.B.Y) - below || low > Math.Max(road.A.Y, road.B.Y) + ceiling) continue;
            var margin = road.Bridge ? .15f : road.Tunnel ? StreetMapBuilder.TunnelCutOffset : 0;
            var width = Math.Max(road.LeftA.Length(), road.LeftB.Length()) + margin;
            if (!new Rect2(Flat(road.A), Vector2.Zero).Expand(Flat(road.B)).Grow(width).Intersects(bounds)) continue;
            var footprint = road.Footprint(margin);
            var remainder = new List<List<Vector3>>();
            foreach (var polygon in polygons ?? [[a, b, c]])
            {
                var inside = StreamMeshClip.Keep(polygon, p => road.HeightOffset(p) + below, remainder);
                if (float.IsFinite(ceiling))
                    inside = StreamMeshClip.Keep(inside, p => ceiling - road.HeightOffset(p), remainder);
                StreamMeshClip.Convex(inside, footprint, remainder);
            }
            if (remainder.Count == 0) return;
            polygons = remainder;
        }
        if (polygons == null) mesh.Add(a, b, c, true);
        else foreach (var polygon in polygons) mesh.Polygon(polygon, true);
    }

    internal IEnumerable<Road> Around(Vector3 point, float distance)
    {
        var min = Key(Flat(point) - Vector2.One * distance);
        var max = Key(Flat(point) + Vector2.One * distance);
        var seen = new HashSet<Road>();
        for (var x = min.X; x <= max.X; x++)
        for (var z = min.Y; z <= max.Y; z++)
            if (cells.TryGetValue(new Vector2I(x, z), out var candidates))
                foreach (var road in candidates)
                    if (seen.Add(road)) yield return road;
    }

    internal bool Occupied(Vector3 point, float margin, long skip = 0)
    {
        foreach (var road in At(point))
        {
            if (road.Tunnel || road.Way == skip) continue;
            var nearest = road.Nearest(point);
            if (Math.Abs(nearest.Y - point.Y) < 2 && Flat(nearest - point).Length() < road.HalfWidth + margin) return true;
        }
        return false;
    }

    internal bool LampBlocksRoad(Vector3 foot, float height)
    {
        foreach (var road in At(foot))
        {
            var surface = road.Nearest(foot).Y;
            if (foot.Y > surface + 2.5f || foot.Y + height < surface - .08f) continue;
            var probe = foot with { Y = surface };
            if (CoveredFootprint(probe, probe, road, .18f, float.PositiveInfinity, out _, out _)) return true;
        }
        return false;
    }

    internal bool PierBlocksRoad(Vector3 center, Vector3 along, float depth, float breadth, float bottom, float top)
    {
        foreach (var road in At(center))
        {
            if (road.Tunnel && !road.OpenCut) continue;
            var surface = road.Nearest(center).Y;
            if (surface < bottom - .5f || surface >= top + .1f) continue;
            var axis = road.Line.Normalized();
            var parallel = Mathf.Abs(axis.Dot(Flat(along)));
            var cross = Mathf.Abs(axis.Cross(Flat(along)));
            var width = depth * cross + breadth * parallel;
            var reach = depth * parallel + breadth * cross + .38f;
            var probe = center with { Y = surface };
            var offset = new Vector3(axis.X, 0, axis.Y) * reach;
            if (CoveredFootprint(probe - offset, probe + offset, road, width + .38f, float.PositiveInfinity, out _, out _))
                return true;
        }
        return false;
    }

    internal Vector3? SignSite(Vector3 station, Vector3 outward, float halfWidth,
        IReadOnlyList<StreamJunctions.Crossing> crossings, Func<Vector3, float> ground, bool bridge, bool allowShift = true)
    {
        foreach (var ahead in allowShift ? new[] { 0f, -1.35f, 1.35f } : new[] { 0f })
        foreach (var margin in new[] { .69f, 1.05f, 1.48f, 1.95f })
        {
            if (bridge && margin > 1.48f) break;
            var spot = station + outward * (halfWidth + margin) + outward.Cross(Vector3.Up) * ahead;
            if (crossings.Any(crossing => crossing.Covers(spot, .9f)) ||
                At(spot).Any(road => Math.Abs(road.Nearest(spot).Y - spot.Y) < .85f &&
                    CoveredFootprint(spot, spot, road, .38f, float.PositiveInfinity, out _, out _))) continue;
            return spot with { Y = bridge ? spot.Y + .10f : ground(spot) };
        }
        return null;
    }

    internal float? RoadHeightAt(Vector3 point, bool bridge, Vector3? guide = null, float margin = .04f)
    {
        float? height = null;
        var distance = float.PositiveInfinity;
        foreach (var road in At(point))
        {
            if (road.Bridge != bridge || road.Tunnel ||
                guide is { } along && Math.Abs(Flat(along).Dot(road.Line.Normalized())) < .83f ||
                !MapArea.Inside(road.Footprint(margin), point)) continue;
            var nearest = road.Nearest(point);
            var gap = Flat(point - nearest).LengthSquared();
            if (gap >= distance) continue;
            distance = gap;
            height = nearest.Y;
        }
        return height;
    }

    internal Vector3 SnapParkEdge(Vector3 point, Vector3 along)
    {
        var direction = Flat(along).Normalized();
        var closest = float.PositiveInfinity;
        var result = point;
        foreach (var road in At(point))
        {
            if (road.Bridge || road.Tunnel || Math.Abs(road.Line.Normalized().Dot(direction)) < .8f) continue;
            var relative = Flat(point - road.A);
            var t = relative.Dot(road.Line) / road.Line.LengthSquared();
            if (t < 0 || t > 1) continue;
            var projected = road.A.Lerp(road.B, t);
            var distance = Flat(point - projected).Length();
            if (distance > road.HalfWidth + 1.8f || distance >= closest) continue;
            var normal = new Vector2(road.Line.Y, -road.Line.X).Normalized();
            var left = normal.Dot(relative) > 0;
            var sidewalk = left ? road.WalkLeft : road.WalkRight;
            var offset = road.HalfWidth + (sidewalk ? 1.58f : .40f);
            var p = new Vector3(normal.X, 0, normal.Y) * (left ? offset : -offset);
            closest = distance;
            result = projected + p + Vector3.Up * (sidewalk ? .1f : 0);
        }
        return result;
    }

    internal bool FacesWater(Vector3 bank, Vector3 shore, long way) =>
        !Around(bank.Lerp(shore, .5f), Flat(shore - bank).Length() / 2 + 2).Any(road => road.Way != way && !road.Tunnel &&
            Covered(bank, shore with { Y = bank.Y }, road, road.HalfWidth + .25f, 1.5f, out _, out _));

    internal IEnumerable<(Vector3 A, Vector3 B)> FreeSpans(Vector3 a, Vector3 b, long skip = 0, bool bridge = false,
        IReadOnlyList<StreamJunctions.Crossing>? crossings = null, float margin = .22f, bool embankment = false,
        float minLength = .25f, (float A, float B)? wallTop = null, bool keepShoulderFence = false)
    {
        List<(float Start, float End)> spans = [(0, 1)];
        var delta = b - a;
        foreach (var road in At(a.Lerp(b, .5f)))
        {
            if (road.Tunnel && !road.OpenCut && wallTop == null || road.Way == skip) continue;
            var bridgeEdge = bridge && skip != 0;
            var clearance = road.Bridge && (embankment || bridge && !bridgeEdge) ? 1.55f : margin;
            var tolerance = road.Bridge && embankment ? float.PositiveInfinity : road.Bridge && bridge && !bridgeEdge ? 1.25f : .75f;
            var footprint = road;
            if (keepShoulderFence && road.LaneHalfWidth > 0 && road.LaneHalfWidth < road.HalfWidth)
            {
                var scale = road.LaneHalfWidth / road.HalfWidth;
                footprint = road with { HalfWidth = road.LaneHalfWidth, LeftA = road.LeftA * scale, LeftB = road.LeftB * scale };
            }
            if (CoveredFootprint(a, b, footprint, clearance, tolerance, out var lo, out var hi, wallTop)) Cut(lo, hi);
            if (spans.Count == 0) yield break;
        }
        if (crossings != null)
            foreach (var crossing in crossings)
            {
                var bounds = new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(margin);
                if (!bounds.Intersects(crossing.Bounds)) continue;
                float lo = 0, hi = 1;
                var heightA = a.Y - crossing.HeightAt(a);
                var heightB = b.Y - crossing.HeightAt(b);
                var covered = Clip(heightA, heightB - heightA, -.75f, .75f, ref lo, ref hi);
                for (var i = 0; covered && i < crossing.Polygon.Length; i++)
                {
                    var start = crossing.Polygon[i];
                    var side = Flat(crossing.Polygon[(i + 1) % crossing.Polygon.Length] - start).Normalized();
                    covered = Clip(side.Cross(Flat(a - start)), side.Cross(Flat(delta)), -margin, float.PositiveInfinity, ref lo, ref hi);
                }
                if (covered) Cut(lo, hi);
                if (spans.Count == 0) yield break;
            }
        foreach (var span in spans)
            if ((span.End - span.Start) * Flat(delta).Length() > minLength)
                yield return (a + delta * span.Start, a + delta * span.End);

        void Cut(float lo, float hi)
        {
            var keep = new List<(float, float)>(spans.Count + 1);
            foreach (var (start, end) in spans)
            {
                if (hi <= start || lo >= end) keep.Add((start, end));
                else
                {
                    if (lo > start) keep.Add((start, lo));
                    if (hi < end) keep.Add((hi, end));
                }
            }
            spans = keep;
        }
    }

    private static bool CoveredFootprint(Vector3 a, Vector3 b, Road road, float margin, float tolerance,
        out float lo, out float hi, (float A, float B)? wallTop = null)
    {
        if (road.LeftA == Vector3.Zero || road.LeftB == Vector3.Zero)
            return Covered(a, b, road, road.HalfWidth + margin, tolerance, out lo, out hi);
        lo = 0;
        hi = 1;
        var offsetA = road.HeightOffset(a);
        var offsetB = road.HeightOffset(b);
        if (wallTop is { } top)
        {
            var topA = offsetA + top.A - a.Y;
            var topB = offsetB + top.B - b.Y;
            if (!Clip(offsetA, offsetB - offsetA, float.NegativeInfinity, 2.5f, ref lo, ref hi) ||
                !Clip(topA, topB - topA, -.08f, float.PositiveInfinity, ref lo, ref hi)) return false;
        }
        else if (!Clip(offsetA, offsetB - offsetA, -tolerance, tolerance, ref lo, ref hi)) return false;
        var polygon = road.Footprint(margin);
        var delta = Flat(b - a);
        for (var i = 0; i < polygon.Length; i++)
        {
            var start = polygon[i];
            var edge = Flat(polygon[(i + 1) % polygon.Length] - start).Normalized();
            if (!Clip(edge.Cross(Flat(a - start)), edge.Cross(delta), 0, float.PositiveInfinity, ref lo, ref hi)) return false;
        }
        return true;
    }

    private static bool Covered(Vector3 a, Vector3 b, Road road, float width, float tolerance, out float lo, out float hi)
    {
        var along = road.Line.Normalized();
        var side = new Vector2(along.Y, -along.X);
        var center = Flat(a - road.A);
        var delta = b - a;
        var flat = Flat(delta);
        var roadSlope = (road.B.Y - road.A.Y) / road.Line.Length();
        var difference = a.Y - road.A.Y - center.Dot(along) * roadSlope;
        lo = 0;
        hi = 1;
        return Clip(center.Dot(along), flat.Dot(along), -.18f, road.Line.Length() + .18f, ref lo, ref hi) &&
            Clip(center.Dot(side), flat.Dot(side), -width, width, ref lo, ref hi) &&
            Clip(difference, delta.Y - flat.Dot(along) * roadSlope, -tolerance, tolerance, ref lo, ref hi);
    }

    private static bool Clip(float position, float velocity, float min, float max, ref float lo, ref float hi)
    {
        if (Math.Abs(velocity) < .00001f) return position >= min && position <= max;
        var a = (min - position) / velocity; var b = (max - position) / velocity;
        lo = Math.Max(lo, Math.Min(a, b)); hi = Math.Min(hi, Math.Max(a, b));
        return lo < hi;
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
    private static Vector2I Key(Vector2 p) => new(Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Y / CellSize));
}
