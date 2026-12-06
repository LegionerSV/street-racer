using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class GostinyDvorArt
{
    internal const string AreaKey = "relation/1147588/0";
    private const float Eaves = 12.26f;
    private static readonly Color Plaster = new("#d0b779");
    private static readonly Color Stone = new("#e2ddcb");

    internal static void Add(MapArea area, Vector3 origin, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var wall = surfaces[MapSurface.MonumentPlaster];
        var floor = surfaces[MapSurface.PavingSlab];
        var glass = surfaces[MapSurface.FacadeGlass];
        var trim = surfaces[MapSurface.FacadeWindowTrim];
        var roof = surfaces[MapSurface.RoofSeam];
        var outline = Straighten(area.Outer);
        var winding = Winding(outline, origin);
        for (var i = 0; i < outline.Length; i++)
        {
            var a = outline[i] with { Y = origin.Y };
            var b = outline[(i + 1) % outline.Length] with { Y = origin.Y };
            AddArcade(wall, floor, glass, trim, a, b, winding);
        }
        wall.Paint(new Color("#c7ae77"));
        foreach (var ring in area.Holes)
        {
            var sign = -Winding(ring, origin);
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i] with { Y = origin.Y - .62f };
                var b = ring[(i + 1) % ring.Length] with { Y = origin.Y - .62f };
                var outwards = Vector3.Up.Cross(b - a) * sign;
                var up = Vector3.Up * (Eaves + .62f);
                Face(wall, a, a + up, b + up, outwards);
                Face(wall, a, b + up, b, outwards);
            }
        }

        roof.Paint(new Color("#625f55"));
        var rings = area.Holes.Prepend(outline).ToArray();
        foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, area.Bounds))
        {
            var middle = Elevated((a + b + c + d) * .25f);
            var p = Elevated(a);
            var q = Elevated(b);
            var r = Elevated(c);
            var s = Elevated(d);
            roof.Add(p, q, middle, true);
            roof.Add(q, r, middle, true);
            roof.Add(r, s, middle, true);
            roof.Add(s, p, middle, true);
        }

        Vector3 Elevated(Vector3 point)
        {
            var closest = float.PositiveInfinity;
            foreach (var ring in rings)
                for (var i = 0; i < ring.Length; i++)
                    closest = Math.Min(closest, Geometry3D.GetClosestPointToSegment(point, ring[i], ring[(i + 1) % ring.Length])
                        .DistanceSquaredTo(point));
            return point with { Y = origin.Y + Eaves + Math.Min(2.85f, Mathf.Sqrt(closest) * .37f) };
        }
    }

    private static void AddArcade(MeshTriangles wall, MeshTriangles floor, MeshTriangles glass, MeshTriangles trim,
        Vector3 start, Vector3 end, int winding)
    {
        var length = start.DistanceTo(end);
        if (length < .10f) return;
        var axis = (end - start) / length;
        var outside = Vector3.Up.Cross(axis) * winding;
        wall.Paint(new Color("#9e9681"));
        WallFace(wall, 0, length, -.72f, .22f, 0);
        wall.Paint(Plaster);
        if (length < 2.85f)
        {
            WallFace(wall, 0, length, .22f, Eaves, 0);
            WallFace(wall, 0, length, .22f, Eaves, -3.64f);
            Cornice();
            return;
        }
        var bays = Math.Max(1, Mathf.RoundToInt(length / 4.12f));
        var width = length / bays;
        for (var i = 0; i < bays; i++)
        {
            var x = i * width;
            DrawBay(x, .22f, 3.17f, 1.46f, 5.61f, .79f, 3.64f);
            DrawBay(x, 6.05f, 8.67f, 1.13f, 11.73f, .68f, .75f);
            wall.Paint(Stone);
            WallFace(wall, x + width * .17f, x + width * .83f, 6.08f, 6.44f, -.06f);
        }
        wall.Paint(Stone);
        WallFace(wall, 0, length, 5.60f, 6.05f, .11f);
        Cornice();
        floor.Paint(new Color("#aaa28e"));
        FloorPanel(floor, 0, length, .235f, -.02f, -3.68f, Vector3.Up);
        wall.Paint(new Color("#b5a381"));
        FloorPanel(wall, 0, length, 5.6f, -.01f, -3.67f, Vector3.Down);

        void DrawBay(float x, float bottom, float spring, float rise, float top, float thickness, float depth)
        {
            var pier = width * .136f;
            var left = x + pier;
            var right = x + width - pier;
            wall.Paint(Plaster);
            WallFace(wall, x, left, bottom, top, 0);
            WallFace(wall, right, x + width, bottom, top, 0);
            WallFace(wall, x, x + width, bottom, top, -depth);
            wall.Paint(Stone);
            WallFace(wall, x, left, bottom, spring, .064f);
            WallFace(wall, right, x + width, bottom, spring, .064f);
            Panel(wall, At(left, bottom, 0), At(left, spring, 0), At(left, spring, -thickness),
                At(left, bottom, -thickness), axis);
            Panel(wall, At(right, bottom, 0), At(right, spring, 0), At(right, spring, -thickness),
                At(right, bottom, -thickness), -axis);
            for (var segment = 0; segment < 10; segment++)
            {
                var a = segment / 10f;
                var b = (segment + 1) / 10f;
                var x0 = Mathf.Lerp(left, right, a);
                var x1 = Mathf.Lerp(left, right, b);
                var h0 = spring + rise * Mathf.Sqrt(1 - (2 * a - 1) * (2 * a - 1));
                var h1 = spring + rise * Mathf.Sqrt(1 - (2 * b - 1) * (2 * b - 1));
                wall.Paint(Plaster);
                Panel(wall, At(x0, h0, 0), At(x0, top, 0), At(x1, top, 0), At(x1, h1, 0), outside);
                wall.Paint(Stone);
                Panel(wall, At(x0, h0, .06f), At(x0, h0 + .23f, .06f),
                    At(x1, h1 + .23f, .06f), At(x1, h1, .06f), outside);
                Panel(wall, At(x0, h0, 0), At(x0, h0, -thickness), At(x1, h1, -thickness),
                    At(x1, h1, 0), Vector3.Down);
            }

            var y0 = bottom + .51f;
            var y1 = spring + rise * .28f;
            var pane = -depth + .035f;
            glass.Paint(new Color(depth > 2 ? "#596060" : "#727873"));
            WallFace(glass, left + .24f, right - .24f, y0, y1, pane);
            trim.Paint(new Color("#665748"));
            var center = (left + right) * .5f;
            WallFace(trim, center - .041f, center + .041f, y0, y1, pane + .035f);
            WallFace(trim, left + .24f, right - .24f, y1 - .11f, y1, pane + .036f);
        }

        void Cornice()
        {
            wall.Paint(Stone);
            WallFace(wall, 0, length, 11.73f, Eaves, .29f);
            FloorPanel(wall, 0, length, Eaves, .29f, 0, Vector3.Up);
        }

        Vector3 At(float x, float y, float width) => start + axis * x + Vector3.Up * y + outside * width;
        void WallFace(MeshTriangles mesh, float x0, float x1, float y0, float y1, float width) =>
            Panel(mesh, At(x0, y0, width), At(x0, y1, width), At(x1, y1, width), At(x1, y0, width), outside);
        void FloorPanel(MeshTriangles mesh, float x0, float x1, float y, float d0, float d1, Vector3 normal) =>
            Panel(mesh, At(x0, y, d0), At(x0, y, d1), At(x1, y, d1), At(x1, y, d0), normal);
    }

    private static void Panel(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        Face(mesh, a, b, c, normal);
        Face(mesh, a, c, d, normal);
    }

    private static Vector3[] Straighten(Vector3[] outline)
    {
        var result = new List<Vector3>(outline.Length);
        for (var i = 0; i < outline.Length; i++)
        {
            var a = outline[(i + outline.Length - 1) % outline.Length];
            var b = outline[i];
            var c = outline[(i + 1) % outline.Length];
            if (Geometry3D.GetClosestPointToSegment(b, a, c).DistanceSquaredTo(b) > .0324f) result.Add(b);
        }
        return result.Count >= 3 ? result.ToArray() : outline;
    }
}
