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

    internal TrafficLaneChange(float offset) : this(new TrafficLaneSample(offset, 0, 0)) { }

    private TrafficLaneChange(TrafficLaneSample initial)
    {
        start = initial;
        target = initial.Offset;
    }

    internal void SetTarget(float next, float speed)
    {
        if (Mathf.IsEqualApprox(next, target) && (length > 0 || start.Slope == 0 && start.Curvature == 0)) return;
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
        if (length == 0 || at <= 0)
            return new(start.Offset + at * (start.Slope + .5f * at * start.Curvature),
                start.Slope + at * start.Curvature, start.Curvature);
        if (at >= length) return new(target, 0, 0);
        var t = at / length;
        return new(start.Offset + t * (c1 + t * (c2 + t * (c3 + t * (c4 + t * c5)))),
            (c1 + t * (2 * c2 + t * (3 * c3 + t * (4 * c4 + t * 5 * c5)))) / length,
            (2 * c2 + t * (6 * c3 + t * (12 * c4 + t * 20 * c5))) / (length * length));
    }

    internal TrafficLaneSample OnRoad(RoadInfo road, TravelPath path, float station) =>
        road.LaneVariation == null || road.Offsets.Length == 0 ? Sample() :
            Derivatives(ahead => MapOffset(road, path, station + ahead, Sample(ahead).Offset));

    internal TrafficLaneChange CrossTaper(RoadInfo previous, TravelPath previousPath,
        RoadInfo next, TravelPath nextPath, float station, int lane)
    {
        var actual = OnRoad(previous, previousPath, previousPath.Length);
        if (next.LaneVariation == null || next.Offsets.Length == 0) return new TrafficLaneChange(actual);
        var preferred = next.Offsets[lane % next.Offsets.Length];
        var nominal = Derivatives(ahead => MapOffset(next, nextPath, station + ahead,
            actual.Offset + actual.Slope * ahead + .5f * actual.Curvature * ahead * ahead, inverse: true, preferred));
        return new TrafficLaneChange(nominal);
    }

    private static TrafficLaneSample Derivatives(System.Func<float, float> value)
    {
        var before = value(-1);
        var center = value(0);
        var after = value(1);
        return new TrafficLaneSample(center, (after - before) * .5f, before + after - 2 * center);
    }

    private static float MapOffset(RoadInfo road, TravelPath path, float station, float position,
        bool inverse = false, float preferred = 0)
    {
        (float From, float To)? lower = null, upper = null;
        for (int i = 0; i < road.Offsets.Length; i++)
        {
            var nominal = road.Offsets[i];
            var actual = road.LaneOffset(path, station, i);
            var entry = inverse ? (From: actual, To: nominal) : (From: nominal, To: actual);
            if (entry.From <= position && (lower == null || entry.From > lower.Value.From || Prefer(entry, lower.Value))) lower = entry;
            if (entry.From >= position && (upper == null || entry.From < upper.Value.From || Prefer(entry, upper.Value))) upper = entry;
        }
        if (lower is { } a && upper is { } b && a.From != b.From)
            return Mathf.Lerp(a.To, b.To, Mathf.InverseLerp(a.From, b.From, position));
        var nearest = (lower ?? upper)!.Value;
        return position + nearest.To - nearest.From;

        bool Prefer((float From, float To) entry, (float From, float To) other) => inverse &&
            entry.From == other.From && Mathf.Abs(entry.To - preferred) < Mathf.Abs(other.To - preferred);
    }
}
