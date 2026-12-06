using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class KunstkameraArt
{
    internal const string AreaKey = "relation/3296328/0";
    private const float Eaves = 19.8f;
    private static readonly Color Teal = new("#6f9e99");
    private static readonly Color Ivory = new("#e2e0cd");
    private static readonly LandmarkFacade.Storey[] WingStoreys =
        [new(.45f, 6.35f, 1.4f, 4.65f), new(6.35f, 12.77f, 7.41f, 11.1f), new(12.77f, Eaves, 13.87f, 17.65f)];

    internal static bool IsReplacedPart(MapArea _, MapArea area) => area.Id == 3296329;

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var along = new Vector3(.651f, 0, -.759f).Normalized();
        var front = along.Cross(Vector3.Up);
        var facade = new LandmarkFacade(surfaces, Teal, Ivory);
        foreach (var ring in area.Holes.Prepend(area.Outer))
        {
            var winding = Winding(ring, ground) * (ring == area.Outer ? 1 : -1);
            for (var i = 0; i < ring.Length; i++)
                facade.Wall(ring[i] with { Y = ground.Y }, ring[(i + 1) % ring.Length] with { Y = ground.Y }, winding, 4.7f,
                    WingStoreys);
        }

        var roof = surfaces[MapSurface.RoofCopper];
        roof.Paint(new Color("#526057"));
        var hipped = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(hipped, ground.Y + Eaves + 4.2f, Eaves + 4.2f, 4.2f, -1).Add(area, roof);

        var reach = area.Outer.Select(point => (point - ground).Dot(along)).ToArray();
        var projection = area.Outer.Max(point => (point - ground).Dot(front)) - 8.15f;
        var center = ground + along * ((reach.Min() + reach.Max()) / 2) + front * projection;
        Drum(8, 8.15f, 45, [new(19.2f, 27.1f, 21.1f, 25.62f)]);
        Cover(8, [(27.1f, 8.45f), (27.55f, 8.50f), (29.37f, 6.37f), (29.5f, 6.20f)]);
        Drum(8, 5.86f, 45, [new(29.3f, 35.6f, 30.15f, 34.04f)]);
        Cover(32, [(35.59f, 6.05f), (36.01f, 5.95f), (37.5f, 4.15f), (38.01f, 3.42f)]);
        Drum(8, 3.23f, 45, [new(37.88f, 41.92f, 38.35f, 40.89f)]);
        Cover(32, [(41.9f, 3.38f), (42.65f, 3.34f), (43.69f, 2.85f), (44.72f, 1.86f), (45.42f, .82f), (45.55f, .25f)]);

        var gold = surfaces[MapSurface.RoofGold];
        gold.Paint(new Color("#c4a161"));
        var sphere = center + Vector3.Up * 46.96f;
        Lathe(gold, center, 16, [(45.27f, .29f), (46.02f, .13f), (47.95f, .065f)]);
        Ring(Vector3.Up, along, 1.22f);
        Ring(front, Vector3.Up, 1.22f);
        Ring((along + Vector3.Up * .48f).Normalized(), front, 1.25f);

        void Drum(int sides, float radius, float angle, LandmarkFacade.Storey[] storeys)
        {
            var ring = Enumerable.Range(0, sides)
                .Select(i => center + Radial(Mathf.DegToRad(angle) + i * Mathf.Tau / sides) * radius).ToArray();
            var winding = Winding(ring, center);
            for (var i = 0; i < sides; i++)
                facade.Wall(ring[i], ring[(i + 1) % sides], winding, radius, storeys);
        }

        void Cover(int sides, (float Height, float Radius)[] levels)
        {
            var rings = levels.Select(level => Enumerable.Range(0, sides)
                .Select(i => center + Vector3.Up * level.Height +
                    Radial(Mathf.Pi / 4 + i * Mathf.Tau / sides) * level.Radius).ToArray()).ToArray();
            if (Winding(rings[0], center) < 0)
                foreach (var ring in rings) System.Array.Reverse(ring);
            Stack(roof, rings, center + Vector3.Up * levels[^1].Height);
        }

        Vector3 Radial(float angle) => along * Mathf.Cos(angle) + front * Mathf.Sin(angle);

        void Ring(Vector3 normal, Vector3 first, float radius)
        {
            var second = normal.Cross(first);
            var rings = new Vector3[41][];
            for (var i = 0; i < rings.Length; i++)
            {
                var heading = i == rings.Length - 1 ? 0 : i * Mathf.Tau / (rings.Length - 1);
                var radial = first * Mathf.Cos(heading) + second * Mathf.Sin(heading);
                rings[i] = Enumerable.Range(0, 6).Select(side =>
                {
                    var angle = side * Mathf.Tau / 6;
                    return sphere + radial * (radius + .057f * Mathf.Cos(angle)) - normal * (.057f * Mathf.Sin(angle));
                }).ToArray();
            }
            Stack(gold, rings, sphere, cap: false);
        }
    }
}
