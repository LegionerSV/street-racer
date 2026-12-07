using System;
using System.Collections.Generic;
using Godot;
using static LandmarkMesh;

internal static class FortressWallsArt
{
    internal const long Fortress = 227969;
    internal const long NikolskayaCurtain = 13084741;
    internal const long PetrovskyAccess = 67241349;
    private static readonly Color Granite = new("#94877a");
    private static readonly Color Brick = new("#936655");
    // OSM 67241349, 67241364, 67241362 и 373635641.
    private static readonly (double Lat, double Lon)[] Access =
    [
        (59.9507412, 30.3198911), (59.9507614, 30.3199788), (59.9508168, 30.3203535), (59.9508277, 30.3204223),
        (59.9509218, 30.3209244), (59.9509850, 30.3212419), (59.9510141, 30.3213631), (59.9510897, 30.3215817),
        (59.9511251, 30.3216505), (59.9512547, 30.3217688), (59.9514074, 30.3218970), (59.9514246, 30.3219080),
        (59.9526299, 30.3226730)
    ];

    internal static bool Replaces(MapArea area) => area.Id is Fortress or 2594679 or 2594690;
    internal static float Height(MapArea area) => area.Id == Fortress ? 10.45f : 9.19f;
    internal static Vector3[] AccessPoints(CityData city, Func<float, float, float> roadHeight) => Array.ConvertAll(Access, item =>
    {
        var point = city.ToLocal(item.Lat, item.Lon);
        return point with { Y = roadHeight(point.X, point.Z) + .17f };
    });

    internal static void AddAccess(CityData city, Rect2 block, Func<float, float, float> roadHeight,
        List<StreamBuildingCuts.Passage> passages, MeshTriangles paving, MeshTriangles structure)
    {
        var first = city.ToLocal(Access[0].Lat, Access[0].Lon);
        var last = city.ToLocal(Access[^1].Lat, Access[^1].Lon);
        var path = AccessPoints(city, roadHeight);
        AddArch(0, 3, 4.25f, 4.05f);
        AddArch(8, 11, 4.10f, 3.95f);
        if (!block.Grow(22).Intersects(Section(first, last))) return;
        for (var i = 2; i < path.Length; i++)
        {
            var a = path[i - 1];
            var b = path[i];
            var bridge = i == path.Length - 1;
            var half = bridge ? 4.1f : 2.08f;
            var length = (b - a).Length();
            var axis = ((b - a) with { Y = 0 }).Normalized();
            var lateral = axis.Cross(Vector3.Up) * half;
            if (!Section(a, b).Grow(half + .3f).Intersects(block)) continue;
            var start = a - axis * .13f;
            var end = b + axis * .13f;
            paving.Paint(new Color(bridge ? "#746557" : "#959184"));
            paving.ClipQuad(start - lateral, start + lateral, end + lateral, end - lateral, block);
            if (!bridge) continue;
            structure.Paint(new Color("#65584c"));
            foreach (var side in new[] { -1, 1 })
            {
                var p = a + lateral * side;
                var q = b + lateral * side;
                structure.ClipQuad(p, q, q - Vector3.Up * .52f, p - Vector3.Up * .52f, block);
                for (var at = 2f; at < length; at += 6)
                {
                    var post = p.Lerp(q, at / length);
                    if (block.HasPoint(new Vector2(post.X, post.Z)))
                        structure.Box(post - Vector3.Up * 2.4f, axis * .24f, lateral.Normalized() * .24f, 2.3f);
                }
            }
        }

        void AddArch(int from, int to, float width, float clearance)
        {
            for (var i = from + 1; i <= to; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                var along = ((b - a) with { Y = 0 }).Normalized();
                passages.Add(new StreamBuildingCuts.Passage(a - along * 2, b + along * 2, width, clearance, Vaulted: true));
            }
        }
    }

