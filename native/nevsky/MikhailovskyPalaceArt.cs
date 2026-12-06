using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class MikhailovskyPalaceArt
{
    internal const string AreaKey = "relation/1502547/0";
    private const float Eaves = 21.95f;
    private static readonly Vector3 Along = new Vector3(.974f, 0, .224f).Normalized();
    private static readonly Vector3 Front = Along.Cross(Vector3.Up);
    private static readonly Color Ivory = new("#e9e1d1");
    private static readonly Color MainPlaster = new("#cbb587");

    internal static void Add(MapArea area, Vector3 origin, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var wall = surfaces[MapSurface.MonumentPlaster];
        var granite = surfaces[MapSurface.MonumentStone];
        var glass = surfaces[MapSurface.FacadeGlass];
        var architecture = surfaces[MapSurface.FacadeArchitecture];
        var roof = surfaces[MapSurface.RoofSeam];
        var center = new Vector3(area.Bounds.GetCenter().X - 5.54f, origin.Y, area.Bounds.End.Y - 13.36f);
        foreach (var ring in area.Holes.Prepend(area.Outer))
        {
            var sign = Winding(ring, origin) * (ring == area.Outer ? 1 : -1);
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i] with { Y = origin.Y };
                var b = ring[(i + 1) % ring.Length] with { Y = origin.Y };
                var relative = (a + b) * .5f - center;
                var belowPortico = Math.Abs(relative.Dot(Along)) < 14.8f && Math.Abs(relative.Dot(Front)) < 1.05f;
                RossiFacade.AddWall(wall, granite, glass, a, b, sign, belowPortico ? 4.3f : 0, Eaves, MainPlaster);
            }
        }
        roof.Paint(new Color("#72746a"));
        var hipped = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(hipped, origin.Y + 24.03f, 24.03f, 2.08f, -1).Add(area, roof);
        AddPortico(center, granite, wall, architecture, roof);
    }

    private static void AddPortico(Vector3 center, MeshTriangles granite, MeshTriangles wall, MeshTriangles architecture,
        MeshTriangles roof)
    {
        granite.Paint(new Color("#a49786"));
        for (var step = 0; step < 8; step++)
        {
            var back = -.9f;
            var edge = 4.98f - step * .56f;
            granite.Box(At(0, step * .18f, (edge + back) * .5f), Along * 6.62f,
                -Front * ((edge - back) * .5f), .18f);
        }
        wall.Paint(MainPlaster);
        const float spacing = 3.89f;
        for (var bay = 0; bay < 7; bay++)
        {
            var left = (bay - 3.5f) * spacing + .62f;
            var right = (bay - 2.5f) * spacing - .62f;
            var floor = bay is 2 or 3 or 4 ? 1.44f : 0;
            Block(wall, left - .63f, left, floor, 8.78f, .8f, -.41f);
            Block(wall, right, right + .63f, floor, 8.78f, .8f, -.41f);
            for (var slice = 0; slice < 12; slice++)
            {
                var u = slice / 12f;
                var v = (slice + 1) / 12f;
                var x0 = Mathf.Lerp(left, right, u);
                var x1 = Mathf.Lerp(left, right, v);
                var y0 = 5.18f + 1.31f * Mathf.Sqrt(1 - (2 * u - 1) * (2 * u - 1));
                var y1 = 5.18f + 1.31f * Mathf.Sqrt(1 - (2 * v - 1) * (2 * v - 1));
                Panel(wall, At(x0, y0, .80f), At(x0, 8.8f, .8f), At(x1, 8.8f, .8f), At(x1, y1, .80f), Front);
                Panel(wall, At(x0, y0, .80f), At(x0, y0, -.62f), At(x1, y1, -.62f), At(x1, y1, .80f), Vector3.Down);
            }
        }
        wall.Paint(Ivory);
        Block(wall, -14.48f, 14.48f, 8.74f, 9.22f, 1.22f, -4.9f);
        wall.Paint(new Color("#c3ac83"));
        Block(wall, -14.78f, 14.78f, 19.92f, 21.41f, 1.15f, -5.2f);
        wall.Paint(Ivory);
        Block(wall, -15.38f, 15.38f, 21.40f, 21.97f, 1.44f, -5.5f);

        architecture.Paint(Ivory);
        for (var column = 0; column < 8; column++)
        {
            var x = (column - 3.5f) * spacing;
            Lathe(architecture, At(x, 0, .12f), 28, [(9.19f, .75f), (9.46f, .75f), (9.59f, .58f), (10f, .57f),
                (17.95f, .47f), (18.40f, .47f), (18.53f, .51f), (18.76f, .57f), (19.15f, .66f), (19.67f, .78f), (19.93f, .80f)]);
            for (var leaf = 0; leaf < 8; leaf++)
            {
                var angle = leaf * Mathf.Tau / 8;
                var normal = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var root = At(x, 18.73f, .12f) + normal * .52f;
                var tip = At(x, 19.61f, .12f) + normal * .77f;
                var side = normal.Cross(Vector3.Up) * .13f;
                Face(architecture, root - side, root + side, tip, normal);
            }
        }
        var peak = At(0, 24.55f, 1.38f);
        var leftRoof = At(-15.27f, 21.89f, 1.38f);
        var rightRoof = At(15.27f, 21.89f, 1.38f);
        wall.Paint(new Color("#cdb68e"));
        Face(wall, leftRoof, peak, rightRoof, Front);
        architecture.Paint(Ivory);
        Panel(architecture, leftRoof - Vector3.Up * .18f, leftRoof + Vector3.Up * .06f, peak + Vector3.Up * .14f,
            peak - Vector3.Up * .10f, Front);
        Panel(architecture, rightRoof - Vector3.Up * .18f, rightRoof + Vector3.Up * .06f, peak + Vector3.Up * .14f,
            peak - Vector3.Up * .10f, Front);
        roof.Paint(new Color("#666b61"));
        Panel(roof, leftRoof, peak, peak - Front * 7.24f, leftRoof - Front * 7.24f, Vector3.Up);
        Panel(roof, peak, rightRoof, rightRoof - Front * 7.24f, peak - Front * 7.24f, Vector3.Up);

        for (var side = -1; side <= 1; side += 2)
        {
            var x = 7.64f * side;
            granite.Paint(new Color("#aaa090"));
            Block(granite, x - .72f, x + .72f, 0, 1.45f, 3.05f, 1.3f);
            architecture.Paint(Ivory);
            for (var paw = -1; paw <= 1; paw += 2)
            {
                Tube(architecture, [(At(x + paw * .21f, 1.49f, 2.73f), .11f), (At(x + paw * .18f, 2.02f, 2.61f), .14f)]);
                Tube(architecture, [(At(x + paw * .21f, 1.49f, 1.68f), .11f), (At(x + paw * .17f, 1.98f, 1.85f), .17f)]);
            }
            Tube(architecture, [(At(x, 1.96f, 1.60f), .28f), (At(x, 2.14f, 2.11f), .34f), (At(x, 2.31f, 2.63f), .29f)]);
            Tube(architecture, [(At(x, 2.28f, 2.48f), .25f), (At(x, 2.59f, 2.72f), .28f), (At(x, 2.52f, 3.0f), .16f)]);
        }

        Vector3 At(float x, float y, float d) => center + Along * x + Vector3.Up * y + Front * d;
        void Block(MeshTriangles mesh, float left, float right, float bottom, float top, float front, float back) =>
            mesh.Box(At((left + right) * .5f, bottom, (front + back) * .5f), Along * ((right - left) * .5f),
                -Front * ((front - back) * .5f), top - bottom);
    }

    private static void Panel(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        Face(mesh, a, b, c, normal);
        Face(mesh, a, c, d, normal);
    }
}
