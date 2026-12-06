using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkFacade;
using static LandmarkMesh;

internal static class SaviourChurchArt
{
    internal const string AreaKey = "way/28966446";

    private static readonly Vector3 Axis = new Vector3(.98f, 0, .20f).Normalized();
    private static readonly Vector3 South = Axis.Cross(Vector3.Up);
    private static readonly Color Brick = new("#975c47");
    private static readonly Color Marble = new("#d5c6a9");
    private static readonly Color Granite = new("#8e8d7f");
    private static readonly Color Copper = new("#576e61");
    private static readonly Color Gilt = new("#cfab61");
    private static readonly Color Blue = new("#35868b");
    private static readonly Color Green = new("#678a56");
    private static readonly Color Cream = new("#dbc994");
    private static readonly Color DarkBlue = new("#365c68");
    private static readonly Color[] Mosaic = [new("#607d8b"), new("#b59a63"), new("#999982"), new("#a66d56"), Marble];

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var limits = area.Bounds.GetCenter();
        var center = new Vector3(limits.X - 1.37f, ground.Y, limits.Y - 1.04f);
        var wall = surfaces[MapSurface.MonumentPlaster];
        var stone = surfaces[MapSurface.MonumentStone];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var copper = surfaces[MapSurface.RoofCopper];
        var glaze = surfaces[MapSurface.RoofTile];
        var gold = surfaces[MapSurface.RoofGold];
        var facade = new LandmarkFacade(surfaces, Brick, Marble);
        var outline = area.Outer.Select(p => new Vector3(p.X, center.Y, p.Z)).ToArray();
        var winding = Winding(outline, center);
        Storey[] baseStoreys = [new(.86f, 4.64f, 1.76f, 3.47f, .29f), new(4.64f, 14.93f, 6.85f, 11.32f, 1.25f)];
        for (var edge = 0; edge < outline.Length; edge++)
            facade.Wall(outline[edge], outline[(edge + 1) % outline.Length], winding, 3.82f, baseStoreys);
        copper.Paint(Copper.Darkened(.13f));
        copper.Polygon(outline.Select(p => p + Vector3.Up * 14.91f).ToArray(), true);

        var nave = At(4.2f, 0, 3.66f);
        Block(nave, 15.95f, 13.86f, [new(14.86f, 23.48f, 16.17f, 20.86f, 1.07f)], 4.35f);
        stone.Paint(Granite);
        Lathe(stone, nave, 8, [(23.28f, 10.02f), (26.14f, 9.84f), (26.91f, 9.34f)]);
        Drum(nave, 8.44f, 16, [new(26.65f, 44.19f, 28.76f, 37.05f, 2.75f)]);
        copper.Paint(Copper);
        Lathe(copper, nave, 8, [(43.80f, 9.03f), (45.10f, 8.79f), (49.61f, 6.85f),
            (56.11f, 4.43f), (62.73f, 2.53f), (68.77f, 1.45f)]);
        trim.Paint(Marble);
        for (var sector = 0; sector < 8; sector++)
        {
            var outward = Radial(sector, 8);
            Gable(nave + outward * 8.50f + Vector3.Up * 42.62f, outward, 1.82f, 3.05f, false);
            Tube(trim, [(nave + outward * 8.98f + Vector3.Up * 44.44f, .12f),
                (nave + outward * 2.53f + Vector3.Up * 62.73f, .097f),
                (nave + outward * 1.48f + Vector3.Up * 68.77f, .068f)]);
        }
        Drum(nave, 1.48f, 8, [new(67.59f, 71.19f, 68.02f, 70.24f, .32f)]);
        Onion(nave, 71.10f, 3.05f, 5.85f, [Green, Cream, Blue, DarkBlue], .87f, false);
        Cross(nave, 76.95f, 81f, 1.64f);

        Corner(-7.74f, -6.31f, [Green, Cream, Blue], .64f, false);
        Corner(-7.74f, 13.61f, [Blue, Cream, Green, DarkBlue], 0, true);
        Corner(14.12f, -6.31f, [Blue, Green, Cream, DarkBlue], -.64f, false);
        Corner(14.12f, 13.61f, [Green, Cream, Blue, DarkBlue], 0, true);
        var belfry = At(-19.48f, 0, 3.64f);
        Block(belfry, 5.88f, 11.26f, [new(14.87f, 29.87f, 17.73f, 25.88f, 1.21f)], 4.12f);
        Drum(belfry, 6.09f, 12, [new(29.59f, 48.21f, 33.18f, 41.12f, 2.50f)]);
        Onion(belfry, 48.13f, 5.32f, 9.07f, null, 0, false);
        Cross(belfry, 57.20f, 63f, 2.75f);

