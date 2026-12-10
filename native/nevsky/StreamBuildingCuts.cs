using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class StreamBuildingCuts
{
    private const float EdgeMargin = .004f;
    internal const float PassageOverlap = .25f;
    private readonly List<Prism> masks = [];

    internal readonly record struct Passage(Vector3 A, Vector3 B, float Width, float Clearance = 5.5f,
        bool Unpaved = false, bool HasLining = false, bool Vaulted = false, bool FitA = false, bool FitB = false)
    {
        internal Rect2 Bounds => new Rect2(Flat(A), Vector2.Zero).Expand(Flat(B)).Grow(Width / 2);

        internal bool CoversApproach(Vector3 from, Vector3 to)
        {
            var axis = Flat(B - A);
            var road = Flat(to - from);
            var length = axis.Length();
            if (length < .05f || road.LengthSquared() < .0025f) return false;
            axis /= length;
            if (Math.Abs(axis.Dot(road.Normalized())) < .9f) return false;
            var side = new Vector2(axis.Y, -axis.X);
            var start = Flat(from - A);
            var end = Flat(to - A);
            var first = start.Dot(axis);
            var last = end.Dot(axis);
            if (Math.Max(first, last) < -1.25f || Math.Min(first, last) > length + 1.25f) return false;
            var middle = Math.Clamp((first + last) * .5f, 0, length);
            var fraction = Math.Clamp((middle - first) / (last - first), 0, 1);
            var height = Mathf.Lerp(A.Y, B.Y, middle / length);
            return Math.Abs(start.Lerp(end, fraction).Dot(side)) <= Width * .4f &&
                Math.Abs(Mathf.Lerp(from.Y, to.Y, fraction) - height) < 1;
        }

        internal Passage FitToFacades(MapArea area)
        {
            if (!FitA && !FitB) return this;
            var start = Flat(A);
            var span = B - A;
            var length = Flat(span).Length();
            if (length < .05f) return this;
            var axis = Flat(span) / length;
            var across = new Vector2(axis.Y, -axis.X);
            var width = Width;
            var startExtension = FitA ? Extension(0, -1) : 0;
            var endExtension = FitB ? Extension(length, 1) : 0;
            return this with { A = A - span * (startExtension / length), B = B + span * (endExtension / length) };

            float Extension(float station, int sign)
            {
                var nearest = 1.15f;
                var extension = 0f;
                foreach (var ring in area.Holes.Prepend(area.Outer))
                for (var i = 0; i < ring.Length; i++)
                {
                    var a = Flat(ring[i]) - start;
                    var b = Flat(ring[(i + 1) % ring.Length]) - start;
                    var sa = a.Dot(across);
                    var sb = b.Dot(across);
                    if (sa * sb > 0 || Mathf.Abs(sb - sa) < .02f) continue;
                    var along = (b - a).Dot(axis);
                    var center = a.Dot(axis) - along * sa / (sb - sa) - station;
                    if (Mathf.Abs(center) >= nearest) continue;
                    nearest = Mathf.Abs(center);
                    var sideExtension = Mathf.Abs(along / (sb - sa)) * width / 2;
                    extension = Mathf.Clamp(center * sign + sideExtension, 0, width * .65f + .5f);
                }
                return extension;
            }
        }
    }

    private sealed record Prism(Vector3[] Ring, Rect2 Bounds, float Floor, float Ceiling, Vector3 Origin, Vector2 Slope);

    internal bool TouchesFacade(Vector3 a, Vector3 b, float bottom, float top)
    {
        if (masks.Count == 0) return false;
        const float reach = .26f;
        var start = Flat(a);
        var end = Flat(b);
        var bounds = new Rect2(start, Vector2.Zero).Expand(end).Grow(reach);
        foreach (var mask in masks)
        {
            if (!bounds.Intersects(mask.Bounds)) continue;
            var entry = 0f;
            var exit = 1f;
            for (var i = 0; i < mask.Ring.Length; i++)
            {
                var vertex = Flat(mask.Ring[i]);
                var edge = Flat(mask.Ring[(i + 1) % mask.Ring.Length]) - vertex;
                var margin = (reach + EdgeMargin) * edge.Length();
                var from = edge.Cross(start - vertex) + margin;
                var to = edge.Cross(end - vertex) + margin;
                if (from < 0 && to < 0) { entry = 2; break; }
                if (from < 0) entry = Math.Max(entry, from / (from - to));
                else if (to < 0) exit = Math.Min(exit, from / (from - to));
                if (entry > exit) break;
            }
            if (entry > exit) continue;
            var origin = Flat(mask.Origin);
            var low = mask.Origin.Y + (start.Lerp(end, entry) - origin).Dot(mask.Slope);
            var high = mask.Origin.Y + (start.Lerp(end, exit) - origin).Dot(mask.Slope);
            var allowance = reach * mask.Slope.Length() + EdgeMargin;
            if (top >= Math.Min(low, high) + mask.Floor - allowance &&
                bottom <= Math.Max(low, high) + mask.Ceiling + allowance) return true;
        }
        return false;
    }

    internal void AddPart(MapArea area, float floor, float ceiling, Rect2 target)
    {
        foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, target))
            Add([a, b, c, d], floor, ceiling, default, default);
    }

    internal void AddPassage(Passage passage, float clearance = 5.5f, float approach = 0)
    {
        var line = Flat(passage.B - passage.A);
        if (line.LengthSquared() < .0001f || passage.Width <= 0) return;
        var side = new Vector3(line.Y, 0, -line.X).Normalized() * (passage.Width / 2);
        var along = new Vector3(line.X, 0, line.Y).Normalized() * approach;
        Add([passage.A - along + side, passage.B + along + side, passage.B + along - side, passage.A - along - side], -1000, clearance,
            passage.A, line * ((passage.B.Y - passage.A.Y) / line.LengthSquared()));
    }

    internal void AddVaultedPassage(Passage passage, float approach)
    {
        const int strips = 12;
        var axis = (passage.B - passage.A) with { Y = 0 };
        var across = axis.Normalized().Cross(Vector3.Up);
        var stripWidth = passage.Width / strips;
        for (var i = 0; i < strips; i++)
        {
            var fraction = (i + .5f) * 2 / strips - 1;
            var offset = across * (fraction * passage.Width / 2);
            var height = passage.Clearance - 1.15f * (1 - Mathf.Sqrt(1 - fraction * fraction));
            AddPassage(passage with { A = passage.A + offset, B = passage.B + offset, Width = stripWidth + .02f }, height, approach);
        }
    }

    internal static void AddLining(Passage passage, MapArea area, float floor, float eaves, MeshTriangles mesh,
        MeshTriangles paving, Func<Vector3, float> ground)
    {
        var line = Flat(passage.B - passage.A);
        if (line.LengthSquared() < .0001f || passage.Width <= 0) return;
        var along = (passage.B - passage.A) * (PassageOverlap / line.Length());
        var start = passage.A - along;
        var end = passage.B + along;
        var side = new Vector3(line.Y, 0, -line.X).Normalized() * (passage.Width / 2);
        var a = start - side;
        var b = end - side;
        var c = end + side;
        var d = start + side;
        var bounds = passage.Bounds.Grow(PassageOverlap);
        if (!bounds.Intersects(area.Bounds)) return;
        var ceiling = Vector3.Up * passage.Clearance;
        var walls = new List<Vector3>[]
        {
            [a + Vector3.Down * .25f, b + Vector3.Down * .25f, b + ceiling, a + ceiling],
            [c + Vector3.Down * .25f, d + Vector3.Down * .25f, d + ceiling, c + ceiling],
            [a + ceiling, b + ceiling, c + ceiling, d + ceiling]
        };
        var outside = new List<List<Vector3>>();
        foreach (var (p, q, r, s) in MapAreas.GroundSlices(area, bounds))
        {
            Vector3[] slice = [p, q, r, s];
            foreach (var face in walls)
            {
                outside.Clear();
                var piece = StreamMeshClip.Convex(face, slice, outside);
                piece = StreamMeshClip.Keep(piece, point => point.Y - floor, outside);
                piece = StreamMeshClip.Keep(piece, point => eaves - point.Y, outside);
                mesh.Polygon(piece, top: false);
            }
            paving.Paint(new Color("#78766c"));
            if (passage.Unpaved) Floor([a, b, c, d], followGround: true);
            else
            {
                var inset = side.Normalized() * .34f;
                Floor([a, b, b + inset, a + inset], followGround: false);
                Floor([c, d, d - inset, c - inset], followGround: false);
            }

            void Floor(List<Vector3> face, bool followGround)
            {
                outside.Clear();
                var surface = StreamMeshClip.Convex(face, slice, outside);
                if (followGround)
                    surface = surface.ConvertAll(point => point with { Y = Math.Max(point.Y, ground(point) + .03f) });
                else
                    surface = surface.ConvertAll(point => point + Vector3.Up * .008f);
                paving.Polygon(surface, top: true);
            }
        }
    }

    internal void AddArchedOpening(MapArea area, float floor, float height)
    {
        var ring = area.Outer;
        var edge = ring.Select((p, i) => Flat(ring[(i + 1) % ring.Length] - p))
            .MaxBy(side => side.LengthSquared());
        if (edge.LengthSquared() < .01f) return;
        var center = ring.Aggregate(Vector3.Zero, (sum, p) => sum + p) / ring.Length;
        var axis = new Vector3(-edge.Y, 0, edge.X).Normalized();
        var half = ring.Max(p => Math.Abs((p - center).Dot(axis))) + 2;
        center.Y = floor;
        AddPassage(new Passage(center - axis * half, center + axis * half, Math.Min(14, edge.Length() * .42f)),
            Math.Min(14, height * .58f));
    }

    internal void Draw(MeshTriangles mesh, List<Vector3> polygon, bool top = false, Func<Vector3, Vector2>? uv = null)
    {
        if (masks.Count == 0)
        {
            mesh.Polygon(polygon, top, uv);
            return;
        }
        var bounds = Bounds(polygon).Grow(EdgeMargin);
        var low = polygon.Min(p => p.Y);
        var high = polygon.Max(p => p.Y);
        List<List<Vector3>> pieces = [polygon];
        foreach (var mask in masks)
        {
            if (!bounds.Intersects(mask.Bounds)) continue;
            var delta = bounds.Size.Length() * mask.Slope.Length();
            var grade = mask.Origin.Y + (bounds.GetCenter() - Flat(mask.Origin)).Dot(mask.Slope);
            if (high < grade + mask.Floor - delta - EdgeMargin || low > grade + mask.Ceiling + delta + EdgeMargin) continue;
            var next = new List<List<Vector3>>();
            foreach (var piece in pieces)
            {
                var inside = StreamMeshClip.Keep(piece, p => AtHeight(p) - mask.Floor + EdgeMargin, next);
                inside = StreamMeshClip.Keep(inside, p => mask.Ceiling - AtHeight(p) + EdgeMargin, next);
                StreamMeshClip.Convex(inside, mask.Ring, next, EdgeMargin);
            }
            pieces = next;
            if (pieces.Count == 0) return;

            float AtHeight(Vector3 p) => p.Y - mask.Origin.Y - Flat(p - mask.Origin).Dot(mask.Slope);
        }
        foreach (var piece in pieces) mesh.Polygon(piece, top, uv);
    }

    private void Add(Vector3[] ring, float floor, float ceiling, Vector3 origin, Vector2 slope)
    {
        if (float.IsFinite(floor) && float.IsFinite(ceiling) && ceiling > floor)
            masks.Add(new Prism(ring, Bounds(ring).Grow(EdgeMargin), floor, ceiling, origin, slope));
    }

    private static Rect2 Bounds(IReadOnlyList<Vector3> points) => points.Aggregate(new Rect2(Flat(points[0]), Vector2.Zero),
        (bounds, point) => bounds.Expand(Flat(point)));
    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