    internal static void Add(MapArea area, Rect2 block, float ground, StreamBuildingCuts cuts,
        IReadOnlyList<StreamBuildingCuts.Passage> passages,
        IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var stone = surfaces[MapSurface.MonumentStone];
        var facing = surfaces[MapSurface.FacadeArchitecture];
        var rampart = surfaces[MapSurface.RoofStone];
        var crest = Height(area);
        var cell = new Vector3[]
        {
            Flat(block.Position), Flat(new Vector2(block.End.X, block.Position.Y)), Flat(block.End),
            Flat(new Vector2(block.Position.X, block.End.Y))
        };
        var midpoint = area.Bounds.GetCenter();
        var center = Flat(midpoint);
        Outline(area.Outer, true);
        foreach (var hole in area.Holes) Outline(hole, false);

        var capCuts = new StreamBuildingCuts();
        foreach (var passage in passages)
            capCuts.AddPassage(passage, passage.Vaulted ? crest + 12 : passage.Clearance, approach: .28f);
        rampart.Paint(new Color("#7d7960"));
        foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, block))
            capCuts.Draw(rampart, [Ramp(a), Ramp(b), Ramp(c), Ramp(d)], top: true);

        void Outline(Vector3[] contour, bool exterior)
        {
            var winding = Winding(contour, center) * (exterior ? 1 : -1);
            for (var edge = 0; edge < contour.Length; edge++)
            {
                var start = contour[edge] with { Y = ground };
                var end = contour[(edge + 1) % contour.Length] with { Y = ground };
                var length = start.DistanceTo(end);
                if (length < .045f || !block.Grow(1.1f).Intersects(Section(start, end))) continue;
                var outward = Vector3.Up.Cross((end - start) / length) * winding;
                var towardNeva = exterior && (start.Z + end.Z) * .5f > midpoint.Y + (area.Id == 2594679 ? -62 : 14) &&
                    outward.Dot(new Vector3(.35f, 0, .936f)) > -.28f;
                var color = towardNeva ? Granite : Brick;
                var top = exterior ? crest : FloorInside(start.Lerp(end, .5f));
                var foot = exterior ? -1.41f : -.42f;
                stone.Paint(color.Darkened(.12f));
                FaceStrip(stone, 0, 1, foot, .49f, 0);
                stone.Paint(color.Darkened(.035f));
                FaceStrip(stone, 0, 1, .49f, top - .38f, 0);
                stone.Paint(color.Lightened(.11f));
                FaceStrip(stone, 0, 1, top - .38f, top, .092f);
                if (!exterior) continue;

                var courseHeight = towardNeva ? .68f : .45f;
                var brickLength = towardNeva ? 2.45f : 1.53f;
                for (var row = 0; .44f + row * courseHeight < top - .55f; row++)
                {
                    var y0 = .44f + row * courseHeight;
                    var y1 = Math.Min(top - .40f, y0 + courseHeight);
                    var startOffset = row % 2 == 0 ? 0 : -brickLength * .5f;
                    for (var x = startOffset; x < length; x += brickLength)
                    {
                        var from = Mathf.Clamp((x + .027f) / length, 0, 1);
                        var to = Mathf.Clamp((x + brickLength - .027f) / length, 0, 1);
                        if (to - from < .0002f) continue;
                        var tint = Mathf.Sin((row + 1) * 2.73f + x * 1.18f + edge * 1.49f);
                        facing.Paint(tint > 0 ? color.Lightened(.053f * tint) : color.Darkened(-.053f * tint));
                        FaceStrip(facing, from, to, y0 + .026f, y1 - .025f, .022f);
                    }
                }

                Vector3 Point(float t, float height, float lip) => start.Lerp(end, t) + Vector3.Up * height +
                    outward * (lip + Math.Max(0, top - height) * (exterior ? .044f : .016f));
                void FaceStrip(MeshTriangles mesh, float x0, float x1, float y0, float y1, float lip)
                {
                    var a = Point(x0, y0, lip);
                    var b = Point(x0, y1, lip);
                    var c = Point(x1, y1, lip);
                    var d = Point(x1, y0, lip);
                    if (!block.Intersects(Section(a, c).Merge(Section(b, d)))) return;
                    List<Vector3> corners = (c - a).Cross(b - a).Dot(outward) >= 0 ? [a, b, c, d] : [a, d, c, b];
                    var clipped = StreamMeshClip.Convex(corners, cell, []);
                    if (clipped.Count >= 3) cuts.Draw(mesh, clipped);
                }
            }
        }

        Vector3 Ramp(Vector3 point) => point with { Y = ground + FloorInside(point) };

        float FloorInside(Vector3 point)
        {
            var closest = float.PositiveInfinity;
            for (var i = 0; i < area.Outer.Length; i++)
            {
                var a = area.Outer[i] with { Y = 0 };
                var b = area.Outer[(i + 1) % area.Outer.Length] with { Y = 0 };
                var delta = b - a;
                var distance = delta.LengthSquared();
                if (distance < .001f) continue;
                var sample = point with { Y = 0 };
                var nearest = a + delta * Mathf.Clamp((sample - a).Dot(delta) / distance, 0, 1);
                closest = Math.Min(closest, nearest.DistanceSquaredTo(sample));
            }
            return Mathf.Lerp(crest - .35f, .95f, Mathf.Clamp((Mathf.Sqrt(closest) - 2.5f) / 17, 0, 1));
        }
    }

    private static Rect2 Section(Vector3 a, Vector3 b) =>
        new Rect2(new Vector2(a.X, a.Z), Vector2.Zero).Expand(new Vector2(b.X, b.Z)).Grow(.008f);

    private static Vector3 Flat(Vector2 point) => new(point.X, 0, point.Y);
}
