using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class StreamJunctions
{
    internal readonly record struct Link(long From, long To, Vector3 A, Vector3 B, float Width, float Length);
    private sealed class JunctionNode(Vector3 point)
    {
        internal Vector3 Point { get; } = point;
        internal float Width { get; set; }
        internal HashSet<long> Neighbors { get; } = [];
    }

    internal sealed record Crossing(Vector3[] Polygon)
    {
        private readonly Vector3 normal = (Polygon[1] - Polygon[0]).Cross(Polygon[2] - Polygon[0]);
        internal float Height => Polygon[0].Y;
        internal Rect2 Bounds { get; } = Polygon.Skip(1)
            .Aggregate(new Rect2(Flat(Polygon[0]), Vector2.Zero), (bounds, p) => bounds.Expand(Flat(p)));
        internal bool Covers(Vector3 point, float tolerance) =>
            Math.Abs(point.Y - Height) < tolerance && Bounds.HasPoint(Flat(point)) && MapArea.Inside(Polygon, point);

        internal float HeightAt(Vector3 point)
        {
            var offset = point - Polygon[0];
            return Math.Abs(normal.Y) < .000001f ? Height : Height - (offset.X * normal.X + offset.Z * normal.Z) / normal.Y;
        }
    }

    internal static Crossing[] Build(IReadOnlyList<Link> roads)
    {
        var nodes = new Dictionary<long, JunctionNode>();
        var validRoads = roads.Where(link => link.From != link.To && link.A.IsFinite() && link.B.IsFinite() &&
            float.IsFinite(link.Width) && link.Width > 0 && float.IsFinite(link.Length) && link.Length > 0).ToArray();
        foreach (var link in validRoads)
        {
            Add(link.From, link.To, link.A, link.Width);
            Add(link.To, link.From, link.B, link.Width);
        }

        var shortLinks = new Dictionary<long, HashSet<long>>();
        foreach (var link in validRoads)
        {
            var a = nodes[link.From];
            var b = nodes[link.To];
            if (a.Neighbors.Count < 3 || b.Neighbors.Count < 3 ||
                link.Length > 2 * Math.Max(a.Width, b.Width) || Math.Abs(a.Point.Y - b.Point.Y) > .25f) continue;
            Connect(link.From, link.To);
            Connect(link.To, link.From);
        }

        var seen = new HashSet<long>();
        var crossings = new List<Crossing>();
        foreach (var first in shortLinks.Keys)
        {
            if (seen.Contains(first)) continue;
            var pending = new Stack<long>();
            var group = new List<long>();
            pending.Push(first);
            while (pending.TryPop(out var id))
            {
                if (!seen.Add(id)) continue;
                group.Add(id);
                foreach (var neighbor in shortLinks[id]) pending.Push(neighbor);
            }
            if (group.Count < 3 || group.Any(id => shortLinks[id].Count < 2)) continue;
            var members = group.Select(id => nodes[id]).ToArray();
            var diameter = 2 * members.Max(n => n.Width) + 4.4f;
            if (members.Any(a => members.Any(b => Flat(a.Point - b.Point).LengthSquared() > diameter * diameter ||
                Math.Abs(a.Point.Y - b.Point.Y) > .25f))) continue;
            var y = members.Average(n => n.Point.Y);
            var polygon = Hull(members.SelectMany(n => Enumerable.Range(0, 12).Select(i =>
                new Vector3(n.Point.X + Mathf.Cos(i * Mathf.Pi / 6) * n.Width / 2,
                    y, n.Point.Z + Mathf.Sin(i * Mathf.Pi / 6) * n.Width / 2))).ToArray());
            if (polygon.Length >= 3) crossings.Add(new Crossing(polygon));
        }
        return crossings.ToArray();

        void Add(long id, long other, Vector3 point, float width)
        {
            if (!nodes.TryGetValue(id, out var node)) nodes[id] = node = new JunctionNode(point);
            node.Width = Math.Max(node.Width, width);
            node.Neighbors.Add(other);
        }

        void Connect(long from, long to)
        {
            if (!shortLinks.TryGetValue(from, out var neighbors)) shortLinks[from] = neighbors = [];
            neighbors.Add(to);
        }
    }

    private static Vector3[] Hull(Vector3[] points)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Z).ToArray();
        return Half(sorted).Concat(Half(sorted.Reverse())).ToArray();

        static IEnumerable<Vector3> Half(IEnumerable<Vector3> ordered)
        {
            var result = new List<Vector3>();
            foreach (var point in ordered)
            {
                while (result.Count >= 2 &&
                    Flat(result[^1] - result[^2]).Cross(Flat(point - result[^2])) <= 0) result.RemoveAt(result.Count - 1);
                result.Add(point);
            }
            return result.Take(result.Count - 1);
        }
    }

    internal static void AddOutside(MeshTriangles mesh, List<Vector3> face, Rect2 block, Crossing[] crossings,
        StreamRoadside? roadside = null, long way = 0, long joinedWay = 0, bool clipSameWay = false)
    {
        if (face.Count < 3) return;
        var bounds = face.Skip(1).Aggregate(new Rect2(Flat(face[0]), Vector2.Zero), (box, p) => box.Expand(Flat(p))).Grow(.01f);
        List<List<Vector3>> polygons = [face];
        foreach (var crossing in crossings)
        {
            if (!bounds.Intersects(crossing.Bounds)) continue;
            var next = new List<List<Vector3>>();
            foreach (var polygon in polygons) Subtract(polygon, crossing, next);
            polygons = next;
            if (polygons.Count == 0) return;
        }
        if (roadside != null)
        {
            var center = bounds.GetCenter();
            var low = face.Min(p => p.Y);
            var high = face.Max(p => p.Y);
            foreach (var road in roadside.Around(new Vector3(center.X, 0, center.Y), bounds.Size.Length() / 2))
            {
                if (!clipSameWay && road.Way == way || road.Way == joinedWay ||
                    Math.Max(road.A.Y, road.B.Y) < low - .6f || Math.Min(road.A.Y, road.B.Y) > high + .6f) continue;
                var mask = road.Footprint(clipSameWay ? 0 : .25f);
                var extent = mask.Skip(1).Aggregate(new Rect2(Flat(mask[0]), Vector2.Zero), (box, p) => box.Expand(Flat(p)));
                if (!bounds.Intersects(extent)) continue;
                var next = new List<List<Vector3>>();
                foreach (var polygon in polygons)
                {
                    var inside = StreamMeshClip.Keep(polygon, p => road.HeightOffset(p) + .6f, next);
                    inside = StreamMeshClip.Keep(inside, p => .6f - road.HeightOffset(p), next);
                    StreamMeshClip.Convex(inside, mask, next);
                }
                polygons = next;
                if (polygons.Count == 0) return;
            }
        }
        foreach (var polygon in polygons) mesh.ClipPolygon(polygon, block);
    }

    private static void Subtract(List<Vector3> polygon, Crossing crossing, List<List<Vector3>> exterior)
    {
        const float halfHeight = .6f;
        var inside = StreamMeshClip.Keep(polygon, p => p.Y - crossing.HeightAt(p) + halfHeight, exterior);
        inside = StreamMeshClip.Keep(inside, p => crossing.HeightAt(p) + halfHeight - p.Y, exterior);
        StreamMeshClip.Convex(inside, crossing.Polygon, exterior);
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
