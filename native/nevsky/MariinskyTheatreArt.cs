using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class MariinskyTheatreArt
{
    internal const string AreaKey = "relation/1690283/0";
    private const float Eaves = 17.65f;
    private static readonly Color Green = new("#79a598");
    private static readonly Color Ivory = new("#e2ded1");
    private static readonly Vector3 Along = new Vector3(.418f, 0, .908f).Normalized();
    private static readonly Vector3 Front = Vector3.Up.Cross(Along);
    private static readonly LandmarkFacade.Storey[] Wing =
        [new(.43f, 5.85f, 1.28f, 3.64f, .67f), new(5.85f, 12.06f, 6.79f, 10.02f, .75f), new(12.06f, Eaves, 13.04f, 16.03f)];
    private static readonly LandmarkFacade.Storey[] Vestibule =
        [new(17.24f, 22.58f, 18.06f, 20.86f, .44f)];
    private static readonly LandmarkFacade.Storey[] Hall =
        [new(17.21f, 25.56f, 19.49f, 23.89f), new(25.56f, 29.6f, 26.1f, 27.77f, .65f)];

    internal static bool IsReplacedPart(MapArea _, MapArea area) =>
        area.Id is >= 3170454 and <= 3170459 && area.Tag("building:part") == "yes";

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var facade = new LandmarkFacade(surfaces, Green, Ivory);
        foreach (var ring in area.Holes.Prepend(area.Outer))
        {
            var winding = Winding(ring, ground) * (ring == area.Outer ? 1 : -1);
            for (var i = 0; i < ring.Length; i++)
                facade.Wall(ring[i] with { Y = ground.Y }, ring[(i + 1) % ring.Length] with { Y = ground.Y }, winding, 4.12f, Wing);
        }

        var roof = surfaces[MapSurface.RoofCopper];
        roof.Paint(new Color("#5b6d68"));
        var lowRoof = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(lowRoof, ground.Y + Eaves + 2.45f, Eaves + 2.45f, 2.45f, -1).Add(area, roof);

        var depth = area.Outer.Max(point => (point - ground).Dot(Front));
        var vestibule = area.Outer.Where(point => (point - ground).Dot(Front) > depth - 3.65f)
            .Select(point => (point - ground).Dot(Along)).ToArray();
        var center = ground + Front * (depth - 1.08f) + Along * ((vestibule.Min() + vestibule.Max()) * .5f);
        var half = (vestibule.Max() - vestibule.Min()) * .5f;
        var volume = new[] { At(-half, 0, -8.1f), At(half, 0, -8.1f), At(half, 0, 0), At(-half, 0, 0) };
        var volumeSign = Winding(volume, center);
        for (var i = 0; i < volume.Length; i++)
            facade.Wall(volume[i], volume[(i + 1) % volume.Length], volumeSign, 3.95f, Vestibule);

        var trim = surfaces[MapSurface.FacadeArchitecture];
        var iron = surfaces[MapSurface.MonumentBronze];
        var doors = surfaces[MapSurface.FacadeWindowTrim];
        trim.Paint(Ivory);
        trim.Box(At(0, 22.53f, -4.06f), Along * (half + .32f), Front * 4.41f, .53f);
        trim.Box(At(0, 6.32f, 1.84f), Along * 9.83f, Front * 2.0f, .39f);
        iron.Paint(new Color("#354754"));
        iron.Box(At(0, 6.71f, 1.87f), Along * 9.97f, Front * 2.12f, .55f);
        foreach (var offset in new[] { -9.45f, -3.09f, 3.09f, 9.45f })
        {
            iron.Box(At(offset, .16f, 3.32f), Along * .11f, Front * .11f, 6.55f);
            iron.Box(At(offset, .16f, 3.32f), Along * .21f, Front * .21f, .48f);
        }
        doors.Paint(new Color("#66554c"));
        for (var i = -1; i <= 1; i++)
        {
            var x = i * 6.18f;
            trim.Box(At(x, .12f, .37f), Along * 1.49f, Front * .18f, 4.62f);
            doors.Box(At(x, .14f, .565f), Along * 1.11f, Front * .029f, 4.03f);
        }

        var hall = center - Front * 33.65f + Along * 1.2f;
        var hallRing = Ring(0, 1);
        var hallWinding = Winding(hallRing, hall);
        for (var i = 0; i < hallRing.Length; i++)
            facade.Wall(hallRing[i], hallRing[(i + 1) % hallRing.Length], hallWinding, 3.96f, Hall, false);
        Stack(roof, [Ring(29.59f, 1.026f), Ring(30.08f, .95f), Ring(31.52f, .47f), Ring(31.87f, .13f)],
            hall + Vector3.Up * 31.87f);
        trim.Paint(Ivory);
        Lathe(trim, hall, 18, [(31.65f, 1.91f), (31.90f, 2.02f), (32.08f, 1.55f), (33.4f, 1.52f)]);
        Lathe(roof, hall, 18, [(33.38f, 1.69f), (33.75f, 1.66f), (34.17f, .96f), (34.36f, .07f)]);

        Vector3 At(float x, float y, float d) => center + Along * x + Vector3.Up * y + Front * d;
        Vector3[] Ring(float height, float scale) => Enumerable.Range(0, 24).Select(i =>
        {
            var angle = i * Mathf.Tau / 24;
            return hall + Vector3.Up * height + (Along * (17.65f * Mathf.Cos(angle)) - Front * (15.8f * Mathf.Sin(angle))) * scale;
        }).ToArray();
    }
}
