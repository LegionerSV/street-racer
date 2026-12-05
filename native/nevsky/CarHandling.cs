using Godot;

internal readonly record struct CarHandling(float SpeedSteering, float SteeringSmoothing, float YawAssist,
    float SideAssist, float CombinedGrip)
{
    internal static readonly CarHandling Original = new(1, 1, 1, 1, 0);
    internal static readonly CarHandling Var1 = new(.55f, .4f, .2f, .15f, .85f);
    internal static readonly CarHandling Road = Var1 with { Curve = new SteeringCurve(59, 13.1f, -.4f, 0) };
    internal static readonly CarHandling Parabola = Var1 with { Curve = new SteeringCurve(70, 9.5f, -.7f, 0) };
    internal SteeringCurve? Curve { get; init; }

    internal float SteeringLimit(float speed, float grip, bool handbrake)
    {
        if (Curve is { } curve) grip = Mathf.Lerp(1, grip, curve.SurfaceInfluence);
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

internal readonly record struct SteeringCurve(float StartKmh, float DropDegrees, float Bend, float SurfaceInfluence)
{
    internal const float EndKmh = 220;
    internal static readonly SteeringCurve Legacy = new(70, 0, -.7f, 1);
    internal bool IsValid => StartKmh is >= 40 and <= 160 && DropDegrees is >= 0 and <= 16 &&
        Bend is >= -1 and <= 1 && SurfaceInfluence is >= 0 and <= 1;

    internal float Reduction(float speed)
    {
        var t = Mathf.Clamp((speed * 3.6f - StartKmh) / (EndKmh - StartKmh), 0, 1);
        return Mathf.DegToRad(DropDegrees * (t + Bend * t * (1 - t)));
    }
}
