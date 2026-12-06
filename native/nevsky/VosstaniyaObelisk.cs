using Godot;

internal static class VosstaniyaObelisk
{
    internal const string AreaKey = "way/1214651508";
    private const float Axis = .86f;
    private const float PedestalRadius = 1.76f;

    internal static bool IsReplacedPart(string key) => key is "way/1214651505" or "way/1214651506" or
        "way/1214651507" or "way/1214651509" or "way/1214651510";

    internal static void Add(Vector3 origin, MeshTriangles granite, MeshTriangles bronze, MeshTriangles gold)
    {
        granite.Paint(new Color("#979693"));
        Profile(granite, origin, 5, Axis, 1, [(-.18f, 8.42f), (.14f, 8.42f), (.2f, 8.34f), (.2f, 6.72f),
            (.34f, 6.72f), (.4f, 6.64f), (.4f, 4.81f), (.94f, 4.81f), (1f, 4.73f)]);
        granite.Paint(new Color("#82817e"));
        Profile(granite, origin, 5, Axis, 1, [(.98f, 2.23f), (1.16f, 2.23f), (1.28f, 2.04f),
            (1.48f, 2.04f), (1.58f, PedestalRadius), (6.67f, PedestalRadius)]);
        granite.Paint(new Color("#908f8d"));
        Profile(granite, origin, 10, Axis, .56f, [(6.52f, 1.63f), (11.4f, 1.51f),
            (32.9f, .86f), (34.08f, .44f)]);

        bronze.Paint(new Color("#555044"));
        Profile(bronze, origin, 30, Axis, 1, [(6.22f, 2f), (6.36f, 2.17f),
            (6.67f, 2.15f), (6.81f, 2f)]);
        for (var i = 0; i < 40; i++)
        {
            var outward = Radial(Axis + i * Mathf.Tau / 40);
            var side = outward.Cross(Vector3.Up);
            var mid = origin + outward * 2.17f + Vector3.Up * (6.43f + .18f * (i % 2));
            var start = mid - side * .19f - Vector3.Up * .14f;
            var tip = mid + side * .2f + Vector3.Up * .15f;
            var crest = mid + outward * .052f;
            bronze.Add(start, crest, mid + Vector3.Up * .11f);
            bronze.Add(mid + Vector3.Up * .11f, crest, tip);
            bronze.Add(tip, crest, mid - Vector3.Up * .11f);
            bronze.Add(mid - Vector3.Up * .11f, crest, start);
        }

        var faceDistance = PedestalRadius * Mathf.Cos(Mathf.Pi / 5);
        for (var face = 0; face < 5; face++)
        {
            var outward = Radial(Axis + (face + .5f) * Mathf.Tau / 5);
            var plaque = origin + outward * (faceDistance + .012f) + Vector3.Up * 3.82f;
            AddPlaque(bronze, plaque, outward, face);
        }

        gold.Paint(new Color("#c89b52"));
        Profile(gold, origin, 16, Axis, 1, [(34.08f, .25f), (34.22f, .25f), (34.32f, .18f),
            (34.42f, .24f), (34.56f, .22f), (34.66f, .1f)]);
        AddStar(gold, origin + Vector3.Up * 35.1f, Radial(Mathf.Pi + Axis), .9f);
    }

    private static void Profile(MeshTriangles mesh, Vector3 origin, int sides, float angle, float innerRatio,
        (float Height, float Radius)[] levels)
    {
        var rings = new Vector3[levels.Length][];
        for (var ring = 0; ring < levels.Length; ring++)
        {
            var (height, radius) = levels[ring];
            rings[ring] = new Vector3[sides];
            for (var i = 0; i < sides; i++)
                rings[ring][i] = origin + Vector3.Up * height +
                    Radial(angle + i * Mathf.Tau / sides) * (radius * (i % 2 == 0 ? 1 : innerRatio));
        }
        for (var i = 0; i < sides; i++)
        {
            var j = (i + 1) % sides;
            for (var ring = 1; ring < rings.Length; ring++)
                mesh.Quad(rings[ring - 1][i], rings[ring - 1][j], rings[ring][j], rings[ring][i]);
            mesh.Add(origin + Vector3.Up * levels[^1].Height, rings[^1][i], rings[^1][j], true);
        }
    }

