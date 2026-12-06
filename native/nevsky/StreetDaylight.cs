using System;
using Godot;

internal static class StreetDaylight
{
    internal const float WetSunsetHour = 20.72f;
    private const int SummerDay = 166; // 15 июня
    private const int MoscowUtcOffset = 3;

    // Углы по NOAA GML: https://gml.noaa.gov/grad/solcalc/solareqns.PDF
    internal static Vector3 SunDirection(double latitude, double longitude, float hour)
    {
        var gamma = Math.Tau / 365 * (SummerDay - 1 + (hour - 12) / 24);
        var equation = 229.18 * (.000075 + .001868 * Math.Cos(gamma) - .032077 * Math.Sin(gamma) -
            .014615 * Math.Cos(2 * gamma) - .040849 * Math.Sin(2 * gamma));
        var declination = .006918 - .399912 * Math.Cos(gamma) + .070257 * Math.Sin(gamma) -
            .006758 * Math.Cos(2 * gamma) + .000907 * Math.Sin(2 * gamma) -
            .002697 * Math.Cos(3 * gamma) + .00148 * Math.Sin(3 * gamma);
        var solarMinutes = hour * 60 + equation + longitude * 4 - MoscowUtcOffset * 60;
        var angle = Mathf.DegToRad(solarMinutes / 4 - 180);
        var lat = Mathf.DegToRad(latitude);
        var east = -Math.Cos(declination) * Math.Sin(angle);
        var north = Math.Cos(lat) * Math.Sin(declination) - Math.Sin(lat) * Math.Cos(declination) * Math.Cos(angle);
        var up = Math.Sin(lat) * Math.Sin(declination) + Math.Cos(lat) * Math.Cos(declination) * Math.Cos(angle);
        return new Vector3((float)east, (float)up, (float)-north).Normalized();
    }

    internal static float CloudCover(float clouds) => Mathf.SmoothStep(.16f, .88f, clouds);

    internal static ShaderMaterial CreateSky(Godot.Environment environment, bool forwardPlus)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://StreetSky.gdshader") };
        material.SetShaderParameter("overcast_sky", GD.Load<Texture2D>("res://assets/surfaces/overcast-sky.hdr"));
        environment.Sky = new Sky
        {
            SkyMaterial = material, ProcessMode = Sky.ProcessModeEnum.Incremental,
            RadianceSize = forwardPlus ? Sky.RadianceSizeEnum.Size256 : Sky.RadianceSizeEnum.Size128
        };
        return material;
    }
}
