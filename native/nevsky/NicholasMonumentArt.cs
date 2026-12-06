using System.Linq;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class NicholasMonumentArt
{
    internal const string AreaKey = "landmark/isaac-square-nicholas";
    internal const double Latitude = 59.9321040;
    internal const double Longitude = 30.3084347;
    private static readonly Vector3 Front = new Vector3(-.592f, 0, -.806f).Normalized();
    private static readonly Vector3 Across = Vector3.Up.Cross(Front);

    internal static MapArea Footprint(Vector3 center)
    {
        var width = Across * 5.05f;
        var length = Front * 5.93f;
        return new MapArea(AreaKey, -1, new() { ["building"] = "monument", ["historic"] = "monument" },
            [center - width - length, center + width - length, center + width + length, center - width + length], []);
    }

    internal static void Add(Vector3 center, MeshTriangles granite, MeshTriangles bronze, MeshTriangles gold)
    {
        granite.Paint(new Color("#9c928a"));
        Course(granite, (-.14f, 5.05f, 5.93f), (.25f, 5.06f, 5.93f), (.32f, 4.77f, 5.61f), (.69f, 4.77f, 5.61f),
            (.72f, 4.47f, 5.33f), (1.11f, 4.45f, 5.31f), (1.15f, 4.12f, 4.92f), (1.64f, 4.12f, 4.92f));
        granite.Paint(new Color("#7d6258"));
        Course(granite, (1.63f, 4.14f, 4.94f), (1.86f, 4.12f, 4.91f), (2.03f, 3.94f, 4.71f),
            (2.67f, 3.75f, 4.48f), (2.87f, 3.81f, 4.52f), (3.17f, 3.85f, 4.58f),
            (3.25f, 3.62f, 4.31f), (5.66f, 3.62f, 4.31f), (5.83f, 3.99f, 4.63f),
            (6.12f, 4.05f, 4.71f), (6.22f, 3.83f, 4.62f));
        granite.Paint(new Color("#c3b9a7"));
        Course(granite, (6.20f, 3.84f, 4.59f), (6.35f, 3.69f, 4.48f), (6.79f, 3.27f, 4.01f),
            (7.18f, 2.67f, 3.51f), (8.35f, 2.36f, 3.25f), (9.13f, 2.31f, 3.23f),
            (9.23f, 2.52f, 3.49f), (9.58f, 2.52f, 3.49f), (9.64f, 2.65f, 3.57f),
            (9.83f, 2.65f, 3.57f), (10.08f, 2.49f, 3.27f), (10.30f, 2.18f, 2.98f));
        bronze.Paint(new Color("#4b5047"));
        Course(bronze, (10.29f, 1.27f, 2.46f), (10.46f, 1.25f, 2.44f));
        var slots = new[] { Front, Across, -Front, -Across };
        for (var i = 0; i < slots.Length; i++)
        {
            var radial = slots[i];
            Relief(radial, i);
            Allegory((radial + slots[(i + 1) % slots.Length] * .83f).Normalized(), i);
        }

        bronze.Paint(new Color("#555b4d"));
        Oval(bronze, Front, Across, 26, [(Horse(0, 2.91f, -1.93f), .19f, .29f), (Horse(0, 2.93f, -1.61f), .65f, .78f),
            (Horse(0, 2.78f, -1.05f), .77f, .79f), (Horse(0, 2.78f, -.26f), .62f, .69f),
            (Horse(0, 2.92f, .55f), .67f, .76f), (Horse(0, 3.07f, .98f), .51f, .56f), (Horse(0, 3.19f, 1.16f), .28f, .39f)]);
        Oval(bronze, Vector3.Up, Across, 22, [(Horse(0, 2.94f, .87f), .48f, .62f), (Horse(0, 3.52f, 1.03f), .42f, .66f),
            (Horse(0, 3.93f, 1.16f), .34f, .52f), (Horse(0, 4.27f, 1.39f), .31f, .40f), (Horse(0, 4.43f, 1.60f), .28f, .36f)]);
        Oval(bronze, (Front - Vector3.Up).Normalized(), Across, 20, [(Horse(0, 4.39f, 1.41f), .33f, .30f),
            (Horse(0, 4.43f, 1.67f), .35f, .39f), (Horse(0, 4.14f, 1.94f), .27f, .29f),
            (Horse(0, 3.87f, 2.09f), .24f, .246f), (Horse(0, 3.68f, 2.14f), .22f, .17f)]);
        foreach (var side in new[] { -1, 1 })
        {
            var hoof = side > 0 ? -1.4f : -1.88f;
            Tube(bronze, [(Horse(side * .39f, 2.85f, -1.26f), .43f), (Horse(side * .50f, 2.08f, -1.08f), .28f),
                (Horse(side * .43f, 1.61f, -1.06f), .19f), (Horse(side * .43f, .84f, hoof - .17f), .17f),
                (Horse(side * .37f, .13f, hoof), .18f)]);
            Shoe(side * .37f, 0, hoof, .184f, .23f);
            var reach = side > 0 ? 2.80f : 2.34f;
            var height = side > 0 ? 1.79f : 2.14f;
            Tube(bronze, [(Horse(side * .42f, 3.01f, .74f), .30f), (Horse(side * .57f, 2.34f, 1.25f), .25f),
                (Horse(side * .59f, 2.39f, 1.79f), .154f), (Horse(side * .46f, height + .33f, reach - .26f), .103f),
                (Horse(side * .40f, height + .09f, reach), .13f)]);
            Shoe(side * .40f, height, reach, .144f, .155f);
            Tube(bronze, [(Horse(side * .188f, 4.55f, 1.58f), .11f),
                (Horse(side * .23f, 4.82f, 1.55f), .059f), (Horse(side * .25f, 4.91f, 1.59f), .027f)]);
            Tube(bronze, [(Horse(side * .35f, 3.44f, -.29f), .23f), (Horse(side * .63f, 2.90f, .36f), .21f),
                (Horse(side * .65f, 2.24f, .25f), .13f)]);
            Shoe(side * .65f, 2.18f, .32f, .136f, .234f);
            Tube(bronze, [(Horse(side * .37f, 4.80f, -.31f), .168f), (Horse(side * .45f, 4.26f, -.14f), .12f),
                (Horse(side * .22f, 4.05f, .53f), .086f)]);
            Tube(bronze, [(Horse(side * .22f, 4.05f, .53f), .029f), (Horse(side * .37f, 3.84f, 1.19f), .027f),
                (Horse(side * .23f, 3.89f, 2.12f), .024f)]);
        }
        bronze.Paint(new Color("#494f44"));
        for (var fold = 0; fold < 5; fold++)
        {
            var x = (fold - 2) * .074f;
            Tube(bronze, [(Horse(x, 3.21f, -1.68f), .103f), (Horse(x * 1.2f, 3.64f, -2.12f), .113f),
                (Horse(x * 1.4f, 3.82f, -2.53f), .115f), (Horse(x * 1.8f, 3.40f, -2.87f), .087f),
                (Horse(x * 2f, 2.78f + fold * .057f, -2.98f), .040f)]);
            Tube(bronze, [(Horse(x, 4.54f, 1.52f), .099f), (Horse(x * 1.4f, 4.28f, 1.05f), .13f),
                (Horse(x * 1.55f, 3.58f, .57f), .11f)]);
        }

        bronze.Paint(new Color("#606353"));
        Oval(bronze, Vector3.Up, Across, 22, [(Horse(0, 3.29f, -.24f), .45f, .39f), (Horse(0, 3.78f, -.27f), .41f, .31f),
            (Horse(0, 4.14f, -.32f), .32f, .29f), (Horse(0, 4.77f, -.30f), .48f, .31f), (Horse(0, 4.98f, -.23f), .26f, .23f)]);
        Head(bronze, Horse(0, 5.20f, -.17f), Front, .44f);
        Oval(bronze, Vector3.Up, Across, 20, [(Horse(0, 5.29f, -.19f), .254f, .217f),
            (Horse(0, 5.44f, -.16f), .236f, .233f), (Horse(0, 5.62f, -.18f), .16f, .169f)]);
        Tube(bronze, [(Horse(0, 5.55f, -.18f), .105f), (Horse(0, 5.83f, -.16f), .096f)]);
        for (var side = -1; side <= 1; side += 2)
            Tube(bronze, [(Horse(0, 5.76f, -.16f), .092f), (Horse(side * .21f, 5.83f, -.171f), .042f)]);

        void Course(MeshTriangles mesh, params (float Height, float Width, float Length)[] levels) =>
            Oval(mesh, Vector3.Up, Across, 48, levels.Select(l => (P(0, l.Height, 0), l.Width, l.Length)).ToArray());

        void Relief(Vector3 radial, int panel)
        {
            var across = radial.Cross(Vector3.Up);
            var depth = panel % 2 == 0 ? 4.31f : 3.62f;
            var width = panel % 2 == 0 ? 3.62f : 4.31f;
            bronze.Paint(new Color("#46493e"));
            for (var i = 0; i < 12; i++)
            {
                var a = Mathf.Lerp(-1.96f, 1.96f, i / 12f);
                var b = Mathf.Lerp(-1.96f, 1.96f, (i + 1) / 12f);
                Quad(bronze, Plate(a, 3.46f, 0), Plate(a, 5.43f, 0), Plate(b, 5.43f, 0), Plate(b, 3.46f, 0), radial);
            }
            bronze.Paint(new Color("#686955"));
            for (var i = 0; i < 7; i++)
            {
                var x = (i - 3) * .52f;
                var y = 4.50f + Mathf.Sin((panel * 3 + i) * 1.95f) * .25f;
                Tube(bronze, [(Plate(x - .11f, 3.62f, .02f), .094f), (Plate(x, y - .27f, .013f), .16f),
                    (Plate(x + .066f, y, .06f), .112f), (Plate(x + .047f, y + .24f, .074f), .071f)]);
            }
            gold.Paint(new Color("#b49b69"));
            var shield = center + radial * (panel % 2 == 0 ? 3.42f : 2.56f) + Vector3.Up * 7.84f;
            Tube(gold, [(shield - Vector3.Up * .15f, .108f), (shield + Vector3.Up * .17f, .218f),
                (shield + Vector3.Up * .37f, .012f)]);

            Vector3 Plate(float x, float y, float d) =>
                center + across * x + Vector3.Up * y + radial * (d + .063f + depth * Mathf.Sqrt(1 - x * x / (width * width)));
        }

        void Allegory(Vector3 outward, int pose)
        {
            var tangent = Vector3.Up.Cross(outward);
            var root = center + outward * 3.20f + Vector3.Up * 6.08f;
            bronze.Paint(new Color("#565c4f"));
            Oval(bronze, Vector3.Up, tangent, 20, [(A(0, 0, .13f), .61f, .67f), (A(.16f, .67f, .29f), .55f, .59f),
                (A(.06f, 1.13f, .10f), .44f, .44f), (A(-.17f, 1.71f, -.05f), .35f, .29f),
                (A(-.21f, 2.14f, -.09f), .39f, .25f), (A(-.19f, 2.40f, -.03f), .18f, .162f)]);
            Head(bronze, A(-.18f, 2.60f, .045f), outward, .41f);
            var arm = pose % 2 == 0 ? 1 : -1;
            Tube(bronze, [(A(arm * .30f - .17f, 2.08f, -.04f), .151f), (A(arm * .61f, 1.91f, .19f), .107f),
                (A(arm * .69f, 2.04f + pose * .08f, .51f), .08f)]);
            Tube(bronze, [(A(-arm * .29f - .15f, 2.04f, -.025f), .154f), (A(-arm * .57f, 1.37f, .18f), .111f),
                (A(-arm * .37f, 1.22f, .56f), .08f)]);
            for (var fold = 0; fold < 5; fold++)
            {
                var x = (fold - 2) * .15f;
                Tube(bronze, [(A(x, 1.43f, .26f), .076f), (A(x + .13f, 1.02f, .60f), .072f),
                    (A(x * 1.20f + .18f, .27f, .77f), .05f)]);
            }
            var hand = A(arm * .69f, 2.04f + pose * .08f, .51f);
            if (pose == 1)
                Tube(bronze, [(hand - Vector3.Up * .52f, .051f), (hand + Vector3.Up * .51f, .043f)]);
            else
            {
                Tube(bronze, [(hand - Vector3.Up * .18f, .045f), (hand + Vector3.Up * .48f, .038f)]);
                Tube(bronze, [(hand + Vector3.Up * .27f - tangent * .22f, .053f),
                    (hand + Vector3.Up * .27f + tangent * .22f, .053f)]);
            }

            Vector3 A(float x, float y, float s) => root + tangent * x + Vector3.Up * y + outward * s;
        }

        void Shoe(float x, float y, float s, float width, float depth) => Oval(bronze, Vector3.Up, Across, 14,
            [(Horse(x, y, s), width, depth), (Horse(x, y + .11f, s - .025f), width * .91f, depth * .89f),
                (Horse(x, y + .23f, s - .05f), width * .71f, depth * .61f)]);

        Vector3 Horse(float x, float y, float s) => P(x, y + 10.46f, s);
        Vector3 P(float x, float y, float s) => center + Across * x + Vector3.Up * y + Front * s;
    }

    private static void Head(MeshTriangles mesh, Vector3 center, Vector3 outward, float size)
    {
        Lathe(mesh, center, 18, [(-size * .40f, size * .29f), (-size * .26f, size * .42f), (0, size * .51f),
            (size * .35f, size * .46f), (size * .52f, size * .29f), (size * .57f, size * .12f)]);
        Tube(mesh, [(center + outward * size * .42f, size * .115f),
            (center + outward * size * .62f - Vector3.Up * size * .062f, size * .076f)]);
    }
}
