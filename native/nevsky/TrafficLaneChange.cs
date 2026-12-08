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

internal sealed class TrafficLaneChange
{
    private float target;
    private TrafficLaneSample start;
    private float length;
    private float progress;
    private float c1, c2, c3, c4, c5;
    private TrafficLaneChange? taperCorrection;

    internal TrafficLaneChange(float offset) : this(new TrafficLaneSample(offset, 0, 0)) { }

    private TrafficLaneChange(TrafficLaneSample initial)
    {
        start = initial;
        target = initial.Offset;
    }

    internal float Remaining => length - progress;
    internal float Target => target;

    internal static float Distance(float displacement, float speed) =>
        Mathf.Max(14, Mathf.Max(speed * 2.15f, Mathf.Abs(displacement) * 5));

    internal void SetTarget(float next, float speed, float maxDistance = float.PositiveInfinity)
    {
        if (Mathf.IsEqualApprox(next, target) && (length > 0 && Remaining <= maxDistance ||
            length == 0 && start.Slope == 0 && start.Curvature == 0)) return;
        start = Sample();
        target = next;
        progress = 0;
        length = Mathf.Min(maxDistance, Distance(target - start.Offset, speed));
        c1 = start.Slope * length;
        c2 = .5f * start.Curvature * length * length;
        var displacement = target - start.Offset - c1 - c2;
        var slope = -c1 - 2 * c2;
        var curvature = -2 * c2;
        c3 = 10 * displacement - 4 * slope + .5f * curvature;
        c4 = -15 * displacement + 7 * slope - curvature;
        c5 = 6 * displacement - 3 * slope + .5f * curvature;
    }

    internal void Advance(float distance)
    {
        progress = Mathf.Min(length, progress + Mathf.Max(0, distance));
        taperCorrection?.Advance(distance);
    }

    internal TrafficLaneSample Sample(float ahead = 0)
    {
        var at = progress + ahead;
        if (length == 0 || at <= 0)
            return new(start.Offset + at * (start.Slope + .5f * at * start.Curvature),
                start.Slope + at * start.Curvature, start.Curvature);
        if (at >= length) return new(target, 0, 0);
        var t = at / length;
        return new(start.Offset + t * (c1 + t * (c2 + t * (c3 + t * (c4 + t * c5)))),
            (c1 + t * (2 * c2 + t * (3 * c3 + t * (4 * c4 + t * 5 * c5)))) / length,
            (2 * c2 + t * (6 * c3 + t * (12 * c4 + t * 20 * c5))) / (length * length));
    }

    internal TrafficLaneSample OnRoad(RoadInfo road, TravelPath path, float station)
    {
        var nominal = road.LaneVariation == null || road.Offsets.Length == 0 ? Sample() :
            Derivatives(ahead => MapOffset(road, path, station + ahead, Sample(ahead).Offset));
        if (taperCorrection == null) return nominal;
        var correction = taperCorrection.Sample();
        return new TrafficLaneSample(nominal.Offset + correction.Offset, nominal.Slope + correction.Slope,
            nominal.Curvature + correction.Curvature);
    }

    internal TrafficLaneChange CrossTaper(RoadInfo previous, TravelPath previousPath,
        RoadInfo next, TravelPath nextPath, float station, int lane, float speed)
    {
        var actual = OnRoad(previous, previousPath, previousPath.Length);
        if (next.LaneVariation == null || next.Offsets.Length == 0) return new TrafficLaneChange(actual);
        var mapped = new TrafficLaneChange(next.Offsets[lane % next.Offsets.Length]);
        var curve = mapped.OnRoad(next, nextPath, station);
        var correction = new TrafficLaneChange(new TrafficLaneSample(actual.Offset - curve.Offset,
            actual.Slope - curve.Slope, Mathf.Clamp(actual.Curvature - curve.Curvature, -.25f, .25f)));
        correction.SetTarget(0, speed, Mathf.Clamp(nextPath.Length - station, 3, 12));
        mapped.taperCorrection = correction;
        return mapped;
    }

    private static TrafficLaneSample Derivatives(System.Func<float, float> value)
    {
        var before = value(-1);
        var center = value(0);
        var after = value(1);
        return new TrafficLaneSample(center, (after - before) * .5f, before + after - 2 * center);
    }

    private static float MapOffset(RoadInfo road, TravelPath path, float station, float position)
    {
        (float From, float To)? lower = null, upper = null;
        for (int i = 0; i < road.Offsets.Length; i++)
        {
            var nominal = road.Offsets[i];
            var actual = road.LaneOffset(path, station, i);
            var entry = (From: nominal, To: actual);
            if (nominal <= position && (lower == null || nominal > lower.Value.From)) lower = entry;
            if (nominal >= position && (upper == null || nominal < upper.Value.From)) upper = entry;
        }
        if (lower is { } a && upper is { } b && a.From != b.From)
            return Mathf.Lerp(a.To, b.To, Mathf.InverseLerp(a.From, b.From, position));
        var nearest = (lower ?? upper)!.Value;
        return position + nearest.To - nearest.From;
    }
}
