using Godot;

internal sealed class RaceRun(RaceInfo route)
{
    internal RaceInfo Route { get; } = route;
    internal float Countdown { get; private set; } = 3;
    internal double Seconds { get; private set; }
    internal int Next { get; private set; } = 1;
    internal int Lap { get; private set; } = 1;
    internal bool Finished { get; private set; }
    internal void Step(Vector3 from, Vector3 to, float dt)
    {
        if (Finished) return;
        if (Countdown > 0) { Countdown = Mathf.Max(0, Countdown - dt); return; }
        Seconds += dt;
        var gate = CityData.Point(Route.Points[Next]);
        var change = to - from;
        var horizontal = new Vector2(change.X, change.Z);
        if (Mathf.Abs(gate.Y - to.Y) >= 5 || horizontal.LengthSquared() < .0025f) return;
        var gateFrom = new Vector2(gate.X - from.X, gate.Z - from.Z);
        var t = Mathf.Clamp(gateFrom.Dot(horizontal) / horizontal.LengthSquared(), 0, 1);
        var previous = CityData.Point(Route.Points[Next - 1]);
        var approach = new Vector2(gate.X - previous.X, gate.Z - previous.Z);
        if (approach.Dot(horizontal) <= 0 ||
            (gateFrom - horizontal * t).Length() >= (t is > 0 and < 1 ? 16 : 22) ||
            gateFrom.Dot(horizontal) > horizontal.LengthSquared() + 22 * horizontal.Length()) return;
        Next++;
        if (Next < Route.Points.Length) return;
        if (Lap >= Route.Laps) Finished = true;
        else { Lap++; Next = 1; }
    }
}

internal sealed class TravelPath
{
    private readonly Vector3[] points;
    private readonly float[] lengths;
    internal float Length => lengths[^1];
    internal TravelPath(float[][] data)
    {
        points = System.Array.ConvertAll(data, CityData.Point);
        lengths = new float[points.Length];
        for (int i = 1; i < points.Length; i++)
            lengths[i] = lengths[i - 1] + points[i].DistanceTo(points[i - 1]);
    }

    internal float DistanceAt(int index) => lengths[Mathf.Clamp(index, 0, lengths.Length - 1)];

    internal (Vector3 Point, Vector3 Forward) Sample(float distance)
    {
        var (index, fraction) = Section(distance);
        var a = points[index - 1];
        var b = points[index];
        var diff = b - a;
        var direction = new Vector3(diff.X, 0, diff.Z).Normalized();
        return (a.Lerp(b, fraction), direction);
    }

    internal float Interpolate(float[] samples, float distance)
    {
        var (index, fraction) = Section(distance);
        return Mathf.Lerp(samples[index - 1], samples[index], fraction);
    }

    private (int Index, float Fraction) Section(float distance)
    {
        distance = Mathf.Clamp(distance, 0, Length);
        var index = System.Array.BinarySearch(lengths, distance);
        if (index < 0) index = ~index;
        index = Mathf.Clamp(index, 1, points.Length - 1);
        return (index, Mathf.Clamp((distance - lengths[index - 1]) / Mathf.Max(.001f, lengths[index] - lengths[index - 1]), 0, 1));
    }
}
