using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial class StreetMapBuilder
{
    [Flags]
    internal enum LaneTurn { None = 0, Through = 1, Left = 2, Right = 4 }

    internal static bool IsMarkedCrossing(MapPoint node, bool crossingPath) =>
        node.Crossing is not ("no" or "unmarked") && node.CrossingMarkings is not ("no" or "unmarked") &&
        (node.Highway == "crossing" || crossingPath);

    internal static LaneTurn[] LaneTurns(MapWay way, StreamLanes lanes, bool reverse)
    {
        var text = way.Tag(reverse ? "turn:lanes:backward" : "turn:lanes:forward");
        if (text.Length == 0 && lanes.OneWay == (reverse ? -1 : 1)) text = way.Tag("turn:lanes");
        if (text.Length == 0) return [];
        var definitions = text.Split('|');
        if (definitions.Length != (reverse ? lanes.Backward : lanes.Forward)) return [];
        return definitions.Select(ParseLane).ToArray();

        static LaneTurn ParseLane(string definition)
        {
            var result = LaneTurn.None;
            foreach (var value in definition.Split(';'))
            {
                var turn = value.Trim() switch
                {
                    "through" => LaneTurn.Through,
                    "left" or "slight_left" or "sharp_left" => LaneTurn.Left,
                    "right" or "slight_right" or "sharp_right" => LaneTurn.Right,
                    _ => LaneTurn.None
                };
                if (turn == LaneTurn.None) return LaneTurn.None;
                result |= turn;
            }
            return result;
        }
    }

    private static void AddStreetSigns(List<RoadSegment> roads, IEnumerable<MapWay> ways,
        IReadOnlyDictionary<long, MapPoint> points, Rect2 block, StreamRoadside roadside, RoadTapers tapers, Func<Vector3, float> ground,
        MeshTriangles markings, MeshTriangles signs)
    {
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
                    var roadsidePoint = center + direction.Cross(Vector3.Up) * (signWidth / 2 + .69f) - direction * 2.45f;
                    if (!Own(block, roadsidePoint) || roadside.Occupied(roadsidePoint, .27f)) continue;
                    var face = Signpost(roadsidePoint, direction, .66f, .66f, bridge: plan.Bridge);
                    var forward = -direction;
                    var right = direction.Cross(Vector3.Up);
                    Vector3 OnSign(float x, float y, float front = .006f) =>
                        face + right * x + Vector3.Up * y + forward * front;
                    signs.Paint(new Color("#e1e4dd"));
                    LandmarkMesh.Face(signs, OnSign(0, .24f), OnSign(-.255f, -.205f), OnSign(.255f, -.205f), forward);
                    signs.Paint(new Color("#222727"));
                    Stroke(signs, OnSign(-.13f, -.153f, .011f), OnSign(.13f, -.153f, .011f), Vector3.Up, .021f, forward);
                    Stroke(signs, OnSign(-.04f, .045f, .012f), OnSign(.025f, -.066f, .012f),
                        right * .87f - Vector3.Up * .5f, .031f, forward);
                    Stroke(signs, OnSign(.025f, -.065f, .012f), OnSign(-.07f, -.142f, .012f),
                        right * .63f - Vector3.Up * .77f, .024f, forward);
                    Stroke(signs, OnSign(.025f, -.065f, .012f), OnSign(.10f, -.142f, .012f),
                        right * .72f + Vector3.Up * .70f, .024f, forward);
                    LandmarkMesh.Tube(signs, [(OnSign(-.041f, .101f, .012f), .027f), (OnSign(-.041f, .101f, .024f), .027f)]);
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
                    if (!Own(block, center)) return;
                    var offsets = plan.Lanes.Offsets(reverse);
                    var slope = (segment.Profile[sample + 1] - segment.Profile[sample]).Normalized() * (reverse ? -1 : 1);
                    for (int i = 0; i < turns.Length; i++)
                    {
                        var lane = center + across * offsets[i];
                        Arrow(markings, turns[i], lane + Vector3.Up * .045f, across, slope, Vector3.Up, .68f);
                    }
                    var signPoint = center + across * (tapers.PavementWidth(plan, station) / 2 + .75f);
                    if (turns.Length >= 2 && turns.All(turn => turn != LaneTurn.None) && !roadside.Occupied(signPoint, .3f))
                    {
                        var face = Signpost(signPoint, along, turns.Length * .32f + .18f, .64f, plan.Bridge);
                        for (var i = 0; i < turns.Length; i++)
                            Arrow(signs, turns[i], face + across * ((i - (turns.Length - 1) / 2f) * .32f) - along * .006f,
                                across, Vector3.Up, -along, .16f);
                    }
                    return;
                }
            }
        }

        Vector3 Signpost(Vector3 point, Vector3 facing, float width, float height, bool bridge)
        {
            if (!bridge) point.Y = ground(point);
            var right = facing.Cross(Vector3.Up);
            signs.Paint(new Color("#7d8280"));
            signs.Box(point, right * .038f, facing * .038f, 2.82f);
            var center = point + Vector3.Up * 2.65f - facing * .05f;
            Board(center, width, height, new Color("#e1e6e1"));
            Board(center - facing * .004f, width - .035f, height - .035f, new Color("#23599a"));
            return center - facing * .006f;

            void Board(Vector3 at, float w, float h, Color paint)
            {
                var horizontal = right * (w / 2);
                var vertical = Vector3.Up * (h / 2);
                signs.Paint(paint);
                LandmarkMesh.Face(signs, at - horizontal - vertical, at + horizontal - vertical, at + horizontal + vertical, -facing);
                LandmarkMesh.Face(signs, at - horizontal - vertical, at + horizontal + vertical, at - horizontal + vertical, -facing);
            }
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