        Apse(24.61f, 3.74f, 6.77f, 29f);
        Apse(20.27f, -6.42f, 4.34f, 26f);
        Apse(20.27f, 13.81f, 4.34f, 26f);

        foreach (var sign in new[] { -1, 1 })
        {
            var outward = South * sign;
            var edge = nave + outward * 13.86f;
            Gable(edge + Vector3.Up * 22.60f, outward, 6.40f, 6.08f, true);
            foreach (var lateral in new[] { -10.23f, 10.23f })
                Gable(edge + Axis * lateral + Vector3.Up * 22.49f, outward, 3.15f, 3.24f, false);

            var porch = At(-18.27f, 0, 18.42f * sign + 3.66f);
            Block(porch, 3.92f, 2.80f, [new(.84f, 9.05f, 1.54f, 5.89f, 1.12f)], 3.19f);
            copper.Paint(Copper);
            var roofBase = porch + Vector3.Up * 9.02f;
            Vector3[] corners = [roofBase - Axis * 4.24f - South * 3.12f, roofBase + Axis * 4.24f - South * 3.12f,
                roofBase + Axis * 4.24f + South * 3.12f, roofBase - Axis * 4.24f + South * 3.12f];
            for (var i = 0; i < 4; i++)
                Face(copper, corners[i], corners[(i + 1) % 4], roofBase + Vector3.Up * 5.82f, Vector3.Up);
            Gable(porch + outward * 2.81f + Vector3.Up * 8.98f, outward, 2.84f, 2.48f, false);
        }

        Vector3 At(float x, float y, float z) => center + Axis * x + Vector3.Up * y + South * z;

        void Block(Vector3 point, float width, float depth, Storey[] floors, float spacing)
        {
            Vector3[] ring = [point - Axis * width - South * depth, point + Axis * width - South * depth,
                point + Axis * width + South * depth, point - Axis * width + South * depth];
            for (var i = 0; i < 4; i++) facade.Wall(ring[i], ring[(i + 1) % 4], 1, spacing, floors);
            copper.Paint(Copper.Darkened(.12f));
            copper.Polygon(ring.Select(p => p + Vector3.Up * floors[^1].Top).ToArray(), true);
        }

        void Drum(Vector3 point, float radius, int sides, Storey[] floors)
        {
            for (var i = 0; i < sides; i++)
            {
                var radial = Radial(i, sides);
                var a = point + radial * radius;
                var b = point + Radial(i + 1, sides) * radius;
                facade.Wall(a, b, 1, a.DistanceTo(b), floors);
                trim.Paint(Marble);
                Lathe(trim, a + radial * .10f, 10, [(floors[0].Bottom + .10f, .22f), (floors[0].Bottom + .53f, .17f),
                    (floors[^1].Top - .78f, .17f), (floors[^1].Top - .62f, .25f)]);
            }
            trim.Paint(Marble);
            var top = floors[^1].Top;
            Lathe(trim, point, sides, [(top - .66f, radius + .18f), (top - .42f, radius + .28f), (top, radius + .22f)]);
        }

        void Corner(float x, float z, Color[] colors, float twist, bool diamonds)
        {
            var point = At(x, 0, z);
            Drum(point, 4.38f, 10, [new(23.23f, 35.77f, 26.82f, 31.52f, 1.42f),
                new(35.77f, 45.43f, 36.88f, 42.48f, 1.23f)]);
            Onion(point, 45.34f, 4.90f, 8.15f, colors, twist, diamonds);
            Cross(point, 53.49f, 59f, 2.06f);
        }

        void Apse(float x, float z, float radius, float top)
        {
            var point = At(x, 0, z);
            copper.Paint(Copper);
            Lathe(copper, point, 20, [(14.82f, radius), (15.27f, radius - .54f), (top - 10.13f, 1.67f)]);
            Drum(point, 1.48f, 10, [new(top - 10.21f, top - 7.68f, top - 9.63f, top - 8.43f, .31f)]);
            Onion(point, top - 7.71f, 2.04f, 3.73f, null, 0, false);
            Cross(point, top - 3.98f, top, 1.19f);
        }

