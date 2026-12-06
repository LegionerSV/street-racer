using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class LakhtaTowerArt
{
    internal const string AreaKey = "relation/18102137/0";
    internal const double Latitude = 59.987032;
    internal const double Longitude = 30.178086;
    internal const float ViewDistance = 1650;
    private const float Height = 462;
    private static readonly (float Height, float Scale)[] Profiles =
        [(0, 1), (64, .989f), (115, .944f), (231, .812f), (347, .566f), (404, .325f), (433, .121f), (462, .0026f)];
    private static readonly Color SilverBlue = new("#74939c");
    private static readonly Color Blue = new("#526f7c");

    internal static bool IsReplacedPart(MapArea _, MapArea area) =>
        area.Id is 14667933 or 18102140 or >= 566178960 and <= 566178964;

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces) =>
        Skin(area, ground.Y, surfaces[MapSurface.LakhtaGlazing], surfaces[MapSurface.FacadeArchitecture],
            surfaces[MapSurface.Structures]);

    internal static SurfaceData? FarSurface(MapTileCache cache, Vector3 location)
    {
        var source = cache.Source(location);
        if (!cache.Contains(source)) return null;
        var tile = cache.Read(source);
        var area = MapAreas.Read(tile.Points, tile.Ways.ToDictionary(way => way.Id), tile.Relations)
            .FirstOrDefault(candidate => candidate.Key == AreaKey);
        if (area == null) return null;
        var geometry = new MeshTriangles();
        var ground = cache.Terrain is { } elevation ? elevation.At(location.X, location.Z) - cache.Datum : 0;
        Skin(area, ground, geometry, null, null);
        return geometry.Finish();
    }

    private static void Skin(MapArea area, float ground, MeshTriangles glass, MeshTriangles? trim, MeshTriangles? foundation)
    {
        var centroid = area.Outer.Aggregate(Vector3.Zero, (sum, point) => sum + point) / area.Outer.Length
            + new Vector3(-.92f, 0, -.06f);
        var pivot = centroid with { Y = ground };
        var ring = area.Outer.Select(point => (point - pivot) with { Y = 0 }).ToArray();
        var winding = Winding(area.Outer, pivot);
        var floors = trim == null ? 28 : 87;
        var sections = new Vector3[floors + 1][];
        for (var level = 0; level <= floors; level++)
        {
            var y = level * Height / floors;
            var turn = y / Height * Mathf.Pi / 2;
            var scale = WidthAt(y);
            sections[level] = ring.Select(point =>
                pivot + Vector3.Up * y + point.Rotated(Vector3.Up, turn) * scale).ToArray();
        }

        for (var level = 1; level <= floors; level++)
        for (var edge = 0; edge < ring.Length; edge++)
        {
            var next = (edge + 1) % ring.Length;
            var a = sections[level - 1][edge];
            var b = sections[level - 1][next];
            var c = sections[level][next];
            var d = sections[level][edge];
            var outward = Vector3.Up.Cross(b - a).Normalized() * winding;
            var shade = .42f + .29f * outward.Dot(new Vector3(.69f, 0, .72f)) + .15f * level / floors;
            glass.Paint(Blue.Lerp(SilverBlue, Mathf.Clamp(shade, 0, 1)));
            Quad(glass, a, b, c, d, outward);
            if (foundation != null && level <= 4)
            {
                foundation.Paint(new Color("#4c6671"));
                var inside = outward * -.16f;
                Quad(foundation, a + inside - Vector3.Up * .19f, b + inside - Vector3.Up * .19f, c + inside, d + inside, outward);
            }
            if (trim == null || level == floors) continue;

            var rise = d.Y - a.Y;
            var lip = outward * .019f;
            var row = .064f / rise;
            trim.Paint(new Color("#85969b"));
            Quad(trim, d + lip, c + lip, c.Lerp(b, row) + lip, d.Lerp(a, row) + lip, outward);
            var count = Mathf.RoundToInt(a.DistanceTo(b) / 3.8f);
            if (count < 2) continue;
            var gap = Math.Min(.012f, .039f / a.DistanceTo(b));
            trim.Paint(new Color("#91a3a8"));
            for (var pane = 1; pane < count; pane++)
            {
                var parameter = (float)pane / count;
                Quad(trim, a.Lerp(b, parameter - gap) + lip, a.Lerp(b, parameter + gap) + lip,
                    d.Lerp(c, parameter + gap) + lip, d.Lerp(c, parameter - gap) + lip, outward);
            }
        }
        glass.Paint(SilverBlue);
        for (var side = 0; side < ring.Length; side++)
            Face(glass, pivot + Vector3.Up * Height, sections[^1][side], sections[^1][(side + 1) % ring.Length], Vector3.Up);
    }

    private static float WidthAt(float altitude)
    {
        for (var i = 1; i < Profiles.Length; i++)
        {
            if (altitude > Profiles[i].Height) continue;
            var (low, widest) = Profiles[i - 1];
            var (high, narrow) = Profiles[i];
            return Mathf.Lerp(widest, narrow, (altitude - low) / (high - low));
        }
        return Profiles[^1].Scale;
    }
}
