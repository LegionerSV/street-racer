using System;
using System.Collections.Generic;
using Godot;

internal sealed class StreamWaterSurface
{
    private const float CellSize = 32;
    private readonly Vector3[] vertices;
    private readonly Dictionary<Vector2I, List<int>> cells = [];

    internal StreamWaterSurface(Vector3[] vertices)
    {
        this.vertices = vertices;
        for (var i = 0; i + 2 < vertices.Length; i += 3)
        {
            var a = Cell(vertices[i]);
            var b = Cell(vertices[i + 1]);
            var c = Cell(vertices[i + 2]);
            for (var x = Math.Min(a.X, Math.Min(b.X, c.X)); x <= Math.Max(a.X, Math.Max(b.X, c.X)); x++)
            for (var z = Math.Min(a.Y, Math.Min(b.Y, c.Y)); z <= Math.Max(a.Y, Math.Max(b.Y, c.Y)); z++)
            {
                var cell = new Vector2I(x, z);
                if (!cells.TryGetValue(cell, out var triangles)) cells[cell] = triangles = [];
                triangles.Add(i);
            }
        }
    }

    internal float? At(Vector3 point)
    {
        if (!point.IsFinite() || !cells.TryGetValue(Cell(point), out var triangles)) return null;
        var planar = Flat(point);
        float? highest = null;
        foreach (var i in triangles)
        {
            var a = vertices[i];
            var b = vertices[i + 1];
            var c = vertices[i + 2];
            var ab = Flat(b - a);
            var ac = Flat(c - a);
            var d = planar - Flat(a);
            var area = ab.Cross(ac);
            if (Math.Abs(area) < .000001f) continue;
            var u = d.Cross(ac) / area;
            var v = ab.Cross(d) / area;
            if (u < -.00001f || v < -.00001f || u + v > 1.00001f) continue;
            var height = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
            highest = highest.HasValue ? Math.Max(highest.Value, height) : height;
        }
        return highest;
    }

    private static Vector2 Flat(Vector3 point) => new(point.X, point.Z);
    private static Vector2I Cell(Vector3 point) => new(Mathf.FloorToInt(point.X / CellSize), Mathf.FloorToInt(point.Z / CellSize));
}

internal static class StreetWater
{
    internal const float RainThreshold = .15f;
    internal const float RecoveryDelay = .70f;

    internal static float InWater(float? surface, float wheel, bool sheltered) =>
        !sheltered && surface is { } level ? Math.Max(0, level - wheel) : 0;

    internal static float Grip(float depth) => Mathf.Lerp(1, .32f, Mathf.Clamp(depth / .85f, 0, 1));

    internal static Vector3 Drag(Vector3 velocity, float depth)
    {
        var horizontal = velocity with { Y = 0 };
        var strength = Mathf.Clamp(depth / .95f, 0, 1);
        return -horizontal * (strength * Math.Min(5.5f, 1.25f + horizontal.Length() * .24f));
    }

    internal static float DeepFor(float elapsed, float depth, float dt) => depth >= .82f ? elapsed + dt : 0;

    internal static float RainFill(float rain) => Mathf.SmoothStep(RainThreshold, .55f, rain);

    internal static float PuddleDepth(Vector3 point, float rain, RoadDepression depression = default) =>
        rain > RainThreshold ? Mathf.Max(.055f * RainFill(rain) * Puddle(point), depression.WaterDepth(rain)) : 0;

    // Keep the cell layout in sync with WetAsphalt.gdshader.
    internal static float Puddle(Vector3 point)
    {
        var x = point.X / 4.5f;
        var z = point.Z / 4.5f;
        var cellX = Mathf.FloorToInt(x);
        var cellZ = Mathf.FloorToInt(z);
        if (PuddleHash(cellX, cellZ, 0) < .43f) return 0;
        var u = (x - cellX - Mathf.Lerp(.32f, .68f, PuddleHash(cellX, cellZ, 5))) / Mathf.Lerp(.12f, .27f, PuddleHash(cellX, cellZ, 11));
        var v = (z - cellZ - Mathf.Lerp(.25f, .75f, PuddleHash(cellX, cellZ, 7))) / Mathf.Lerp(.085f, .20f, PuddleHash(cellX, cellZ, 13));
        var angle = PuddleHash(cellX, cellZ, 17) * Mathf.Tau;
        var shape = new Vector2(u + .17f * Mathf.Sin(v * 4.1f + angle), v + .21f * Mathf.Sin(u * 3.8f - angle));
        return 1 - Mathf.SmoothStep(.67f, 1, shape.Length());
    }

    internal static float PuddleHash(int x, int z, int salt)
    {
        var n = ((x * 53 + z * 97 + salt * 37) % 257 + 257) % 257;
        return ((n * n + 47 * n + 113) % 257) / 257f;
    }
}

internal readonly record struct WheelSpray(Vector3 Position, float Depth, bool Puddle);
