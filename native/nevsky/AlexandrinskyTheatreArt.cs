using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class AlexandrinskyTheatreArt
{
    internal const string AreaKey = "way/28893849";
    private const float Eaves = 23.8f;
    private static readonly Vector3 Along = new Vector3(.973f, 0, .232f).Normalized();
    private static readonly Vector3 Front = Vector3.Up.Cross(Along);
    private static readonly Color Ivory = new("#e9dfc9");
    private static readonly Color Ochre = new("#ccae73");

    internal static void Add(MapArea area, Vector3 origin, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var wall = surfaces[MapSurface.MonumentPlaster];
        var granite = surfaces[MapSurface.MonumentStone];
        var glass = surfaces[MapSurface.FacadeGlass];
        var architecture = surfaces[MapSurface.FacadeArchitecture];
        var bronze = surfaces[MapSurface.MonumentBronze];
        var roof = surfaces[MapSurface.RoofSeam];
        var center = new Vector3(area.Bounds.GetCenter().X + 8.83f, origin.Y, area.Bounds.Position.Y + 4.96f);
        foreach (var ring in area.Holes.Prepend(area.Outer))
        {
            var winding = Winding(ring, origin) * (ring == area.Outer ? 1 : -1);
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i] with { Y = origin.Y };
                var b = ring[(i + 1) % ring.Length] with { Y = origin.Y };
                var centerPanel = (a + b) * .5f - center;
                var loggia = Math.Abs(centerPanel.Dot(Front)) < .85f && Math.Abs(centerPanel.Dot(Along)) < 12.2f;
                RossiFacade.AddWall(wall, granite, glass, a, b, winding, loggia ? 3.48f : 0, Eaves, Ochre);
            }
        }
        roof.Paint(new Color("#706d62"));
        var hipped = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(hipped, origin.Y + 26.4f, 26.4f, 2.6f, -1).Add(area, roof);
        AddLoggia(center, granite, wall, architecture, bronze);
    }

    private static void AddLoggia(Vector3 center, MeshTriangles granite, MeshTriangles wall, MeshTriangles architecture,
        MeshTriangles bronze)
    {
        granite.Paint(new Color("#9e9387"));
        for (var step = 0; step < 4; step++)
            Block(granite, 0, step * .14f, .98f - step * .19f, 9.02f, .14f, 1.38f);
        wall.Paint(Ivory);
        Block(wall, 0, 5.84f, -1.32f, 12.53f, .49f, 2.55f);
        Block(wall, 0, 18.65f, -1.29f, 12.60f, .64f, 2.55f);
        Block(wall, 0, 22.56f, -.47f, 15.18f, .60f, 2.25f);
        wall.Paint(Ochre);
        Block(wall, 0, 19.27f, -1.24f, 12.28f, 3.30f, 2.36f);
        Block(wall, 0, 23.15f, -.61f, 14.56f, 2.31f, 2.0f);
        wall.Paint(Ivory);
        Block(wall, 0, 25.20f, -.45f, 14.72f, .27f, 2.09f);

        architecture.Paint(Ivory);
        for (var i = 0; i < 6; i++) DrawColumn(At((i - 2.5f) * 4.44f, 0, .85f));
        for (var side = -1; side <= 1; side += 2)
        {
            for (var i = 0; i < 8; i++) DrawColumn(At(side * 27.64f, 0, -23.17f - i * 4.31f));
            var x = 16.91f * side;
            wall.Paint(new Color("#95846a"));
            Block(wall, x, 6.46f, .29f, 1.21f, 5.92f, .09f);
            architecture.Paint(Ivory);
            Tube(architecture, [(At(x, 6.53f, .40f), .37f), (At(x + side * .06f, 7.79f, .43f), .35f),
                (At(x + side * .07f, 8.87f, .49f), .30f), (At(x + side * .06f, 9.93f, .52f), .24f),
                (At(x + side * .10f, 10.36f, .55f), .195f)]);
            var relief = At(side * 8.8f, 24.16f, 1.44f);
            Face(architecture, relief - Along * 1.68f, relief + Vector3.Up * .64f - Along * .25f,
                relief + Along * 1.47f + Vector3.Up * .25f, Front);
            Face(architecture, relief + Along * 1.47f + Vector3.Up * .25f,
                relief - Along * .26f + Vector3.Up * .64f, relief + Along * .30f - Vector3.Up * .31f, Front);
        }

        bronze.Paint(new Color("#414b44"));
        Block(bronze, 0, 25.42f, -.92f, 5.06f, .32f, 2.24f);
        AddQuadriga(bronze, At(0, 25.67f, -.81f));

        void DrawColumn(Vector3 point) => Lathe(architecture, point, 28, [(6.33f, .68f), (6.6f, .68f),
            (6.76f, .54f), (10f, .52f), (16.9f, .46f), (17.18f, .53f), (17.47f, .62f), (18.40f, .74f), (18.68f, .75f)]);

        Vector3 At(float x, float y, float d) => center + Along * x + Vector3.Up * y + Front * d;
        void Block(MeshTriangles mesh, float x, float y, float d, float halfWidth, float height, float halfDepth) =>
            mesh.Box(At(x, y, d), Along * halfWidth, Front * halfDepth, height);
    }

    private static void AddQuadriga(MeshTriangles mesh, Vector3 origin)
    {
        for (var horse = 0; horse < 4; horse++)
        {
            var x = (horse - 1.5f) * 2.05f;
            var d = horse is 0 or 3 ? -.25f : .07f;
            ChariotHorseArt.Add(mesh, Point(x, 0, d), Along, Front, 1, horse % 2 == 0);
        }

        mesh.Box(Point(0, .67f, -2.72f), Along * .8f, Front * .52f, .34f);
        for (var side = -1; side <= 1; side += 2)
        {
            var hub = Point(side * .94f, .64f, -2.62f);
            var ring = Enumerable.Range(0, 25).Select(i =>
            {
                var a = i * Mathf.Tau / 24;
                return (hub + (Front * Mathf.Cos(a) + Vector3.Up * Mathf.Sin(a)) * .58f, .044f);
            }).ToArray();
            for (var i = 0; i < ring.Length - 1; i++) Tube(mesh, [ring[i], ring[i + 1]]);
        }
        Tube(mesh, [(Point(0, .97f, -2.80f), .32f), (Point(0, 1.88f, -2.82f), .37f),
            (Point(0, 2.44f, -2.72f), .32f), (Point(0, 2.67f, -2.70f), .2f), (Point(.06f, 3.08f, -2.65f), .189f)]);
        for (var side = -1; side <= 1; side += 2)
            Tube(mesh, [(Point(.30f * side, 2.44f, -2.70f), .128f), (Point(.51f * side, 2.27f, -2.35f), .11f),
                (Point(.66f * side, 2.45f, -1.88f), .075f)]);

        Vector3 Point(float x, float y, float d) => origin + Along * x + Vector3.Up * y + Front * d;
    }
}
