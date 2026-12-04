using Godot;

internal readonly record struct CarHandling(float SpeedSteering, float SteeringSmoothing, float YawAssist,
    float SideAssist, float CombinedGrip)
{
    internal static readonly CarHandling Original = new(1, 1, 1, 1, 0);
    internal static readonly CarHandling Road = new(.55f, .4f, .2f, .15f, .85f);

    internal float SteeringLimit(float speed, float grip, bool handbrake)
    {
        var forwardTurn = speed > 0 && !handbrake;
        var fullAngle = forwardTurn ? .61f : .58f;
        var safeAngle = Mathf.Atan((forwardTurn ? 14.6f : 8.5f) * grip * 2.75f / Mathf.Max(16, speed * speed));
        var limitedAngle = Mathf.Min(fullAngle, handbrake ? Mathf.Max(safeAngle, .22f) : safeAngle);
        return Mathf.Lerp(fullAngle, limitedAngle, SpeedSteering);
    }

    internal float[] Values() => [SpeedSteering, SteeringSmoothing, YawAssist, SideAssist, CombinedGrip];

    internal static CarHandling FromValues(float[] values) =>
        new(values[0], values[1], values[2], values[3], values[4]);

    internal static Vector2 LimitTyre(Vector2 demand, Vector2 limit)
    {
        if (limit.X <= 0 || limit.Y <= 0) return Vector2.Zero;
        return demand / Mathf.Max(1, (demand / limit).Length());
    }
}
