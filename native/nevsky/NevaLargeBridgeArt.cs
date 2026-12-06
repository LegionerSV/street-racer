using System;
using System.Collections.Generic;
using Godot;

internal static partial class NevaBridgeArt
{
    private static readonly Site Bolsheokhtinsky = new(59.9427443, 30.3981798, 59.9425736, 30.4042374,
        [396198511, 396198518], [134.3f, 44.7f, 134.3f]);
    private static readonly Site Obukhovsky = new(59.8536441, 30.4847726, 59.8553903, 30.5072375,
        [31396432, 177042611, 1244744475, 104848871], [66, 66, 174, 382, 174, 66, 66]);
    private static readonly Color ArchIron = new("#4d6162");
    private static readonly Color TowerGranite = new("#a49d92");
    private static readonly Color CableSteel = new("#a7aeb0");

    internal static void CutObukhovskyApproach(MapArea area, Vector3 owner, StreamRoadside roadside, StreamBuildingCuts cuts)
    {
        if (area.Id != 61418501) return;
        foreach (var road in roadside.Around(owner, area.Bounds.Size.Length() * .5f + 20))
            if (road.Way == 1244744475)
                cuts.AddPassage(new StreamBuildingCuts.Passage(road.A, road.B, road.HalfWidth * 2 + .6f), 4.5f, .12f);
    }

    private static void AddObukhovsky(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, float?> waterAt,
        IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var middle = city.ToLocal(59.8541667, 30.4936111);
        var level = city.TileCache is { Terrain: { } heights } cache
            ? heights.At(middle.X, middle.Z) - cache.Datum - .4f : waterAt(middle);
        foreach (var (way, approach) in new[] { (31396432L, 1244744475L), (177042611L, 104848871L) })
        {
            var deck = FindDeck(Obukhovsky with { Ways = [way, approach] }, city, block, roadside);
            if (deck == null) continue;
            var steel = surfaces[MapSurface.BridgeIron];
            var stone = surfaces[MapSurface.BridgeStone];
            var cables = surfaces[MapSurface.FacadeArchitecture];
            var center = deck.StationOf(middle);
            var start = Math.Max(1, center - 497);
            var end = Math.Min(deck.Length - 1, center + 497);
            Sections(deck, block, start, end, 7.3f, (a, b, _, _) =>
            {
                steel.Paint(new Color("#68777b"));
                Girder(block, deck, steel, a, b, 2.56f, 2.56f, .97f, .55f);
                steel.Paint(new Color("#b1b8b5"));
                foreach (var side in new[] { -1, 1 }) Fascia(block, deck, steel, a, b, side, -.12f, -.46f, .043f);
            });

            foreach (var sign in new[] { -1, 1 })
            {
                var location = center + sign * 191;
                if (!deck.TrySection(location, out var section)) continue;
                var water = level ?? waterAt(section.Center) ?? section.Center.Y - 30;
                var top = water + 126.0f;
                var baseLevel = water + 2.06f;
                foreach (var side in new[] { -1, 1 })
                {
                    var origin = Edge(deck, section, side, baseLevel - section.Center.Y, -2.35f);
                    var shoulder = Edge(deck, section, side, -.18f, -2.35f);
                    var archKnee = (section.Center + deck.Across * (side * section.HalfWidth * .70f)) with
                        { Y = Mathf.Lerp(section.Center.Y, top, .29f) };
                    var head = section.Center with { Y = top };
                    var splice = head + deck.Across * (side * .52f);
                    if (block.HasPoint(Flat(origin)))
                    {
                        stone.Paint(new Color("#93978f"));
                        stone.Box(origin - Vector3.Up * 4.4f, deck.Along * 4.06f, deck.Across * 3.32f, 4.82f);
                    }
                    steel.Paint(new Color("#aeb6b4"));
                    Column(origin, shoulder, 2.20f, 1.95f);
                    Column(shoulder, archKnee, 1.78f, 1.54f);
                    Column(archKnee, splice, 1.56f, 1.02f);

                    cables.Paint(CableSteel);
                    foreach (var inward in new[] { -1, 1 })
                    {
                        var count = inward == -sign ? 15 : 12;
                        var reach = inward == -sign ? 184f : 168f;
                        for (var k = 1; k <= count; k++)
                        {
                            var fraction = (float)k / count;
                            var anchor = location + inward * Mathf.Lerp(14, reach, fraction);
                            if (!deck.Near(block, location, anchor) || !deck.TrySection(anchor, out var landing)) continue;
                            var attachY = Mathf.Lerp(.55f, .97f, fraction);
                            var attach = archKnee.Lerp(splice, attachY) + deck.Along * inward * .14f;
                            var onDeck = Edge(deck, landing, side, .27f, -.26f);
                            Bar(block, cables, attach, onDeck, deck.Across, .195f);
                            Bar(block, cables, attach, onDeck, Vector3.Up, .173f);
                        }
                    }
                }
                steel.Paint(new Color("#8a9798"));
                var tieY = Mathf.Lerp(section.Center.Y, top, .33f);
                var tie = section.Center with { Y = tieY };
                var tieWidth = section.HalfWidth * .66f;
                var left = tie - deck.Across * tieWidth;
                var right = tie + deck.Across * tieWidth;
                Bar(block, steel, left, right, deck.Along, 2.47f);
                Bar(block, steel, left, right, Vector3.Up, 1.88f);
            }

            void Column(Vector3 from, Vector3 to, float baseWidth, float tipWidth)
            {
                if ((to - from).LengthSquared() < 1) return;
                var across = (to - from).Cross(deck.Along).Normalized();
                var longAxis = deck.Along * 2.05f;
                Vector3[] baseRing = [from - longAxis - across * baseWidth, from + longAxis - across * baseWidth,
                    from + longAxis + across * baseWidth, from - longAxis + across * baseWidth];
                Vector3[] topRing = [to - longAxis - across * tipWidth, to + longAxis - across * tipWidth,
                    to + longAxis + across * tipWidth, to - longAxis + across * tipWidth];
                for (var i = 0; i < 4; i++)
                {
                    var next = (i + 1) % 4;
                    Panel(block, steel, baseRing[i], baseRing[next], topRing[next], topRing[i],
                        (baseRing[i] + baseRing[next]) * .5f - from);
                }
            }
        }
    }

