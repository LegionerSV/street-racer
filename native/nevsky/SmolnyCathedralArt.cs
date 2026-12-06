using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class SmolnyCathedralArt
{
    internal const string AreaKey = "relation/2864743/0";
    private static readonly Color SkyBlue = new("#76aabd");
    private static readonly Color Ivory = new("#e2e4da");
    private static readonly Color Silver = new("#a5adb0");
    private const float Eaves = 30.95f;

    internal static bool IsReplacedPart(MapArea _, MapArea area) =>
        area.Key is "way/751397803" or "way/751397804" or "way/751397805" or "way/751397806";

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var limits = area.Bounds.GetCenter();
        var center = new Vector3(limits.X + 3.03f, ground.Y, limits.Y + 2.39f);
        var facade = new LandmarkFacade(surfaces, SkyBlue, Ivory);
        var wall = surfaces[MapSurface.MonumentPlaster];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var roof = surfaces[MapSurface.RoofCopper];
        var gold = surfaces[MapSurface.RoofGold];
        var stone = surfaces[MapSurface.MonumentStone];
        LandmarkFacade.Storey[] floors =
            [new(.92f, 15.92f, 3.66f, 10.77f, 1.66f), new(15.92f, Eaves, 18.81f, 24.79f, 2.15f)];
        var winding = Winding(area.Outer, center);
        for (var edge = 0; edge < area.Outer.Length; edge++)
        {
            var a = area.Outer[edge] with { Y = ground.Y };
            var b = area.Outer[(edge + 1) % area.Outer.Length] with { Y = ground.Y };
            facade.Wall(a, b, winding, 5.34f, floors);
            var length = a.DistanceTo(b);
            if (length < 4.65f) continue;
            var bays = Math.Max(1, Mathf.RoundToInt(length / 5.34f));
            for (var bay = 0; bay <= bays; bay++)
            {
                var outward = Vector3.Up.Cross((b - a).Normalized()) * winding;
                var pillar = a.Lerp(b, Mathf.Clamp(bay / (float)bays, .05f, .95f)) + outward * .12f;
                Pilaster(pillar, .49f, .82f, 14.72f);
                Pilaster(pillar, .44f, 16.03f, 29.82f);
            }
        }
        roof.Paint(new Color("#6f8588"));
        var shape = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(shape, ground.Y + 35.1f, 35.1f, 4.15f, -1).Add(area, roof);

        var entrance = new Vector3(area.Bounds.Position.X, ground.Y, center.Z - 2.43f);
        var axis = Vector3.Back;
        var front = Vector3.Left;
        stone.Paint(new Color("#a49b88"));
        for (var step = 0; step < 5; step++)
            stone.Box(entrance + front * (1.25f - step * .14f) + Vector3.Up * (-.55f + step * .22f),
                axis * (8.12f - step * .23f), -front * (2.43f - step * .27f), .22f);
        trim.Paint(Ivory);
        for (var sign = -1; sign <= 1; sign += 2)
            Pilaster(entrance + axis * (sign * 6.13f) + front * 1.01f, .82f, .67f, 16.12f);
        wall.Paint(new Color("#796449"));
        var door = entrance + front * .74f;
        wall.Box(door + Vector3.Up * .44f, axis * 2.43f, -front * .19f, 8.20f);
        trim.Paint(Ivory);
        trim.Box(door + Vector3.Up * 8.61f, axis * 3.02f, -front * .36f, .43f);
        var rosette = entrance + front * .69f + Vector3.Up * 23.88f;
        Oval(trim, front, axis, 32, [(rosette - front * .14f, 2.25f, 2.45f), (rosette, 2.12f, 2.27f)]);
        var glass = surfaces[MapSurface.FacadeGlass];
        glass.Paint(new Color("#465b67"));
        Oval(glass, front, axis, 32, [(rosette, 1.66f, 1.86f), (rosette + front * .06f, 1.67f, 1.87f)]);

        Drum(center, 12.35f, 12, [new(29.93f, 44.12f, 33.83f, 40.62f, 1.51f)]);
        Drum(center, 10.78f, 16, [new(43.95f, 57.55f, 46.62f, 53.73f, 1.31f)]);
        Dome(center, 58.1f, 10.84f, 19.34f, 16);
        Drum(center, 2.87f, 10, [new(76.71f, 83.97f, 78.72f, 82.02f, .73f)]);
        Onion(center, 83.66f, 2.55f, 6.22f);
        Cross(center + Vector3.Up * 89.66f, 4.04f, 2.84f);

        for (var x = -1; x <= 1; x += 2)
        for (var z = -1; z <= 1; z += 2)
        {
            var bell = center + new Vector3(x * 10.66f, 0, z * 8.38f);
            Drum(bell, 4.69f, 8, [new(29.01f, 46.85f, 33.04f, 41.02f, 1.42f)]);
            Drum(bell, 4.17f, 8, [new(46.80f, 62.37f, 49.22f, 57.85f, 1.38f)]);
            Dome(bell, 62.08f, 4.33f, 8.05f, 8);
            Onion(bell, 69.74f, 2.48f, 7.61f);
            Cross(bell + Vector3.Up * 76.78f, 4.19f, 2.31f);
        }

        void Pilaster(Vector3 foot, float radius, float bottom, float top)
        {
            trim.Paint(Ivory);
            Lathe(trim, foot, 18, [(bottom, radius * 1.28f), (bottom + .49f, radius * 1.10f),
                (bottom + .73f, radius), (top - .65f, radius * .75f), (top - .37f, radius * .98f), (top, radius * 1.32f)]);
        }

        void Drum(Vector3 anchor, float radius, int sides, LandmarkFacade.Storey[] levels)
        {
            var contour = Enumerable.Range(0, sides).Select(i =>
                anchor + new Vector3(Mathf.Cos((i + .5f) * Mathf.Tau / sides), 0, Mathf.Sin((i + .5f) * Mathf.Tau / sides)) * radius).ToArray();
            var sign = Winding(contour, anchor);
            for (var i = 0; i < sides; i++)
            {
                facade.Wall(contour[i], contour[(i + 1) % sides], sign, radius * 1.9f, levels, false);
                Pilaster(contour[i], radius *.105f, levels[0].Bottom + .39f, levels[^1].Top - .39f);
            }
        }

        void Dome(Vector3 anchor, float bottom, float radius, float rise, int ribs)
        {
            (float Height, float Radius)[] profile = [(0, 1), (.145f, .974f), (.37f, .856f), (.59f, .701f),
                (.75f, .52f), (.90f, .342f), (1, .242f)];
            var levels = profile.Select(level => (bottom + level.Height * rise, level.Radius * radius)).ToArray();
            roof.Paint(Silver);
            Lathe(roof, anchor, 48, levels);
            roof.Paint(new Color("#bdc4c1"));
            for (var rib = 0; rib < ribs; rib++)
            {
                var angle = rib * Mathf.Tau / ribs;
                var outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                Tube(roof, levels.Select(l => (anchor + Vector3.Up * l.Item1 + outward * l.Item2, radius * .014f)).ToArray());
            }
        }

        void Onion(Vector3 anchor, float bottom, float radius, float rise)
        {
            roof.Paint(Silver);
            Lathe(roof, anchor, 42, [(bottom, radius * .73f), (bottom + rise * .28f, radius),
                (bottom + rise * .47f, radius * .88f), (bottom + rise * .65f, radius * .52f),
                (bottom + rise * .84f, radius * .26f), (bottom + rise, radius * .13f)]);
        }

        void Cross(Vector3 foot, float height, float width)
        {
            gold.Paint(new Color("#bca161"));
            Lathe(gold, foot, 20, [(-.39f, .20f), (-.18f, .34f), (.10f, .32f), (.23f, .11f)]);
            Tube(gold, [(foot, .076f), (foot + Vector3.Up * height, .062f)]);
            var bar = foot + Vector3.Up * (height * .69f);
            Tube(gold, [(bar - Vector3.Back * (width * .5f), .077f), (bar + Vector3.Back * (width * .5f), .077f)]);
        }
    }
}
