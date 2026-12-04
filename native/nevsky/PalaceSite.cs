using Godot;

internal sealed class PalaceSite(CityData city)
{
    internal const long SquareId = 1947508;
    internal const uint ReflectionLayer = 262144;
    private static readonly Vector2 Along = new(.807f, -.589f);
    private static readonly Vector2 Riverward = new(-.589f, -.807f);
    private readonly Vector2 anchor = Flat(city.ToLocal(59.9404, 30.3137));

    internal bool IsQuay(Vector2 point) => InQuay(point, 96, 148);
    internal bool IsQuayWalk(Vector3 point) => InQuay(Flat(point), 87, 136);

    internal bool InTreeGarden(Vector3 point) => anchor.DistanceSquaredTo(Flat(point)) <= 345 * 345;

    internal bool IsRiverBlock(Vector2 point)
    {
        var offset = point - anchor;
        return offset.LengthSquared() <= 470 * 470 && offset.Dot(Riverward) >= -10;
    }

    internal Vector2 RiverSample => anchor + Riverward * 160;

    internal bool CanReflect(Vector3 point)
    {
        var offset = Flat(point) - anchor;
        return offset.LengthSquared() <= 440 * 440 && offset.Dot(Riverward) >= 55;
    }

    internal float Influence(Vector3 point) =>
        1 - Mathf.SmoothStep(190, 450, anchor.DistanceTo(Flat(point)));

    private bool InQuay(Vector2 point, float from, float to)
    {
        var offset = point - anchor;
        return Mathf.Abs(offset.Dot(Along)) <= 220 && offset.Dot(Riverward) >= from && offset.Dot(Riverward) <= to;
    }

    private static Vector2 Flat(Vector3 point) => new(point.X, point.Z);

    internal static void Light(DirectionalLight3D sun, Godot.Environment sky, float influence,
        float daylight, float clouds, float sunset, int quality)
    {
        var weight = influence * Mathf.SmoothStep(.35f, .8f, daylight);
        sun.DirectionalShadowMaxDistance = Mathf.Lerp(130, quality == 0 ? 245 : 175, influence);
        if (weight <= 0) return;
        var direction = new Vector3(-.57f, 1.64f, 0).Lerp(new Vector3(-.25f, 1.9f, 0), sunset);
        sun.Rotation = sun.Rotation.Lerp(direction, weight * (1 - clouds * .45f));
        sun.LightColor = sun.LightColor.Lerp(new Color("#fff1da"), weight * (1 - sunset) * .66f);
        sky.AmbientLightEnergy *= 1 - weight * (1 - clouds * .66f) * .25f;
        sky.FogDensity *= 1 - weight * .32f;
    }
}

