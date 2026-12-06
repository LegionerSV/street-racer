using Godot;
using static LandmarkMesh;

internal static class BronzeHorsemanArt
{
    internal const string AreaKey = "landmark/senate-square-bronze-horseman";
    internal const double Latitude = 59.9364084;
    internal const double Longitude = 30.3021774;
    private static readonly Vector3 Front = new Vector3(-.592f, 0, -.806f).Normalized();
    private static readonly Vector3 Across = Vector3.Up.Cross(Front);

    internal static MapArea Footprint(Vector3 center)
    {
        var width = Across * 4.25f;
        var length = Front * 7.25f;
        return new MapArea(AreaKey, -1, new() { ["building"] = "monument", ["historic"] = "monument" },
            [center - width - length, center + width - length, center + width + length, center - width + length], []);
    }

    internal static void Add(Vector3 origin, MeshTriangles granite, MeshTriangles bronze)
    {
        AddRock();
        bronze.Paint(new Color("#464b42"));
        Oval(bronze, Front, Across, 26, [(P(0, 6.43f, .20f), .11f, .17f), (P(0, 6.52f, .48f), .57f, .67f),
            (P(0, 6.68f, .97f), .74f, .81f), (P(0, 6.90f, 1.65f), .64f, .71f),
            (P(0, 7.17f, 2.21f), .69f, .74f), (P(0, 7.23f, 2.67f), .54f, .61f), (P(0, 7.24f, 2.89f), .32f, .37f)]);
        Oval(bronze, Vector3.Up, Across, 24, [(P(0, 7.14f, 2.38f), .56f, .57f), (P(0, 7.56f, 2.61f), .50f, .66f),
            (P(0, 8.04f, 2.80f), .40f, .64f), (P(0, 8.54f, 3.02f), .31f, .53f),
            (P(0, 8.89f, 3.23f), .28f, .41f), (P(0, 9.05f, 3.37f), .23f, .27f)]);
        Oval(bronze, (Front - Vector3.Up).Normalized(), Across, 22,
            [(P(0, 9.04f, 3.04f), .21f, .26f), (P(0, 9.08f, 3.39f), .35f, .39f),
                (P(0, 8.88f, 3.66f), .32f, .30f), (P(0, 8.62f, 3.94f), .24f, .23f),
                (P(0, 8.43f, 4.16f), .26f, .232f), (P(0, 8.36f, 4.24f), .17f, .139f)]);
        foreach (var side in new[] { -1, 1 })
        {
            var heel = side < 0 ? 1.13f : .76f;
            var floor = side < 0 ? 4.73f : 4.59f;
            Tube(bronze, [(P(side * .38f, 6.50f, .89f), .43f), (P(side * .54f, 6.02f, 1.26f), .33f),
                (P(side * .55f, 5.67f, 1.54f), .195f), (P(side * .50f, 5.37f, .92f), .184f),
                (P(side * .40f, 5.06f, heel - .13f), .132f), (P(side * .40f, floor + .12f, heel), .161f)]);
            Shoe(side * .4f, floor, heel, .172f, .228f);

            var reach = side < 0 ? 4.02f : 3.52f;
            var bend = side < 0 ? 7.02f : 6.73f;
            Tube(bronze, [(P(side * .42f, 7.31f, 2.31f), .35f), (P(side * .55f, 7.1f, 2.86f), .28f),
                (P(side * .58f, 7.20f, reach - .34f), .167f), (P(side * .52f, bend + .24f, reach), .115f),
                (P(side * .39f, bend + .08f, reach - .20f), .142f)]);
            Shoe(side * .39f, bend, reach - .21f, .155f, .141f);
            Tube(bronze, [(P(side * .181f, 9.19f, 3.38f), .101f), (P(side * .218f, 9.47f, 3.27f), .053f),
                (P(side * .215f, 9.63f, 3.30f), .025f)]);
            Tube(bronze, [(P(side * .255f, 8.93f, 3.60f), .077f), (P(side * .307f, 8.95f, 3.67f), .068f)]);
        }
        bronze.Paint(new Color("#3d4338"));
        for (var n = 0; n < 6; n++)
        {
            var x = (n - 2.5f) * .069f;
            Tube(bronze, [(P(x * .5f, 9.19f, 3.22f), .075f), (P(x, 8.84f, 2.76f), .115f),
                (P(x * 1.21f, 8.36f, 2.42f), .119f), (P(x * 1.35f, 7.75f, 2.15f), .098f)]);
            Tube(bronze, [(P(x * .45f, 6.84f, .38f), .094f), (P(x * .81f, 6.49f, .01f), .132f),
                (P(x * 1.17f, 5.86f, -.43f), .115f), (P(x * 1.40f, 5.18f, -.54f), .085f),
                (P(x * 1.48f, 4.34f + n * .034f, -.40f), .045f)]);
        }
        Tube(bronze, [(P(.72f, 4.11f, -1.30f), .11f), (P(.32f, 4.20f, -1.0f), .164f), (P(-.52f, 4.34f, -.63f), .12f),
            (P(-.77f, 4.53f, -.13f), .098f), (P(-.40f, 5.01f, .20f), .137f), (P(.06f, 5.10f, .31f), .076f)]);

        bronze.Paint(new Color("#52564a"));
        Oval(bronze, Vector3.Up, Across, 24, [(P(0, 7.49f, 1.73f), .49f, .45f), (P(0, 7.87f, 1.69f), .43f, .38f),
            (P(0, 8.36f, 1.66f), .38f, .29f), (P(0, 8.75f, 1.72f), .48f, .33f),
            (P(.015f, 9.12f, 1.78f), .43f, .28f), (P(.03f, 9.31f, 1.81f), .28f, .24f)]);
        foreach (var side in new[] { -1, 1 })
        {
            Tube(bronze, [(P(side * .35f, 7.73f, 1.69f), .29f), (P(side * .67f, 7.34f, 2.19f), .23f),
                (P(side * .73f, 7.0f, 2.05f), .16f), (P(side * .71f, 6.6f, 1.88f), .128f)]);
            Shoe(side * .71f, 6.56f, 2.01f, .128f, .262f);
            var back = Across * side - Front;
            var shoulder = P(side * .37f, 9.04f, 1.50f);
            var fold = P(side * .60f, 8.22f, 1.14f);
            var hem = P(side * .66f, 7.69f, .28f);
            var curl = P(side * .16f, 7.5f, .43f);
            Face(bronze, shoulder, fold, hem, back);
            Face(bronze, shoulder, hem, curl, back);
            Face(bronze, shoulder + Front * .17f, hem, curl, -back);
            Face(bronze, shoulder + Front * .17f, fold, hem, -back);
            Tube(bronze, [(shoulder, .076f), (fold, .075f), (hem, .047f), (curl, .035f)]);
        }
        Tube(bronze, [(P(-.36f, 8.94f, 1.83f), .196f), (P(-.65f, 8.80f, 2.55f), .153f),
            (P(-.74f, 8.61f, 3.12f), .117f), (P(-.91f, 8.48f, 3.74f), .087f),
            (P(-.94f, 8.44f, 3.97f), .095f), (P(-.97f, 8.45f, 4.12f), .05f)]);
        Tube(bronze, [(P(.39f, 8.95f, 1.85f), .184f), (P(.59f, 8.42f, 2.02f), .139f),
            (P(.42f, 8.18f, 2.70f), .084f)]);
        Tube(bronze, [(P(.42f, 8.18f, 2.70f), .027f), (P(.38f, 7.99f, 3.34f), .030f),
            (P(.24f, 8.46f, 4.06f), .022f)]);
        Oval(bronze, Vector3.Up, Across, 20, [(P(.032f, 9.17f, 1.81f), .155f, .15f), (P(.055f, 9.44f, 1.86f), .142f, .145f),
            (P(.06f, 9.53f, 1.96f), .196f, .193f), (P(.065f, 9.75f, 1.95f), .224f, .226f),
            (P(.07f, 9.94f, 1.91f), .205f, .214f), (P(.07f, 10.075f, 1.89f), .12f, .138f)]);
        Face(bronze, P(-.025f, 9.78f, 2.12f), P(.077f, 9.68f, 2.25f), P(.138f, 9.77f, 2.11f), Front);
        bronze.Paint(new Color("#414a3e"));
        Oval(bronze, Vector3.Up, Across, 20, [(P(.073f, 9.65f, 1.83f), .229f, .162f),
            (P(.072f, 9.92f, 1.87f), .233f, .216f), (P(.072f, 10.10f, 1.87f), .145f, .158f),
            (P(.07f, 10.15f, 1.865f), .062f, .085f)]);

        Vector3 P(float x, float y, float s) => origin + Across * x + Vector3.Up * y + Front * s;

        void Shoe(float x, float y, float s, float width, float depth) => Oval(bronze, Vector3.Up, Across, 14,
            [(P(x, y, s), width * .98f, depth), (P(x, y + .09f, s), width, depth * .95f),
                (P(x, y + .23f, s - .04f), width * .90f, depth * .69f)]);

        void AddRock()
        {
            (float Position, float Width, float Crown)[] profiles =
            [
                (-7.25f, 1.35f, .41f), (-6.57f, 2.42f, .82f), (-5.58f, 3.18f, 1.43f), (-4.2f, 3.81f, 2.35f),
                (-2.85f, 4.05f, 3.27f), (-1.32f, 4.11f, 3.95f), (.25f, 4.25f, 4.43f), (1.45f, 4.18f, 4.83f),
                (2.92f, 4.08f, 5.03f), (4.39f, 3.65f, 5.11f), (5.66f, 3.39f, 4.99f), (6.59f, 2.85f, 4.61f),
                (7.25f, 1.57f, 3.85f)
            ];
            var rows = new Vector3[profiles.Length][];
            for (var i = 0; i < profiles.Length; i++)
            {
                var (s, width, height) = profiles[i];
                var seam = Mathf.Sin(i * 2.29f) * .12f;
                rows[i] = [P(-width, -.115f, s), P(-width * .84f, height * .32f, s + seam),
                    P(-width * .69f, height * (.72f + seam * .22f), s - seam),
                    P(-width * .42f, height * .93f, s), P(-width * .08f, height, s), P(width * .29f, height * .972f, s),
                    P(width * .66f, height * (.78f - seam * .19f), s + seam),
                    P(width * .79f, height * .37f, s - seam), P(width, -.115f, s)];
            }
            var shades = new[] { new Color("#9e9186"), new Color("#a49789"), new Color("#a79b8f"), new Color("#a99d91") };
            for (var row = 1; row < rows.Length; row++)
            for (var col = 1; col < rows[0].Length; col++)
            {
                var a = rows[row - 1][col - 1];
                var b = rows[row - 1][col];
                var c = rows[row][col];
                var d = rows[row][col - 1];
                granite.Paint(shades[(row * 17 + col * col) % shades.Length]);
                granite.Quad(a, b, c, d);
            }
            granite.Paint(new Color("#9c9084"));
            for (var col = 1; col < rows[0].Length; col++)
            {
                Face(granite, P(0, -.115f, profiles[0].Position), rows[0][col - 1], rows[0][col], -Front);
                Face(granite, P(0, -.115f, profiles[^1].Position), rows[^1][col - 1], rows[^1][col], Front);
            }
        }
    }
}
