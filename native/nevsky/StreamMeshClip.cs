using System;
using System.Collections.Generic;
using Godot;

internal static class StreamMeshClip
{
    internal static List<Vector3> Keep(List<Vector3> polygon, Func<Vector3, float> distance, List<List<Vector3>> outside)
    {
        if (polygon.Count < 3) return polygon;
        var negative = new List<Vector3>();
        var positive = new List<Vector3>();
        var previous = polygon[^1];
        var last = distance(previous);
        foreach (var point in polygon)
        {
            var next = distance(point);
            if ((last >= 0) != (next >= 0))
            {
                var intersection = previous.Lerp(point, last / (last - next));
                negative.Add(intersection);
                positive.Add(intersection);
            }
            (next >= 0 ? positive : negative).Add(point);
            (previous, last) = (point, next);
        }
        if (negative.Count >= 3) outside.Add(negative);
        return positive;
    }

    internal static List<Vector3> Convex(List<Vector3> polygon, IReadOnlyList<Vector3> ring, List<List<Vector3>> outside, float margin = 0)
    {
        for (var i = 0; i < ring.Count && polygon.Count >= 3; i++)
        {
            var start = new Vector2(ring[i].X, ring[i].Z);
            var next = ring[(i + 1) % ring.Count];
            var edge = new Vector2(next.X, next.Z) - start;
            var epsilon = margin * edge.Length();
            polygon = Keep(polygon, p => edge.Cross(new Vector2(p.X, p.Z) - start) + epsilon, outside);
        }
        return polygon;
    }
}
