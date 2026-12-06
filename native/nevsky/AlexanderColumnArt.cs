using System;
using Godot;
using static LandmarkMesh;

internal static class AlexanderColumnArt
{
    internal const string AreaKey = "relation/2000648/0";
    private static readonly Vector3 Front = new Vector3(-.6f, 0, -.8f).Normalized();
    private static readonly Vector3 Across = Vector3.Up.Cross(Front);
    private static readonly Vector2[] Corners =
        [new(-1, -.92f), new(-.92f, -1), new(.92f, -1), new(1, -.92f), new(1, .92f), new(.92f, 1), new(-.92f, 1), new(-1, .92f)];

    internal static bool IsReplacedPart(MapArea area) => area.Key == "relation/18056121/0" ||
        area.Id is >= 1316244700 and <= 1316244731 && area.Key.StartsWith("way/", StringComparison.Ordinal);

    internal static void Add(Vector3 origin, MeshTriangles stone, MeshTriangles bronze)
    {
        stone.Paint(new Color("#9b938b"));
        Masonry(stone, origin, [(-.08f, 5.2f), (.46f, 5.2f), (.5f, 5.14f), (.5f, 4.65f),
            (.96f, 4.65f), (1f, 4.59f), (1f, 4.14f), (1.46f, 4.14f), (1.5f, 4.08f)]);
        stone.Paint(new Color("#a17a70"));
        Masonry(stone, origin, [(1.48f, 3.2f), (3.3f, 3.2f), (3.45f, 3.13f), (3.45f, 3.05f),
            (4.72f, 3.05f), (5.03f, 2.64f), (7.82f, 2.64f), (7.82f, 3.18f), (8.19f, 3.18f),
            (8.22f, 3f), (8.75f, 2.83f), (9.02f, 2.61f), (9.68f, 2.58f), (9.79f, 2.35f)]);
        stone.Paint(new Color("#b18c7e"));
        Lathe(stone, origin, 64, [(9.79f, 1.87f), (10.15f, 1.84f), (13.8f, 1.81f),
            (20.2f, 1.76f), (29.3f, 1.68f), (35.89f, 1.58f), (36.08f, 1.61f)]);

        bronze.Paint(new Color("#48564f"));
        Lathe(bronze, origin, 48, [(9.59f, 2.07f), (9.72f, 2.27f), (9.87f, 2.32f), (10.05f, 2.19f),
            (10.23f, 1.89f), (10.42f, 1.88f), (10.5f, 1.82f)]);
        Lathe(bronze, origin, 48, [(36.05f, 1.59f), (36.14f, 1.75f), (36.36f, 1.84f), (36.71f, 2.05f),
            (37.06f, 2.14f), (37.23f, 2.29f), (37.31f, 2.29f)]);
        Lathe(bronze, origin, 40, [(37.29f, 1.52f), (38.95f, 1.52f), (39.03f, 1.77f), (39.23f, 1.77f),
            (39.36f, 1.57f), (39.72f, 1.50f), (40.14f, 1.32f), (40.55f, .98f), (40.83f, .55f), (40.89f, .25f)]);

        for (var face = 0; face < 4; face++)
            AddRelief(bronze, origin, Front.Rotated(Vector3.Up, face * Mathf.Pi / 2), face == 0);
        AddAngel(bronze, origin + Vector3.Up * 40.55f);
    }

    private static void AddAngel(MeshTriangles mesh, Vector3 origin)
    {
        mesh.Paint(new Color("#59685d"));
        (float X, float Y, float Z, float Width, float Depth)[] levels =
        [(-.17f, .07f, .08f, .36f, .24f), (-.12f, .26f, .08f, .55f, .34f), (-.07f, .83f, .04f, .61f, .36f),
            (.02f, 1.54f, 0, .56f, .35f), (.07f, 2.26f, .01f, .51f, .36f), (.15f, 2.79f, .05f, .44f, .32f),
            (.26f, 3.23f, .1f, .54f, .35f), (.35f, 3.56f, .16f, .50f, .30f), (.39f, 3.72f, .16f, .22f, .22f)];
        var rings = new Vector3[levels.Length][];
        for (var row = 0; row < levels.Length; row++)
        {
            var (x, y, z, width, depth) = levels[row];
            rings[row] = new Vector3[32];
            for (var side = 0; side < rings[row].Length; side++)
            {
                var angle = side * Mathf.Tau / rings[row].Length;
                var pleat = 1 + .085f * Mathf.Cos(7 * angle + y * 1.8f) + .035f * Mathf.Sin(11 * angle - y);
                rings[row][side] = Point(x + Mathf.Cos(angle) * width * pleat, y, z + Mathf.Sin(angle) * depth * pleat);
            }
        }
        Stack(mesh, rings, Point(.39f, 3.72f, .16f));
        Lathe(mesh, Point(.43f, 3.53f, .23f), 20, [(0, .15f), (.26f, .17f), (.36f, .23f),
            (.52f, .27f), (.77f, .25f), (.92f, .16f), (.98f, .045f)]);
        Tube(mesh, [(Point(.67f, 3.44f, .13f), .22f), (Point(.96f, 3.89f, .08f), .17f),
            (Point(1.16f, 4.22f, .13f), .137f), (Point(1.27f, 4.65f, .24f), .102f),
            (Point(1.27f, 4.84f, .27f), .101f), (Point(1.26f, 5.05f, .27f), .033f)]);
        Tube(mesh, [(Point(-.18f, 3.43f, .16f), .22f), (Point(-.60f, 3.35f, .19f), .17f),
            (Point(-.91f, 3.53f, .28f), .121f), (Point(-1.22f, 3.52f, .32f), .11f)]);
        for (var side = -1; side <= 1; side += 2)
        {
            var r = Point(side * .32f, 3.12f, -.19f);
            var peak = Point(side * 1.2f, side < 0 ? 4.35f : 4.08f, -.67f);
            var shoulder = Point(side * 1.70f, 3.86f, -.9f);
            var edge = Point(side * 1.85f, 2.91f, -1.14f);
            var tip = Point(side * 1.13f, 1.34f, -.98f);
            var root = Point(side * .36f, 2.58f, -.34f);
            Vector3[] outline = [r, peak, shoulder, edge, tip, root];
            var ridge = Point(side * 1.09f, 3.12f, -.47f);
            for (var i = 0; i < outline.Length; i++)
            {
                var next = outline[(i + 1) % outline.Length];
                Face(mesh, ridge, outline[i], next, Front);
                Face(mesh, ridge - Front * .31f, outline[i], next, -Front);
            }
            for (var feather = 0; feather < 7; feather++)
            {
                var basePoint = ridge.Lerp(peak, feather / 8f) - Front * .13f;
                var end = feather < 3 ? tip.Lerp(edge, feather / 3f) : edge.Lerp(shoulder, (feather - 3) / 4f);
                var tangent = (end - basePoint).Normalized();
                var flank = tangent.Cross(Front) * .075f;
                Face(mesh, basePoint - flank, basePoint + flank, end, -Front);
            }
        }

        mesh.Paint(new Color("#3d4c43"));
        Tube(mesh, [(Point(-1.47f, .09f, .36f), .095f), (Point(-1.24f, .17f, .48f), .114f),
            (Point(-.82f, .10f, .66f), .10f), (Point(-.36f, .14f, .54f), .080f), (Point(.03f, .18f, .27f), .045f)]);
        mesh.Box(Point(-1.22f, .10f, .33f), Across * .128f, -Front * .12f, 6.85f);
        mesh.Box(Point(-1.22f, 5.49f, .33f), Across * .87f, -Front * .107f, .24f);

        Vector3 Point(float x, float y, float z) => origin + Across * x + Vector3.Up * y + Front * z;
    }

