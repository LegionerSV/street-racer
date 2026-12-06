using System;
using System.Collections.Generic;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class GeneralStaffArt
{
    internal const string ArchKey = "way/100016301";
    private const float Eaves = 21.38f;
    private static readonly Vector3 Axis = new Vector3(.815f, 0, -.579f).Normalized();
    private static readonly Vector3 Front = Vector3.Up.Cross(Axis);
    private static readonly Color Plaster = new("#c8b18a");
    private static readonly Color Ivory = new("#e2d7bf");
    private static readonly Storey[] Floors = [new(.39f, 5.84f, 1.14f, 4.21f, .43f),
        new(5.84f, 11.29f, 6.56f, 10.02f), new(11.29f, 16.54f, 11.99f, 15.11f), new(16.54f, Eaves, 17.12f, 19.8f)];

    internal static MapArea WithWingProfile(MapArea area) =>
        IsWing(area) ? area with { Tags = new(area.Tags) { ["height"] = "23.15", ["roof:shape"] = "hipped",
            ["roof:height"] = "1.77", ["building:colour"] = "#c8b18a", ["roof:colour"] = "#6b6b5c" } } : area;

    internal static bool TryAddWingFace(MapArea area, Vector3 a, Vector3 b, float ground, Vector3 palaceSquare,
        IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces, StreamBuildingCuts cuts)
    {
        if (!IsWing(area)) return false;
        var face = (a + b) / 2;
        var outward = (b - a).Cross(Vector3.Up).Normalized();
        if (outward.Dot((palaceSquare - face).Normalized()) < .59f) return false;
        var nearSquare = area.Id == 1453436
            ? Math.Max(a.Z, b.Z) < area.Bounds.Position.Y + 17.6f
            : Math.Max(a.X, b.X) < area.Bounds.Position.X + 28.5f;
        if (!nearSquare) return false;
        new LandmarkFacade(surfaces, Plaster, Ivory).Wall(a with { Y = ground }, b with { Y = ground }, -1,
            4.32f, Floors, false, cuts);
        return true;
    }

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var anchor = area.Bounds.GetCenter();
        var center = new Vector3(anchor.X, ground.Y, anchor.Y) + Front * 5.0f;
        var stone = surfaces[MapSurface.MonumentStone];
        var wall = surfaces[MapSurface.MonumentPlaster];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var copper = surfaces[MapSurface.MonumentBronze];
        const float span = 8.44f;
        const float spring = 11.65f;
        const float rear = -9.83f;
        stone.Paint(new Color("#9e9386"));
        wall.Paint(Plaster);
        for (var side = -1; side <= 1; side += 2)
        {
            Block(stone, (span + 1.44f) * side, -.52f, rear * .5f, 1.47f, 5.0f, .92f);
            Block(wall, (span + 1.35f) * side, .39f, rear * .5f, 1.35f, 4.91f, 20.08f);
            trim.Paint(Ivory);
            for (var i = 0; i < 2; i++)
                Lathe(trim, Point(side * (9.2f + i * 1.77f), 0, .39f), 36,
                    [(1.13f, .78f), (1.43f, .76f), (1.83f, .66f), (3.15f, .64f), (16.40f, .53f),
                        (17.04f, .57f), (17.33f, .63f), (17.90f, .76f), (18.28f, .88f)], (3.15f, 16.4f, .038f));
            copper.Paint(new Color("#586153"));
            Figure(copper, Point(side * 10.08f, 2.82f, 1.05f), .89f, false);
        }

        for (var i = 0; i < 32; i++)
        {
            var a = i * Mathf.Pi / 32;
            var b = (i + 1) * Mathf.Pi / 32;
            var x0 = -span * Mathf.Cos(a);
            var x1 = -span * Mathf.Cos(b);
            var h0 = spring + span * Mathf.Sin(a);
            var h1 = spring + span * Mathf.Sin(b);
            wall.Paint(Plaster);
            Quad(wall, Point(x0, h0, 0), Point(x0, 20.42f, 0), Point(x1, 20.42f, 0), Point(x1, h1, 0), Front);
            Quad(wall, Point(x0, h0, rear), Point(x0, 20.42f, rear), Point(x1, 20.42f, rear), Point(x1, h1, rear), -Front);
            wall.Paint(i % 2 == 0 ? new Color("#a99c81") : new Color("#b2a488"));
            Quad(wall, Point(x0, h0, 0), Point(x0, h0, rear), Point(x1, h1, rear), Point(x1, h1, 0), Vector3.Down);
            trim.Paint(Ivory);
            Quad(trim, Point(x0, h0, .16f), Point(-9.01f * Mathf.Cos(a), spring + 9.01f * Mathf.Sin(a), .16f),
                Point(-9.01f * Mathf.Cos(b), spring + 9.01f * Mathf.Sin(b), .16f), Point(x1, h1, .16f), Front);
        }

        wall.Paint(Plaster);
        Block(wall, 0, 20.36f, rear * .5f, 11.37f, 5.11f, 3.10f);
        trim.Paint(Ivory);
        Block(trim, 0, 20.33f, rear * .5f, 11.65f, 5.39f, .32f);
        Block(trim, 0, 23.42f, rear * .5f, 11.74f, 5.43f, .53f);
        wall.Paint(new Color("#c2ac86"));
        Block(wall, 0, 23.94f, rear * .5f, 10.62f, 4.85f, 3.62f);
        trim.Paint(Ivory);
        Block(trim, 0, 27.54f, rear * .5f, 11.02f, 5.06f, .46f);
        for (var i = 0; i < 10; i++)
        {
            var flag = Point((i - 4.5f) * 1.68f, 24.62f, .035f);
            Face(trim, flag - Axis * .55f, flag + Axis * .61f + Vector3.Up * 1.16f,
                flag + Axis * .57f + Vector3.Up * .30f, Front);
        }

        copper.Paint(new Color("#4e6054"));
        Block(copper, 0, 28.0f, -2.96f, 5.27f, 3.12f, .31f);
        for (var i = 0; i < 6; i++)
        {
            var x = (i - 2.5f) * 1.99f;
            var d = i is 0 or 5 ? -1.03f : -.58f;
            ChariotHorseArt.Add(copper, Point(x, 28.23f, d), Axis, Front, 1.12f, i % 2 == 0);
        }
        Block(copper, 0, 28.55f, -3.69f, 1.68f, .95f, .49f);
        for (var side = -1; side <= 1; side += 2)
        {
            Figure(copper, Point(side * 6.56f, 28.25f, -.83f), 1.04f, false);
            var wheel = Point(side * 1.76f, 29.08f, -3.65f);
            for (var i = 0; i < 22; i++)
            {
                var a = i * Mathf.Tau / 22;
                var b = (i + 1) * Mathf.Tau / 22;
                Tube(copper, [(Wheel(a), .07f), (Wheel(b), .07f)]);
            }
            Vector3 Wheel(float angle) => wheel + (Front * Mathf.Cos(angle) + Vector3.Up * Mathf.Sin(angle)) * .78f;
        }
        Figure(copper, Point(0, 29.11f, -3.91f), 1.47f, true);

        Vector3 Point(float x, float y, float d) => center + Axis * x + Vector3.Up * y + Front * d;
        void Block(MeshTriangles mesh, float x, float y, float d, float halfWidth, float halfDepth, float height) =>
            mesh.Box(Point(x, y, d), Axis * halfWidth, Front * halfDepth, height);
    }

    private static void Figure(MeshTriangles mesh, Vector3 origin, float scale, bool winged)
    {
        Vector3 P(float x, float y, float d) => origin + (Axis * x + Vector3.Up * y + Front * d) * scale;
        Oval(mesh, Vector3.Up, Axis, 20, [(P(0, 0, 0), .33f * scale, .26f * scale), (P(0, .75f, 0), .46f * scale, .27f * scale),
            (P(0, 1.76f, .04f), .34f * scale, .26f * scale), (P(.05f, 2.59f, .07f), .44f * scale, .27f * scale),
            (P(.07f, 2.95f, .085f), .25f * scale, .17f * scale)]);
        Lathe(mesh, P(.083f, 3.17f, .092f), 18,
            [(-.24f * scale, .17f * scale), (0, .22f * scale), (.20f * scale, .22f * scale), (.34f * scale, .079f * scale)]);
        for (var side = -1; side <= 1; side += 2)
        {
            var arm = winged && side == 1;
            Tube(mesh, [(P(side * .38f, 2.65f, .10f), .17f * scale), (P(side * .60f, arm ? 3.12f : 2.15f, .20f), .123f * scale),
                (P(side * .63f, arm ? 3.86f : 1.89f, .47f), .079f * scale)]);
            if (!winged) continue;
            var root = P(side * .29f, 2.69f, -.09f);
            var tip = P(side * 1.62f, 3.40f, -.30f);
            var edge = P(side * 1.46f, 2.60f, -.29f);
            var fold = P(side * .72f, 1.82f, -.11f);
            Quad(mesh, root, tip, edge, fold, Front);
            Quad(mesh, root, tip, edge, fold, -Front);
        }
    }

    private static bool IsWing(MapArea area) => area.Id is 1453436 or 309796655;
}