    private static void AddBolsheokhtinsky(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var deck = FindDeck(Bolsheokhtinsky, city, block, roadside);
        if (deck == null) return;
        var stations = deck.Stations(Bolsheokhtinsky.Spans);
        var steel = surfaces[MapSurface.BridgeIron];
        var stone = surfaces[MapSurface.BridgeStone];
        var glass = surfaces[MapSurface.FacadeGlass];
        for (var span = 0; span < stations.Length - 1; span++)
        {
            var movable = span == 1;
            if (!deck.TrySection(stations[span], out var start) ||
                !deck.TrySection(stations[span + 1], out var end)) continue;
            var halfWidth = Math.Max(9.6f, Math.Max(start.HalfWidth, end.HalfWidth) - .55f);
            Sections(deck, block, stations[span], stations[span + 1], movable ? 3.2f : 5.9f, (a, b, u, v) =>
            {
                steel.Paint(movable ? new Color("#586769") : ArchIron.Darkened(.13f));
                Girder(block, deck, steel, a, b, Depth(a), Depth(b), .965f, .29f);
                if (movable) return;
                var riseA = Arch(u);
                foreach (var side in new[] { -1, 1 })
                {
                    var outward = deck.Across * side;
                    var upperA = Rib(u, side, upper: true);
                    var upperB = Rib(v, side, upper: true);
                    var lowerA = Rib(u, side, upper: false);
                    var lowerB = Rib(v, side, upper: false);
                    steel.Paint(ArchIron);
                    Bar(block, steel, upperA, upperB, outward, 1.01f);
                    Bar(block, steel, upperA, upperB, Vector3.Up, .82f);
                    Bar(block, steel, lowerA, lowerB, outward, .82f);
                    Bar(block, steel, lowerA, lowerB, Vector3.Up, .62f);
                    steel.Paint(ArchIron.Lightened(.11f));
                    Bar(block, steel, lowerA, upperA, outward, .36f);
                    Bar(block, steel, lowerA, upperB, outward, .23f);
                    var hanger = lowerA with { Y = a.Center.Y - .3f };
                    if (lowerA.Y > hanger.Y + 1.3f) Bar(block, steel, hanger, lowerA, outward, .24f);
                    if (v >= .9999f)
                    {
                        hanger = lowerB with { Y = b.Center.Y - .3f };
                        if (lowerB.Y > hanger.Y + 1.3f) Bar(block, steel, hanger, lowerB, outward, .24f);
                    }
                }
                if (riseA >= 7.9f)
                {
                    var left = Rib(u, 1, upper: true) - Vector3.Up * .19f;
                    var right = Rib(u, -1, upper: true) - Vector3.Up * .19f;
                    steel.Paint(ArchIron.Darkened(.09f));
                    Bar(block, steel, left, right, deck.Along, .61f);
                    Bar(block, steel, left, right, Vector3.Up, .58f);
                }
            });
            if (!movable)
            {
                AddPortal(start.Center);
                AddPortal(end.Center);
            }

            Vector3 Rib(float fraction, int side, bool upper)
            {
                var axis = start.Center.Lerp(end.Center, fraction);
                var rise = Arch(fraction) - (upper ? 0 : .38f + 2.85f * Mathf.Sin(Mathf.Pi * fraction));
                return axis + deck.Across * (halfWidth * side) + Vector3.Up * rise;
            }

            void AddPortal(Vector3 center)
            {
                if (!block.Grow(halfWidth + 2).HasPoint(Flat(center))) return;
                steel.Paint(ArchIron);
                foreach (var side in new[] { -1, 1 })
                {
                    var foot = center + deck.Across * (halfWidth * side);
                    Bar(block, steel, foot, foot + Vector3.Up * 9.8f, deck.Along, 1.1f);
                    Bar(block, steel, foot, foot + Vector3.Up * 9.8f, deck.Across, .75f);
                }
                for (var i = 1; i <= 12; i++)
                {
                    var a = Header((i - 1) / 12f);
                    var b = Header(i / 12f);
                    Bar(block, steel, a, b, deck.Along, .92f);
                }
                Vector3 Header(float t) => center + deck.Across * Mathf.Lerp(-halfWidth, halfWidth, t) +
                    Vector3.Up * (8.5f + 2.2f * Mathf.Sin(Mathf.Pi * t));
            }
        }

        for (var i = 1; i <= 2; i++)
        {
            if (!deck.Near(block, stations[i], stations[i]) || !deck.TrySection(stations[i], out var section)) continue;
            var water = waterAt(section.Center);
            var level = water ?? atGround(section.Center).Y;
            var top = section.Center.Y - Depth(section) + .22f;
            var length = PierLength(roadside, Bolsheokhtinsky, deck, section, 1.35f, 6.46f, level - 2.65f, top);
            if (length <= 0) continue;
            MasonryPier(block, deck, stone, section, level, top, length, 1.35f, water.HasValue);
            var point = Edge(deck, section, 1, 0, -3.32f);
            if (block.HasPoint(Flat(point))) Tower(point, level);
        }

        float Depth(Section section) => waterAt(section.Center) is { } level
            ? Math.Min(1.86f, Math.Max(.55f, section.Center.Y - level - .75f)) : .55f;

        static float Arch(float position) => 1.42f + 21.18f * (4 * position * (1 - position));

        void Tower(Vector3 center, float water)
        {
            var lantern = Math.Max(20, water + 29.8f - center.Y);
            stone.Paint(TowerGranite.Darkened(.13f));
            LandmarkMesh.Lathe(stone, center, 12, [(-3.15f, 3.27f), (.37f, 3.27f), (.65f, 2.96f), (1.21f, 2.87f)]);
            stone.Paint(TowerGranite);
            LandmarkMesh.Lathe(stone, center, 12, [(1.15f, 2.86f), (4.72f, 2.78f), (7.07f, 2.52f),
                (lantern - 5.23f, 2.28f), (lantern - 4.77f, 2.54f), (lantern - 3.82f, 2.57f),
                (lantern - 3.40f, 2.33f), (lantern - .59f, 2.19f), (lantern, 2.42f)]);
            steel.Paint(new Color("#53686b"));
            LandmarkMesh.Lathe(steel, center, 12, [(lantern, 2.26f), (lantern + .44f, 2.19f)]);
            glass.Paint(new Color("#657479"));
            LandmarkMesh.Lathe(glass, center, 12, [(lantern + .41f, 1.79f), (lantern + 2.20f, 1.79f)]);
            stone.Paint(TowerGranite.Lightened(.12f));
            for (var i = 0; i < 10; i++)
            {
                var radial = deck.Along.Rotated(Vector3.Up, i * Mathf.Tau / 10);
                var point = center + radial * 1.79f;
                LandmarkMesh.Lathe(stone, point, 8, [(lantern + .39f, .135f), (lantern + 2.23f, .135f)]);
                var at = center + radial * 2.26f + Vector3.Up * (lantern - 6.23f);
                var across = radial.Cross(Vector3.Up) * .25f;
                LandmarkFacade.Quad(glass, at - across, at + across, at + across + Vector3.Up * 1.65f,
                    at - across + Vector3.Up * 1.65f, radial);
            }
            steel.Paint(new Color("#627170"));
            LandmarkMesh.Lathe(steel, center, 18, [(lantern + 2.17f, 2.02f), (lantern + 2.64f, 2.04f),
                (lantern + 3.27f, 1.42f), (lantern + 4.40f, .62f), (lantern + 5.09f, .12f),
                (lantern + 6.2f, .057f)]);
        }
    }

    private static void Bar(Rect2 block, MeshTriangles mesh, Vector3 from, Vector3 to, Vector3 outward, float width)
    {
        var side = (to - from).Cross(outward).Normalized() * width * .5f;
        var a = from - side;
        var b = to - side;
        var c = to + side;
        var d = from + side;
        Panel(block, mesh, a, b, c, d, outward);
        Panel(block, mesh, a, b, c, d, -outward);
    }
}