    private static void AddRelief(MeshTriangles mesh, Vector3 origin, Vector3 front, bool dedication)
    {
        var across = Vector3.Up.Cross(front);
        var panel = origin + front * 2.655f + Vector3.Up * 6.39f;
        mesh.Paint(new Color("#414d45"));
        Layer(Vector3.Zero, 2.39f, 1.24f, 0);
        mesh.Paint(new Color("#59665a"));
        Layer(Vector3.Up * 1.13f, 2.39f, .055f, .045f);
        Layer(Vector3.Down * 1.13f, 2.39f, .055f, .045f);
        var center = panel + front * .10f + Vector3.Up * .07f;
        if (dedication)
        {
            Layer(Vector3.Up * .16f, .91f, .30f, .05f);
            for (var i = 0; i < 3; i++)
                Layer(Vector3.Up * (.33f - i * .15f), .73f - i % 2 * .12f, .023f, .074f);
        }
        else
        {
            for (var i = 0; i < 24; i++)
                Face(mesh, center + front * .15f, Ellipse(i), Ellipse(i + 1), front);
        }
        for (var side = -1; side <= 1; side += 2)
        {
            var root = panel + across * (side * .63f) - Vector3.Up * .96f + front * .08f;
            for (var layer = 0; layer < 4; layer++)
            {
                var high = panel + across * (side * (1.19f + .26f * layer)) + Vector3.Up * (.97f - layer * .11f);
                Face(mesh, root - across * .22f, high + front * (.11f + .017f * layer), root + across * .22f, front);
            }
            var shield = panel + across * (side * 1.66f) - Vector3.Up * .28f;
            Face(mesh, shield + Vector3.Up * .58f + front * .09f,
                shield - across * .55f - Vector3.Up * .32f + front * .05f,
                shield + front * .24f - Vector3.Up * .38f, front);
            Face(mesh, shield + Vector3.Up * .58f + front * .09f,
                shield + front * .24f - Vector3.Up * .38f,
                shield + across * .55f - Vector3.Up * .32f + front * .05f, front);
        }

        Vector3 Ellipse(int i)
        {
            var angle = i * Mathf.Tau / 24;
            return center + across * (.66f * Mathf.Cos(angle)) + Vector3.Up * (.73f * Mathf.Sin(angle));
        }

        void Layer(Vector3 offset, float width, float height, float depth)
        {
            var at = panel + offset + front * depth;
            var x = across * width;
            var y = Vector3.Up * height;
            Face(mesh, at - x - y, at - x + y, at + x + y, front);
            Face(mesh, at - x - y, at + x + y, at + x - y, front);
        }
    }

    private static void Masonry(MeshTriangles mesh, Vector3 origin, (float Height, float Radius)[] levels) =>
        BuildProfile(mesh, origin, Corners, levels);

    private static void Lathe(MeshTriangles mesh, Vector3 origin, int sides, (float Height, float Radius)[] levels)
    {
        var outline = new Vector2[sides];
        for (var i = 0; i < sides; i++) outline[i] = Vector2.FromAngle(i * Mathf.Tau / sides);
        BuildProfile(mesh, origin, outline, levels);
    }

    private static void BuildProfile(MeshTriangles mesh, Vector3 origin, Vector2[] outline, (float Height, float Radius)[] levels)
    {
        var rings = new Vector3[levels.Length][];
        for (var i = 0; i < levels.Length; i++)
        {
            var (height, radius) = levels[i];
            var middle = origin + Vector3.Up * height;
            rings[i] = Array.ConvertAll(outline, point => middle + (Across * point.X + Front * point.Y) * radius);
        }
        Stack(mesh, rings, origin + Vector3.Up * levels[^1].Height);
    }

}
