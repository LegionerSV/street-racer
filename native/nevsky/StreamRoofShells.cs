using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

internal static class StreamRoofShells
{
    private static readonly string[] Bearings =
        ["N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"];

    internal sealed record Facet(MapArea Area, float Bottom, float Top, Vector3[] Points);

    internal sealed record Shell(Facet[] Faces, Vector3[] Lower, Vector3[] Upper)
    {
        private readonly Vector3 lowerCenter = CenterOf(Lower);
        private readonly Vector3 upperCenter = CenterOf(Upper);
        internal Rect2 Bounds { get; } = Lower.Concat(Upper)
            .Aggregate(new Rect2(Flat(Lower[0]), Vector2.Zero), (bounds, point) => bounds.Expand(Flat(point)));
        internal Vector3 Center => lowerCenter with { Y = 0 };
        internal IEnumerable<Vector3> Outline => Lower.Concat(Upper);
        internal float Bottom => lowerCenter.Y;
        internal float Top => upperCenter.Y;

        internal void Draw(Func<MapArea, MeshTriangles> surface, float ground)
        {
            var offset = Vector3.Up * ground;
            foreach (var face in Faces)
            {
                var (a, b, c) = (face.Points[0], face.Points[1], face.Points[2]);
                var middle = (a + b + c) / 3;
                var axis = lowerCenter.Lerp(upperCenter, (middle.Y - Bottom) / (Top - Bottom));
                if ((c - a).Cross(b - a).Dot(middle - axis) < 0) (b, c) = (c, b);
                surface(face.Area).Add(a + offset, b + offset, c + offset);
            }
            var cap = surface(Faces[0].Area);
            cap.Polygon(Lower.Reverse().Select(p => p + offset).ToArray(), false);
            cap.Polygon(Upper.Select(p => p + offset).ToArray(), true);
        }
    }

    internal static Shell[] Assemble(IEnumerable<MapArea> areas)
    {
        var result = new List<Shell>();
        foreach (var level in areas.Select(Read).OfType<Facet>().GroupBy(face => (face.Bottom, face.Top)))
        {
            var faces = level.ToArray();
            if (faces.Length < 6) continue;
            var edges = faces.SelectMany((face, index) => Edges(face.Points).Select(edge => (Edge: edge, Index: index)))
                .ToLookup(item => item.Edge, item => item.Index);
            var seen = new HashSet<int>();
            for (var start = 0; start < faces.Length; start++)
            {
                if (!seen.Add(start)) continue;
                var pending = new Queue<int>();
                pending.Enqueue(start);
                var connected = new List<Facet>();
                while (pending.TryDequeue(out var index))
                {
                    var face = faces[index];
                    connected.Add(face);
                    foreach (var edge in Edges(face.Points))
                    foreach (var adjacent in edges[edge])
                        if (seen.Add(adjacent)) pending.Enqueue(adjacent);
                }
                if (Close(connected) is { } shell) result.Add(shell);
            }
        }
        return result.ToArray();
    }

    private static Facet? Read(MapArea area)
    {
        if (area is not { Outer.Length: 3, Holes.Length: 0 } || area.Tag("roof:shape") != "skillion" ||
            area.Tag("building:part") is "" or "no" or "roof" ||
            Math.Abs(Flat(area.Outer[1] - area.Outer[0]).Cross(Flat(area.Outer[2] - area.Outer[0]))) < .00001f ||
            !Height(area.Tag("min_height"), out var bottom) || bottom < 0 ||
            !Height(area.Tag("height"), out var top) || top <= bottom ||
            !Height(area.Tag("roof:height"), out var rise) || Math.Abs(top - bottom - rise) > .05f) return null;

        var tag = area.Tag("roof:direction").Trim();
        if (!Number(tag, out var angle))
        {
            var bearing = Array.IndexOf(Bearings, tag.ToUpperInvariant());
            if (bearing < 0) return null;
            angle = bearing * 22.5f;
        }
        if (angle < 0 || angle > 360) return null;
        var heading = Mathf.DegToRad(angle);
        var downhill = new Vector2(Mathf.Sin(heading), -Mathf.Cos(heading));
        var positions = area.Outer.Select(p => Flat(p - area.Outer[0]).Dot(downhill)).ToArray();
        var high = positions.Min();
        var span = positions.Max() - high;
        if (span < .01f || rise < span) return null;
        var levels = positions.Select(position => (position - high) / span).ToArray();
        if (levels.Any(level => level is > .2f and < .8f)) return null;
        return new Facet(area, bottom, top, area.Outer.Select((p, index) => p with
            { Y = levels[index] > .5f ? bottom : top }).ToArray());
    }

