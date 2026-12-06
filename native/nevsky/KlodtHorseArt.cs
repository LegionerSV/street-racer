using Godot;
using static LandmarkMesh;

internal static class KlodtHorseArt
{
    internal readonly record struct Site(string Key, double Latitude, double Longitude, int Facing, int HandlerSide,
        float Rearing, bool Fallen);

    internal static readonly Site[] Sites =
    [
        new("landmark/klodt-northwest", 59.933479, 30.3430457, -1, 1, .10f, false),
        new("landmark/klodt-southwest", 59.9331359, 30.3428715, -1, -1, .49f, false),
        new("landmark/klodt-southeast", 59.9330404, 30.3436745, 1, 1, .95f, true),
        new("landmark/klodt-northeast", 59.933384, 30.3438784, 1, -1, .73f, false)
    ];

    private static readonly Vector3 BridgeAxis = new Vector3(.973f, 0, .231f).Normalized();
    private static readonly Vector3 Lateral = Vector3.Up.Cross(BridgeAxis);

    internal static MapArea Footprint(Site site, Vector3 center)
    {
        var length = BridgeAxis * 1.94f;
        var width = Lateral * 1.18f;
        return new MapArea(site.Key, -1, new() { ["building"] = "monument", ["historic"] = "monument" },
            [center - length - width, center + length - width, center + length + width, center - length + width], []);
    }

    internal static Site? At(string key)
    {
        foreach (var site in Sites)
            if (site.Key == key) return site;
        return null;
    }

