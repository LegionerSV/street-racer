using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class IsaacCathedralArt
{
    internal const string AreaKey = "relation/3229838/0";
    private static readonly Vector3 Axis = new Vector3(.807f, 0, -.590f).Normalized();
    private static readonly Vector3 South = Axis.Cross(Vector3.Up);
    private static readonly Color Marble = new("#b4b0a7");
    private static readonly Color Cornice = new("#c5bcab");
    private static readonly Color Granite = new("#886758");
    private static readonly Color Bronze = new("#506b57");

    internal static bool IsReplacedPart(MapArea _, MapArea area) =>
        area.Id is >= 3229896 and <= 3229901 or >= 3229921 and <= 3229928;

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var limits = area.Bounds.GetCenter();
        var center = new Vector3(limits.X - .55f, ground.Y, limits.Y - .27f);
        var stone = surfaces[MapSurface.MonumentStone];
        var wall = surfaces[MapSurface.MonumentMarble];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var bronze = surfaces[MapSurface.MonumentBronze];
        var gold = surfaces[MapSurface.RoofGold];
        var roof = surfaces[MapSurface.RoofCopper];
        var marble = StreamFacades.TaggedWallColour(area) ?? Marble;
        var facade = new LandmarkFacade(surfaces, marble, Cornice, MapSurface.MonumentMarble);
        var outline = new[] { At(-32.68f, 0, -32.40f), At(31.19f, 0, -32.40f), At(31.19f, 0, 33.25f), At(-32.68f, 0, 33.25f) };
        var winding = Winding(outline, center);
        LandmarkFacade.Storey[] floors = [new(.78f, 24.79f, 5.51f, 16.91f, 2.92f)];
        for (var edge = 0; edge < 4; edge++)
            facade.Wall(outline[edge], outline[(edge + 1) % 4], winding, 10.61f, floors);
        wall.Paint(marble);
        Box(wall, center + Vector3.Up * 24.76f, Axis, South, 31.91f, 32.79f, 11.77f);
        trim.Paint(Cornice);
        Box(trim, center + Vector3.Up * 24.68f, Axis, South, 32.28f, 33.02f, .52f);
        Box(trim, center + Vector3.Up * 35.68f, Axis, South, 32.43f, 33.13f, .93f);
        roof.Paint(new Color("#6a7364"));
        Box(roof, center + Vector3.Up * 36.61f, Axis, South, 31.82f, 32.37f, .35f);

        Portico(South, Axis, 39.84f, 18.65f, true);
        Portico(-South, Axis, 41.05f, 18.65f, true);
        Portico(Axis, South, 47.40f, 22.05f, false);
        Portico(-Axis, South, 46.89f, 22.05f, false);
        for (var x = -1; x <= 1; x += 2)
        for (var z = -1; z <= 1; z += 2)
        {
            var bell = At(x * 25.07f, 0, z * 26.28f);
            Drum(bell, 4.93f, 8, [new(36.83f, 51.72f, 40.64f, 47.87f, 1.16f)]);
            trim.Paint(Cornice);
            Lathe(trim, bell, 32, [(50.91f, 5.04f), (51.62f, 5.14f), (52.22f, 5.03f)]);
            gold.Paint(new Color("#c0a061"));
            Lathe(gold, bell, 40, [(52.16f, 4.72f), (52.93f, 4.42f), (55.08f, 3.80f), (57.60f, 2.52f),
                (59.62f, 1.13f), (60.11f, .59f), (60.53f, .38f)]);
            Cross(bell + Vector3.Up * 60.53f, 2.23f, 1.62f);
            Figure(At(x * 31.13f, 36.55f, z * 31.47f), (Axis * x + South * z).Normalized(), 2.78f, true);
        }

        stone.Paint(new Color("#9c9485"));
        Lathe(stone, center, 72, [(36.52f, 19.02f), (38.19f, 19.02f), (38.71f, 18.83f),
            (43.10f, 18.25f), (44.88f, 17.91f), (46.12f, 17.91f)]);
        Drum(center, 13.41f, 24, [new(44.83f, 69.86f, 52.15f, 64.18f, 1.48f)]);
        for (var i = 0; i < 24; i++)
        {
            var radial = Axis.Rotated(Vector3.Up, i * Mathf.Tau / 24);
            var foot = center + radial * 16.16f;
            Column(foot, 45.52f, 21.64f, .78f);
            Figure(foot + Vector3.Up * 69.12f, radial, 1.39f, false);
        }
        trim.Paint(Cornice);
        Lathe(trim, center, 80, [(66.93f, 17.07f), (68.02f, 17.47f), (68.66f, 17.81f), (69.12f, 17.81f),
            (69.76f, 17.20f), (70.44f, 15.92f), (71.7f, 14.51f), (72.15f, 13.31f)]);
        (float Height, float Radius)[] dome = [(72.08f, 12.90f), (74.01f, 12.88f), (76.32f, 12.55f),
            (79.00f, 11.92f), (81.88f, 10.84f), (84.28f, 9.35f), (86.85f, 7.35f),
            (88.86f, 5.36f), (90.16f, 3.09f), (90.65f, 2.34f)];
        gold.Paint(new Color("#c7a355"));
        Lathe(gold, center, 96, dome);
        gold.Paint(new Color("#d0b06a"));
        for (var i = 0; i < 24; i++)
        {
            var radial = Axis.Rotated(Vector3.Up, i * Mathf.Tau / 24);
            Tube(gold, dome.Select(level =>
                (center + radial * level.Radius + Vector3.Up * level.Height, .117f)).ToArray());
        }
        Drum(center, 2.56f, 8, [new(90.36f, 95.95f, 91.59f, 94.21f, .41f)]);
        gold.Paint(new Color("#c3a05e"));
        Lathe(gold, center, 36, [(95.79f, 2.65f), (96.22f, 2.59f), (97.06f, 2.01f),
            (98.18f, 1.17f), (98.73f, .53f), (99.06f, .24f)]);
        Cross(center + Vector3.Up * 98.82f, 2.68f, 1.81f);

        void Portico(Vector3 normal, Vector3 axis, float face, float halfWidth, bool doubleRow)
        {
            Vector3 P(float x, float y, float d) => center + axis * x + Vector3.Up * y + normal * (face + d);
            stone.Paint(new Color("#a49b8a"));
            for (var step = 0; step < 9; step++)
                Box(stone, P(0, -.55f + step * .22f, -2.54f - step * .43f), axis, normal,
                    halfWidth + 2.24f - step * .078f, 6.46f - step * .28f, .22f);
            for (var i = 0; i < 8; i++)
            {
                var axisOffset = Mathf.Lerp(-halfWidth, halfWidth, i / 7f);
                Column(P(axisOffset, 0, -.49f), 1.43f, 18.92f, 1);
                if (doubleRow) Column(P(axisOffset, 0, -5.00f), 1.43f, 18.92f, 1);
            }
            trim.Paint(Cornice);
            Box(trim, P(0, 20.25f, -3.72f), axis, normal, halfWidth + 2.08f, 5.99f, .66f);
            wall.Paint(new Color("#a38c77"));
            Box(wall, P(0, 20.90f, -3.68f), axis, normal, halfWidth + 1.94f, 5.92f, 1.71f);
            trim.Paint(Cornice);
            Box(trim, P(0, 22.59f, -3.65f), axis, normal, halfWidth + 2.20f, 6.09f, .52f);
            var left = P(-halfWidth - 2.17f, 23.07f, 2.4f);
            var right = P(halfWidth + 2.17f, 23.07f, 2.4f);
            var apex = P(0, 29.53f, 2.4f);
            Face(wall, left, apex, right, normal);
            Face(trim, left, apex, apex + Vector3.Up * .39f, normal);
            Face(trim, right, apex, apex + Vector3.Up * .39f, normal);
            roof.Paint(new Color("#687062"));
            Quad(roof, left, apex, apex - normal * 12.2f, left - normal * 12.2f, Vector3.Up);
            Quad(roof, apex, right, right - normal * 12.2f, apex - normal * 12.2f, Vector3.Up);
            for (var figure = -5; figure <= 5; figure++)
            {
                var x = figure * (halfWidth + .5f) / 5.62f;
                var size = 1.07f + 2.42f * (1 - Math.Abs(figure) / 5.5f);
                Figure(P(x, 23.46f, 2.63f), normal, size, false);
            }
            Figure(P(0, 29.54f, 2.22f), normal, 2.14f, true);
        }

        void Column(Vector3 foot, float bottom, float height, float scale)
        {
            stone.Paint(Granite);
            (float Height, float Radius)[] section = height < 20
                ? [(bottom, 1.05f * scale), (bottom + .44f, 1.01f * scale), (bottom + .74f, .88f * scale),
                    (12.35f, .817f * scale), (bottom + height - .73f, .74f * scale)]
                : [(bottom, 1.05f * scale), (bottom + .44f, 1.01f * scale), (bottom + .74f, .88f * scale),
                    (bottom + height * .53f, .817f * scale), (bottom + height - .73f, .74f * scale)];
            Lathe(stone, foot, 32, section);
            bronze.Paint(Bronze);
            Lathe(bronze, foot, 28, [(bottom + height - .82f, .72f * scale), (bottom + height - .60f, .78f * scale),
                (bottom + height - .24f, .871f * scale), (bottom + height, .96f * scale)]);
        }

        void Drum(Vector3 anchor, float radius, int count, LandmarkFacade.Storey[] floors)
        {
            var ring = Enumerable.Range(0, count).Select(i =>
                anchor + Axis.Rotated(Vector3.Up, i * Mathf.Tau / count) * radius).ToArray();
            var sign = Winding(ring, anchor);
            for (var i = 0; i < count; i++)
                facade.Wall(ring[i], ring[(i + 1) % count], sign, radius * 2, floors, false);
        }

        void Figure(Vector3 foot, Vector3 normal, float height, bool wings)
        {
            var side = Vector3.Up.Cross(normal);
            bronze.Paint(Bronze);
            Tube(bronze, [(foot + Vector3.Up * (.08f * height), .145f * height),
                (foot + normal * (.04f * height) + Vector3.Up * (.52f * height), .117f * height),
                (foot + Vector3.Up * (.74f * height), .139f * height), (foot + Vector3.Up * (.82f * height), .071f * height)]);
            Lathe(bronze, foot, 14, [(.81f * height, .061f * height), (.88f * height, .078f * height),
                (.96f * height, .068f * height), (height, .034f * height)]);
            for (var i = -1; i <= 1; i += 2)
            {
                var root = foot + side * (.106f * i * height) + Vector3.Up * (.73f * height);
                var end = root + side * (.21f * i * height) + normal * (.16f * height) - Vector3.Up * (.15f * height);
                Tube(bronze, [(root, .052f * height), (root.Lerp(end, .55f), .038f * height), (end, .027f * height)]);
                if (!wings) continue;
                var tip = root + side * (.44f * i * height) + Vector3.Up * (.29f * height) - normal * (.14f * height);
                Face(bronze, root, tip, end - normal * (.15f * height), normal);
                Face(bronze, root, tip, end - normal * (.15f * height), -normal);
            }
        }

        void Cross(Vector3 foot, float height, float width)
        {
            Tube(gold, [(foot, .071f), (foot + Vector3.Up * height, .063f)]);
            var centerBar = foot + Vector3.Up * (height * .69f);
            Tube(gold, [(centerBar - Axis * (width * .5f), .065f), (centerBar + Axis * (width * .5f), .065f)]);
        }

        Vector3 At(float x, float y, float d) => center + Axis * x + Vector3.Up * y + South * d;
        static void Box(MeshTriangles mesh, Vector3 floor, Vector3 axis, Vector3 normal, float width, float depth, float height)
        {
            var side = Vector3.Up.Cross(axis).Dot(normal) < 0 ? -normal : normal;
            mesh.Box(floor, axis * width, side * depth, height);
        }
    }
}
