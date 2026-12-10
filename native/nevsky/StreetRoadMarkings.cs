using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial class StreetMapBuilder
{
    [Flags]
    internal enum LaneTurn { None = 0, Through = 1, Left = 2, Right = 4, Reverse = 8 }

    internal static bool IsMarkedCrossing(MapPoint node, bool crossingPath) =>
        node.Crossing is not ("no" or "unmarked") && node.CrossingMarkings is not ("no" or "unmarked") &&
        (node.Highway == "crossing" || crossingPath);

    internal static LaneTurn[] LaneTurns(MapWay way, StreamLanes lanes, bool reverse, bool includeReverse = false)
    {
        var text = way.Tag(reverse ? "turn:lanes:backward" : "turn:lanes:forward");
        if (text.Length == 0 && lanes.OneWay == (reverse ? -1 : 1)) text = way.Tag("turn:lanes");
        if (text.Length == 0) return [];
        var definitions = text.Split('|');
        if (definitions.Length != (reverse ? lanes.Backward : lanes.Forward)) return [];
        return definitions.Select(ParseLane).ToArray();

        LaneTurn ParseLane(string definition)
        {
            var result = LaneTurn.None;
            foreach (var value in definition.Split(';'))
            {
                var turn = value.Trim() switch
                {
                    "through" => LaneTurn.Through,
                    "left" or "slight_left" or "sharp_left" => LaneTurn.Left,
                    "right" or "slight_right" or "sharp_right" => LaneTurn.Right,
                    "reverse" when includeReverse => LaneTurn.Reverse,
                    _ => LaneTurn.None
                };
                if (turn == LaneTurn.None) return LaneTurn.None;
                result |= turn;
            }
            return result;
        }
    }

    private static Dictionary<(long Way, bool Reverse), Vector3?> AddStreetSigns(List<RoadSegment> roads, IEnumerable<MapWay> ways,
        IReadOnlyDictionary<long, MapPoint> points, Rect2 block, StreamRoadside roadside, RoadTapers tapers, Func<Vector3, float> ground,
        IReadOnlyList<StreamJunctions.Crossing> crossings, MeshTriangles markings, MeshTriangles signs, List<StreetProp> props)
    {
        var gantryLights = new Dictionary<(long Way, bool Reverse), Vector3?>();
        var paths = ways.Where(way => way.Tag("footway") == "crossing" && way.Tag("crossing") is not ("no" or "unmarked") &&
            way.Tag("crossing:markings") is not ("no" or "unmarked")).SelectMany(way => way.Nodes).ToHashSet();
        var visited = new HashSet<(long Way, long Node)>();
        foreach (var segment in roads)
        {
            var plan = segment.Plan;
            if (plan.Tunnel || plan.Way.Tag("highway") is "motorway" or "motorway_link") continue;
            Crossing(segment.Index, segment.Profile[0], segment.Profile[1] - segment.Profile[0]);
            Crossing(segment.Index + 1, segment.Profile[^1], segment.Profile[^1] - segment.Profile[^2]);

            void Crossing(int index, Vector3 center, Vector3 heading)
            {
                var id = plan.Way.Nodes[index];
                if (!points.TryGetValue(id, out var node) || !IsMarkedCrossing(node, paths.Contains(id))) return;
                var station = plan.Station[index];
                var width = tapers.PavementWidth(plan, station);
                if (!block.Grow(width / 2 + 3).HasPoint(Flat(center)) || !visited.Add((plan.Way.Id, id))) return;
                var along = (heading with { Y = 0 }).Normalized();
                if (along == Vector3.Zero) return;
                var across = along.Cross(Vector3.Up);
                var half = width / 2;
                var stripes = Mathf.Max(3, Mathf.RoundToInt(width));
                for (var stripe = 0; stripe < stripes; stripe++)
                {
                    var side = -half + width * (stripe + .5f) / stripes;
                    var at = center + across * side;
                    var offset = across * (width / stripes * .24f);
                    var length = along * 1.8f;
                    markings.ClipQuad(OnRoad(at - offset - length), OnRoad(at + offset - length),
                        OnRoad(at + offset + length), OnRoad(at - offset + length), block);
                }
                foreach (var direction in new[] { along, -along })
                {
                    var signWidth = tapers.PavementWidth(plan, station - direction.Dot(along) * 2.45f);
                    if (roadside.SignSite(center - direction * 2.45f, direction.Cross(Vector3.Up), signWidth / 2,
                            crossings, ground, plan.Bridge) is not { } roadsidePoint || !Own(block, roadsidePoint)) continue;
                    var side = direction.Dot(along) > 0 ? 1 : -1;
                    props.Add(new StreetProp($"crossing/{plan.Way.Id}/{id}/{side}", "crossing-sign", null,
                        ArrayPoint(roadsidePoint), Mathf.Atan2(-direction.X, -direction.Z), 0, 0));
                }

                Vector3 OnRoad(Vector3 p) => p with
                {
                    Y = (roadside.RoadHeightAt(p, plan.Bridge, along, .13f) ?? center.Y) + .043f
                };
            }
        }

        foreach (var group in roads.Where(segment => !segment.Plan.Tunnel).GroupBy(segment => segment.Plan.Way.Id))
        {
            var plan = group.First().Plan;
            if (plan.Way.Tag("lane_markings") == "no" || plan.Lanes.Shared) continue;
            DrawApproach(false);
            DrawApproach(true);

            void DrawApproach(bool reverse)
            {
                var turns = LaneTurns(plan.Way, plan.Lanes, reverse);
                if (!turns.Any(turn => turn != LaneTurn.None && turn != LaneTurn.Through)) return;
                var distance = Mathf.Min(12, plan.Station[^1] * .33f);
                if (distance < 3.2f) return;
                var station = reverse ? distance : plan.Station[^1] - distance;
                foreach (var segment in group)
                {
                    var from = plan.Station[segment.Index];
                    var to = plan.Station[segment.Index + 1];
                    if (station < from || station > to) continue;
                    var along = (segment.Profile[^1] - segment.Profile[0]) with { Y = 0 };
                    along = along.Normalized() * (reverse ? -1 : 1);
                    var across = along.Cross(Vector3.Up);
                    var index = (station - from) / (to - from) * (segment.Profile.Length - 1);
                    var sample = Math.Min((int)index, segment.Profile.Length - 2);
                    var center = segment.Profile[sample].Lerp(segment.Profile[sample + 1], index - sample);
                    var offsets = plan.Lanes.Offsets(reverse);
                    var width = tapers.PavementWidth(plan, station);
                    var own = Own(block, center);
                    if (turns.Length >= 3 && turns.All(turn => turn != LaneTurn.None) &&
                        (plan.Way.Id == 552641799 || plan.Way.Tag("traffic_sign:support") == "gantry") &&
                        FindGantry(center, along, across, width, offsets, turns, plan.Bridge) is { } light)
                        gantryLights[(plan.Way.Id, reverse)] = light;
                    if (!own) return;
                    var slope = (segment.Profile[sample + 1] - segment.Profile[sample]).Normalized() * (reverse ? -1 : 1);
                    for (int i = 0; i < turns.Length; i++)
                    {
                        var lane = center + across * offsets[i];
                        Arrow(markings, turns[i], lane + Vector3.Up * .045f, across, slope, Vector3.Up, .68f);
                    }
                    if (!gantryLights.ContainsKey((plan.Way.Id, reverse)) && turns.Length >= 2 &&
                        turns.All(turn => turn != LaneTurn.None) &&
                        roadside.SignSite(center, across, width / 2, crossings, ground, plan.Bridge) is { } signPoint &&
                        Own(block, signPoint))
                    {
                        var face = Signpost(signs, signPoint, along, turns.Length * .32f + .18f, .64f, false);
                        for (var i = 0; i < turns.Length; i++)
                            Arrow(signs, turns[i], face + across * ((i - (turns.Length - 1) / 2f) * .32f) - along * .006f,
                                across, Vector3.Up, -along, .16f);
                    }
                    return;
                }
            }
        }
        return gantryLights;

        Vector3? FindGantry(Vector3 station, Vector3 along, Vector3 across, float width, float[] offsets, LaneTurn[] turns,
            bool bridge)
        {
            foreach (var setback in new[] { 0f, 2.4f, 4.8f, 7.2f })
            {
                var center = station - along * setback;
                if (roadside.SignSite(center, across, width / 2 + .32f, crossings, ground, bridge, allowShift: false) is { } right &&
                    roadside.SignSite(center, -across, width / 2 + .32f, crossings, ground, bridge, allowShift: false) is { } left)
                    return AddGantry(center, along, across, offsets, turns, left, right);
            }
            return null;
        }

        Vector3 AddGantry(Vector3 center, Vector3 along, Vector3 across, float[] offsets, LaneTurn[] turns,
            Vector3 left, Vector3 right)
        {
            var top = Math.Max(Math.Max(left.Y, right.Y), center.Y) + 5.85f;
            var beamCenter = ((left + right) / 2) with { Y = top };
            if (Own(block, center))
            {
                signs.Paint(new Color("#4b5454"));
                foreach (var support in new[] { left, right })
                    signs.Box(support, across * .093f, along * .093f, top - support.Y + .09f);
                var span = across * (left.DistanceTo(right) / 2);
                signs.Box(beamCenter, span, along * .10f, .16f);
                signs.Box(beamCenter - Vector3.Up * .42f, span, along * .07f, .10f);
                for (var i = 1; i < 10; i++)
                    signs.Box(left.Lerp(right, i / 10f) with { Y = top - .38f }, across * .047f, along * .047f, .44f);
                for (var i = 0; i < turns.Length; i++)
                {
                    var board = (center + across * offsets[i] - along * .13f) with { Y = top - .15f };
                    SignBoard(signs, board, .67f, .67f, new Color("#e1e6e1"), along);
                    SignBoard(signs, board - along * .004f, .632f, .632f, new Color("#23599a"), along);
                    Arrow(signs, turns[i], board - along * .009f, across, Vector3.Up, -along, .21f);
                }
            }
            return (center - along * .25f) with { Y = top - .15f };
        }

    }

    internal static SurfaceData CrossingSign()
    {
        var mesh = new MeshTriangles();
        var face = Signpost(mesh, Vector3.Zero, Vector3.Forward, .78f, .78f, true);
        PedestrianSymbol(mesh, face, Vector3.Forward);
        var reverse = face + Vector3.Forward * .021f;
        SignBoard(mesh, reverse - Vector3.Forward * .006f, .78f, .78f, new Color("#dbe64f"), Vector3.Back);
        SignBoard(mesh, reverse - Vector3.Forward * .002f, .66f, .66f, new Color("#23599a"), Vector3.Back);
        PedestrianSymbol(mesh, reverse, Vector3.Back);
        return mesh.Finish();
    }

    private static Vector3 Signpost(MeshTriangles signs, Vector3 point, Vector3 facing, float width, float height, bool crossing)
    {
        var right = facing.Cross(Vector3.Up);
        signs.Paint(new Color("#7d8280"));
        signs.Box(point, right * .038f, facing * .038f, 2.82f);
        var center = point + Vector3.Up * 2.65f - facing * .05f;
        SignBoard(signs, center, width, height, new Color(crossing ? "#dbe64f" : "#e1e6e1"), facing);
        var rim = crossing ? .12f : .035f;
        SignBoard(signs, center - facing * .004f, width - rim, height - rim, new Color("#23599a"), facing);
        return center - facing * .006f;
    }

    private static void SignBoard(MeshTriangles signs, Vector3 at, float width, float height, Color paint, Vector3 facing)
    {
        var horizontal = facing.Cross(Vector3.Up) * (width / 2);
        var vertical = Vector3.Up * (height / 2);
        signs.Paint(paint);
        LandmarkMesh.Face(signs, at - horizontal - vertical, at + horizontal - vertical, at + horizontal + vertical, -facing);
        LandmarkMesh.Face(signs, at - horizontal - vertical, at + horizontal + vertical, at - horizontal + vertical, -facing);
    }

    private static void PedestrianSymbol(MeshTriangles mesh, Vector3 origin, Vector3 heading)
    {
        var right = heading.Cross(Vector3.Up);
        var outward = -heading;
        Vector3 At(Vector2 p, float depth) => origin + right * p.X + Vector3.Up * p.Y + outward * depth;

        mesh.Paint(new Color("#f0efe7"));
        LandmarkMesh.Face(mesh, At(new Vector2(0, .267f), .003f), At(new Vector2(-.274f, -.209f), .003f),
            At(new Vector2(.274f, -.209f), .003f), outward);
        mesh.Paint(new Color("#15191b"));
        for (var i = -2; i <= 2; i++)
        {
            var x = i * .066f;
            Fill([new(x - .018f, -.194f), new(x + .018f, -.194f),
                new(x * .75f + .013f, -.177f), new(x * .75f - .013f, -.177f)]);
        }
        Fill([new(-.051f, .088f), new(-.009f, .064f), new(.021f, .024f), new(.062f, .010f),
            new(.061f, -.016f), new(.003f, -.006f), new(-.024f, .023f), new(-.016f, -.021f),
            new(.035f, -.074f), new(.096f, -.143f), new(.074f, -.164f), new(.008f, -.107f),
            new(-.027f, -.072f), new(-.066f, -.149f), new(-.102f, -.155f), new(-.062f, -.057f),
            new(-.067f, .037f), new(-.09f, -.007f), new(-.102f, -.039f), new(-.123f, -.031f),
            new(-.108f, .016f), new(-.079f, .075f)]);
        var head = new Vector2(-.037f, .127f);
        for (var i = 0; i < 12; i++)
        {
            var a = Vector2.FromAngle(Mathf.Tau * i / 12) * .029f;
            var b = Vector2.FromAngle(Mathf.Tau * (i + 1) / 12) * .029f;
            LandmarkMesh.Face(mesh, At(head, .007f), At(head + a, .007f), At(head + b, .007f), outward);
        }

        void Fill(Vector2[] outline)
        {
            var indices = Geometry2D.TriangulatePolygon(outline);
            for (var i = 0; i < indices.Length; i += 3)
                LandmarkMesh.Face(mesh, At(outline[indices[i]], .007f), At(outline[indices[i + 1]], .007f),
                    At(outline[indices[i + 2]], .007f), outward);
        }
    }

    private static void Arrow(MeshTriangles mesh, LaneTurn options, Vector3 center, Vector3 across,
        Vector3 along, Vector3 front, float scale)
    {
        if (options == LaneTurn.None) return;
        if (front != Vector3.Up) mesh.Paint(new Color("#eef3e9"));
        var stem = center - along * scale;
        var fork = center + along * (scale * .17f);
        Stroke(mesh, stem, fork, across, scale * .11f, front);
        if ((options & LaneTurn.Through) != 0) Branch(along, across, .88f);
        if ((options & LaneTurn.Left) != 0) Branch(-across, along, .82f);
        if ((options & LaneTurn.Right) != 0) Branch(across, along, .82f);

        void Branch(Vector3 direction, Vector3 normal, float reach)
        {
            var tip = fork + direction * (scale * reach);
            var basePoint = tip - direction * (scale * .37f);
            Stroke(mesh, fork, basePoint, normal, scale * .11f, front);
            LandmarkMesh.Face(mesh, tip, basePoint - normal * (scale * .22f), basePoint + normal * (scale * .22f), front);
        }
    }

    private static void Stroke(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 across, float width, Vector3 front)
    {
        var edge = across * width / 2;
        LandmarkMesh.Face(mesh, a - edge, a + edge, b + edge, front);
        LandmarkMesh.Face(mesh, a - edge, b + edge, b - edge, front);
    }
}
