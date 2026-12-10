using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkFacade;
using static LandmarkMesh;

internal static class PetrikircheArt
{
    internal const string AreaKey = "way/75374318";
    private static readonly Vector3 Across = new Vector3(.975f, 0, .224f).Normalized();
    private static readonly Vector3 Front = Across.Cross(Vector3.Up);
    private static readonly Color Plaster = new("#ded5bb");
    private static readonly Color Limestone = new("#e7e0cc");
    private static readonly Color Granite = new("#9a9084");
    private static readonly Color SheetMetal = new("#666e67");
    private static readonly Color Door = new("#593b31");
    private static readonly Color Louver = new("#4c4a43");
    private const float Eaves = 18.2f;
    private const float TowerTop = 30.3f;

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var wall = surfaces[MapSurface.MonumentPlaster];
        var stone = surfaces[MapSurface.MonumentStone];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var dark = surfaces[MapSurface.FacadeWindowTrim];
        var glass = surfaces[MapSurface.FacadeGlass];
        var roof = surfaces[MapSurface.RoofSeam];
        var outline = area.Outer.Select(point => point with { Y = ground.Y }).ToArray();
        var frontDepth = outline.Max(point => point.Dot(Front));
        var facadeLine = outline.Where(IsFront).ToArray();
        // The OSM edge facing Nevsky includes split collinear segments.
        var start = facadeLine.Min(point => point.Dot(Across));
        var end = facadeLine.Max(point => point.Dot(Across));
        var half = (end - start) * .5f;
        var origin = Across * (start + half) + Front * frontDepth + Vector3.Up * ground.Y;
        var depth = frontDepth - outline.Min(point => point.Dot(Front));
        var winding = Winding(outline, origin);
        var sideFacade = new LandmarkFacade(surfaces, Plaster, Limestone);
        Storey[] naveStoreys = [new(.65f, 5.4f, 1.42f, 3.65f, .29f), new(5.4f, Eaves, 7.24f, 14.19f, .93f)];
        for (var i = 0; i < outline.Length; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Length];
            if (!IsFront(a) || !IsFront(b)) sideFacade.Wall(a, b, winding, 4.65f, naveStoreys, dress: false);
        }

        roof.Paint(SheetMetal);
        var nearRidge = At(0, 22.2f, -.10f);
        var farRidge = At(0, 22.2f, -depth + .5f);
        Quad(roof, At(-half, Eaves, 0), At(-half, Eaves, -depth), farRidge, nearRidge, Vector3.Up);
        Quad(roof, nearRidge, farRidge, At(half, Eaves, -depth), At(half, Eaves, 0), Vector3.Up);
        wall.Paint(Plaster);
        Face(wall, At(-half, Eaves, -depth), farRidge, At(half, Eaves, -depth), -Front);
        var inner = half - 5.9f;
        wall.Paint(Granite);
        Panel(wall, -half, half, -.55f, .65f, 0);
        dark.Paint(Door);
        Bay(-inner, inner, 0, 3.15f, .65f, 8.82f, 1.58f, 5.16f, 1.57f, .76f, dark);
        glass.Paint(new Color("#424e50"));
        var bayWidth = inner * .4f;
        for (var bay = -2; bay <= 2; bay++)
        {
            var x = bay * bayWidth;
            Bay(x - bayWidth * .5f, x + bayWidth * .5f, x, bayWidth * .72f, 8.82f, 15.62f,
                9.55f, 13.25f, bayWidth * .36f, 1.05f, glass);
        }
        wall.Paint(Plaster);
        Panel(wall, -inner, inner, 15.62f, Eaves, 0);
        Face(wall, At(-inner, Eaves, 0), nearRidge, At(inner, Eaves, 0), Front);
        Band(-half, half, 8.53f, .29f, .42f);
        Band(-half, half, 15.53f, .33f, .35f);
        Band(-half, half, 17.78f, .42f, .48f);
        StoneBox(0, 8.88f, .39f, inner * .94f, .31f, .18f);
        StoneBox(0, 9.75f, .48f, inner * .94f, .16f, .15f);
        for (var x = -inner + .55f; x < inner - .45f; x += .61f)
            StoneBox(x, 9.06f, .48f, .085f, .084f, .71f);

        for (var side = -1; side <= 1; side += 2)
        {
            var center = side * (half + inner) * .5f;
            Tower(center);
            StoneBox(side * 3.05f, .2f, 2.92f, .51f, .53f, 1.56f);
            Figure(side * 3.05f, 1.76f, 2.92f, .94f);
            StoneBox(side * 4.5f, 5.28f, .095f, .66f, .15f, .82f);
            StoneBox(side * 6.26f, 5.28f, .095f, .66f, .15f, .82f);
        }

        stone.Paint(Granite);
        for (var step = 0; step < 10; step++)
        {
            var distance = (10 - step) * .30f;
            Quad(stone, At(-4.2f, step * .158f, distance), At(4.2f, step * .158f, distance),
                At(4.2f, (step + 1) * .158f, distance), At(-4.2f, (step + 1) * .158f, distance), Front);
            Quad(stone, At(-4.2f, (step + 1) * .158f, distance), At(4.2f, (step + 1) * .158f, distance),
                At(4.2f, (step + 1) * .158f, distance - .30f), At(-4.2f, (step + 1) * .158f, distance - .30f), Vector3.Up);
        }
        StoneBox(0, 21.57f, -.11f, 1.38f, 1.02f, .82f);
        Figure(.11f, 22.38f, .06f, .86f);
        trim.Paint(Limestone);
        Face(trim, At(.13f, 23.24f, -.04f), At(-.93f, 24.44f, -.14f), At(-.63f, 22.83f, -.07f), Front);
        Face(trim, At(.16f, 23.24f, -.04f), At(.94f, 24.26f, -.16f), At(.68f, 22.96f, -.07f), Front);
        StoneBox(-.64f, 22.54f, .23f, .083f, .087f, 2.96f);
        StoneBox(-.64f, 24.56f, .23f, .64f, .087f, .17f);

        bool IsFront(Vector3 point) => frontDepth - point.Dot(Front) < .60f;
        Vector3 At(float x, float y, float d) => origin + Across * x + Vector3.Up * y + Front * d;

        void Panel(MeshTriangles mesh, float x0, float x1, float y0, float y1, float d) =>
            Quad(mesh, At(x0, y0, d), At(x1, y0, d), At(x1, y1, d), At(x0, y1, d), Front);

        void StoneBox(float x, float y, float d, float halfWidth, float halfDepth, float height)
        {
            stone.Paint(Limestone);
            stone.Box(At(x, y, d), Across * halfWidth, Front * halfDepth, height);
        }

        void Band(float left, float right, float height, float thickness, float projection) =>
            StoneBox((left + right) * .5f, height, 0, (right - left) * .5f, projection, thickness);

        void Bay(float left, float right, float x, float width, float bottom, float top,
            float sill, float spring, float arch, float reveal, MeshTriangles infill)
        {
            var radius = width * .5f;
            wall.Paint(Plaster);
            trim.Paint(Limestone);
            Panel(wall, left, x - radius, bottom, top, 0);
            Panel(wall, x + radius, right, bottom, top, 0);
            Panel(wall, x - radius, x + radius, bottom, sill, 0);
            Panel(infill, x - radius, x + radius, sill, spring, -reveal);
            Panel(trim, x - radius - .13f, x - radius, sill, spring, .075f);
            Panel(trim, x + radius, x + radius + .13f, sill, spring, .075f);
            Quad(trim, At(x - radius, sill, 0), At(x - radius, spring, 0), At(x - radius, spring, -reveal),
                At(x - radius, sill, -reveal), Across);
            Quad(trim, At(x + radius, sill, -reveal), At(x + radius, spring, -reveal), At(x + radius, spring, 0),
                At(x + radius, sill, 0), -Across);
            Quad(trim, At(x - radius, sill, -reveal), At(x + radius, sill, -reveal), At(x + radius, sill, 0),
                At(x - radius, sill, 0), Vector3.Up);
            for (var i = 0; i < 10; i++)
            {
                var a = i * Mathf.Pi / 10;
                var b = (i + 1) * Mathf.Pi / 10;
                var u = x - radius * Mathf.Cos(a);
                var v = x - radius * Mathf.Cos(b);
                var y = spring + arch * Mathf.Sin(a);
                var z = spring + arch * Mathf.Sin(b);
                Quad(wall, At(u, y, 0), At(v, z, 0), At(v, top, 0), At(u, top, 0), Front);
                Quad(infill, At(u, spring, -reveal), At(v, spring, -reveal), At(v, z, -reveal), At(u, y, -reveal), Front);
                Quad(trim, At(u, y, 0), At(v, z, 0), At(v, z, -reveal), At(u, y, -reveal), Vector3.Down);
                Quad(trim, At(u, y, .075f), At(v, z, .075f), Rim(b), Rim(a), Front);
            }

            Vector3 Rim(float angle) => At(x - (radius + .13f) * Mathf.Cos(angle),
                spring + (arch + .13f) * Mathf.Sin(angle), .075f);
        }

        void Tower(float x)
        {
            const float size = 5.9f;
            var l = x - size * .5f;
            var r = x + size * .5f;
            wall.Paint(Plaster);
            Panel(wall, l, r, 5.18f, 18.4f, 0);
            dark.Paint(Louver);
            for (var i = -1; i <= 1; i++)
            {
                var window = x + i * 1.44f;
                Bay(window - .72f, window + .72f, window, .84f, 23.12f, 29.72f,
                    23.82f, 28.12f, .47f, .40f, dark);
            }
            Panel(wall, l, x - 2.16f, 23.12f, TowerTop, 0);
            Panel(wall, x + 2.16f, r, 23.12f, TowerTop, 0);
            Panel(wall, x - 2.16f, x + 2.16f, 29.72f, TowerTop, 0);
            Panel(wall, l, r, 18.4f, 23.12f, 0);
            dark.Paint(Door);
            Bay(l, r, x, 1.48f, .65f, 5.18f, .83f, 3.87f, .74f, .28f, dark);
            var a = At(l, Eaves, 0);
            var b = At(r, Eaves, 0);
            var c = At(r, Eaves, -size);
            var d = At(l, Eaves, -size);
            var up = Vector3.Up * (TowerTop - Eaves);
            Quad(wall, a, d, d + up, a + up, -Across);
            Quad(wall, b, c, c + up, b + up, Across);
            Quad(wall, d, c, c + up, d + up, -Front);
            StoneBox(x, 22.82f, -size * .5f, size * .5f + .18f, size * .5f + .22f, .24f);
            StoneBox(x, TowerTop - .52f, -size * .5f, size * .5f + .36f, size * .5f + .36f, .52f);
            trim.Paint(Limestone);
            var dial = At(x, 20.86f, .11f);
            var steps = 20;
            for (var i = 0; i < steps; i++)
            {
                var p = RimPoint(i);
                var q = RimPoint(i + 1);
                Face(trim, dial, p, q, Front);
            }
            dark.Paint(Louver);
            Panel(dark, x - .035f, x + .036f, 20.83f, 21.48f, .125f);
            Panel(dark, x, x + .47f, 20.82f, 20.89f, .125f);
            roof.Paint(SheetMetal);
            var peak = At(x, TowerTop + .89f, -size * .5f);
            var e = At(l - .32f, TowerTop, .32f);
            var f = At(r + .32f, TowerTop, .32f);
            var g = At(r + .32f, TowerTop, -size - .32f);
            var h = At(l - .32f, TowerTop, -size - .32f);
            Face(roof, e, f, peak, Vector3.Up);
            Face(roof, f, g, peak, Vector3.Up);
            Face(roof, g, h, peak, Vector3.Up);
            Face(roof, h, e, peak, Vector3.Up);

            Vector3 RimPoint(int i)
            {
                var angle = i * Mathf.Tau / steps;
                return dial + Across * (.82f * Mathf.Cos(angle)) + Vector3.Up * (.82f * Mathf.Sin(angle));
            }
        }

        void Figure(float x, float y, float d, float scale)
        {
            stone.Paint(Limestone);
            var foot = At(x, y, d);
            Lathe(stone, foot, 10, [(0, .38f * scale), (.34f * scale, .29f * scale), (1.13f * scale, .28f * scale),
                (1.42f * scale, .35f * scale), (1.68f * scale, .14f * scale)]);
            Lathe(stone, foot, 10, [(1.66f * scale, .12f * scale), (1.84f * scale, .18f * scale),
                (2.03f * scale, .125f * scale), (2.08f * scale, .028f * scale)]);
        }
    }
}
