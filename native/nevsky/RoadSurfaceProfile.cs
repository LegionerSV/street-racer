using System;
using System.Collections.Generic;
using Godot;

internal readonly record struct RoadDepression(float Pit, float Rut, float RutCapacity)
{
    internal float Depth => Mathf.Max(Pit, Rut);

    internal float WaterDepth(float rain)
    {
        var empty = 1 - StreetWater.RainFill(rain);
        return Mathf.Max(0, Mathf.Max(Pit - RoadSurfaceProfile.PitCapacity * empty, Rut - RutCapacity * empty));
    }
}

internal static class RoadSurfaceProfile
{
    // Keep the basins and wheel tracks in sync with WetAsphalt.gdshader.
    internal const float PitCapacity = .052f;

    internal static RoadDepression Relief(Vector3 point, Vector2 uv)
    {
        if (uv.X < -.5f)
        {
            var edge = Mathf.SmoothStep(.04f, .20f, Mathf.Min(uv.Y, 1 - uv.Y));
            return new RoadDepression(Pit(point) * edge * PitCapacity, 0, 0);
        }
        if (uv.X < 1) return default;

        var wheel = Mathf.Abs(Mathf.Abs(uv.X - Mathf.Floor(uv.X) - .5f) - .235f);
        var groove = 1 - Mathf.SmoothStep(.013f, .086f, wheel);
        if (groove <= 0) return default;
        var capacity = Mathf.Lerp(.008f, .018f, RutWear(point));
        return new RoadDepression(0, groove * capacity, capacity);
    }

    private static float Pit(Vector3 point)
    {
        var grid = new Vector2(point.X, point.Z) / 7.5f;
        var cell = (Vector2I)grid.Floor();
        if (StreetWater.PuddleHash(cell.X, cell.Y, 161) < .79f) return 0;
        float At(int salt) => StreetWater.PuddleHash(cell.X, cell.Y, salt);
        var center = new Vector2(Mathf.Lerp(.20f, .80f, At(5)), Mathf.Lerp(.20f, .80f, At(18)));
        var radius = new Vector2(Mathf.Lerp(.035f, .071f, At(29)), Mathf.Lerp(.028f, .049f, At(40)));
        return 1 - Mathf.SmoothStep(.43f, 1.02f, ((grid - new Vector2(cell.X, cell.Y) - center) / radius).Length());
    }

    private static float RutWear(Vector3 point)
    {
        var grid = new Vector2(point.X, point.Z) / 14;
        var cell = (Vector2I)grid.Floor();
        var x = Mathf.SmoothStep(0, 1, grid.X - cell.X);
        var z = Mathf.SmoothStep(0, 1, grid.Y - cell.Y);
        return Mathf.Lerp(Mathf.Lerp(StreetWater.PuddleHash(cell.X, cell.Y, 211), StreetWater.PuddleHash(cell.X + 1, cell.Y, 211), x),
            Mathf.Lerp(StreetWater.PuddleHash(cell.X, cell.Y + 1, 211), StreetWater.PuddleHash(cell.X + 1, cell.Y + 1, 211), x), z);
    }
}

internal readonly record struct RoadSurfaceUv(Vector2 Uv, Vector2 AlongX, Vector2 AlongZ);

internal sealed class RoadSurfaceMesh(SurfaceData surface)
{
    private const float CellSize = 12;
    private Dictionary<Vector2I, List<int>>? cells;

    internal bool TryUv(Vector3 localPoint, out RoadSurfaceUv coordinates)
    {
        coordinates = default;
        cells ??= Index();
        if (!cells.TryGetValue(Cell(localPoint), out var faces) || surface.UV == null) return false;
        var closest = .16f;
        var found = false;
        foreach (var face in faces)
        {
            var ia = IndexAt(face);
            var ib = IndexAt(face + 1);
            var ic = IndexAt(face + 2);
            var a = surface.Vertices[ia];
            var ab = surface.Vertices[ib] - a;
            var ac = surface.Vertices[ic] - a;
            var offset = localPoint - a;
            var determinant = ab.X * ac.Z - ab.Z * ac.X;
            if (Mathf.Abs(determinant) < .00001f) continue;

            var b = (offset.X * ac.Z - offset.Z * ac.X) / determinant;
            var c = (ab.X * offset.Z - ab.Z * offset.X) / determinant;
            if (b < -.0001f || c < -.0001f || b + c > 1.0001f) continue;
            var distance = Mathf.Abs(offset.Y - ab.Y * b - ac.Y * c);
            if (distance >= closest) continue;

            var uvA = surface.UV[ia];
            var uvB = surface.UV[ib] - uvA;
            var uvC = surface.UV[ic] - uvA;
            coordinates = new RoadSurfaceUv(uvA + uvB * b + uvC * c,
                (uvB * ac.Z - uvC * ab.Z) / determinant, (uvC * ab.X - uvB * ac.X) / determinant);
            closest = distance;
            found = true;
        }
        return found;
    }

    private Dictionary<Vector2I, List<int>> Index()
    {
        var index = new Dictionary<Vector2I, List<int>>();
        var count = surface.Indices?.Length ?? surface.Vertices.Length;
        for (var face = 0; face + 2 < count; face += 3)
        {
            var a = Cell(surface.Vertices[IndexAt(face)]);
            var b = Cell(surface.Vertices[IndexAt(face + 1)]);
            var c = Cell(surface.Vertices[IndexAt(face + 2)]);
            for (var x = Math.Min(a.X, Math.Min(b.X, c.X)); x <= Math.Max(a.X, Math.Max(b.X, c.X)); x++)
            for (var z = Math.Min(a.Y, Math.Min(b.Y, c.Y)); z <= Math.Max(a.Y, Math.Max(b.Y, c.Y)); z++)
            {
                var cell = new Vector2I(x, z);
                if (!index.TryGetValue(cell, out var faces)) index[cell] = faces = [];
                faces.Add(face);
            }
        }
        return index;
    }

    private int IndexAt(int i) => surface.Indices?[i] ?? i;

    private static Vector2I Cell(Vector3 point) => new(Mathf.FloorToInt(point.X / CellSize), Mathf.FloorToInt(point.Z / CellSize));
}

internal sealed partial class RoadSurfaceCollider : StaticBody3D
{
    internal RoadSurfaceMesh? Mesh { get; init; }

    internal RoadDepression Sample(Vector3 point, ref Vector3 normal)
    {
        if (Mesh == null || !Mesh.TryUv(ToLocal(point), out var uv)) return default;
        var relief = RoadSurfaceProfile.Relief(point, uv.Uv);
        if (relief.Depth <= 0) return relief;

        const float step = .035f;
        var inverse = GlobalBasis.Inverse();
        var localX = inverse * Vector3.Right;
        var localZ = inverse * Vector3.Back;
        var dx = (uv.AlongX * localX.X + uv.AlongZ * localX.Z) * step;
        var dz = (uv.AlongX * localZ.X + uv.AlongZ * localZ.Z) * step;
        var x = (RoadSurfaceProfile.Relief(point + Vector3.Right * step, uv.Uv + dx).Depth -
            RoadSurfaceProfile.Relief(point - Vector3.Right * step, uv.Uv - dx).Depth) / (2 * step);
        var z = (RoadSurfaceProfile.Relief(point + Vector3.Back * step, uv.Uv + dz).Depth -
            RoadSurfaceProfile.Relief(point - Vector3.Back * step, uv.Uv - dz).Depth) / (2 * step);
        normal = (normal + new Vector3(x, 0, z)).Normalized();
        return relief;
    }
}
