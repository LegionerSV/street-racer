using Godot;

internal readonly record struct TrafficMotion(Vector3 Point, Vector3 Forward, float Speed);

internal static class TrafficFlow
{
    internal static int Budget(float meters, int density, bool mobile)
    {
        int cap = mobile ? density == 2 ? 48 : density == 1 ? 36 : 20 :
            density == 2 ? 220 : density == 1 ? 144 : 72;
        return Mathf.Min(cap, Mathf.FloorToInt(meters / (density == 2 ? 22 : density == 1 ? 35 : 70)));
    }

    internal static bool EnterOutsideView(Vector3 point, Vector3 player, Vector3 heading, float frontier)
    {
        var relative = point - player;
        var forward = relative.Dot(heading);
        var lateral = Mathf.Abs(relative.Dot(heading.Cross(Vector3.Up)));
        return forward <= 0 || lateral > forward * 1.25f + 25 || forward >= frontier;
    }

    internal static float StopAtSignal(float travel, float end, int axis, float time)
    {
        var phase = Mathf.PosMod(time - axis * 24, 48);
        return axis >= 0 && phase >= 18 && travel < end ? Mathf.Max(end - 5, travel) : float.PositiveInfinity;
    }

    internal static float ConflictDistance(TrafficMotion a, TrafficMotion b)
    {
        var delta = b.Point - a.Point;
        if (Mathf.Abs(delta.Y) >= 2.5f) return float.PositiveInfinity;
        delta.Y = 0;
        var velocity = b.Forward * Mathf.Max(0, b.Speed) - a.Forward * Mathf.Max(0, a.Speed);
        velocity.Y = 0;
        var speed = velocity.LengthSquared();
        var time = speed > .001f ? Mathf.Clamp(-delta.Dot(velocity) / speed, 0, 4) : 0;
        return (delta + velocity * time).LengthSquared() < 16 ? a.Speed * time : float.PositiveInfinity;
    }

    internal static bool OccupiesLane(TrafficMotion car, Vector3 forward, Vector3 other, float shift)
    {
        var delta = other - car.Point;
        if (Mathf.Abs(delta.Y) > 3) return false;
        var along = delta.Dot(forward);
        var lateral = Mathf.Abs(delta.Dot(forward.Cross(Vector3.Up)) - shift);
        return along >= -14 && along <= 45 && lateral <= 2.5f;
    }
}
