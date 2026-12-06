using Godot;
using static LandmarkMesh;

internal static class PushkinMonumentArt
{
    internal const string AreaKey = "landmark/arts-square-pushkin";
    internal const double Latitude = 59.937269;
    internal const double Longitude = 30.331653;
    private static readonly Vector3 Front = new Vector3(-.21f, 0, .978f).Normalized();
    private static readonly Vector3 Across = Vector3.Up.Cross(Front);

    internal static MapArea Footprint(Vector3 center)
    {
        var side = Across * 1.64f;
        var depth = Front * 1.34f;
        return new MapArea(AreaKey, -1, new() { ["building"] = "monument", ["historic"] = "monument", ["height"] = "8.6" },
            [center - side - depth, center + side - depth, center + side + depth, center - side + depth], []);
    }

    internal static void Add(Vector3 origin, MeshTriangles granite, MeshTriangles bronze)
    {
        granite.Paint(new Color("#9b938b"));
        granite.Box(origin - Vector3.Up * .12f, Across * 1.64f, -Front * 1.34f, .32f);
        granite.Box(origin + Vector3.Up * .2f, Across * 1.39f, -Front * 1.16f, .22f);
        granite.Paint(new Color("#746766"));
        granite.Box(origin + Vector3.Up * .42f, Across * 1.13f, -Front * .85f, .23f);
        granite.Box(origin + Vector3.Up * .64f, Across * .98f, -Front * .76f, 3.58f);
        granite.Paint(new Color("#827672"));
        granite.Box(origin + Vector3.Up * 4.20f, Across * 1.08f, -Front * .84f, .30f);

        var statue = origin + Vector3.Up * 4.5f;
        bronze.Paint(new Color("#535249"));
        bronze.Box(statue, Across * .73f, -Front * .67f, .11f);
        Tube(bronze, [(Point(-.45f, .12f, .12f), .22f), (Point(-.40f, .42f, -.01f), .18f),
            (Point(-.27f, 1.06f, .13f), .22f), (Point(-.18f, 1.56f, .04f), .25f), (Point(-.16f, 2.12f, .03f), .28f)]);
        Tube(bronze, [(Point(.38f, .12f, -.13f), .22f), (Point(.37f, .45f, -.23f), .169f),
            (Point(.32f, 1.05f, -.22f), .216f), (Point(.27f, 1.63f, -.04f), .26f), (Point(.22f, 2.16f, -.07f), .281f)]);
        Ellipse(bronze, [(-.42f, .07f, .16f, .25f, .34f), (-.43f, .19f, .13f, .23f, .36f),
            (-.41f, .35f, .05f, .19f, .24f)], 16);
        Ellipse(bronze, [(.37f, .08f, -.12f, .23f, .31f), (.37f, .19f, -.14f, .23f, .33f),
            (.37f, .34f, -.19f, .18f, .23f)], 16);

        bronze.Paint(new Color("#55594d"));
        Ellipse(bronze, [(.035f, 1.85f, -.10f, .545f, .33f), (.043f, 2.13f, -.08f, .57f, .38f),
            (.065f, 2.5f, -.035f, .49f, .35f), (.08f, 2.86f, .013f, .52f, .35f),
            (.09f, 3.17f, .015f, .57f, .34f), (.13f, 3.45f, .035f, .31f, .266f)], 28);
        AddCoatTail(-1);
        AddCoatTail(1);
        Tube(bronze, [(Point(-.37f, 3.22f, .02f), .244f), (Point(-.70f, 2.98f, .14f), .235f),
            (Point(-1.04f, 2.80f, .29f), .177f), (Point(-1.45f, 2.83f, .44f), .154f),
            (Point(-1.86f, 2.91f, .51f), .123f)]);
        Tube(bronze, [(Point(.51f, 3.16f, .04f), .22f), (Point(.68f, 2.78f, -.12f), .186f),
            (Point(.59f, 2.52f, -.29f), .141f), (Point(.47f, 2.17f, -.32f), .118f),
            (Point(.45f, 1.94f, -.31f), .094f)]);

        bronze.Paint(new Color("#606053"));
        Tube(bronze, [(Point(-1.83f, 2.90f, .52f), .116f), (Point(-1.99f, 2.94f, .56f), .126f),
            (Point(-2.10f, 2.98f, .59f), .104f), (Point(-2.23f, 3.02f, .61f), .043f)]);
        Tube(bronze, [(Point(-1.94f, 2.94f, .59f), .062f), (Point(-2.03f, 3.05f, .704f), .043f)]);
        Ellipse(bronze, [(.16f, 3.28f, .10f, .185f, .179f), (.17f, 3.50f, .12f, .172f, .159f),
            (.13f, 3.57f, .18f, .209f, .209f), (.10f, 3.76f, .19f, .237f, .245f),
            (.09f, 3.97f, .16f, .217f, .215f), (.10f, 4.05f, .137f, .123f, .16f)], 20);
        Face(bronze, Point(.021f, 3.79f, .396f), Point(.093f, 3.73f, .488f), Point(.167f, 3.76f, .405f), Front);
        bronze.Paint(new Color("#464a40"));
        Ellipse(bronze, [(.115f, 3.75f, .064f, .247f, .15f), (.101f, 3.93f, .083f, .252f, .22f),
            (.09f, 4.035f, .09f, .203f, .221f), (.08f, 4.1f, .107f, .092f, .114f)], 20);
        Tube(bronze, [(Point(-.098f, 3.7f, .19f), .060f), (Point(-.12f, 3.88f, .174f), .093f)]);
        Tube(bronze, [(Point(.292f, 3.68f, .178f), .057f), (Point(.317f, 3.89f, .144f), .092f)]);

        bronze.Paint(new Color("#696b59"));
        Face(bronze, Point(-.20f, 3.43f, .242f), Point(.05f, 2.88f, .35f), Point(-.01f, 3.22f, .394f), Front);
        Face(bronze, Point(.42f, 3.40f, .229f), Point(.13f, 2.90f, .347f), Point(.29f, 3.20f, .382f), Front);
        Face(bronze, Point(.028f, 3.41f, .27f), Point(.21f, 3.18f, .38f), Point(.273f, 3.43f, .27f), Front);

        Vector3 Point(float x, float y, float z) => statue + Across * x + Vector3.Up * y + Front * z;

        void Ellipse(MeshTriangles mesh, (float X, float Y, float Z, float Width, float Depth)[] levels, int sides)
        {
            var rings = new Vector3[levels.Length][];
            for (var row = 0; row < levels.Length; row++)
            {
                var (x, y, z, width, depth) = levels[row];
                rings[row] = new Vector3[sides];
                for (var i = 0; i < sides; i++)
                {
                    var angle = i * Mathf.Tau / sides;
                    rings[row][i] = Point(x + Mathf.Cos(angle) * width, y, z + Mathf.Sin(angle) * depth);
                }
            }
            var (cx, cy, cz, _, _) = levels[^1];
            Stack(mesh, rings, Point(cx, cy, cz));
        }

        void AddCoatTail(int side)
        {
            var shoulder = Point(side * .39f, 2.67f, -.18f);
            var fold = Point(side * .53f, 1.82f, -.36f);
            var edge = Point(side * .54f, 1.14f + side * .14f, -.37f);
            var end = Point(side * .13f, 1.13f, -.48f);
            Face(bronze, shoulder, fold, edge, Across * side - Front);
            Face(bronze, shoulder, edge, end, -Front);
            Face(bronze, shoulder + Front * .077f, edge, end, Front);
            Face(bronze, shoulder + Front * .077f, fold, edge, Front);
        }
    }
}