        void Gable(Vector3 point, Vector3 outward, float width, float height, bool mosaic)
        {
            var along = outward.Cross(Vector3.Up);
            var profile = new (float X, float Y)[] { (-1, 0), (-.95f, .31f), (-.78f, .59f), (-.54f, .74f),
                (-.26f, .83f), (0, 1), (.26f, .83f), (.54f, .74f), (.78f, .59f), (.95f, .31f), (1, 0) };
            for (var i = 1; i < profile.Length; i++)
            {
                var a = Point(i - 1, 1, .02f);
                var b = Point(i, 1, .02f);
                wall.Paint(Brick);
                Face(wall, point, a, b, outward);
                Face(wall, point - outward * .57f, a - outward * .59f, b - outward * .59f, -outward);
                trim.Paint(Marble);
                Quad(trim, a, b, Point(i, .89f, .14f), Point(i - 1, .89f, .14f), outward);
                copper.Paint(Copper);
                Quad(copper, a - outward * .59f, b - outward * .59f, b, a, Vector3.Up);
                if (!mosaic) continue;
                glaze.Paint(Mosaic[i % Mosaic.Length]);
                var low = point + outward * .17f + along * (width * .20f * profile[i].X) + Vector3.Up * (height * .13f);
                Face(glaze, low, Point(i, .77f, .17f), Point(i - 1, .77f, .17f), outward);
                if (i > 1)
                    Face(glaze, low, Point(i - 1, .77f, .17f), point + outward * .17f +
                        along * (width * .20f * profile[i - 1].X) + Vector3.Up * (height * .13f), outward);
            }

            Vector3 Point(int i, float scale, float offset) => point + along * (profile[i].X * width * scale) +
                Vector3.Up * (profile[i].Y * height * scale) + outward * offset;
        }

        void Cross(Vector3 point, float foot, float top, float span)
        {
            gold.Paint(Gilt.Lightened(.11f));
            var basePoint = point + Vector3.Up * foot;
            var height = top - foot;
            Tube(gold, [(basePoint, .135f), (basePoint + Vector3.Up * height, .062f)]);
            var bar = basePoint + Vector3.Up * (height * .72f);
            foreach (var direction in new[] { Axis, South })
            {
                Tube(gold, [(bar - direction * span * .5f, .073f), (bar + direction * span * .5f, .073f)]);
                var lower = basePoint + Vector3.Up * (height * .33f);
                Tube(gold, [(lower - direction * span * .36f - Vector3.Up * .22f, .056f),
                    (lower + direction * span * .36f + Vector3.Up * .22f, .056f)]);
            }
        }

        void Onion(Vector3 point, float bottom, float width, float height, Color[]? colors, float twist, bool diamonds)
        {
            (float Height, float Radius)[] profile = [(0, .63f), (.07f, .76f), (.17f, .91f), (.28f, 1),
                (.39f, .99f), (.50f, .88f), (.61f, .69f), (.72f, .47f), (.83f, .26f), (.92f, .12f), (1, .047f)];
            if (colors == null)
            {
                gold.Paint(Gilt);
                Lathe(gold, point, 48, profile.Select(level => (bottom + height * level.Height, width * level.Radius)).ToArray());
                return;
            }
            const int segments = 72;
            for (var course = 1; course < profile.Length; course++)
            for (var side = 0; side < segments; side++)
            {
                if (diamonds)
                    glaze.Paint((side + course * 3) % 12 is 0 or 1 or 2 or 3 ? colors[1] :
                        (side + course * 3) % 12 is 5 or 6 ? colors[2] : colors[0]);
                else
                    glaze.Paint(colors[side / 3 % colors.Length]);
                Quad(glaze, Vertex(course - 1, side), Vertex(course - 1, side + 1),
                    Vertex(course, side + 1), Vertex(course, side), Radial(side, segments, twist * profile[course].Height));
            }
            Vector3 Vertex(int course, int side)
            {
                var (y, radius) = profile[course];
                var relief = diamonds ? (1 + Mathf.Cos((side + course * 3) * Mathf.Tau / 12)) * .032f :
                    (side % 3 == 1 ? .066f : .012f);
                return point + Vector3.Up * (bottom + height * y) +
                    Radial(side, segments, twist * y) * (width * radius * (1 + relief));
            }
        }
    }

    private static Vector3 Radial(int index, int sides, float angleOffset = 0)
    {
        var angle = index * Mathf.Tau / sides + angleOffset;
        return Axis * Mathf.Cos(angle) + South * Mathf.Sin(angle);
    }
}
