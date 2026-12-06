using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class StockExchangeArt
{
    internal const string AreaKey = "relation/3084726/0";
    private static readonly Vector3 Axis = new Vector3(.859f, 0, -.512f).Normalized();
    private static readonly Vector3 Across = Vector3.Up.Cross(Axis);
    private static readonly Color Ivory = new("#dfd9c9");

    internal static bool IsReplacedPart(MapArea parent, MapArea part)
    {
        var center = part.Bounds.GetCenter();
        return part.Tag("building:part") is not ("" or "no") && parent.Bounds.Grow(.65f).Encloses(part.Bounds) &&
            parent.Contains(new Vector3(center.X, 0, center.Y));
    }

    internal static void Add(MapArea area, Vector3 origin, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var granite = surfaces[MapSurface.MonumentStone];
        var plaster = surfaces[MapSurface.MonumentPlaster];
        var glass = surfaces[MapSurface.FacadeGlass];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var roof = surfaces[MapSurface.RoofSeam];
        var offsets = area.Outer.Select(point => point - origin).ToArray();
        var longOffsets = offsets.Select(point => point.Dot(Axis)).ToArray();
        var wideOffsets = offsets.Select(point => point.Dot(Across)).ToArray();
        var center = origin + Axis * ((longOffsets.Min() + longOffsets.Max()) * .5f) +
            Across * ((wideOffsets.Min() + wideOffsets.Max()) * .5f);

        granite.Paint(new Color("#a59a8a"));
        Box(granite, 0, -.18f, 0, 42.07f, 2.92f, 29.82f);
        granite.Paint(new Color("#b5a999"));
        Box(granite, 0, 2.72f, 0, 42.23f, .28f, 29.96f);
        for (var side = -1; side <= 1; side += 2)
        {
            AddStairs(Axis * side, Across, 42.05f, 29.8f);
            AddStairs(Across * side, Axis, 29.76f, 40.3f);
        }

        plaster.Paint(Ivory);
        for (var side = -1; side <= 1; side += 2)
        {
            for (var column = 0; column < 10; column++) AddColumn(side * 39.35f, (column - 4.5f) * 6.03f);
            for (var column = 1; column < 13; column++) AddColumn((column - 6.5f) * 6.05f, side * 27.13f);
        }
        plaster.Paint(new Color("#e9e3d6"));
        Box(plaster, 0, 13.94f, 0, 41.02f, .43f, 28.78f);
        Box(plaster, 0, 14.33f, 0, 40.72f, 2.46f, 28.48f);
        Box(plaster, 0, 16.77f, 0, 41.29f, .53f, 29.05f);
        roof.Paint(new Color("#77776c"));
        Box(roof, 0, 17.27f, 0, 41.34f, .30f, 29.12f);

        plaster.Paint(new Color("#d7cdb5"));
        Box(plaster, 0, 2.97f, 0, 34.8f, 22.09f, 20.92f);
        plaster.Paint(Ivory);
        Box(plaster, 0, 24.79f, 0, 35.1f, .44f, 21.22f);
        roof.Paint(new Color("#73776d"));
        Panel(roof, At(-35.28f, 25.22f, -21.32f), At(-35.28f, 29.66f, 0), At(35.28f, 29.66f, 0),
            At(35.28f, 25.22f, -21.32f), Vector3.Up);
        Panel(roof, At(-35.28f, 29.66f, 0), At(-35.28f, 25.22f, 21.32f), At(35.28f, 25.22f, 21.32f),
            At(35.28f, 29.66f, 0), Vector3.Up);

        for (var side = -1; side <= 1; side += 2)
        {
            var end = side * 35.15f;
            plaster.Paint(Ivory);
            Face(plaster, At(end, 25.07f, -21.11f), At(end, 29.66f, 0), At(end, 25.07f, 21.11f), Axis * side);
            EndWindow(end, side, 20.1f, 5.85f, 12.32f);
            for (var bay = -2; bay <= 2; bay++)
                EndWindow(side * 34.85f, side, 4.18f, 6.46f, 2.26f, bay * 6.03f);
            for (var bay = -5; bay <= 5; bay++)
            {
                var x = bay * 5.81f;
                glass.Paint(new Color("#838884"));
                Panel(glass, At(x - .89f, 19.84f, side * 20.98f), At(x - .89f, 22.01f, side * 20.98f),
                    At(x + .89f, 22.01f, side * 20.98f), At(x + .89f, 19.84f, side * 20.98f), Across * side);
            }
            AddSculpture(side, At(side * 36.0f, 25.0f, 0), trim);
        }

        void AddColumn(float x, float z) => Lathe(plaster, At(x, 0, z), 36, [(3f, .978f), (3.15f, .96f),
            (4.72f, .93f), (8f, .87f), (12.78f, .766f), (13.22f, .742f), (13.51f, .85f), (13.95f, .945f)],
            (3.15f, 13.22f, .055f));

        void AddStairs(Vector3 direction, Vector3 width, float initial, float halfWidth)
        {
            for (var step = 0; step < 16; step++)
            {
                var reach = 11.6f - step * .69f;
                var point = center + direction * (initial + (reach - .21f) * .5f) + Vector3.Up * (step * .1875f - .04f);
                var side = direction.Cross(Vector3.Up);
                if (width.Dot(side) < 0) width = -width;
                granite.Box(point, direction * ((reach + .21f) * .5f), -width * halfWidth, .232f);
            }
        }

        void EndWindow(float x, int sign, float bottom, float rise, float width, float z = 0)
        {
            var outward = Axis * sign;
            glass.Paint(new Color("#78847d"));
            var start = At(x + .04f * sign, bottom, z);
            for (var segment = 0; segment < 18; segment++)
            {
                var a = Mathf.Pi * segment / 18;
                var b = Mathf.Pi * (segment + 1) / 18;
                Face(glass, start, Curve(a), Curve(b), outward);
            }
            trim.Paint(Ivory);
            Panel(trim, start - Across * .055f, start - Across * .055f + Vector3.Up * rise + outward * .021f,
                start + Across * .055f + Vector3.Up * rise + outward * .021f, start + Across * .055f, outward);
            Vector3 Curve(float angle) => start + Across * (Mathf.Cos(angle) * width * .5f) + Vector3.Up * (Mathf.Sin(angle) * rise);
        }

        Vector3 At(float x, float y, float z) => center + Axis * x + Vector3.Up * y + Across * z;
        void Box(MeshTriangles mesh, float x, float y, float z, float length, float height, float width) =>
            mesh.Box(At(x, y, z), Axis * length, Across * width, height);
    }

    private static void AddSculpture(int side, Vector3 origin, MeshTriangles mesh)
    {
        var outward = Axis * side;
        mesh.Paint(new Color("#d4cbb9"));
        Tube(mesh, [(At(0, .66f, .54f), 1.0f), (At(0, 2.21f, .28f), .81f), (At(0, 3.75f, .10f), .65f),
            (At(-.08f, 4.66f, .09f), .43f), (At(-.11f, 5.62f, .10f), .413f), (At(-.12f, 5.91f, .13f), .16f)]);
        Tube(mesh, [(At(-.56f, 3.76f, .17f), .30f), (At(-1.20f, 3.26f, .37f), .23f), (At(-1.89f, 3.62f, .50f), .144f)]);
        Tube(mesh, [(At(.54f, 3.75f, .13f), .31f), (At(1.33f, 3.40f, .44f), .22f), (At(2.01f, 3.92f, .46f), .14f)]);
        for (var wing = -1; wing <= 1; wing += 2)
        {
            Tube(mesh, [(At(wing * 2.34f, .44f, .30f), .47f), (At(wing * 4.50f, .61f, .34f), .53f),
                (At(wing * 6.6f, .39f, .52f), .33f), (At(wing * 8.67f, .20f, .67f), .12f)]);
            Tube(mesh, [(At(wing * 3.62f, .66f, .51f), .31f), (At(wing * 3.15f, 1.74f, .62f), .46f),
                (At(wing * 2.88f, 2.31f, .61f), .331f), (At(wing * 2.70f, 2.68f, .59f), .18f)]);
        }
        if (side > 0)
        {
            Tube(mesh, [(At(1.97f, 2.44f, .49f), .068f), (At(2.19f, 6.84f, .48f), .061f)]);
            for (var tooth = -1; tooth <= 1; tooth++)
                Tube(mesh, [(At(2.17f, 6.46f, .48f), .055f), (At(2.19f + tooth * .36f, 6.86f, .48f), .046f)]);
        }

        Vector3 At(float x, float y, float forward) => origin + Across * x + Vector3.Up * y + outward * forward;
    }

    private static void Panel(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        Face(mesh, a, b, c, normal);
        Face(mesh, a, c, d, normal);
    }
}
