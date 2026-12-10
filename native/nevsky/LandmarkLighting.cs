using System;
using System.Linq;
using Godot;

internal sealed class LandmarkLighting(CityStream stream, CityData city)
{
    private readonly record struct Accent(double Latitude, double Longitude, Vector3 Offset, float Height, float Angle);
    private static readonly Accent[] Sites =
    [
        new(59.936622, 30.32360, new(-1.1f, 17.9f, 4.8f), 25, 21),
        new(59.936578, 30.32397, new(-1.1f, 17.9f, 4.8f), 25, 21),
        new(59.936600, 30.323786, new(-1.5f, .4f, 9), 6.5f, 29),
        new(59.934145, 30.32475, new(-2, .45f, -16), 13, 30),
        new(59.9390433, 30.3158163, new(4, .45f, 15), 23, 16),
        new(BronzeHorsemanArt.Latitude, BronzeHorsemanArt.Longitude, new(8, .45f, 3), 5, 23),
        new(NicholasMonumentArt.Latitude, NicholasMonumentArt.Longitude, new(7, .45f, 2), 8, 22),
        new(CatherineMonumentArt.Latitude, CatherineMonumentArt.Longitude, new(6, .45f, 3), 8, 22),
        new(59.9309467, 30.3618665, new(2, .45f, 10), 18, 15)
    ];
    private SpotLight3D[] lights = [];
    private float nextSelection;

    internal void Update(Vector3 player, float seconds, float dusk, bool mobile)
    {
        if (dusk <= 0)
        {
            foreach (var light in lights) light.Hide();
            nextSelection = 0;
            return;
        }
        if (seconds < nextSelection) return;
        nextSelection = seconds + .24f;
        var budget = mobile ? 2 : 4;
        var selected = Sites.Select(site => (Site: site, Anchor: city.ToLocal(site.Latitude, site.Longitude)))
            .Where(item => item.Anchor.DistanceSquaredTo(player with { Y = 0 }) < 175 * 175 && stream.IsReady(item.Anchor))
            .OrderBy(item => item.Anchor.DistanceSquaredTo(player)).Take(budget).ToArray();
        if (lights.Length == 0 && selected.Length == 0) return;
        if (lights.Length == 0)
        {
            lights = new SpotLight3D[4];
            for (var i = 0; i < lights.Length; i++)
            {
                var light = new SpotLight3D
                {
                    Name = "LandmarkAccent" + i, LightColor = new Color("#ffd299"), LightSpecular = .22f,
                    SpotAngleAttenuation = 1.65f, SpotAttenuation = .85f, ShadowEnabled = false,
                    DistanceFadeEnabled = true, DistanceFadeBegin = 120, DistanceFadeLength = 55
                };
                stream.AddChild(light);
                lights[i] = light;
            }
        }
        for (var i = 0; i < lights.Length; i++)
        {
            var light = lights[i];
            light.Visible = i < selected.Length;
            if (!light.Visible) continue;
            var (site, anchor) = selected[i];
            var cache = city.TileCache!;
            var ground = (cache.Terrain?.At(anchor.X, anchor.Z) ?? cache.Datum) - cache.Datum;
            anchor.Y = ground;
            var origin = anchor + site.Offset;
            var ray = anchor + Vector3.Up * site.Height - origin;
            light.Position = origin;
            light.Basis = Basis.LookingAt(ray, Vector3.Up);
            light.SpotRange = ray.Length() + 16;
            light.SpotAngle = site.Angle;
            light.LightEnergy = dusk * (site.Offset.Y > 2 ? 3.2f : site.Height > 12 ? 6.7f : 4.4f);
        }
    }
}
