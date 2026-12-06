using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class MoscowGateArt
{
    internal const string AreaKey = "way/50224296";
    internal const string LetteringPath = "res://assets/landmarks/moscow-gate-lettering.png";
    private static readonly float[] ColumnOffsets = [-15.55f, -9.83f, -4.13f, 4.13f, 9.83f, 15.55f];

    internal static void Add(MapArea area, Vector3 origin, MeshTriangles stone, MeshTriangles iron, MeshTriangles bronze,
        MeshTriangles lettering)
    {
        var edge = area.Outer.Select((point, index) => area.Outer[(index + 1) % area.Outer.Length] - point)
            .MaxBy(side => side.LengthSquared()).Normalized();
        var along = edge.X < 0 ? -edge : edge;
        var south = along.Cross(Vector3.Up);

        stone.Paint(new Color("#97938e"));
        Slab(stone, -.15f, .13f, 18.135f, 4.265f);
        Slab(stone, .13f, .30f, 17.86f, 4.07f);
        foreach (var x in ColumnOffsets)
        {
            for (var side = -1; side <= 1; side += 2)
            {
                var axis = origin + along * x + south * (side * 2.67f);
                stone.Box(axis + Vector3.Up * .29f, along * 1.43f, -south * 1.36f, .38f);
                iron.Paint(new Color("#536a5d"));
                Column(iron, axis, [(.66f, 1.25f), (.83f, 1.25f), (1.01f, 1.14f), (8f, 1.095f),
                    (14.69f, .935f), (14.83f, .94f), (15.03f, 1.02f), (15.24f, 1.14f), (15.37f, 1.14f)]);
                iron.Box(axis + Vector3.Up * 15.35f, along * 1.24f, -south * 1.23f, .30f);
            }
        }

        iron.Paint(new Color("#53675c"));
        Slab(iron, 15.62f, 16.65f, 17.37f, 3.84f);
        Slab(iron, 16.64f, 16.84f, 17.64f, 3.98f);
        Slab(iron, 16.83f, 18.68f, 17.40f, 3.91f);
        Slab(iron, 18.67f, 18.85f, 17.76f, 4.05f);
        Slab(iron, 18.84f, 19.15f, 18.135f, 4.265f);
        Slab(iron, 19.14f, 19.37f, 17.69f, 4.07f);
        Slab(iron, 19.36f, 22.16f, 16.45f, 3.61f);
        Slab(iron, 22.15f, 22.39f, 16.72f, 3.75f);

        for (var side = -1; side <= 1; side += 2)
        {
            var outward = south * side;
            Lettering(lettering, origin + outward * 3.625f + Vector3.Up * 20.76f, outward, 30.2f, 2.36f,
                side > 0 ? .25f : .75f);
            var panel = origin + outward * 3.925f + Vector3.Up * 17.00f;
            for (var i = 0; i < 12; i++) AddFigure(bronze, panel + along * ((i - 5.5f) * 2.87f), outward);
            var end = origin + along * (17.415f * side) + Vector3.Up * 17.00f;
            for (var i = -1; i <= 1; i++) AddFigure(bronze, end + south * (i * 2.39f), along * side);
            foreach (var x in new[] { -16.9f, -13.1f, 13.1f, 16.9f })
                AddTrophy(bronze, origin + along * x + outward * 3.23f + Vector3.Up * 22.29f, outward);
        }

        void Slab(MeshTriangles mesh, float bottom, float top, float halfWidth, float halfDepth) =>
            mesh.Box(origin + Vector3.Up * bottom, along * halfWidth, -south * halfDepth, top - bottom);
    }

    private static void Column(MeshTriangles mesh, Vector3 origin, (float Height, float Radius)[] levels)
    {
        const int sides = 60;
        var rings = new Vector3[levels.Length][];
        for (var row = 0; row < levels.Length; row++)
        {
            var (height, radius) = levels[row];
            rings[row] = new Vector3[sides];
            for (var i = 0; i < sides; i++)
            {
                var inset = height is >= 1.01f and <= 14.69f && i % 3 == 1 ? .072f : 0;
                var angle = i * Mathf.Tau / sides;
                rings[row][i] = origin + new Vector3(Mathf.Cos(angle) * (radius - inset), height,
                    Mathf.Sin(angle) * (radius - inset));
            }
        }
        for (var i = 0; i < sides; i++)
        {
            var next = (i + 1) % sides;
            for (var row = 1; row < rings.Length; row++)
                mesh.Quad(rings[row - 1][i], rings[row - 1][next], rings[row][next], rings[row][i]);
        }
    }

    private static void AddFigure(MeshTriangles mesh, Vector3 origin, Vector3 front)
    {
        var along = Vector3.Up.Cross(front);
        mesh.Paint(new Color("#627569"));
        var top = At(0, 1.40f, .07f);
        var hem = At(0, .04f, .12f);
        var fold = At(.01f, .72f, .24f);
        Face(mesh, hem - along * .21f, fold, top - along * .16f, front);
        Face(mesh, hem + along * .21f, fold, top + along * .16f, front);
        Face(mesh, top - along * .16f, fold, top + along * .16f, front);
        Face(mesh, hem - along * .21f, hem + along * .21f, fold, front);
        for (var side = -1; side <= 1; side += 2)
        {
            Face(mesh, top, At(.49f * side, 1.4f, .06f), At(.69f * side, .86f, .055f), front);
            Face(mesh, top, At(.69f * side, .86f, .055f), At(.32f * side, .62f, .085f), front);
            Face(mesh, top + along * (side * .14f), At(.31f * side, 1.12f, .19f), At(.15f * side, .91f, .26f), front);
        }
        Face(mesh, At(-.127f, 1.43f, .11f), At(0, 1.59f, .21f), At(.127f, 1.43f, .11f), front);
        mesh.Paint(new Color("#728276"));
        for (var i = 0; i < 12; i++)
            Face(mesh, At(0, .83f, .30f), ShieldPoint(i), ShieldPoint(i + 1), front);

        Vector3 At(float x, float y, float z) => origin + along * x + Vector3.Up * y + front * z;
        Vector3 ShieldPoint(int i)
        {
            var angle = i * Mathf.Tau / 12;
            return At(Mathf.Cos(angle) * .24f, .83f + Mathf.Sin(angle) * .31f, .232f);
        }
    }

    private static void AddTrophy(MeshTriangles mesh, Vector3 origin, Vector3 front)
    {
        var along = Vector3.Up.Cross(front);
        mesh.Paint(new Color("#566b5d"));
        mesh.Box(origin, along * .65f, -front * .34f, .14f);
        var crest = origin + Vector3.Up * 1.45f;
        var belly = origin + Vector3.Up * .62f + front * .31f;
        for (var side = -1; side <= 1; side += 2)
        {
            var edge = origin + along * (side * .53f) + Vector3.Up * .72f;
            Face(mesh, crest, edge, belly, front);
            Face(mesh, edge, origin + along * (side * .59f), belly, front);
            Face(mesh, crest, edge, origin + Vector3.Up * .50f - front * .27f, -front);
        }
    }

}
