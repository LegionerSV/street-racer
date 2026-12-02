using Godot;

internal sealed class WetSunset(Vector3 center)
{
    internal const string Argument = "--wet-sunset";
    internal const double Latitude = 59.7474114;
    internal const double Longitude = 30.3932237;
    private const float InnerRadius = 340;
    private const float OuterRadius = 560;
    private readonly Vector2 origin = new(center.X, center.Z);

    internal float Strength(Vector3 point) =>
        1 - Mathf.SmoothStep(InnerRadius, OuterRadius, origin.DistanceTo(new Vector2(point.X, point.Z)));
}
