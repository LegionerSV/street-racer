using System.Collections.Generic;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class SmolnyInstituteArt
{
    internal const string AreaKey = "art/smolny-institute";
    private static readonly Vector3 Along = new Vector3(-.024f, 0, 1).Normalized();
    private static readonly Vector3 Front = Along.Cross(Vector3.Up);
    private static readonly Color Ivory = new("#e7e1d1");
    private static readonly Color Ochre = new("#c9b580");
    private static readonly Storey[] Wings =
        [new(.48f, 5.44f, 1.18f, 4.12f), new(5.44f, 10.77f, 6.37f, 9.40f), new(10.77f, 15.8f, 11.46f, 14.42f)];

    internal static MapArea Footprint(Vector3 facade)
    {
        var u = Along * 16;
        var v = Front * 7.5f;
        return new MapArea(AreaKey, 2133719, new() { ["building"] = "service" },
            [facade - u - v, facade + u - v, facade + u + v, facade - u + v], []);
    }

    internal static void Add(MapArea area, Vector3 center, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var facade = new LandmarkFacade(surfaces, Ochre, Ivory);
        var north = new Vector3[] { new(-28.37f, 0, -86.98f), new(11.42f, 0, -86.15f), new(9.34f, 0, -16.17f) };
        var south = new Vector3[] { new(8.44f, 0, 16.09f), new(6.24f, 0, 84.70f), new(-34.17f, 0, 83.61f) };
        AddWing(north);
        AddWing(south);
        facade.Wall(At(-15.82f, 0, .39f), At(15.82f, 0, .39f), -1, 4.12f, Wings);

        var stone = surfaces[MapSurface.MonumentStone];
        var wall = surfaces[MapSurface.MonumentPlaster];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var roof = surfaces[MapSurface.RoofSeam];
        stone.Paint(new Color("#9a9590"));
        for (var step = 0; step < 3; step++)
            Block(stone, -16.08f, 16.08f, step * .14f, (step + 1) * .14f, 9.11f - step * .34f, 4.04f);
        wall.Paint(Ivory);
        const float spacing = 4.12f;
        const float deck = 5.27f;
        for (var bay = 0; bay < 8; bay++)
        {
            var x = (bay - 3.5f) * spacing;
            Block(wall, x - .56f, x + .56f, .42f, 4.88f, 6.04f, 4.22f);
            Block(stone, x - .73f, x + .73f, .42f, .81f, 6.17f, 4.06f);
            if (bay < 7) Arch(x + spacing / 2);
        }
        Block(wall, -15.68f, 15.68f, 4.82f, 5.10f, 6.36f, .13f);
        Block(stone, -15.87f, 15.87f, 5.10f, deck, 6.48f, .09f);
        for (var column = 0; column < 8; column++)
        {
            var x = (column - 3.5f) * spacing;
            Block(stone, x - .81f, x + .81f, deck, 5.57f, 6.21f, 4.59f);
            trim.Paint(Ivory);
            var anchor = At(x, 0, 5.40f);
            Lathe(trim, anchor, 36, [(5.56f, .71f), (5.76f, .72f), (5.93f, .62f), (6.14f, .58f),
                (7.82f, .56f), (12.50f, .47f), (13.11f, .46f), (13.23f, .53f), (13.32f, .60f),
                (13.75f, .67f), (14.16f, .77f), (14.35f, .79f)], (7.82f, 12.5f, .035f));
            for (var leaf = 0; leaf < 8; leaf++)
            {
                var radial = Along.Rotated(Vector3.Up, leaf * Mathf.Tau / 8);
                var margin = radial.Cross(Vector3.Up) * .12f;
                var basePoint = anchor + Vector3.Up * 13.29f + radial * .57f;
                var tip = anchor + Vector3.Up * 13.99f + radial * .77f;
                Face(trim, basePoint - margin, basePoint + margin, tip, radial);
            }
        }

        wall.Paint(Ochre);
        Block(wall, -15.66f, 15.66f, 14.28f, 15.32f, 6.28f, .04f);
        Block(trim, -16.07f, 16.07f, 15.32f, 15.73f, 6.61f, -.06f);
        var a = At(-16.01f, 15.72f, 6.58f);
        var b = At(16.01f, 15.72f, 6.58f);
        var ridge = At(0, 18.72f, 6.58f);
        Face(wall, a, b, ridge, Front);
        Face(trim, a, ridge, ridge + Vector3.Up * .19f, Front);
        Face(trim, b, ridge, ridge + Vector3.Up * .19f, Front);
        roof.Paint(new Color("#687775"));
        var inset = Front * 7.32f;
        Quad(roof, a, ridge, ridge - inset, a - inset, Vector3.Up);
        Quad(roof, ridge, b, b - inset, ridge - inset, Vector3.Up);

        void AddWing(Vector3[] offsets)
        {
            for (var i = 1; i < offsets.Length; i++)
            {
                var a = center + offsets[i - 1];
                var b = center + offsets[i];
                var shift = (b - a).Normalized().Cross(Vector3.Up) * .43f;
                facade.Wall(a + shift, b + shift, -1, 4.16f, Wings);
            }
        }

        void Arch(float x)
        {
            const float radius = spacing / 2 - .56f;
            for (var i = 0; i < 12; i++)
            {
                var u = i * Mathf.Pi / 12;
                var v = (i + 1) * Mathf.Pi / 12;
                var x0 = x - radius * Mathf.Cos(u);
                var x1 = x - radius * Mathf.Cos(v);
                var y0 = 2.71f + 1.46f * Mathf.Sin(u);
                var y1 = 2.71f + 1.46f * Mathf.Sin(v);
                Quad(wall, At(x0, y0, 6.04f), At(x0, 4.88f, 6.04f), At(x1, 4.88f, 6.04f), At(x1, y1, 6.04f), Front);
                Quad(wall, At(x0, y0, 4.22f), At(x0, 4.88f, 4.22f), At(x1, 4.88f, 4.22f), At(x1, y1, 4.22f), -Front);
                Quad(wall, At(x0, y0, 4.22f), At(x0, y0, 6.04f), At(x1, y1, 6.04f), At(x1, y1, 4.22f), Vector3.Down);
            }
            Block(trim, x - .17f, x + .17f, 4.12f, 4.53f, 6.19f, 6.01f);
        }

        Vector3 At(float x, float y, float d) => center + Along * x + Vector3.Up * y + Front * d;
        void Block(MeshTriangles mesh, float x0, float x1, float y0, float y1, float front, float back) =>
            mesh.Box(At((x0 + x1) / 2, y0, (front + back) / 2), Along * ((x1 - x0) / 2), -Front * ((front - back) / 2), y1 - y0);
    }
}