    private static Shell? Close(List<Facet> faces)
    {
        if (faces.Count < 6) return null;
        var levels = new Dictionary<Vector2, float>();
        foreach (var vertex in faces.SelectMany(face => face.Points))
        {
            var planar = Flat(vertex);
            if (levels.TryGetValue(planar, out var level) && level != vertex.Y) return null;
            levels[planar] = vertex.Y;
        }
        var edges = faces.SelectMany(face => Edges(face.Points)).GroupBy(edge => edge).ToArray();
        var lower = new List<(Vector2 A, Vector2 B)>();
        var upper = new List<(Vector2 A, Vector2 B)>();
        foreach (var edge in edges)
        {
            var (a, b) = edge.Key;
            var sameLevel = levels[a] == levels[b];
            if (edge.Count() != (sameLevel ? 1 : 2)) return null;
            if (sameLevel)
                (levels[a] == faces[0].Bottom ? lower : upper).Add(edge.Key);
        }
        var lowerRing = Ring(lower, faces[0].Bottom);
        var upperRing = Ring(upper, faces[0].Top);
        return lowerRing == null || upperRing == null ? null :
            new Shell(faces.OrderBy(face => face.Area.Key, StringComparer.Ordinal).ToArray(), lowerRing, upperRing);
    }

    private static Vector3[]? Ring(List<(Vector2 A, Vector2 B)> edges, float level)
    {
        if (edges.Count < 3) return null;
        var neighbors = edges.SelectMany(edge => new[] { (Point: edge.A, Next: edge.B), (Point: edge.B, Next: edge.A) })
            .ToLookup(pair => pair.Point, pair => pair.Next);
        if (neighbors.Count != edges.Count || neighbors.Any(pair => pair.Count() != 2)) return null;
        var points = new Vector2[edges.Count];
        var start = edges[0].A;
        var next = edges[0].B;
        for (var i = 0; i < points.Length; i++)
        {
            if (i > 0 && start == points[0]) return null;
            points[i] = start;
            (start, next) = (next, neighbors[next].First(point => point != start));
        }
        if (start != points[0]) return null;
        var origin = points[0];
        var signedArea = 0f;
        for (var i = 2; i < points.Length; i++) signedArea += (points[i - 1] - origin).Cross(points[i] - origin);
        if (Math.Abs(signedArea) < .001f) return null;
        if (signedArea < 0) Array.Reverse(points);
        for (var i = 0; i < points.Length; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Length];
            if (points.Any(point => (b - a).Cross(point - a) < -.001f)) return null;
        }
        return points.Select(point => new Vector3(point.X, level, point.Y)).ToArray();
    }

    private static (Vector2 A, Vector2 B)[] Edges(Vector3[] triangle) =>
        [Edge(triangle[0], triangle[1]), Edge(triangle[1], triangle[2]), Edge(triangle[2], triangle[0])];

    private static (Vector2 A, Vector2 B) Edge(Vector3 from, Vector3 to)
    {
        var a = Flat(from);
        var b = Flat(to);
        return a.X > b.X || a.X == b.X && a.Y > b.Y ? (b, a) : (a, b);
    }

    private static Vector3 CenterOf(Vector3[] ring) => ring.Aggregate(Vector3.Zero, (sum, point) => sum + point) / ring.Length;
    private static Vector2 Flat(Vector3 point) => new(point.X, point.Z);
    private static bool Height(string tag, out float value)
    {
        var trimmed = tag.Trim();
        return Number(trimmed.EndsWith(" m", StringComparison.Ordinal) ? trimmed[..^2] : trimmed, out value);
    }

    private static bool Number(string tag, out float value) =>
        float.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
}
