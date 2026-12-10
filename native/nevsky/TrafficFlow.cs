using Godot;

internal readonly record struct TrafficMotion(Vector3 Point, Vector3 Forward, float Speed);
internal readonly record struct TrafficFootprint(Vector3 Point, Vector3 Forward, float Length, float Width);

internal static class TrafficFlow
{
    internal static int Budget(float meters, int density, bool mobile)
    {
        int cap = mobile ? density == 2 ? 48 : density == 1 ? 36 : 20 :
            density == 2 ? 220 : density == 1 ? 144 : 72;
        return Mathf.Min(cap, Mathf.FloorToInt(meters / (density == 2 ? 22 : density == 1 ? 35 : 70)));
    }

    internal static float LaneMeters(float meters, int lanes, bool shared) =>
        meters * (shared ? .5f : lanes);

    internal static float MeetingDistance(float playerSpeed, float otherSpeed) =>
        Mathf.Round(4 * (Mathf.Max(0, playerSpeed) + Mathf.Max(0, otherSpeed)));

    internal static float SpawnGap(int density, int lanes) =>
        (density == 2 ? 18 : density == 1 ? 25 : 39) + (lanes <= 1 ? 12 : 7f / lanes);

    internal static bool InFlowWindow(float station, int lane, int density) =>
        density != 2 || Mathf.PosMod(station + lane * 26, 96) < 70;

    internal static bool Overlaps(TrafficFootprint candidate, TrafficFootprint other)
    {
        var relative = other.Point - candidate.Point;
        if (Mathf.Abs(relative.Y) > 2.3f) return false;
        relative.Y = 0;
        var a = new Vector2(candidate.Length * .5f + .375f, candidate.Width * .5f + .19f);
        var b = new Vector2(other.Length * .5f + .375f, other.Width * .5f + .19f);
        var radius = a.Length() + b.Length();
        if (relative.LengthSquared() >= radius * radius) return false;
        if (candidate.Forward == Vector3.Zero || other.Forward == Vector3.Zero) return true;

        var sideA = candidate.Forward.Cross(Vector3.Up);
        var sideB = other.Forward.Cross(Vector3.Up);
        var parallel = Mathf.Abs(candidate.Forward.Dot(other.Forward));
        var perpendicular = Mathf.Abs(sideA.Dot(other.Forward));
        return Mathf.Abs(relative.Dot(candidate.Forward)) < a.X + b.X * parallel + b.Y * perpendicular &&
            Mathf.Abs(relative.Dot(sideA)) < a.Y + b.X * perpendicular + b.Y * parallel &&
            Mathf.Abs(relative.Dot(other.Forward)) < b.X + a.X * parallel + a.Y * perpendicular &&
            Mathf.Abs(relative.Dot(sideB)) < b.Y + a.X * perpendicular + a.Y * parallel;
    }

    internal static bool MovementsConflict(TrafficFootprint[] movement, TrafficFootprint other)
    {
        foreach (var footprint in movement)
            if (Overlaps(footprint, other)) return true;
        return false;
    }

    internal static bool PreviewBody(Vector3 relative, Vector3 camera, Vector3 heading, float speed, bool turn, bool mobile)
    {
        var distance = relative.Length();
        if (distance < (turn ? 165 : 92)) return true;
        var ahead = Mathf.Max(relative.Dot(camera), relative.Dot(heading));
        var reach = Mathf.Min(mobile ? 315 : 465, 165 + speed * 3);
        return ahead > distance * .38f && distance < reach;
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
        if (a.Forward.Dot(b.Forward) < -.86f && Mathf.Abs(delta.Dot(a.Forward.Cross(Vector3.Up))) >= 2.6f)
            return float.PositiveInfinity;
        var velocity = b.Forward * Mathf.Max(0, b.Speed) - a.Forward * Mathf.Max(0, a.Speed);
        velocity.Y = 0;
        var speed = velocity.LengthSquared();
        var time = speed > .001f ? Mathf.Clamp(-delta.Dot(velocity) / speed, 0, 4) : 0;
        return (delta + velocity * time).LengthSquared() < 16 ? a.Speed * time : float.PositiveInfinity;
    }

    internal static bool OccupiesLane(TrafficMotion car, Vector3 forward, Vector3 other, float shift,
        float speed = 0, float alignment = 1)
    {
        var delta = other - car.Point;
        if (Mathf.Abs(delta.Y) > 3) return false;
        var along = delta.Dot(forward);
        var lateral = Mathf.Abs(delta.Dot(forward.Cross(Vector3.Up)) - shift);
        var relativeSpeed = speed * alignment - car.Speed;
        return along >= -14 - Mathf.Max(0, relativeSpeed) * 1.6f &&
            along <= 24 + Mathf.Max(0, -relativeSpeed) * 1.8f && lateral <= 2.3f;
    }
}
