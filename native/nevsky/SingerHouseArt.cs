using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;

internal static class SingerHouseArt
{
    internal const string AreaKey = "way/102305449";
    private const float Cornice = 23.5f;
    private static readonly (float Bottom, float Top, float Sill, float Arch, float Width)[] Storeys =
    [
        (0, 5.18f, .48f, .44f, .77f), (5.18f, 9.16f, .46f, .26f, .73f), (9.16f, 12.63f, .53f, .28f, .65f),
        (12.63f, 16.06f, .51f, .37f, .66f), (16.06f, 19.71f, .59f, .54f, .69f), (19.71f, Cornice, .61f, .36f, .62f)
    ];

    internal static void Add(MapArea area, Vector3 origin, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var stone = surfaces[MapSurface.MonumentStone];
        var frames = surfaces[MapSurface.FacadeWindowTrim];
        var windows = surfaces[MapSurface.FacadeGlass];
        var roof = surfaces[MapSurface.RoofCopper];
        var bronze = surfaces[MapSurface.MonumentBronze];
        foreach (var ring in area.Holes.Prepend(area.Outer))
        {
            var sign = Winding(ring, origin) * (ring == area.Outer ? 1 : -1);
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i] with { Y = origin.Y };
                var b = ring[(i + 1) % ring.Length] with { Y = origin.Y };
                AddWall(stone, windows, frames, a, b, sign);
            }
        }

        roof.Paint(new Color("#53675e"));
        var mansard = area with { Tags = new(area.Tags) { ["roof:shape"] = "hipped" } };
        StreamRoof.Read(mansard, origin.Y + 27.1f, 27.1f, 3.6f, -1).Add(area, roof);
        var tower = new Vector3(area.Bounds.End.X - 13.96f, origin.Y, area.Bounds.End.Y - 5.68f);
        AddTower(tower, stone, bronze, roof, surfaces[MapSurface.LandmarkGlazing]);
    }

    private static void AddWall(MeshTriangles stone, MeshTriangles glass, MeshTriangles frames, Vector3 start, Vector3 end,
        int winding)
    {
        var along = (end - start).Normalized();
        var outward = Vector3.Up.Cross(along) * winding;
        var length = start.DistanceTo(end);
        if (length < .05f) return;
        stone.Paint(new Color("#826f66"));
        Front(stone, 0, length, -.72f, .42f, 0);
        var bays = length < 2.45f ? 0 : Mathf.Clamp(Mathf.RoundToInt(length / 3.7f), 1, 21);
        foreach (var (bottom, top, sill, rise, opening) in Storeys)
        {
            stone.Paint(bottom < 5 ? new Color("#91837b") : new Color("#9e9387"));
            if (bays == 0)
                Front(stone, 0, length, bottom, top, 0);
            else
            {
                var width = length / bays;
                for (var bay = 0; bay < bays; bay++)
                    AddBay(bay * width, width, bottom, top, sill, rise, opening);
            }
            stone.Paint(bottom < 5 ? new Color("#927d71") : new Color("#afa294"));
            var projection = top == Cornice ? .37f : top < 6 ? .18f : .092f;
            var band = top == Cornice ? .48f : .16f;
            Front(stone, 0, length, top - band, top, projection);
            Face(stone, At(0, top, 0), At(0, top, projection), At(length, top, projection), Vector3.Up);
            Face(stone, At(0, top, 0), At(length, top, projection), At(length, top, 0), Vector3.Up);
            Face(stone, At(0, top - band, 0), At(length, top - band, projection),
                At(0, top - band, projection), Vector3.Down);
            Face(stone, At(0, top - band, 0), At(length, top - band, 0),
                At(length, top - band, projection), Vector3.Down);
        }

        void AddBay(float from, float width, float bottom, float top, float sill, float rise, float opening)
        {
            var margin = width * (1 - opening) * .5f;
            var left = from + margin;
            var right = from + width - margin;
            var windowBottom = bottom + sill;
            var archStart = top - .49f - rise;
            Front(stone, from, left, bottom, top, 0);
            Front(stone, right, from + width, bottom, top, 0);
            Front(stone, left, right, bottom, windowBottom, 0);
            Front(stone, left, right, windowBottom, top, -.27f);

            glass.Paint(new Color(bottom < 5 ? "#596061" : "#4a5558"));
            Front(glass, left, right, windowBottom, archStart, -.16f);
            frames.Paint(new Color("#74584a"));
            Front(frames, left, left + .10f, windowBottom, archStart, -.071f);
            Front(frames, right - .10f, right, windowBottom, archStart, -.071f);
            var mid = (left + right) * .5f;
            Front(frames, mid - .045f, mid + .045f, windowBottom, archStart + rise * .92f, -.071f);
            var cross = Mathf.Lerp(windowBottom, archStart, .72f);
            Front(frames, left, right, cross - .043f, cross + .043f, -.071f);
            for (var k = 0; k < 10; k++)
            {
                var f = k / 10f;
                var t = (k + 1) / 10f;
                var x0 = Mathf.Lerp(left, right, f);
                var x1 = Mathf.Lerp(left, right, t);
                var y0 = archStart + rise * Mathf.Sqrt(1 - (2 * f - 1) * (2 * f - 1));
                var y1 = archStart + rise * Mathf.Sqrt(1 - (2 * t - 1) * (2 * t - 1));
                Panel(stone, At(x0, y0, 0), At(x0, top, 0), At(x1, top, 0), At(x1, y1, 0));
                Panel(glass, At(x0, archStart, -.16f), At(x0, y0, -.16f), At(x1, y1, -.16f), At(x1, archStart, -.16f));
                Panel(frames, At(x0, y0 - .082f, -.071f), At(x0, y0, -.071f), At(x1, y1, -.071f),
                    At(x1, y1 - .082f, -.071f));
            }
        }

        Vector3 At(float x, float y, float depth) => start + along * x + Vector3.Up * y + outward * depth;
        void Front(MeshTriangles mesh, float x0, float x1, float y0, float y1, float depth) =>
            Panel(mesh, At(x0, y0, depth), At(x0, y1, depth), At(x1, y1, depth), At(x1, y0, depth));
        void Panel(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Face(mesh, a, b, c, outward);
            Face(mesh, a, c, d, outward);
        }
    }

    private static void AddTower(Vector3 center, MeshTriangles stone, MeshTriangles bronze, MeshTriangles copper,
        MeshTriangles glass)
    {
        stone.Paint(new Color("#a0968a"));
        Lathe(stone, 32, [(22.22f, 3.03f), (23.31f, 3.28f), (23.51f, 3.32f), (23.68f, 3.13f), (25.32f, 3.02f)]);
        copper.Paint(new Color("#63766b"));
        Lathe(copper, 32, [(25.15f, 3.10f), (25.41f, 3.13f), (25.56f, 2.94f)]);
        AddCage([(25.5f, 2.92f), (27.1f, 2.96f), (28.22f, 2.95f), (29.12f, 2.78f)], 12);
        Lathe(copper, 36, [(28.98f, 2.99f), (29.15f, 3.14f), (29.34f, 3.20f), (29.48f, 3.01f)]);
        AddCage([(29.42f, 2.97f), (30.22f, 2.96f), (31.22f, 2.80f), (32.28f, 2.45f),
            (33.22f, 1.94f), (34.08f, 1.31f), (34.54f, .65f)], 12);
        Lathe(copper, 24, [(34.43f, .71f), (34.65f, .87f), (34.86f, .65f), (35.32f, .48f),
            (35.58f, .80f), (36.19f, .62f), (36.79f, .34f)]);

        bronze.Paint(new Color("#526a5b"));
        for (var side = -1; side <= 1; side += 2)
        {
            Tube(bronze, [(center + new Vector3(side * 1.09f, 34.93f, .31f), .31f),
                (center + new Vector3(side * 1.0f, 35.72f, .26f), .28f),
                (center + new Vector3(side * .98f, 36.46f, .13f), .20f),
                (center + new Vector3(side * .9f, 36.86f, .10f), .146f)]);
            Tube(bronze, [(center + new Vector3(side * .90f, 36.35f, .13f), .14f),
                (center + new Vector3(side * .80f, 36.97f, -.03f), .10f),
                (center + new Vector3(side * .65f, 37.22f, -.05f), .074f)]);
        }

        const float globeY = 38.12f;
        var sphere = Enumerable.Range(0, 17).Select(step =>
        {
            var angle = Mathf.Pi * step / 16;
            return (globeY - 1.4f * Mathf.Cos(angle), 1.4f * Mathf.Sin(angle));
        }).ToArray();
        Lathe(glass, 32, sphere);
        Lathe(copper, 32, [(38.00f, 1.400f), (38.025f, 1.423f), (38.215f, 1.423f), (38.24f, 1.400f)], cap: false);
        for (var i = 0; i < 8; i++)
        {
            var angle = i * Mathf.Tau / 8;
            Tube(copper, sphere.Skip(1).SkipLast(1).Select(level => (Point(level.Item1, level.Item2, angle), .019f)).ToArray());
        }

        void AddCage((float Height, float Radius)[] levels, int ribs)
        {
            Lathe(glass, 48, levels, cap: false);
            for (var rib = 0; rib < ribs; rib++)
            {
                var angle = rib * Mathf.Tau / ribs;
                Tube(copper, levels.Select(level => (Point(level.Height, level.Radius + .037f, angle), .077f)).ToArray());
            }
        }

        void Lathe(MeshTriangles mesh, int sides, (float Height, float Radius)[] levels, bool cap = true)
        {
            var rings = levels.Select(level => Enumerable.Range(0, sides)
                .Select(side => Point(level.Height, level.Radius, side * Mathf.Tau / sides)).ToArray()).ToArray();
            Stack(mesh, rings, center + Vector3.Up * levels[^1].Height, cap: cap);
        }

        Vector3 Point(float height, float radius, float angle) => center +
            new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);
    }

}
