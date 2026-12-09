using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

internal static class StreamSidewalks
{
    private const float DefaultWidth = 2;
    private const float MaxSegment = 3;
    private const float GroundOffset = .026f;
    private const float DeckOffset = .10f;

    internal static bool IsSeparate(MapWay way) =>
        way.Tag("footway") == "sidewalk" && way.Tag("highway") is ("footway" or "path" or "cycleway" or "") &&
        way.Tag("area") != "yes" && way.Tag("indoor") is ("" or "no") && way.Tag("location") != "underground" &&
        way.Tag("tunnel") is ("" or "no" or "covered" or "building_passage") &&
        (way.Tag("layer") is ("" or "0") || Bridge(way.Tag("bridge")));

    internal static void Add(IEnumerable<MapSidewalk> paths, Rect2 block, Func<Vector3, float> terrain,
        StreamRoadside roads, StreamJunctions.Crossing[] masks, MapArea[] paved, MapArea[] water,
        Dictionary<MapSurface, MeshTriangles> surfaces)
    {
        foreach (var path in paths)
        {
            var points = Clean(path.Points);
            if (points.Length < 2) continue;
            var halfWidth = Width(path.Tag("width")) / 2;
            var bounds = new Rect2(Flat(points[0]), Vector2.Zero);
            foreach (var point in points) bounds = bounds.Expand(Flat(point));
            if (!bounds.Grow(halfWidth * 1.65f).Intersects(block)) continue;
            var bridge = Bridge(path.Tag("bridge"));
            var normals = Enumerable.Range(0, points.Length).Select(i => StreetMapBuilder.RoadNormal(points, i) * halfWidth).ToArray();
            var material = path.Tag("surface").Trim().ToLowerInvariant();
            var surface = material switch
            {
                "" => MapSurface.Sidewalk,
                var name => StreamMaterials.Paving(name)
            };
            if (bridge)
                surface = surface switch
                {
                    MapSurface.Paved => MapSurface.BridgeSidewalkPaved,
                    MapSurface.Sett => MapSurface.BridgeSidewalkSett,
                    MapSurface.PavingSlab => MapSurface.BridgeSidewalkSlab,
                    _ => MapSurface.BridgeSidewalk
                };
            var mesh = surfaces[surface];
            mesh.Paint(material == "asphalt" ? new Color("#777d80") : surface switch
            {
                MapSurface.Paved or MapSurface.BridgeSidewalkPaved => new Color("#858178"),
                MapSurface.Sett or MapSurface.BridgeSidewalkSett => new Color("#918478"),
                MapSurface.PavingSlab or MapSurface.BridgeSidewalkSlab => new Color("#a7a29a"),
                _ => new Color("#999994")
            });
            for (var i = 1; i < points.Length; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                if (!new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(halfWidth * 1.65f).Intersects(block)) continue;
                var direction = (b - a).Normalized();
                var steps = Mathf.CeilToInt((b - a).Length() / MaxSegment);
                for (var step = 0; step < steps; step++)
                {
                    var from = step / (float)steps;
                    var to = (step + 1) / (float)steps;
                    var start = a.Lerp(b, from);
                    var end = a.Lerp(b, to);
                    var left = normals[i - 1].Lerp(normals[i], from);
                    var right = normals[i - 1].Lerp(normals[i], to);
                    var face = new List<Vector3> { start - left, start + left, end + right, end - right };
                    var center = start.Lerp(end, .5f);
                    if (bridge)
                    {
                        var deckA = DeckAt(start, direction, roads);
                        var deckB = DeckAt(end, direction, roads);
                        if (!deckA.HasValue || !deckB.HasValue) continue;
                        face[0] = face[0] with { Y = deckA.Value + DeckOffset };
                        face[1] = face[1] with { Y = face[0].Y };
                        face[2] = face[2] with { Y = deckB.Value + DeckOffset };
                        face[3] = face[3] with { Y = face[2].Y };
                    }
                    else
                    {
                        if (water.Any(area => area.Bounds.HasPoint(Flat(center)) && area.Contains(center))) continue;
                        if (paved.Any(area => area.Bounds.HasPoint(Flat(center)) && area.Contains(center) &&
                                              face.All(point => area.Contains(point)))) continue;
                        for (var corner = 0; corner < face.Count; corner++)
                            face[corner] = face[corner] with { Y = terrain(face[corner]) + GroundOffset };
                    }
                    StreamJunctions.AddOutside(mesh, face, block, masks, roads, clipSameWay: true);
                }
            }
        }
    }

    private static float? DeckAt(Vector3 point, Vector3 direction, StreamRoadside roadside)
    {
        var best = float.PositiveInfinity;
        float? deck = null;
        foreach (var road in roadside.At(point))
        {
            if (!road.Bridge || Mathf.Abs(road.Line.Normalized().Dot(Flat(direction))) < .70f) continue;
            var nearest = road.Nearest(point);
            var distance = Flat(point - nearest).Length();
            if (distance > road.HalfWidth + 4 || distance >= best) continue;
            best = distance;
            deck = nearest.Y;
        }
        return deck;
    }

    private static float Width(string tag)
    {
        var source = tag.Trim().TrimEnd('m').Trim();
        return float.TryParse(source, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
               float.IsFinite(value) && value > 0 ? Math.Clamp(value, .45f, 16) : DefaultWidth;
    }

    private static Vector3[] Clean(Vector3[] source)
    {
        var points = new List<Vector3>(source.Length);
        foreach (var point in source)
            if (point.IsFinite() && (points.Count == 0 || point.DistanceSquaredTo(points[^1]) > .0004f))
                points.Add(point);
        return points.ToArray();
    }

    private static bool Bridge(string tag) => tag is not ("" or "no");
    private static Vector2 Flat(Vector3 point) => new(point.X, point.Z);
}
