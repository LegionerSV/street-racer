using Godot;

internal static class LandmarkMesh
{
    internal static void Tube(MeshTriangles mesh, (Vector3 Center, float Radius)[] levels)
    {
        var tangent = (levels[^1].Center - levels[0].Center).Normalized();
        var axis = Mathf.Abs(tangent.Dot(Vector3.Back)) < .95f ? Vector3.Back : Vector3.Right;
        var side = tangent.Cross(axis).Normalized();
        var other = side.Cross(tangent);
        var rings = new Vector3[levels.Length][];
        for (var i = 0; i < levels.Length; i++)
        {
            var (center, radius) = levels[i];
            rings[i] = new Vector3[12];
            for (var j = 0; j < rings[i].Length; j++)
            {
                var angle = j * Mathf.Tau / rings[i].Length;
                rings[i][j] = center + (side * Mathf.Cos(angle) + other * Mathf.Sin(angle)) * radius;
            }
        }
        Stack(mesh, rings, levels[^1].Center, tangent);
    }

    internal static void Stack(MeshTriangles mesh, Vector3[][] rings, Vector3 top, Vector3 normal = default, bool cap = true)
    {
        var toward = normal == default ? Vector3.Up : normal;
        for (var i = 0; i < rings[0].Length; i++)
        {
            var j = (i + 1) % rings[0].Length;
            for (var level = 1; level < rings.Length; level++)
                mesh.Quad(rings[level - 1][i], rings[level - 1][j], rings[level][j], rings[level][i]);
            if (cap) Face(mesh, top, rings[^1][i], rings[^1][j], toward);
        }
    }

    internal static void Face(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 toward)
    {
        if ((c - a).Cross(b - a).Dot(toward) >= 0) mesh.Add(a, b, c);
        else mesh.Add(a, c, b);
    }

    internal static void Lettering(MeshTriangles mesh, Vector3 center, Vector3 outward, float width, float height, float row)
    {
        var across = Vector3.Up.Cross(outward);
        var u = across * (width * .5f);
        var v = Vector3.Up * (height * .5f);
        mesh.Polygon([center - u - v, center - u + v, center + u + v, center + u - v], false,
            point => new Vector2((point - center).Dot(across) / width + .5f, row - (point.Y - center.Y) / (height * 2)));
    }

    internal static int Winding(Vector3[] ring, Vector3 origin)
    {
        var area = 0f;
        for (var i = 0; i < ring.Length; i++)
        {
            var p = ring[i] - origin;
            var q = ring[(i + 1) % ring.Length] - origin;
            area += p.X * q.Z - q.X * p.Z;
        }
        return area < 0 ? -1 : 1;
    }

    internal static void Oval(MeshTriangles mesh, Vector3 normal, Vector3 across, int sides,
        (Vector3 Center, float Width, float Depth)[] levels)
    {
        var depthAxis = across.Cross(normal);
        var rings = new Vector3[levels.Length][];
        for (var level = 0; level < levels.Length; level++)
        {
            var (point, width, depth) = levels[level];
            rings[level] = new Vector3[sides];
            for (var side = 0; side < sides; side++)
            {
                var angle = side * Mathf.Tau / sides;
                rings[level][side] = point + across * (width * Mathf.Cos(angle)) + depthAxis * (depth * Mathf.Sin(angle));
            }
        }
        Stack(mesh, rings, levels[^1].Center, normal);
    }

    internal static void Lathe(MeshTriangles mesh, Vector3 origin, int sides, (float Height, float Radius)[] levels,
        (float Bottom, float Top, float Depth)? flutes = null)
    {
        var rings = new Vector3[levels.Length][];
        for (var level = 0; level < levels.Length; level++)
        {
            var (height, radius) = levels[level];
            rings[level] = new Vector3[sides];
            for (var side = 0; side < sides; side++)
            {
                var angle = side * Mathf.Tau / sides;
                var inset = flutes is { } span && height >= span.Bottom && height <= span.Top && side % 3 == 1 ? span.Depth : 0;
                rings[level][side] = origin + new Vector3(Mathf.Cos(angle) * (radius - inset), height,
                    Mathf.Sin(angle) * (radius - inset));
            }
        }
        Stack(mesh, rings, origin + Vector3.Up * levels[^1].Height);
    }
}
