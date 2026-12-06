using Godot;
using static LandmarkMesh;

internal static class CatherineMonumentArt
{
    internal const string AreaKey = "landmark/ostrovsky-square-catherine";
    internal const double Latitude = 59.93335995;
    internal const double Longitude = 30.33696255;
    private static readonly Vector3 Front = new Vector3(.20f, 0, -.98f).Normalized();
    private static readonly Vector3 Across = Vector3.Up.Cross(Front);

    internal static MapArea Footprint(Vector3 center)
    {
        var width = Across * 4.93f;
        var length = Front * 4.93f;
        return new MapArea(AreaKey, -1, new() { ["building"] = "monument", ["historic"] = "monument" },
            [center - width - length, center + width - length, center + width + length, center - width + length], []);
    }

    internal static void Add(Vector3 center, MeshTriangles granite, MeshTriangles bronze)
    {
        granite.Paint(new Color("#8d857e"));
        Lathe(granite, center, 56, [(-.14f, 4.93f), (.43f, 4.92f), (.53f, 4.61f), (.86f, 4.60f),
            (.96f, 4.34f), (1.24f, 4.26f), (1.36f, 4.13f), (1.70f, 3.80f), (2.12f, 3.78f)]);
        granite.Paint(new Color("#8a665b"));
        Lathe(granite, center, 52, [(2.10f, 3.82f), (2.63f, 3.82f), (2.72f, 3.91f), (2.98f, 3.91f),
            (3.08f, 3.66f), (3.48f, 3.49f), (3.78f, 3.49f), (4.38f, 3.31f), (4.49f, 3.42f), (4.72f, 3.42f)]);
        granite.Paint(new Color("#77635d"));
        Lathe(granite, center, 52, [(4.70f, 3.47f), (5.00f, 3.47f), (5.12f, 3.37f), (5.80f, 3.07f), (6.34f, 2.95f),
            (6.63f, 2.93f), (6.9f, 2.79f), (7.12f, 2.49f), (8.59f, 2.26f), (9.31f, 1.88f),
            (9.85f, 1.44f), (10.13f, 1.33f), (10.36f, 1.41f), (10.55f, 1.40f), (10.70f, 1.28f)]);

        bronze.Paint(new Color("#54584a"));
        var bearings = new[] { -37, 0, 37, 76, 118, 160, -159, -116, -77 };
        for (var i = 0; i < bearings.Length; i++)
            Attendant(Front.Rotated(Vector3.Up, Mathf.DegToRad(bearings[i])), i);

        var plaque = center + Front * 3.40f + Vector3.Up * 3.64f;
        bronze.Paint(new Color("#536050"));
        bronze.Box(plaque, Across * 1.00f, -Front * .21f, .72f);
        bronze.Box(plaque + Vector3.Up * .65f, Across * 1.07f, -Front * .24f, .12f);
        for (var mark = 0; mark < 5; mark++)
        {
            var x = (mark - 2) * .32f;
            Tube(bronze, [(plaque + Across * x + Front * .234f + Vector3.Up * .11f, .055f),
                (plaque + Across * (x * .91f) + Front * .244f + Vector3.Up * .55f, .058f)]);
        }

        bronze.Paint(new Color("#505848"));
        Oval(bronze, Vector3.Up, Across, 30, [(P(.03f, 10.64f, -.06f), 1.01f, .88f), (P(.05f, 11.03f, -.054f), .92f, .82f),
            (P(.03f, 11.73f, -.11f), .78f, .66f), (P(.075f, 12.32f, -.08f), .60f, .51f),
            (P(.05f, 12.80f, -.06f), .46f, .38f), (P(.02f, 13.45f, .025f), .53f, .37f),
            (P(.025f, 13.79f, .034f), .30f, .26f)]);
        for (var i = 0; i < 13; i++)
        {
            var radial = Front.Rotated(Vector3.Up, i * Mathf.Tau / 13);
            Tube(bronze, [(P(.02f, 13.51f, .014f) + radial * .44f, .065f),
                (P(0, 12.16f, -.20f) + radial * .56f, .082f),
                (P(0, 11.21f, -.11f) + radial * .86f, .084f),
                (P(0, 10.68f, -.07f) + radial * .95f, .05f)]);
        }
        Tube(bronze, [(P(-.41f, 13.48f, .015f), .22f), (P(-.60f, 13.16f, .24f), .17f),
            (P(-.72f, 12.98f, .48f), .113f), (P(-.76f, 12.93f, .56f), .092f)]);
        Tube(bronze, [(P(.43f, 13.46f, .03f), .215f), (P(.61f, 12.94f, .12f), .17f),
            (P(.69f, 12.61f, .42f), .12f), (P(.72f, 12.53f, .55f), .091f)]);
        Tube(bronze, [(P(-.77f, 12.49f, .61f), .039f), (P(-.72f, 13.63f, .55f), .055f)]);
        Lathe(bronze, P(-.72f, 13.57f, .55f), 12, [(0, .079f), (.15f, .086f), (.22f, .018f)]);
        for (var i = 0; i < 14; i++)
        {
            var a = i * Mathf.Tau / 14;
            var b = (i + 1) * Mathf.Tau / 14;
            Tube(bronze, [(P(.79f + .27f * Mathf.Cos(a), 12.41f + .22f * Mathf.Sin(a), .56f), .042f),
                (P(.79f + .27f * Mathf.Cos(b), 12.41f + .22f * Mathf.Sin(b), .56f), .048f)]);
        }
        Oval(bronze, Vector3.Up, Across, 22, [(P(.035f, 13.65f, .064f), .153f, .15f), (P(.051f, 13.96f, .112f), .147f, .15f),
            (P(.055f, 14.14f, .147f), .195f, .203f), (P(.058f, 14.40f, .12f), .236f, .228f),
            (P(.08f, 14.61f, .089f), .23f, .22f), (P(.08f, 14.76f, .067f), .202f, .196f),
            (P(.083f, 14.89f, .064f), .098f, .107f)]);
        Face(bronze, P(-.02f, 14.42f, .331f), P(.073f, 14.30f, .428f), P(.124f, 14.42f, .331f), Front);
        Lathe(bronze, P(-.38f, 10.70f, .64f), 16, [(0, .285f), (.16f, .28f), (.19f, .25f),
            (.35f, .207f), (.45f, .13f), (.51f, .026f)]);

        void Attendant(Vector3 outward, int pose)
        {
            var tangent = Vector3.Up.Cross(outward);
            var anchor = center + outward * (2.70f + (pose % 3) * .081f);
            var folded = pose is 1 or 4 or 8;
            var skew = pose % 2 == 0 ? 1f : -1f;
            Oval(bronze, Vector3.Up, tangent, 18, [(A(0, 6.37f, -.15f), .33f, .37f),
                (A(.16f * skew, 6.74f, folded ? .45f : .03f), .44f, .45f), (A(.12f * skew, 7.24f, .14f), .35f, .36f),
                (A(-.06f * skew, 7.81f, -.02f), .33f, .33f), (A(-.14f * skew, 8.30f, .01f), .41f, .29f),
                (A(-.14f * skew, 8.63f, .028f), .23f, .22f)]);
            var headHeight = folded ? 8.88f : 9.02f + (pose % 3) * .11f;
            Lathe(bronze, A(-.13f * skew, headHeight, .119f), 16,
                [(-.37f, .128f), (-.18f, .174f), (0, .209f), (.17f, .192f), (.27f, .101f)]);
            for (var side = -1; side <= 1; side += 2)
            {
                var raised = side * skew > 0;
                var hand = A(side * (raised ? .61f : .40f), raised ? 8.07f + (pose % 3) * .15f : 7.31f, .49f);
                Tube(bronze, [(A(side * .31f - .10f * skew, 8.33f, .025f), .146f),
                    (A(side * .55f - .10f * skew, 7.93f, .16f), .112f), (hand, .078f)]);
                Tube(bronze, [(A(side * .22f, 7.09f, .19f), .196f), (A(side * .26f + .10f * skew, 6.71f, .37f), .16f),
                    (A(side * .29f + .12f * skew, 6.40f, .55f), .125f)]);
            }

            Vector3 A(float x, float y, float s) => anchor + tangent * x + Vector3.Up * y + outward * s;
        }

        Vector3 P(float x, float y, float s) => center + Across * x + Vector3.Up * y + Front * s;
    }
}
