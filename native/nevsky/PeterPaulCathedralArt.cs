using System.Collections.Generic;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class PeterPaulCathedralArt
{
    internal const string AreaKey = "relation/2594681/0";
    private static readonly Vector3 Axis = new Vector3(.895f, 0, -.446f).Normalized();
    private static readonly Vector3 South = Axis.Cross(Vector3.Up);
    private static readonly Color Plaster = new("#d0b782");
    private static readonly Color Ivory = new("#e5d6ad");

    internal static bool IsReplacedPart(MapArea _, MapArea area) =>
        area.Id is 3080921 or 3080922 or 3080923 or 3080925 or 3085351
            or >= 3216414 and <= 3216429 or 3216746 or 3243273 or 3243274 or 3243275 or 3243488 or 5401457
            or 14293057 or 14293059;

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var limits = area.Bounds.GetCenter();
        var center = new Vector3(limits.X - 24.31f, ground.Y, limits.Y + 10.77f);
        var facade = new LandmarkFacade(surfaces, Plaster, Ivory);
        var wall = surfaces[MapSurface.MonumentPlaster];
        var stone = surfaces[MapSurface.MonumentStone];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var roof = surfaces[MapSurface.RoofCopper];
        var gold = surfaces[MapSurface.RoofGold];
        LandmarkFacade.Storey[] floors = [new(.71f, 11.46f, 2.98f, 8.15f, 1.65f), new(11.46f, 18.39f, 13.42f, 16.65f)];
        var winding = Winding(area.Outer, center);
        for (var edge = 0; edge < area.Outer.Length; edge++)
            facade.Wall(area.Outer[edge] with { Y = ground.Y }, area.Outer[(edge + 1) % area.Outer.Length] with { Y = ground.Y },
                winding, 5.92f, floors);
        roof.Paint(new Color("#527366"));
        var hipped = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(hipped, ground.Y + 23.84f, 23.84f, 5.45f, -1).Add(area, roof);

        TowerTier(7.43f, .49f, 23.16f, 6.27f, 16.19f, 2.01f);
        TowerTier(5.83f, 23.16f, 40.62f, 26.81f, 34.58f, 2.18f);
        TowerTier(4.24f, 40.62f, 55.02f, 43.76f, 50.06f, 1.51f);
        TowerTier(3.54f, 55.02f, 64.74f, 56.74f, 61.01f, 1.09f);
        Volutes(7.29f, 23.37f, 5.68f, 7.59f);
        Volutes(5.63f, 40.83f, 4.12f, 5.05f);
        for (var face = 0; face < 4; face++)
        {
            var outward = South.Rotated(Vector3.Up, face * Mathf.Pi / 2);
            var across = Vector3.Up.Cross(outward);
            var dial = center + outward * 3.65f + Vector3.Up * 63.53f;
            trim.Paint(Ivory);
            Oval(trim, outward, across, 26, [(dial - outward * .14f, .85f, .85f), (dial, .82f, .82f)]);
            var metal = surfaces[MapSurface.MonumentBronze];
            metal.Paint(new Color("#5e5646"));
            var pivot = dial + outward * .045f;
            Tube(metal, [(pivot, .034f), (pivot + Vector3.Up * .55f, .026f)]);
            Tube(metal, [(pivot, .041f), (pivot - Vector3.Up * .16f + across * .36f, .034f)]);
        }

        var entrance = center - Axis * 8.35f;
        stone.Paint(new Color("#a49b88"));
        stone.Box(entrance - Vector3.Up * .55f, South * 4.36f, Axis * 1.66f, .93f);
        trim.Paint(Ivory);
        trim.Box(entrance + Vector3.Up * 7.21f, South * 4.13f, Axis * 1.30f, .48f);
        for (var i = 0; i < 4; i++)
            Lathe(trim, entrance + South * ((i - 1.5f) * 2.17f) - Axis * .74f, 24,
                [(.38f, .49f), (.66f, .43f), (1.05f, .34f), (6.59f, .29f), (7.18f, .46f)]);

        roof.Paint(new Color("#9b824b"));
        Lathe(roof, center, 32, [(64.62f, 3.78f), (65.02f, 4.09f), (65.62f, 3.84f),
            (66.97f, 3.39f), (68.77f, 2.81f), (69.42f, 2.73f)]);
        trim.Paint(Ivory);
        Lathe(trim, center, 24, [(68.97f, 2.52f), (69.43f, 2.40f), (72.29f, 2.39f), (73.55f, 2.77f), (74.05f, 2.64f)]);
        gold.Paint(new Color("#c4a160"));
        Lathe(gold, center, 12, [(73.98f, 2.64f), (76.76f, 2.23f), (82.06f, 1.97f), (90.79f, 1.52f),
            (99.25f, 1.04f), (107.84f, .58f), (115.92f, .26f), (116.19f, .26f)]);
        Lathe(gold, center, 24, [(116.06f, .23f), (116.32f, .43f), (116.65f, .56f), (117.04f, .47f), (117.29f, .19f)]);
        Tube(gold, [(Top(0, 117.15f, 0), .107f), (Top(0, 122.51f, 0), .085f)]);
        Tube(gold, [(Top(-1.28f, 120.96f, 0), .08f), (Top(1.37f, 120.96f, 0), .08f)]);
        Tube(gold, [(Top(.82f, 119.57f, -.06f), .22f), (Top(1.31f, 120.27f, .03f), .34f),
            (Top(1.54f, 120.60f, .06f), .222f), (Top(1.78f, 120.79f, .11f), .20f)]);
        foreach (var side in new[] { -1, 1 })
        {
            var across = South * side;
            var root = Top(1.26f, 120.22f, 0);
            var tip = Top(2.57f, 122.05f, 0) + across * .49f;
            var fold = Top(2.10f, 121.26f, 0) + across * .31f;
            var edge = Top(1.92f, 120.55f, 0) + across * .31f;
            Quad(gold, root, tip, fold, edge, across);
            Quad(gold, root, tip, fold, edge, -across);
        }

        void TowerTier(float half, float bottom, float top, float sill, float lintel, float arch)
        {
            trim.Paint(Ivory);
            Box(trim, Top(0, top - .38f, 0), half + .36f, half + .36f, .38f);
            for (var face = 0; face < 4; face++)
            {
                var outward = South.Rotated(Vector3.Up, face * Mathf.Pi / 2);
                var along = Vector3.Up.Cross(outward);
                var a = center + outward * half;
                var inset = half * .55f;
                facade.Wall(a - along * inset, a + along * inset, -1, half * 3,
                    [new(bottom, top - .29f, sill, lintel, arch)], false);
                wall.Paint(Plaster);
                for (var flank = -1; flank <= 1; flank += 2)
                {
                    var left = a + along * (inset * flank);
                    var right = a + along * (half * flank);
                    Quad(wall, left + Vector3.Up * bottom, right + Vector3.Up * bottom, right + Vector3.Up * (top - .29f),
                        left + Vector3.Up * (top - .29f), outward);
                    trim.Paint(Ivory);
                    var pilaster = a + along * ((half - .36f) * flank);
                    trim.Box(pilaster + Vector3.Up * (bottom + .12f), along * .28f, -outward * .137f, top - bottom - .57f);
                }
            }
        }

        void Volutes(float outer, float bottom, float inner, float rise)
        {
            for (var direction = 0; direction < 4; direction++)
            {
                var normal = South.Rotated(Vector3.Up, direction * Mathf.Pi / 2);
                var side = Vector3.Up.Cross(normal);
                for (var flank = -1; flank <= 1; flank += 2)
                {
                    var points = new Vector3[]
                    {
                        center + normal * inner + side * (outer * flank) + Vector3.Up * bottom,
                        center + normal * inner + side * (outer * flank) + Vector3.Up * (bottom + rise * .29f),
                        center + normal * inner + side * ((outer - .36f) * flank) + Vector3.Up * (bottom + rise * .39f),
                        center + normal * inner + side * ((inner + .51f) * flank) + Vector3.Up * (bottom + rise * .62f),
                        center + normal * inner + side * (inner * flank) + Vector3.Up * (bottom + rise)
                    };
                    wall.Paint(Plaster);
                    var toe = center + normal * inner + side * (inner * flank) + Vector3.Up * bottom;
                    trim.Paint(Ivory);
                    for (var i = 1; i < points.Length; i++)
                    {
                        Face(wall, toe, points[i - 1], points[i], normal);
                        Face(wall, toe, points[i - 1], points[i], -normal);
                        Tube(trim, [(points[i - 1], .112f), (points[i], .115f)]);
                    }
                }
            }
        }

        Vector3 Top(float x, float y, float d) => center + Axis * x + Vector3.Up * y + South * d;
        void Box(MeshTriangles mesh, Vector3 point, float width, float depth, float height) =>
            mesh.Box(point, Axis * width, -South * depth, height);
    }
}
