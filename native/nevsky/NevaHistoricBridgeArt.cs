using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static partial class NevaBridgeArt
{
    private static readonly Site Liteyny = new(59.9501245, 30.3490690, 59.9534643, 30.3498691,
        [305097475, 325785114, 775822956, 775822957], [55.4f, 58.5f, 71.2f, 79.4f, 71.1f, 58.7f]);
    private static readonly Site Volodarsky = new(59.8769078, 30.4498655, 59.8784468, 30.4561402,
        [23084534, 361733103], [43.5f, 125, 57, 125, 44.22f]);
    private static readonly Color LiteynySteel = new("#657871");
    private static readonly Color GraniteBand = new("#aea294");

    internal static bool UsesCustomRailing(long way) =>
        SharedDecks.Value.Any(site => site.Ways.Contains(way)) || Obukhovsky.Ways.Contains(way);

    internal static bool AddRailing(long way, Vector3 start, Vector3 end, float height, MeshTriangles mesh)
    {
        var liteyny = Liteyny.Ways.Contains(way);
        var blagoveshchensky = Blagoveshchensky.Ways.Contains(way);
        var obukhovsky = Obukhovsky.Ways.Contains(way);
        var modern = obukhovsky || Nevsky.Ways.Contains(way) || Volodarsky.Ways.Contains(way);
        if (!UsesCustomRailing(way)) return false;
        var length = Flat(end - start).Length();
        if (length < .17f) return false;
        var normal = (end - start).Cross(Vector3.Up).Normalized();
        var count = Math.Max(1, Mathf.RoundToInt(length / (modern ? 2.3f : 1.65f)));
        mesh.Paint(modern ? new Color("#77898b") : blagoveshchensky ? new Color("#7d8175") :
            liteyny ? new Color("#464c47") : new Color("#444943"));
        Ribbon(0, .13f, length, .13f, .046f);
        Ribbon(0, height - .08f, length, height - .08f, .068f);
        if (modern) Ribbon(0, height * .51f, length, height * .51f, obukhovsky ? .083f : .039f);
        for (var i = 0; i <= count; i++)
        {
            var x = i * length / count;
            Ribbon(x, .05f, x, height - .04f, .060f);
            if (i == count) continue;
            if (modern)
            {
                if (!obukhovsky)
                for (var rail = 1; rail <= 3; rail++)
                {
                    var upright = x + length / count * (rail * .25f);
                    Ribbon(upright, .13f, upright, height - .12f, .038f);
                }
                continue;
            }
            var left = x + length / count * .12f;
            var right = x + length / count * .88f;
            var center = (left + right) * .5f;
            if (blagoveshchensky)
            {
                var span = (right - left) * .5f;
                Ribbon(center, .21f, center, height * .78f, .039f);
                foreach (var sign in new[] { -1, 1 })
                {
                    var trident = center + sign * span * .17f;
                    Ribbon(center, height * .55f, trident, height * .68f, .034f);
                    Ribbon(trident, height * .68f, trident, height * .77f, .034f);
                    var horse = center + sign * span * .59f;
                    Ribbon(horse, height * .31f, horse + span * sign * .15f, height * .59f, .061f);
                    Ribbon(horse + span * sign * .15f, height * .59f, horse, height * .73f, .062f);
                    Ribbon(horse, height * .73f, horse - span * sign * .19f, height * .66f, .056f);
                    Ribbon(horse + span * sign * .05f, height * .51f, horse - span * sign * .25f, height * .47f, .038f);
                    for (var k = 0; k < 7; k++)
                    {
                        var a = k * Mathf.Pi * .24f;
                        var b = (k + 1) * Mathf.Pi * .24f;
                        Ribbon(horse + sign * span * (.09f + .27f * Mathf.Cos(a)), height * (.32f - .12f * Mathf.Sin(a)),
                            horse + sign * span * (.09f + .27f * Mathf.Cos(b)), height * (.32f - .12f * Mathf.Sin(b)), .040f);
                    }
                }
                continue;
            }
            if (!liteyny)
            {
                var span = (right - left) * .37f;
                Ribbon(center, .22f, left, height * .48f, .046f);
                Ribbon(left, height * .48f, center, height * .82f, .046f);
                Ribbon(center, height * .82f, right, height * .48f, .046f);
                Ribbon(right, height * .48f, center, .22f, .046f);
                Ribbon(center - span, .18f, center - span, height * .90f, .034f);
                Ribbon(center + span, .18f, center + span, height * .90f, .034f);
                continue;
            }
            var radius = Math.Min(.19f, (right - left) * .28f);
            var crest = height * .48f;
            for (var j = 0; j < 12; j++)
            {
                var a = j * Mathf.Tau / 12;
                var b = (j + 1) * Mathf.Tau / 12;
                Ribbon(center + Mathf.Cos(a) * radius, crest + Mathf.Sin(a) * radius * 1.27f,
                    center + Mathf.Cos(b) * radius, crest + Mathf.Sin(b) * radius * 1.27f, .034f);
            }
            Ribbon(center - radius * .32f, crest - .07f, center + radius * .32f, crest + .07f, .029f);
            Ribbon(center - radius * .32f, crest + .07f, center + radius * .32f, crest - .07f, .029f);
            Curl(left, 1);
            Curl(right, -1);

            void Curl(float edge, int toward)
            {
                var k = (right - left) * .5f;
                Ribbon(edge, .22f, edge + toward * k * .37f, .32f, .046f);
                Ribbon(edge + toward * k * .37f, .32f, edge + toward * k * .38f, crest + .12f, .049f);
                Ribbon(edge + toward * k * .38f, crest + .12f, center - toward * radius * .82f, crest + .08f, .041f);
                Ribbon(edge + toward * k * .37f, .32f, center - toward * radius * .93f, .22f, .037f);
                Ribbon(edge + toward * k * .38f, crest + .12f, edge + toward * k * .51f, height * .76f, .034f);
            }
        }
        return true;

        void Ribbon(float x0, float y0, float x1, float y1, float width)
        {
            var p = start.Lerp(end, x0 / length) + Vector3.Up * y0;
            var q = start.Lerp(end, x1 / length) + Vector3.Up * y1;
            var d = (q - p).Cross(normal).Normalized() * width * .5f;
            var upper = normal * .031f;
            LandmarkFacade.Quad(mesh, p - d + upper, q - d + upper, q + d + upper, p + d + upper, normal);
            LandmarkFacade.Quad(mesh, p - d - upper, q - d - upper, q + d - upper, p + d - upper, -normal);
            LandmarkFacade.Quad(mesh, p - d + upper, q - d + upper, q - d - upper, p - d - upper, -d);
            LandmarkFacade.Quad(mesh, p + d + upper, q + d + upper, q + d - upper, p + d - upper, d);
        }
    }

    private static void AddLiteyny(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var deck = FindDeck(Liteyny, city, block, roadside);
        if (deck == null) return;
        var stations = deck.Stations(Liteyny.Spans);
        var stone = surfaces[MapSurface.BridgeStone];
        var steel = surfaces[MapSurface.BridgeIron];
        for (var span = 0; span < stations.Length - 1; span++)
        {
            var movable = span == 0;
            Sections(deck, block, stations[span], stations[span + 1], 3.8f,
                (a, b, u, v) =>
                {
                    var depthA = Depth(a, u, movable);
                    var depthB = Depth(b, v, movable);
                    steel.Paint(LiteynySteel);
                    Girder(block, deck, steel, a, b, depthA, depthB, .93f, .22f);
                    steel.Paint(LiteynySteel.Lightened(.17f));
                    foreach (var sign in new[] { -1, 1 })
                        Fascia(block, deck, steel, a, b, sign, -.11f, -.36f, .017f);
                });
        }
        for (var pier = 1; pier < stations.Length - 1; pier++)
        {
            var station = stations[pier];
            if (!deck.Near(block, station, station) || !deck.TrySection(station, out var section)) continue;
            var water = waterAt(section.Center);
            var level = water ?? atGround(section.Center).Y;
            var top = section.Center.Y - Depth(section, 0, false) + .16f;
            var length = PierLength(roadside, Liteyny, deck, section, .92f, pier == 1 ? 5.2f : 2.95f,
                level - (water.HasValue ? 2.65f : .65f), top);
            if (length > 0) MasonryPier(block, deck, stone, section, level, top, length, .92f, water.HasValue);
        }

        float Depth(Section section, float t, bool movable)
        {
            if (waterAt(section.Center) is not { } water) return .55f;
            var profile = movable ? 1.75f + 1.10f * t : 1.45f + 2.70f * Mathf.Pow(Mathf.Abs(2 * t - 1), 1.8f);
            return Math.Min(profile, Math.Max(.55f, section.Center.Y - water - .88f));
        }
    }

    private static float PierLength(StreamRoadside roadside, Site site, Deck deck, Section section, float width,
        float length, float bottom, float top)
    {
        var axis = deck.Across * (section.HalfWidth * width);
        var a = Flat(section.Center - axis);
        var b = Flat(section.Center + axis);
        var available = length;
        foreach (var road in roadside.Around(section.Center, axis.Length() + length + 8))
        {
            if (site.Ways.Contains(road.Way)) continue;
            var nearest = Geometry2D.GetClosestPointsBetweenSegments(a, b, Flat(road.A), Flat(road.B));
            var at = road.Nearest(new Vector3(nearest[1].X, 0, nearest[1].Y));
            if (at.Y + .6f >= bottom && at.Y - .1f < top)
                available = Math.Min(available, nearest[0].DistanceTo(nearest[1]) - road.HalfWidth - .55f);
        }
        return available >= .85f ? available : 0;
    }

    private static void AddVolodarsky(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var deck = FindDeck(Volodarsky, city, block, roadside);
        if (deck == null) return;
        var stations = deck.Stations(Volodarsky.Spans);
        // Первая опора стоит со стороны Невы от проезда Обуховской Обороны.
        stations[1] += 34;
        var steel = surfaces[MapSurface.BridgeIron];
        var stone = surfaces[MapSurface.BridgeStone];
        for (var span = 0; span < stations.Length - 1; span++)
        {
            var index = span;
            Sections(deck, block, stations[span], stations[span + 1], 4.5f, (a, b, u, v) =>
            {
                var depthA = Depth(a, u, index);
                var depthB = Depth(b, v, index);
                steel.Paint(new Color(index == 2 ? "#52686c" : "#6e8187"));
                Girder(block, deck, steel, a, b, depthA, depthB, .97f, .43f);
                foreach (var side in new[] { -1, 1 })
                {
                    steel.Paint(new Color("#8e9da1"));
                    Fascia(block, deck, steel, a, b, side, -.12f, -.39f, .035f);
                    steel.Paint(new Color("#4b6269"));
                    Panel(block, steel, Edge(deck, a, side, -depthA + .12f, a.HalfWidth * .03f + .41f),
                        Edge(deck, b, side, -depthB + .12f, b.HalfWidth * .03f + .41f),
                        Edge(deck, b, side, -depthB, b.HalfWidth * .03f + .41f),
                        Edge(deck, a, side, -depthA, a.HalfWidth * .03f + .41f), deck.Across * side);
                }
            });
        }
        for (var i = 1; i < stations.Length - 1; i++)
        {
            if (!deck.Near(block, stations[i], stations[i]) || !deck.TrySection(stations[i], out var section)) continue;
            var water = waterAt(section.Center);
            var level = water ?? atGround(section.Center).Y;
            var top = section.Center.Y - Depth(section, 0, i == 2 ? 2 : 1) + .17f;
            var length = PierLength(roadside, Volodarsky, deck, section, .94f, i is 2 or 3 ? 5.85f : 3.78f,
                level - (water.HasValue ? 2.65f : .65f), top);
            if (length > 0) MasonryPier(block, deck, stone, section, level, top, length, .94f, water.HasValue);
        }

        foreach (var position in new[] { stations[0] + 8.6f, stations[^1] - 8.6f })
        {
            if (!deck.Near(block, position, position) || !deck.TrySection(position, out var section)) continue;
            foreach (var side in new[] { -1, 1 })
            {
                var point = Edge(deck, section, side, -.09f, -.83f);
                if (!block.HasPoint(Flat(point))) continue;
                stone.Paint(new Color("#a1988b"));
                stone.Box(point - Vector3.Up * .55f, deck.Along * 1.20f, deck.Across * .85f, .55f);
                stone.Box(point, deck.Along * .88f, deck.Across * .68f, .62f);
                stone.Paint(new Color("#b3aa9a"));
                stone.Box(point + Vector3.Up * .58f, deck.Along * .69f, deck.Across * .57f, .51f);
                var foot = point + Vector3.Up * 1.04f;
                stone.Paint(new Color("#9f998a"));
                LandmarkMesh.Oval(stone, Vector3.Up, deck.Along, 4,
                    [(foot, .61f, .55f), (foot + Vector3.Up * 2.96f, .37f, .34f),
                     (foot + Vector3.Up * 3.43f, .041f, .041f)]);
            }
        }

        float Depth(Section section, float t, int span)
        {
            if (waterAt(section.Center) is not { } water) return .55f;
            var profile = span switch { 0 => 2.2f + 1.1f * t, 4 => 3.3f - 1.1f * t, 2 => 2.26f, _ => 3.3f };
            return Math.Min(profile, Math.Max(.55f, section.Center.Y - water - .88f));
        }
    }

    private static void Sections(Deck deck, Rect2 block, float start, float end, float step,
        Action<Section, Section, float, float> draw)
    {
        var count = Mathf.CeilToInt((end - start) / step);
        for (var i = 1; i <= count; i++)
        {
            var u = (i - 1f) / count;
            var v = (float)i / count;
            var a = Mathf.Lerp(start, end, u);
            var b = Mathf.Lerp(start, end, v);
            if (deck.Near(block, a, b) && deck.TrySection(a, out var first) && deck.TrySection(b, out var second))
                draw(first, second, u, v);
        }
    }

    private static Vector3 Edge(Deck deck, Section section, float sign, float rise, float inset = 0) =>
        section.Center + deck.Across * (sign * (section.HalfWidth - inset)) + Vector3.Up * rise;

    private static void Fascia(Rect2 block, Deck deck, MeshTriangles mesh, Section a, Section b, int side, float top,
        float bottom, float projection)
    {
        var outward = deck.Across * side;
        Panel(block, mesh, Edge(deck, a, side, top, -projection), Edge(deck, b, side, top, -projection),
            Edge(deck, b, side, bottom, -projection), Edge(deck, a, side, bottom, -projection), outward);
    }

    private static void Girder(Rect2 block, Deck deck, MeshTriangles mesh, Section a, Section b,
        float depthA, float depthB, float width, float bevel)
    {
        var leftA = Edge(deck, a, 1, -.49f, a.HalfWidth * (1 - width));
        var rightA = Edge(deck, a, -1, -.49f, a.HalfWidth * (1 - width));
        var leftB = Edge(deck, b, 1, -.49f, b.HalfWidth * (1 - width));
        var rightB = Edge(deck, b, -1, -.49f, b.HalfWidth * (1 - width));
        var downA = Vector3.Down * (depthA - .49f);
        var downB = Vector3.Down * (depthB - .49f);
        var chamfer = deck.Across * bevel;
        Panel(block, mesh, leftA, leftB, leftB + downB - chamfer, leftA + downA - chamfer, deck.Across);
        Panel(block, mesh, rightA, rightB, rightB + downB + chamfer, rightA + downA + chamfer, -deck.Across);
        Panel(block, mesh, leftA + downA - chamfer, leftB + downB - chamfer, rightB + downB + chamfer,
            rightA + downA + chamfer, Vector3.Down);
    }

    private static void MasonryPier(Rect2 block, Deck deck, MeshTriangles mesh, Section section,
        float level, float top, float halfLength, float width, bool inWater)
    {
        var bottom = level - (inWater ? 2.65f : .65f);
        if (top < bottom + .75f) return;
        var sill = Math.Min(level + .28f, top - .38f);
        var widthMeters = section.HalfWidth * width;
        var baseRing = Outline(bottom, halfLength, widthMeters);
        var sillRing = Outline(sill, halfLength, widthMeters);
        var shaft = Outline(top - .32f, halfLength * .81f, widthMeters * .93f);
        var head = Outline(top, halfLength * .92f, widthMeters * .99f);
        mesh.Paint(new Color("#817f73"));
        Join(baseRing, sillRing);
        mesh.Paint(new Color("#a29888"));
        Join(sillRing, shaft);
        mesh.Paint(GraniteBand);
        Join(shaft, head);
        mesh.ClipPolygon([.. head], block);

        Vector3[] Outline(float y, float length, float halfWidth)
        {
            var center = section.Center with { Y = y };
            var a = deck.Along * length;
            var b = deck.Across * halfWidth;
            return [center - a - b * .72f, center - b, center + a - b * .72f, center + a + b * .72f,
                center + b, center - a + b * .72f];
        }

        void Join(Vector3[] from, Vector3[] to)
        {
            for (var i = 0; i < from.Length; i++)
            {
                var next = (i + 1) % from.Length;
                Panel(block, mesh, from[i], from[next], to[next], to[i], (from[i] + from[next]) / 2 - section.Center);
            }
        }
    }

    private static void Panel(Rect2 block, MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal) =>
        mesh.ClipPolygon((c - a).Cross(b - a).Dot(normal) >= 0 ? [a, b, c, d] : [a, d, c, b], block, top: false);
}