    private static void AddPlaque(MeshTriangles mesh, Vector3 center, Vector3 outward, int face)
    {
        var right = Vector3.Up.Cross(outward);
        var relief = face != 2;
        var width = relief ? .67f : .52f;
        mesh.Paint(new Color("#48443b"));
        for (var i = 0; i < 32; i++)
        {
            var a = Point(i, 1);
            var b = Point(i + 1, 1);
            var c = Point(i, .89f) + outward * .06f;
            var d = Point(i + 1, .89f) + outward * .06f;
            mesh.Quad(a, c, d, b);
            mesh.Add(center + outward * .067f, d, c);
        }

        mesh.Paint(new Color("#6e6653"));
        if (relief)
        {
            var figures = face switch
            {
                0 => new[] { (-.35f, .51f, -.16f), (-.03f, .66f, .06f), (.29f, .47f, .08f) },
                1 => new[] { (-.27f, .65f, .13f), (.04f, .36f, .16f), (.3f, .58f, -.13f) },
                3 => new[] { (-.38f, .44f, -.12f), (-.09f, .58f, -.05f), (.24f, .69f, -.10f) },
                _ => new[] { (-.30f, .64f, .12f), (0f, .54f, -.1f), (.27f, .61f, -.12f) }
            };
            foreach (var (x, height, lean) in figures)
            {
                var foot = center + right * x - Vector3.Up * .34f + outward * .071f;
                var shoulders = foot + Vector3.Up * height + right * lean;
                var crest = foot.Lerp(shoulders, .59f) + outward * .11f;
                mesh.Add(foot, shoulders - right * .11f, crest);
                mesh.Add(foot, crest, shoulders + right * .11f);
                mesh.Add(shoulders - right * .11f, shoulders + right * .11f, crest);
                var head = shoulders + Vector3.Up * .065f + outward * .05f;
                mesh.Add(head - right * .066f, head + Vector3.Up * .083f, head + right * .066f);
            }
        }
        else
        {
            var badge = center + Vector3.Up * .22f + outward * .096f;
            for (var i = 0; i < 16; i++)
            {
                var a = i * Mathf.Tau / 16;
                var b = (i + 1) * Mathf.Tau / 16;
                mesh.Add(badge + outward * .035f, BadgePoint(b), BadgePoint(a));
            }
            for (var line = 0; line < 3; line++)
            {
                var middle = center + outward * .08f - Vector3.Up * (.11f + line * .09f);
                var half = right * (.26f - .04f * line);
                mesh.Quad(middle - half, middle - half + Vector3.Up * .022f,
                    middle + half + Vector3.Up * .022f, middle + half);
            }

            Vector3 BadgePoint(float angle) => badge + right * (.19f * Mathf.Cos(angle)) +
                Vector3.Up * (.25f * Mathf.Sin(angle));
        }

        Vector3 Point(int i, float scale)
        {
            var angle = i * Mathf.Tau / 32;
            return center + (right * (width * Mathf.Cos(angle)) + Vector3.Up * (.81f * Mathf.Sin(angle))) * scale;
        }
    }

    private static void AddStar(MeshTriangles mesh, Vector3 center, Vector3 front, float radius)
    {
        var right = Vector3.Up.Cross(front);
        var tip = center + front * (radius * .23f);
        var back = center - front * (radius * .23f);
        for (var i = 0; i < 10; i++)
        {
            var a = Point(i);
            var b = Point(i + 1);
            mesh.Add(tip, a, b);
            mesh.Add(back, b, a);
        }

        Vector3 Point(int i)
        {
            var angle = i * Mathf.Tau / 10;
            var distance = radius * (i % 2 == 0 ? 1 : .45f);
            return center + distance * (right * Mathf.Sin(angle) + Vector3.Up * Mathf.Cos(angle));
        }
    }

    private static Vector3 Radial(float angle) => new(Mathf.Cos(angle), 0, Mathf.Sin(angle));
}