    internal static void Add(Site site, Vector3 foundation, MeshTriangles granite, MeshTriangles bronze)
    {
        var front = BridgeAxis * site.Facing;
        var across = Vector3.Up.Cross(front);
        granite.Paint(new Color("#9b8176"));
        granite.Box(foundation - Vector3.Up * .22f, front * 1.94f, across * 1.18f, .52f);
        granite.Paint(new Color("#8c7068"));
        granite.Box(foundation + Vector3.Up * .30f, front * 1.78f, across * 1.07f, 1.22f);
        granite.Paint(new Color("#a18779"));
        granite.Box(foundation + Vector3.Up * 1.52f, front * 1.91f, across * 1.16f, .28f);
        var basePoint = foundation + Vector3.Up * 1.80f;
        bronze.Paint(new Color("#454a3f"));
        bronze.Box(basePoint, front * 1.62f, across * 1.07f, .091f);

        var lift = site.Rearing;
        bronze.Paint(new Color("#4b5044"));
        Oval(bronze, front, across, 26, [(P(0, 1.83f, -1.32f), .19f, .24f), (P(0, 1.86f, -1.11f), .50f, .55f),
            (P(0, 1.89f, -.62f), .63f, .59f), (P(0, 1.93f + lift * .20f, -.14f), .55f, .55f),
            (P(0, 1.99f + lift * .64f, .44f), .60f, .59f), (P(0, 2.05f + lift * .77f, .74f), .43f, .50f),
            (P(0, 2.00f + lift * .77f, .89f), .22f, .31f)]);
        Oval(bronze, Vector3.Up, across, 22, [(P(0, 1.96f + lift * .57f, .52f), .44f, .53f),
            (P(0, 2.36f + lift * .44f, .66f), .415f, .52f),
            (P(.032f * site.HandlerSide, 2.65f + lift * .56f, .76f), .32f, .45f),
            (P(.082f * site.HandlerSide, 2.83f + lift * .63f, .84f), .264f, .35f)]);
        var crown = 3.12f + lift * .69f;
        var nose = 1.42f - lift * .34f;
        Oval(bronze, (front - Vector3.Up * .40f).Normalized(), across, 20,
            [(P(0, crown - .24f, .70f), .25f, .28f), (P(.083f * site.HandlerSide, crown - .18f, .96f), .285f, .32f),
                (P(.13f * site.HandlerSide, crown - .41f, nose), .22f, .21f),
                (P(.15f * site.HandlerSide, crown - .58f, nose + .20f), .18f, .16f)]);

        for (var side = -1; side <= 1; side += 2)
        {
            var x = side * .31f;
            var elbow = 1.38f + lift * .68f;
            var knee = .74f + lift * 1.36f;
            var extension = side * site.HandlerSide > 0 ? .23f : -.22f;
            var heel = side < 0 ? -1.08f : -.78f;
            Tube(bronze, [(P(x, 1.83f, -.89f), .34f), (P(x * 1.19f, 1.31f, -.65f), .205f),
                (P(x * 1.15f, .88f, -.68f), .151f), (P(x, .13f, heel), .118f)]);
            Shoe(x, .092f, heel, .142f);
            Tube(bronze, [(P(x, 1.98f + lift * .57f, .51f), .277f), (P(x * 1.25f, elbow, .72f), .182f),
                (P(x * 1.29f, knee, 1.09f + lift * .34f + extension), .132f),
                (P(x * 1.19f, .19f + lift * (1.33f - extension), .91f + lift * .36f + extension), .105f)]);
            Shoe(x * 1.19f, .105f + lift * (1.33f - extension), .93f + lift * .36f + extension, .131f);
            Tube(bronze, [(P(side * .128f, crown - .15f, .84f), .073f),
                (P(side * .165f, crown + .03f, .79f), .045f)]);
        }

        bronze.Paint(new Color("#414a3e"));
        for (var strand = 0; strand < 5; strand++)
        {
            var x = (strand - 2) * .057f;
            Tube(bronze, [(P(x, 2.18f, -1.17f), .104f), (P(x * 1.55f, 1.92f, -1.43f), .115f),
                (P(x * 2.16f + site.HandlerSide * .12f, 1.48f + lift * .36f, -1.63f), .10f),
                (P(x * 2.6f + site.HandlerSide * .23f, .75f + lift * .70f, -1.55f), .045f)]);
            Tube(bronze, [(P(x, crown - .096f, .75f), .074f), (P(x * 1.54f, 2.78f + lift * .66f, .40f), .105f),
                (P(x * 1.81f, 2.40f + lift * .40f, .20f), .088f)]);
        }

        var man = site.HandlerSide;
        var shoulder = site.Fallen ? P(man * .91f, .60f, .89f) : P(man * .91f, 1.96f + lift * .26f, .77f - lift * .13f);
        var waist = site.Fallen ? P(man * .84f, .29f, .23f) : P(man * .99f, 1.21f + lift * .10f, .35f + .22f * lift);
        var head = shoulder + Vector3.Up * (site.Fallen ? .22f : .38f) + front * .12f;
        var hand = P(man * .34f, crown - .60f, nose + .21f);
        bronze.Paint(new Color("#5b6052"));
        Tube(bronze, [(waist, .216f), (waist.Lerp(shoulder, .48f) + across * (man * .03f), .244f),
            (shoulder, .289f), (shoulder.Lerp(head, .51f), .139f)]);
        Lathe(bronze, head, 18, [(-.175f, .108f), (-.093f, .144f), (.018f, .177f), (.127f, .161f), (.199f, .072f)]);
        Tube(bronze, [(shoulder - front * .09f, .138f), (shoulder - across * (man * .37f) + (hand - shoulder) * .44f, .108f),
            (hand, .067f)]);
        var otherHand = site.Fallen ? P(man * 1.13f, .17f, 1.32f) : P(man * .82f, 1.67f + lift * .53f, 1.21f);
        Tube(bronze, [(shoulder + across * (man * .12f), .14f), (shoulder.Lerp(otherHand, .62f) + across * (man * .15f), .111f),
            (otherHand, .069f)]);
        Tube(bronze, [(waist - front * .079f, .179f), (P(man * .91f, site.Fallen ? .35f : .77f, .12f), .133f),
            (P(man * 1.03f, .116f, -.36f - lift * .72f), .086f)]);
        Tube(bronze, [(waist + front * .093f, .182f), (P(man * .99f, site.Fallen ? .16f : .77f, .58f), .134f),
            (P(man * 1.10f, .116f, site.Fallen ? -.83f : 1.02f), .084f)]);
        bronze.Paint(new Color("#414539"));
        var bridle = P(man * .23f, crown - .49f, nose + .09f);
        Tube(bronze, [(bridle, .034f), (bridle.Lerp(otherHand, .56f) - Vector3.Up * .23f, .029f), (otherHand, .027f)]);

        Vector3 P(float x, float y, float s) => basePoint + across * x + Vector3.Up * y + front * s;
        void Shoe(float x, float y, float s, float radius) => Oval(bronze, Vector3.Up, across, 14,
            [(P(x, y, s), radius, radius * 1.32f), (P(x, y + .091f, s), radius, radius * 1.20f),
                (P(x, y + .16f, s - .044f), radius * .85f, radius * .86f)]);
    }
}
