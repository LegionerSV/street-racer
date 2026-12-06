using System.Collections.Generic;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class AdmiraltyArt
{
    internal const string Tower = "relation/3229958/0";
    private static readonly Vector3 Axis = new Vector3(.787f, 0, -.617f).Normalized();
    private static readonly Vector3 Front = Axis.Cross(Vector3.Up);
    private static readonly Color Ochre = new("#c5a474");
    private static readonly Color Ivory = new("#e2dcc8");
    private static readonly Storey[] Wings =
        [new(.47f, 6.08f, 1.67f, 4.77f), new(6.08f, 11.46f, 7.03f, 10.02f), new(11.46f, 17.12f, 12.44f, 15.26f)];

    internal static bool IsReplacedPart(MapArea _, MapArea area) => area.Id is 3229954 or 3229955 or 3229956;

    internal static MapArea WithWingProfile(MapArea area) => area.Id is 2612859 or 3229957 or 3229959
        ? area with { Tags = new(area.Tags) { ["height"] = "18.72", ["building:levels"] = "3", ["roof:shape"] = "hipped",
            ["roof:height"] = "1.60", ["building:colour"] = "#c5a474", ["roof:colour"] = "#687166" } }
        : area;

    internal static bool TryAddWingFace(Vector3 a, Vector3 b, float ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces,
        StreamBuildingCuts cuts)
    {
        new LandmarkFacade(surfaces, Ochre, Ivory).Wall(a with { Y = ground }, b with { Y = ground }, -1, 4.18f, Wings, false, cuts);
        return true;
    }

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var boundCenter = area.Bounds.GetCenter();
        var center = new Vector3(boundCenter.X + .03f, ground.Y, boundCenter.Y + .27f);
        var stone = surfaces[MapSurface.MonumentStone];
        var wall = surfaces[MapSurface.MonumentPlaster];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var roof = surfaces[MapSurface.RoofCopper];
        var gold = surfaces[MapSurface.RoofGold];
        const float span = 4.14f;
        const float spring = 7.75f;
        const float depth = 11.23f;
        stone.Paint(new Color("#9d9080"));
        wall.Paint(Ochre);
        for (var side = -1; side <= 1; side += 2)
        {
            Box(stone, Side(side * 9.79f, -.51f, 0), 5.67f, depth + .47f, 1.02f);
            Box(wall, Side(side * 9.64f, .51f, 0), 5.50f, depth, 14.56f);
            Nymphs(side);
        }

        for (var segment = 0; segment < 26; segment++)
        {
            var from = segment * Mathf.Pi / 26;
            var to = (segment + 1) * Mathf.Pi / 26;
            var a = -span * Mathf.Cos(from);
            var b = -span * Mathf.Cos(to);
            var y0 = spring + span * Mathf.Sin(from);
            var y1 = spring + span * Mathf.Sin(to);
            wall.Paint(Ochre);
            for (var face = -1; face <= 1; face += 2)
            {
                var outward = Front * face;
                Quad(wall, Side(a, y0, face * depth), Side(a, 15.05f, face * depth), Side(b, 15.05f, face * depth),
                    Side(b, y1, face * depth), outward);
                trim.Paint(segment % 2 == 0 ? Ivory : new Color("#cabea9"));
                var edge = face * (depth + .09f);
                Quad(trim, Side(a, y0, edge), Side(-4.86f * Mathf.Cos(from), spring + 4.86f * Mathf.Sin(from), edge),
                    Side(-4.86f * Mathf.Cos(to), spring + 4.86f * Mathf.Sin(to), edge), Side(b, y1, edge), outward);
            }
            wall.Paint(new Color("#ad956e"));
            Quad(wall, Side(a, y0, -depth), Side(a, y0, depth), Side(b, y1, depth), Side(b, y1, -depth), Vector3.Down);
        }

        wall.Paint(Ochre);
        Box(wall, Side(0, 15f, 0), 15.15f, 11.28f, 4.13f);
        trim.Paint(Ivory);
        Box(trim, Side(0, 15.05f, 0), 15.56f, 11.69f, .35f);
        Box(trim, Side(0, 19.0f, 0), 15.73f, 11.86f, .42f);
        Box(trim, Side(0, 19.40f, 0), 15.34f, 11.46f, .30f);
        wall.Paint(Ochre);
        Box(wall, Side(0, 19.69f, 0), 13.95f, 10.83f, 2.92f);
        trim.Paint(Ivory);
        Box(trim, Side(0, 22.56f, 0), 14.21f, 11.06f, .38f);
        Box(trim, Side(0, 20.55f, 10.90f), 12.12f, .15f, 1.22f);
        trim.Paint(new Color("#d3c5ad"));
        for (var i = 0; i < 13; i++)
        {
            var crest = Side((i - 6) * 1.69f, 20.78f, 11.08f);
            Face(trim, crest - Axis * .59f, crest + Vector3.Up * .64f + Axis * .32f, crest + Axis * .68f, Front);
        }

        wall.Paint(Ochre);
        Box(wall, Side(0, 22.93f, 0), 6.45f, 6.48f, 2.71f);
        Box(wall, Side(0, 25.60f, 0), 4.76f, 4.73f, 8.19f);
        trim.Paint(Ivory);
        Box(trim, Side(0, 25.53f, 0), 6.26f, 6.24f, .34f);
        for (var edge = 0; edge < 4; edge++)
        {
            var normal = Front.Rotated(Vector3.Up, edge * Mathf.Pi / 2);
            var along = Vector3.Up.Cross(normal);
            for (var i = 0; i < 8; i++)
            {
                var foot = center + normal * 5.79f + along * Mathf.Lerp(-5.30f, 5.30f, i / 7f);
                Lathe(trim, foot, 26, [(25.84f, .44f), (26.11f, .43f), (26.36f, .33f), (32.22f, .27f),
                    (32.58f, .31f), (33.09f, .45f), (33.37f, .46f)]);
            }
        }
        Box(trim, Side(0, 33.25f, 0), 6.35f, 6.36f, .38f);
        Box(trim, Side(0, 34.18f, 0), 6.66f, 6.66f, .42f);
        wall.Paint(Ochre);
        Box(wall, Side(0, 33.61f, 0), 6.25f, 6.25f, .58f);
        Lathe(wall, center, 8, [(34.55f, 5.45f), (35.32f, 5.34f), (36.60f, 4.61f), (37.34f, 4.10f)]);
        trim.Paint(Ivory);
        for (var side = -1; side <= 1; side += 2)
        {
            var normal = Front * side;
            var face = Side(0, 36.44f, 4.85f * side);
            Oval(trim, normal, Axis, 32, [(face - normal * .33f, 1.07f, 1.07f), (face, 1.09f, 1.09f)]);
            var copper = surfaces[MapSurface.MonumentBronze];
            copper.Paint(new Color("#52544a"));
            Tube(copper, [(face + normal * .045f, .040f), (face + normal * .045f + Vector3.Up * .68f, .041f)]);
            Tube(copper, [(face + normal * .055f, .050f), (face + normal * .055f + Axis * .54f, .053f)]);
        }
        roof.Paint(new Color("#617064"));
        Lathe(roof, center, 28, [(37.31f, 4.08f), (37.68f, 3.91f), (38.53f, 3.36f),
            (39.82f, 2.17f), (40.13f, 1.54f), (42.12f, 1.44f), (42.66f, 1.72f), (43.28f, 1.29f)]);
        gold.Paint(new Color("#bd9d54"));
        Lathe(gold, center, 12, [(43.17f, 1.10f), (44.62f, .89f), (50.0f, .62f), (55.0f, .42f),
            (61.0f, .26f), (65.9f, .14f), (69.12f, .061f), (70.03f, .047f)]);
        Lathe(gold, center, 16, [(69.88f, .09f), (70.19f, .22f), (70.42f, .17f), (70.60f, .065f)]);
        Ship();

        void Nymphs(int side)
        {
            var basePoint = Side(side * 8.69f, 1.64f, 12.02f);
            stone.Paint(new Color("#a49b88"));
            Box(stone, basePoint - Vector3.Up * 1.64f, 1.31f, 1.20f, 1.64f);
            trim.Paint(Ivory);
            for (var i = 0; i < 3; i++)
            {
                var outward = Front.Rotated(Vector3.Up, i * Mathf.Tau / 3);
                var p = basePoint + outward * .52f;
                Lathe(trim, p, 16, [(0, .33f), (1.05f, .31f), (1.82f, .27f), (2.47f, .29f), (2.70f, .155f)]);
                Lathe(trim, p, 14, [(2.70f, .13f), (2.96f, .188f), (3.15f, .132f), (3.20f, .075f)]);
                Tube(trim, [(p + Vector3.Up * 2.35f, .105f),
                    (p + outward * .26f + Vector3.Up * 2.82f, .09f), (basePoint + outward * .51f + Vector3.Up * 3.33f, .06f)]);
            }
            Lathe(trim, basePoint, 28, [(3.12f, .21f), (3.27f, .48f), (3.60f, .58f),
                (3.90f, .54f), (4.11f, .36f), (4.24f, .02f)]);
        }

        void Ship()
        {
            var direction = new Vector3(.985f, 0, -.173f).Normalized();
            var across = direction.Cross(Vector3.Up);
            Vector3 P(float s, float y, float d) => center + direction * s + Vector3.Up * y + across * d;
            Tube(gold, [(P(-.95f, 70.88f, 0), .025f), (P(-.75f, 70.85f, 0), .115f),
                (P(-.35f, 70.83f, 0), .147f), (P(.45f, 70.87f, 0), .113f), (P(.97f, 70.98f, 0), .025f)]);
            Tube(gold, [(P(0, 70.39f, 0), .071f), (P(0, 70.84f, 0), .068f)]);
            foreach (var mast in new[] { -.57f, -.02f, .43f })
            {
                var top = 72.21f - Mathf.Abs(mast) * .69f;
                Tube(gold, [(P(mast, 70.91f, 0), .034f), (P(mast + .035f, top, 0), .025f)]);
                for (var sail = 0; sail < 2; sail++)
                {
                    var y = top - .15f - .43f * sail;
                    var a = P(mast - .17f, y - .30f, .035f);
                    var b = P(mast - .15f, y, .039f);
                    var c = P(mast + .18f, y, .04f);
                    var d = P(mast + .22f, y - .29f, .046f);
                    var belly = P(mast + .036f, y - .13f, .124f);
                    foreach (var normal in new[] { across, -across })
                    {
                        Face(gold, a, b, belly, normal);
                        Face(gold, b, c, belly, normal);
                        Face(gold, c, d, belly, normal);
                        Face(gold, d, a, belly, normal);
                    }
                }
            }
        }

        Vector3 Side(float x, float y, float d) => center + Axis * x + Vector3.Up * y + Front * d;
        void Box(MeshTriangles mesh, Vector3 foot, float width, float length, float height) =>
            mesh.Box(foot, Axis * width, -Front * length, height);
    }
}
