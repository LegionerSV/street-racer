using Godot;

internal readonly record struct CityWeather(float Hour, float Rain, float Clouds, float Wetness, float Daylight)
{
    private static readonly float[] StormCycle = [0, .2f, .85f, 1, .35f, 0];
    internal static float AsphaltGrip(float wetness) => 1 - .2f * Mathf.Clamp(wetness, 0, 1);
    internal float Sunset => Mathf.SmoothStep(15, 18, Hour) * (1 - Mathf.SmoothStep(18.3f, 20.5f, Hour)) *
        (1 - Clouds * .65f);
    internal string Caption
    {
        get
        {
            var minutes = (int)(Hour * 60);
            var label = Rain > .15f ? "Дождь" : Clouds > .55f ? "Облачно" : "Ясно";
            return $"{minutes / 60:00}:{minutes % 60:00} · {label}" + (Wetness > .2f ? " · Мокрая дорога" : "");
        }
    }

    internal static CityWeather At(float elapsed, int hourAtStart, int mode)
    {
        var hour = (hourAtStart + elapsed / 50) % 24;
        var block = (int)(elapsed / 180);
        var blend = Mathf.SmoothStep(0, 1, elapsed % 180 / 180);
        var storm = Mathf.Lerp(StormCycle[block % StormCycle.Length], StormCycle[(block + 1) % StormCycle.Length], blend);
        var rain = mode switch { 3 => .70f, 1 or 2 => 0, _ => Mathf.Clamp((storm - .25f) / .75f, 0, 1) };
        var clouds = mode switch { 1 => .16f, 2 => .9f, 3 => 1, _ => .16f + storm * .84f };
        var daylight = Mathf.SmoothStep(0, 1, (Mathf.Sin((hour - 6) / 24 * Mathf.Tau) + .12f) / .45f);
        var wetness = Mathf.Max(rain, Mathf.Max(0, clouds - .5f) * .7f);
        return new CityWeather(hour, rain, clouds, wetness, daylight);
    }
}
