using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class MikhailovskyCastleArt
{
    internal const string AreaKey = "relation/238571/0";
    private static readonly Vector3 Axis = new Vector3(.945f, 0, -.326f).Normalized();
    private static readonly Vector3 South = Axis.Cross(Vector3.Up);
    private static readonly Color Salmon = new("#bc866d");
    private static readonly Color Limestone = new("#ddd0b6");
    private static readonly Storey[] Floors = [new(.56f, 7.65f, 1.47f, 4.65f),
        new(7.65f, 15.93f, 8.86f, 13.77f, .69f), new(15.93f, 24.36f, 17.12f, 21.64f)];

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces,
        StreamBuildingCuts cuts)
    {
        var limits = area.Bounds.GetCenter();
        var gate = new Vector3(limits.X + 19.58f, ground.Y, limits.Y + 52.84f);
        var church = new Vector3(area.Bounds.Position.X + 11.46f, ground.Y, limits.Y + 18.20f);
        var facade = new LandmarkFacade(surfaces, Salmon, Limestone);
        var stone = surfaces[MapSurface.MonumentStone];
        var wall = surfaces[MapSurface.MonumentPlaster];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var glass = surfaces[MapSurface.FacadeGlass];
        var roof = surfaces[MapSurface.RoofCopper];
        var gold = surfaces[MapSurface.RoofGold];
        foreach (var ring in area.Holes.Prepend(area.Outer))
        {
            var sign = Winding(ring, ground) * (ring == area.Outer ? 1 : -1);
            for (var i = 0; i < ring.Length; i++)
                facade.Wall(ring[i] with { Y = ground.Y }, ring[(i + 1) % ring.Length] with { Y = ground.Y }, sign,
                    4.78f, Floors, false, cuts);
        }
        roof.Paint(new Color("#686e61"));
        var shape = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(shape, ground.Y + 27.1f, 27.1f, 2.74f, -1).Add(area, roof, cuts);

        stone.Paint(new Color("#9d9281"));
        for (var sign = -1; sign <= 1; sign += 2)
        {
            Block(stone, At(7.81f * sign, -.55f, .10f), 5.19f, .91f, .88f);
            for (var course = 0; course < 12; course++)
            {
                var age = (course % 3 - 1) * .037f;
                stone.Paint(new Color("#b5a999").Lightened(age));
                Block(stone, At(7.61f * sign, .33f + course * .64f, .39f + age),
                    4.88f, .56f, .619f);
            }
        }
        wall.Paint(Limestone);
        Block(wall, At(0, 7.94f, -.10f), 12.64f, .78f, 16.27f);
        trim.Paint(new Color("#b5a386"));
        for (var side = -1; side <= 1; side += 2)
        for (var i = 0; i < 2; i++)
        {
            var anchor = At(side * (8.59f + i * 2.16f), 0, 1.00f);
            Lathe(trim, anchor, 36, [(7.62f, .81f), (7.94f, .78f), (8.18f, .66f), (8.60f, .59f),
                (17.40f, .52f), (20.36f, .49f), (20.53f, .58f), (20.97f, .78f)]);
        }
        trim.Paint(Limestone);
        Block(trim, At(0, 20.94f, .19f), 13.52f, 1.18f, 1.18f);
        Block(trim, At(0, 22.09f, .34f), 13.68f, 1.27f, .35f);
        var west = At(-13.51f, 22.40f, 1.56f);
        var east = At(13.51f, 22.40f, 1.56f);
        var apex = At(0, 28.16f, 1.56f);
        Face(trim, west, east, apex, South);
        roof.Paint(new Color("#667166"));
        Quad(roof, west, apex, apex - South * 4.84f, west - South * 4.84f, Vector3.Up);
        Quad(roof, apex, east, east - South * 4.84f, apex - South * 4.84f, Vector3.Up);
        trim.Paint(new Color("#c7b695"));
        for (var engraving = 0; engraving < 13; engraving++)
        {
            var x = (engraving - 6) * 1.6f;
            var top = 23.31f + 2.58f * (1 - Mathf.Abs(x) / 10);
            var baseMark = At(x, 23.15f, 1.58f);
            var head = At(x + .22f, top, 1.63f);
            Face(trim, baseMark - Axis * .47f, head, baseMark + Axis * .49f, South);
        }
        glass.Paint(new Color("#635954"));
        for (var i = 0; i < 16; i++)
        {
            var a = i * Mathf.Pi / 16;
            var b = (i + 1) * Mathf.Pi / 16;
            var x0 = -2.52f * Mathf.Cos(a);
            var x1 = -2.52f * Mathf.Cos(b);
            Quad(glass, At(x0, 10.37f, .697f), At(x0, 16.98f + 2.35f * Mathf.Sin(a), .697f),
                At(x1, 16.98f + 2.35f * Mathf.Sin(b), .697f), At(x1, 10.37f, .697f), South);
        }

        var north = gate - South * 109.9f;
        trim.Paint(Limestone);
        for (var i = 0; i < 8; i++)
            Lathe(trim, north + Axis * ((i - 3.5f) * 3.78f), 30, [(4.18f, .75f), (4.39f, .75f), (4.69f, .59f),
                (15.98f, .50f), (16.21f, .55f), (16.53f, .71f)]);
        Block(trim, north + Vector3.Up * 16.51f, 15.1f, 1.14f, .57f);

        roof.Paint(new Color("#547162"));
        Lathe(roof, church, 50, [(23.28f, 8.76f), (24.21f, 8.72f), (25.12f, 8.23f), (27.55f, 7.69f),
            (30.10f, 6.78f), (32.53f, 5.41f), (34.68f, 4.02f), (36.19f, 2.84f)]);
        trim.Paint(Limestone);
        Lathe(trim, church, 24, [(35.91f, 2.76f), (36.27f, 2.81f), (36.64f, 2.49f),
            (40.92f, 2.43f), (42.37f, 2.66f), (42.62f, 2.78f)]);
        gold.Paint(new Color("#bfa05e"));
        Lathe(gold, church, 8, [(42.56f, 1.91f), (43.71f, 1.53f), (48.31f, .94f), (53.62f, .57f),
            (59.62f, .25f), (60.79f, .125f)]);
        Lathe(gold, church, 20, [(60.63f, .11f), (61.02f, .35f), (61.31f, .38f), (61.59f, .16f)]);
        var foot = church + Vector3.Up * 61.44f;
        Tube(gold, [(foot, .068f), (foot + Vector3.Up * 2.61f, .061f)]);
        var bar = foot + Vector3.Up * 1.72f;
        Tube(gold, [(bar - Axis * .83f, .064f), (bar + Axis * .83f, .064f)]);

        RoundFront(new Vector3(area.Bounds.Position.X + 7.61f, ground.Y, limits.Y + 20.42f), Vector3.Left, 7.93f);
        RoundFront(new Vector3(area.Bounds.End.X - 16.83f, ground.Y, limits.Y - 16.81f), Vector3.Right, 5.79f);

        void RoundFront(Vector3 anchor, Vector3 outward, float radius)
        {
            trim.Paint(Limestone);
            for (var i = 0; i < 4; i++)
            {
                var angle = (i - 1.5f) * .46f;
                Lathe(trim, Point(angle, 0, .04f), 18, [(6.70f, .36f), (7.02f, .32f), (7.36f, .25f),
                    (18.84f, .215f), (19.15f, .31f), (19.58f, .32f)]);
            }
            for (var window = -1; window <= 1; window++)
            {
                var middle = window * .46f;
                var opening = 1.08f / radius;
                for (var i = 0; i < 10; i++)
                {
                    var u = i * Mathf.Pi / 10;
                    var v = (i + 1) * Mathf.Pi / 10;
                    var x0 = middle - opening * Mathf.Cos(u);
                    var x1 = middle - opening * Mathf.Cos(v);
                    var y0 = 14.37f + 1.29f * Mathf.Sin(u);
                    var y1 = 14.37f + 1.29f * Mathf.Sin(v);
                    var normal = outward.Rotated(Vector3.Up, (x0 + x1) / 2);
                    glass.Paint(new Color("#565c58"));
                    Quad(glass, Point(x0, 8.67f, .073f), Point(x0, y0, .073f), Point(x1, y1, .073f),
                        Point(x1, 8.67f, .073f), normal);
                    Quad(trim, Point(x0, y0, .095f), Point(x0, y0 + .22f, .095f), Point(x1, y1 + .22f, .095f),
                        Point(x1, y1, .095f), normal);
                }
            }

            Vector3 Point(float angle, float y, float lip) =>
                anchor + outward.Rotated(Vector3.Up, angle) * (radius + lip) + Vector3.Up * y;
        }

        Vector3 At(float x, float y, float d) => gate + Axis * x + Vector3.Up * y + South * d;
        void Block(MeshTriangles mesh, Vector3 floor, float width, float depth, float height) =>
            mesh.Box(floor, Axis * width, -South * depth, height);
    }
}
