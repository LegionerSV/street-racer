using System;
using System.Collections.Generic;
using Godot;

internal sealed class StationPath
{
    private readonly Vector3[] points;
    private readonly float[] stations;
    internal float Length => stations[^1];

    internal StationPath(IEnumerable<Vector3> input, float radius)
    {
        var anchors = new List<(Vector3 Point, float At)>();
        var previous = Vector3.Zero;
        var first = true;
        var station = 0f;
        foreach (var point in input)
        {
            if (!first) station += point.DistanceTo(previous);
            previous = point;
            first = false;
            if (anchors.Count > 0 && Horizontal(anchors[^1].Point, point) < .05f) continue;
            while (anchors.Count > 1)
            {
                var a = anchors[^2].Point;
                var b = anchors[^1].Point;
                var gap = Horizontal(a, b);
                var tangent = b - a;
                var next = point - b;
                var turn = new Vector2(tangent.X, tangent.Z).AngleTo(new Vector2(next.X, next.Z));
                var line = a.Lerp(point, gap / Mathf.Max(.001f, Horizontal(a, point)));
                if (Mathf.Abs(turn) > .025f || Mathf.Abs(b.Y - line.Y) > .1f) break;
                anchors.RemoveAt(anchors.Count - 1);
            }
            anchors.Add((point, station));
        }
        if (anchors.Count == 0) anchors.Add((Vector3.Zero, 0));
        var samples = new List<(Vector3 Point, float At)> { anchors[0] };
        for (int i = 1; i < anchors.Count - 1; i++)
        {
            var a = anchors[i - 1];
            var b = anchors[i];
            var c = anchors[i + 1];
            var incoming = Horizontal(a.Point, b.Point);
            var outgoing = Horizontal(b.Point, c.Point);
            var trim = Mathf.Min(radius, Mathf.Min(incoming, outgoing) * .45f);
            var start = b.Point.Lerp(a.Point, trim / incoming);
            var end = b.Point.Lerp(c.Point, trim / outgoing);
            var from = b.At - (b.At - a.At) * trim / incoming;
            var to = b.At + (c.At - b.At) * trim / outgoing;
            samples.Add((start, from));
            for (int j = 1; j <= 24; j++)
            {
                var t = j / 24f;
                samples.Add((start.Lerp(b.Point, t).Lerp(b.Point.Lerp(end, t), t), Mathf.Lerp(from, to, t)));
            }
        }
        if (anchors.Count > 1) samples.Add(anchors[^1]);
        points = samples.ConvertAll(p => p.Point).ToArray();
        stations = samples.ConvertAll(p => p.At).ToArray();
    }

    private static float Horizontal(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    private Vector3 At(float distance)
    {
        if (points.Length == 1) return points[0];
        distance = Mathf.Clamp(distance, 0, Length);
        var i = Array.BinarySearch(stations, distance);
        if (i >= 0) return points[i];
        i = Mathf.Clamp(~i, 1, points.Length - 1);
        return points[i - 1].Lerp(points[i],
            (distance - stations[i - 1]) / Mathf.Max(.001f, stations[i] - stations[i - 1]));
    }

    internal (Vector3 Point, Vector3 Forward) Sample(float distance)
    {
        var tangent = At(distance + .35f) - At(distance - .35f);
        tangent.Y = 0;
        return (At(distance), tangent.LengthSquared() > .00001f ? tangent.Normalized() : Vector3.Forward);
    }
}
