using System.Collections.Generic;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class RostralColumnArt
{
    internal const string North = "relation/19710429/0";
    internal const string South = "relation/3084697/0";
    private static readonly Vector3 Axis = new Vector3(.854f, 0, -.520f).Normalized();
    private static readonly Vector3 Across = Axis.Cross(Vector3.Up);
    private static readonly Color Copper = new("#4d6353");
    private static readonly Color Limestone = new("#c5bbaa");

    internal static bool IsReplacedPart(MapArea parent, MapArea area) =>
        area.Tag("building:part") is "yes" or "roof" &&
        parent.Bounds.Grow(.33f).Encloses(area.Bounds) &&
        parent.Bounds.GetCenter().DistanceSquaredTo(area.Bounds.GetCenter()) < 9.25f * 9.25f;

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var boundCenter = area.Bounds.GetCenter();
        var center = new Vector3(boundCenter.X, ground.Y, boundCenter.Y);
        var stone = surfaces[MapSurface.MonumentStone];
        var plaster = surfaces[MapSurface.MonumentPlaster];
        var copper = surfaces[MapSurface.MonumentBronze];
        var limestone = surfaces[MapSurface.FacadeArchitecture];
        stone.Paint(new Color("#9e8d81"));
        foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, area.Bounds))
            stone.Quad(a with { Y = ground.Y + .09f }, b with { Y = ground.Y + .09f }, c with { Y = ground.Y + .09f },
                d with { Y = ground.Y + .09f }, true);
        stone.Box(At(-.32f), Axis * 6.05f, -Across * 4.65f, .52f);
        stone.Paint(new Color("#aba49a"));
        for (var step = 0; step < 6; step++)
        {
            var y = .2f + step * .264f;
            stone.Box(At(y), Axis * (5.84f - step * .245f), -Across * (4.38f - step * .284f), .264f);
        }
        stone.Box(At(1.76f), Axis * 4.63f, -Across * 2.91f, .35f);
        stone.Box(At(2.11f), Axis * 2.97f, -Across * 2.99f, .47f);
        stone.Paint(new Color("#a49b8f"));
        stone.Box(At(2.58f), Axis * 2.62f, -Across * 2.64f, 3.17f);
        stone.Box(At(5.75f), Axis * 2.98f, -Across * 3.0f, .32f);
        Lathe(stone, center, 48, [(6.04f, 2.12f), (6.28f, 2.04f), (6.55f, 1.81f), (6.81f, 1.55f)]);
        plaster.Paint(new Color("#b75e4c"));
        Lathe(plaster, center, 56, [(6.76f, 1.55f), (9.25f, 1.55f), (15.25f, 1.43f), (22.68f, 1.25f),
            (25.89f, 1.145f), (26.42f, 1.14f)]);
        Lathe(plaster, center, 48, [(27.27f, 1.62f), (27.64f, 1.62f), (27.7f, 1.31f), (28.14f, 1.31f)]);

        copper.Paint(Copper);
        Lathe(copper, center, 48, [(26.18f, 1.19f), (26.43f, 1.22f), (26.54f, 1.52f), (26.66f, 1.91f),
            (26.92f, 1.94f), (27.04f, 2.26f), (27.27f, 2.26f), (27.37f, 1.95f)]);
        for (var side = -1; side <= 1; side += 2)
        {
            Bow(Axis * side, 4.88f, 2.49f, 2.0f, .68f);
            Bow(Across * side, 11.25f, 1.33f, 1.99f, .70f);
            Bow(Axis * side, 16.53f, 1.26f, 2.09f, .74f);
            Bow(Across * side, 22.68f, 1.13f, 1.67f, .59f);
            Anchor(Axis * side, 12.22f, 1.52f);
            Anchor(Across * side, 17.73f, 1.42f);
            Anchor(Axis * side, 23.62f, 1.25f);
        }

        copper.Paint(new Color("#474642"));
        for (var i = 0; i < 3; i++)
        {
            var radial = Axis.Rotated(Vector3.Up, i * Mathf.Tau / 3);
            Tube(copper, [(At(28.1f) + radial * .84f, .17f), (At(28.93f) + radial * .45f, .099f),
                (At(29.76f) + radial * .42f, .077f), (At(30.42f) + radial * .73f, .108f)]);
        }
        Lathe(copper, center, 32, [(30.37f, .44f), (30.63f, .56f), (30.86f, .81f), (31.08f, .96f),
            (31.21f, 1.05f), (31.32f, 1.05f), (31.38f, .92f), (31.42f, .79f)]);

        var north = area.Key == North;
        limestone.Paint(Limestone);
        River(Axis, north ? .38f : .54f, true, !north);
        River(-Axis, north ? .65f : .52f, false, false);

        Vector3 At(float y) => center + Vector3.Up * y;

        void Bow(Vector3 outward, float height, float root, float length, float halfWidth)
        {
            var across = outward.Cross(Vector3.Up);
            var start = At(height) + outward * root;
            var rings = new[] { Hull(0, halfWidth, .15f, -.26f), Hull(.44f, halfWidth * .86f, .38f, -.37f),
                Hull(.79f, halfWidth * .51f, .73f, -.23f), Hull(1, .075f, 1.16f, .15f) };
            foreach (var side in new[] { -1, 1 })
            {
                var rim = side < 0 ? 0 : 1;
                for (var i = 1; i < rings.Length; i++)
                    Tube(copper, [(rings[i - 1][rim], .065f), (rings[i][rim], .065f)]);
            }
            Stack(copper, rings, start + outward * length + Vector3.Up * .70f, outward);
            var figure = start + outward * (length * .87f);
            Tube(copper, [(figure + Vector3.Up * .54f, .22f),
                (figure + outward * .12f + Vector3.Up * 1.06f, .24f),
                (figure + outward * .14f + Vector3.Up * 1.24f, .13f)]);
            Head(copper, figure + outward * .20f + Vector3.Up * 1.43f, outward, .26f);

            Vector3[] Hull(float t, float width, float top, float keel)
            {
                var p = start + outward * (t * length);
                return [p + across * width + Vector3.Up * top, p - across * width + Vector3.Up * top,
                    p - across * (width * .53f) + Vector3.Up * (keel + .15f), p + Vector3.Up * keel,
                    p + across * (width * .53f) + Vector3.Up * (keel + .15f)];
            }
        }

        void Anchor(Vector3 outward, float y, float radius)
        {
            var anchor = At(y) + outward * radius;
            var across = outward.Cross(Vector3.Up);
            var bottom = anchor - Vector3.Up * .60f;
            Tube(copper, [(bottom, .052f), (anchor + Vector3.Up * .66f, .043f)]);
            Tube(copper, [(anchor - across * .24f + Vector3.Up * .36f, .046f),
                (anchor + across * .24f + Vector3.Up * .36f, .046f)]);
            for (var side = -1; side <= 1; side += 2)
            {
                var arm = across * side;
                Tube(copper, [(bottom, .048f), (bottom + arm * .30f + Vector3.Up * .08f, .052f),
                    (bottom + arm * .47f + Vector3.Up * .36f, .11f)]);
            }
        }

        void River(Vector3 outward, float armRise, bool woman, bool horn)
        {
            var across = outward.Cross(Vector3.Up);
            var basePoint = At(2.1f) + outward * 4.98f;
            var upper = woman ? .46f : .59f;
            stone.Paint(new Color("#a99f92"));
            stone.Box(basePoint - Vector3.Up * .38f, across * 1.61f, -outward * 1.53f, .41f);
            Lathe(limestone, basePoint - outward * .36f, 16,
                [(0, 1.09f), (.66f, 1.02f), (1.29f, .74f), (1.64f, .51f)]);
            Tube(limestone, [(P(0, 1.31f, -.16f), .54f), (P(-.18f, 1.91f, -.17f), .46f),
                (P(-.38f, 2.59f, -.09f), upper), (P(-.40f, 2.90f, -.04f), .27f)]);
            Head(limestone, P(-.40f, 3.30f, .02f), outward, .48f);
            foreach (var side in new[] { -1, 1 })
            {
                Tube(limestone, [(P(.20f * side, 1.48f, -.08f), .39f),
                    (P(.44f * side + .19f, 1.37f + side * .14f, .72f), .34f),
                    (P(.50f * side + .31f, .42f, .92f + side * .12f), .20f)]);
                Tube(limestone, [(P(.37f * side - .38f, 2.60f, -.03f), .235f),
                    (P(.84f * side - .29f, 2.09f, .22f), .17f),
                    (P(.92f * side - .20f, 1.89f + (side < 0 ? armRise : 0), .85f), .12f)]);
            }
            for (var fold = 0; fold < 5; fold++)
            {
                var x = (fold - 2) * .17f;
                Tube(limestone, [(P(x - .1f, 1.78f, .34f), .09f), (P(x + .24f, 1.52f, .91f), .085f),
                    (P(x + .46f, .68f, 1.06f), .084f)]);
            }
            if (horn)
                Tube(limestone, [(P(.64f, .33f, 1.0f), .075f), (P(1.05f, 1.19f, .85f), .20f),
                    (P(1.22f, 1.94f, .73f), .33f)]);
            else
                Tube(limestone, [(P(-1.28f, .2f, .78f), .20f), (P(-1.05f, 1.47f, .79f), .079f),
                    (P(-.88f, 2.77f, .72f), .066f)]);
            if (!woman)
                Lathe(limestone, P(1.03f, .09f, .55f), 18,
                    [(0, .30f), (.27f, .39f), (.51f, .34f), (.59f, .22f), (.68f, .28f)]);

            Vector3 P(float x, float y, float depth) => basePoint + across * x + Vector3.Up * y + outward * depth;
        }
    }

    private static void Head(MeshTriangles mesh, Vector3 center, Vector3 front, float size)
    {
        Lathe(mesh, center, 16, [(-size * .42f, size * .29f), (-size * .24f, size * .46f), (0, size * .52f),
            (size * .27f, size * .48f), (size * .55f, size * .24f), (size * .59f, .01f)]);
        Tube(mesh, [(center + front * (size * .42f), size * .12f),
            (center + front * (size * .65f) - Vector3.Up * (size * .08f), size * .09f)]);
    }
}
