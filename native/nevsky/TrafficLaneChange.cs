using Godot;

internal readonly record struct TrafficLaneSample(float Offset, float Slope, float Curvature)
{
    internal Vector3 Forward(Vector3 roadForward) => (roadForward + roadForward.Cross(Vector3.Up) * Slope).Normalized();

    internal float Steering(float wheelbase, float roadCurvature)
    {
        float curvature = roadCurvature - Curvature / Mathf.Pow(1 + Slope * Slope, 1.5f);
        return Mathf.Clamp(Mathf.Atan(wheelbase * curvature), -.55f, .55f);
    }
}

internal sealed class TrafficLaneChange(float offset)
{
    private float target = offset;
    private TrafficLaneSample start = new(offset, 0, 0);
    private float length;
    private float progress;
    private float c1, c2, c3, c4, c5;

    internal void SetTarget(float next, float speed)
    {
        if (Mathf.IsEqualApprox(next, target)) return;
        start = Sample();
        target = next;
        progress = 0;
        length = Mathf.Max(14, Mathf.Max(speed * 2.15f, Mathf.Abs(target - start.Offset) * 5));
        c1 = start.Slope * length;
        c2 = .5f * start.Curvature * length * length;
        var displacement = target - start.Offset - c1 - c2;
        var slope = -c1 - 2 * c2;
        var curvature = -2 * c2;
        c3 = 10 * displacement - 4 * slope + .5f * curvature;
        c4 = -15 * displacement + 7 * slope - curvature;
        c5 = 6 * displacement - 3 * slope + .5f * curvature;
    }

    internal void Advance(float distance) => progress = Mathf.Min(length, progress + Mathf.Max(0, distance));

    internal TrafficLaneSample Sample(float ahead = 0)
    {
        var at = progress + ahead;
        if (at >= length) return new(target, 0, 0);
        if (at <= 0) return start;
        var t = at / length;
        return new(start.Offset + t * (c1 + t * (c2 + t * (c3 + t * (c4 + t * c5)))),
            (c1 + t * (2 * c2 + t * (3 * c3 + t * (4 * c4 + t * 5 * c5)))) / length,
            (2 * c2 + t * (6 * c3 + t * (12 * c4 + t * 20 * c5))) / (length * length));
    }
}
