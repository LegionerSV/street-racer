using System;
using Godot;
using static LandmarkMesh;

internal static class RossiFacade
{
    private const float ReferenceEaves = 21.95f;
    private static readonly Color Ivory = new("#e9e1d1");

    internal static void AddWall(MeshTriangles wall, MeshTriangles granite, MeshTriangles glass, Vector3 a, Vector3 b,
        int winding, float inset, float eaves, Color plaster)
    {
        var length = a.DistanceTo(b);
        if (length < .08f) return;
        var along = (b - a) / length;
        var outwards = Vector3.Up.Cross(along) * winding;
        var start = a - outwards * inset;
        granite.Paint(new Color("#9f9183"));
        Quad(granite, 0, length, -.64f, .37f, 0);
        wall.Paint(plaster);
        Quad(wall, 0, length, 8.67f, 9.3f, .08f);
        Quad(wall, 0, length, 19.86f, ReferenceEaves, 0);
        var bays = Math.Max(1, Mathf.RoundToInt(length / 4.05f));
        var width = length / bays;
        for (var i = 0; i < bays; i++)
        {
            var x = i * width;
            var left = x + width * .19f;
            var right = x + width * .81f;
            wall.Paint(new Color("#c2a678"));
            Quad(wall, x, left, .37f, 8.67f, 0);
            Quad(wall, right, x + width, .37f, 8.67f, 0);
            Quad(wall, left, right, .37f, 2.18f, 0);
            Quad(wall, left, right, 5.59f, 8.67f, 0);
            Quad(wall, left, right, 2.18f, 5.59f, -.23f);
            glass.Paint(new Color("#50585a"));
            Quad(glass, left + .11f, right - .11f, 2.29f, 5.50f, -.174f);
            if (width > 1.8f)
                for (var row = 1; row < 9; row++)
                {
                    var y = .76f + row * .79f;
                    wall.Paint(new Color("#b39a73"));
                    Quad(wall, x, left, y, y + .04f, .031f);
                    Quad(wall, right, x + width, y, y + .04f, .031f);
                }

            wall.Paint(plaster);
            Quad(wall, x, left, 9.3f, 19.86f, 0);
            Quad(wall, right, x + width, 9.3f, 19.86f, 0);
            Quad(wall, left, right, 9.3f, 10.1f, 0);
            Quad(wall, left, right, 16.95f, 19.86f, 0);
            Quad(wall, left, right, 10.1f, 16.95f, -.25f);
            glass.Paint(new Color("#64706a"));
            Quad(glass, left + .1f, right - .1f, 10.19f, 16.77f, -.15f);
            granite.Paint(new Color("#8b7b6d"));
            var mid = (left + right) * .5f;
            Quad(granite, mid - .039f, mid + .039f, 10.19f, 16.77f, -.123f);
            Quad(granite, left + .1f, right - .1f, 13.58f, 13.67f, -.122f);
        }
        wall.Paint(Ivory);
        Quad(wall, 0, length, 8.68f, 9.13f, .21f);
        Quad(wall, 0, length, 20.92f, ReferenceEaves, .31f);

        Vector3 Point(float x, float y, float d) => start + along * x + Vector3.Up * (y < 0 ? y : y * eaves / ReferenceEaves) + outwards * d;
        void Quad(MeshTriangles mesh, float x0, float x1, float y0, float y1, float d) =>
            Panel(mesh, Point(x0, y0, d), Point(x0, y1, d), Point(x1, y1, d), Point(x1, y0, d), outwards);
    }

    private static void Panel(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        Face(mesh, a, b, c, normal);
        Face(mesh, a, c, d, normal);
    }
}
