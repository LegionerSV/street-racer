using System;
using System.Collections.Generic;
using Godot;

internal sealed class StreamGroundGrade
{
    private const float Grid = 16;
    private const float LevelMargin = 6;
    private const float Shoulder = 18;
    private readonly record struct Link(Vector3 A, Vector3 B, float HalfWidth);
    private readonly Dictionary<Vector2I, List<Link>> links = new();

    internal void Add(Vector3 a, Vector3 b, float halfWidth)
    {
        var reach = new Vector2(halfWidth + LevelMargin + Shoulder, halfWidth + LevelMargin + Shoulder);
        var pa = Flat(a); var pb = Flat(b);
        var min = Key(pa.Min(pb) - reach);
        var max = Key(pa.Max(pb) + reach);
        var link = new Link(a, b, halfWidth);
        for (int x = min.X; x <= max.X; x++)
        for (int z = min.Y; z <= max.Y; z++)
        {
            var key = new Vector2I(x, z);
            if (!links.TryGetValue(key, out var list)) links[key] = list = [];
            list.Add(link);
        }
    }

    internal float At(float x, float z, float raw)
    {
        var point = new Vector2(x, z);
        if (!links.TryGetValue(Key(point), out var list)) return raw;
        var closest = float.PositiveInfinity;
        var result = raw;
        foreach (var link in list)
        {
            var a = Flat(link.A);
            var delta = Flat(link.B) - a;
            if (delta.LengthSquared() < .001f) continue;
            var t = Mathf.Clamp((point - a).Dot(delta) / delta.LengthSquared(), 0, 1);
            var squared = (point - (a + delta * t)).LengthSquared();
            if (squared >= closest) continue;
            var distance = Mathf.Sqrt(squared);
            var lip = link.HalfWidth + LevelMargin;
            if (distance >= lip + Shoulder) continue;
            closest = squared;
            var grade = Mathf.Lerp(link.A.Y, link.B.Y, t) - .15f;
            result = Mathf.Lerp(grade, raw, Mathf.SmoothStep(lip, lip + Shoulder, distance));
        }
        return result;
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
    private static Vector2I Key(Vector2 p) => new(Mathf.FloorToInt(p.X / Grid), Mathf.FloorToInt(p.Y / Grid));
}
