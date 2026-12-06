using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static partial class NevaBridgeArt
{
    private static readonly Site Nevsky = new(59.9247104, 30.3907101, 59.9267936, 30.4009325,
        [143868613, 143874150], [49.8f, 110, 123.5f, 52, 123.5f, 110, 49.8f]);

    private sealed record Site(double StartLat, double StartLon, double EndLat, double EndLon, long[] Ways, float[] Spans);
    private readonly record struct Section(Vector3 Center, float HalfWidth);
    private static readonly Lazy<Site[]> SharedDecks = new(ReadSharedDecks);
    private static readonly long[] NevskyDeck = [.. Nevsky.Ways, 317391534, 1424478414, 1424478418];
    internal static bool IsNevskyApproach(long way) => way is 1424478414 or 1424478418;

    internal static long[]? SharedDeck(long way) => Array.IndexOf(NevskyDeck, way) >= 0 ? NevskyDeck :
        Array.Find(SharedDecks.Value, site => Array.IndexOf(site.Ways, way) >= 0)?.Ways;

    private static Site[] ReadSharedDecks() => [Nevsky, Liteyny, Volodarsky, Palace, Blagoveshchensky, Trinity, Bolsheokhtinsky];

    internal static void Add(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        AddNevsky(city, block, roadside, atGround, waterAt, surfaces);
        AddLiteyny(city, block, roadside, atGround, waterAt, surfaces);
        AddVolodarsky(city, block, roadside, atGround, waterAt, surfaces);
        AddPalace(city, block, roadside, atGround, waterAt, surfaces);
        AddBlagoveshchensky(city, block, roadside, atGround, waterAt, surfaces);
        AddTrinity(city, block, roadside, atGround, waterAt, surfaces);
        AddBolsheokhtinsky(city, block, roadside, atGround, waterAt, surfaces);
        AddObukhovsky(city, block, roadside, waterAt, surfaces);
    }

    private static void AddNevsky(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var deck = FindDeck(Nevsky, city, block, roadside);
        if (deck == null) return;
        var stations = deck.Stations(Nevsky.Spans);
        var concrete = surfaces[MapSurface.BridgeStone];
        var steel = surfaces[MapSurface.BridgeIron];
        for (var span = 0; span < stations.Length - 1; span++)
        {
            var from = stations[span];
            var to = stations[span + 1];
            var movable = span == 3;
            var ringCount = Mathf.CeilToInt((to - from) / 4.5f);
            for (var ring = 1; ring <= ringCount; ring++)
            {
                var u = (ring - 1f) / ringCount;
                var v = (float)ring / ringCount;
                var a = Mathf.Lerp(from, to, u);
                var b = Mathf.Lerp(from, to, v);
                if (!deck.Near(block, a, b) || !deck.TrySection(a, out var first) || !deck.TrySection(b, out var second)) continue;
                var mesh = movable ? steel : concrete;
                mesh.Paint(movable ? new Color("#65747a") : new Color("#a49b8b"));
                foreach (var side in new[] { -1, 1 })
                {
                    Beam(mesh, first, second, side, Depth(first, span, u), Depth(second, span, v));
                    var left = first.Center + deck.Across * (side * (first.HalfWidth + .037f)) - Vector3.Up * .14f;
                    var right = second.Center + deck.Across * (side * (second.HalfWidth + .037f)) - Vector3.Up * .14f;
                    steel.Paint(new Color("#829093"));
                    Face(steel, left, right, right - Vector3.Up * .48f, left - Vector3.Up * .48f, deck.Across * side);
                    if (movable) mesh.Paint(new Color("#65747a"));
                }
            }
        }

        for (var pier = 1; pier < stations.Length - 1; pier++)
        {
            var station = stations[pier];
            if (!deck.Near(block, station, station) || !deck.TrySection(station, out var section)) continue;
            var water = waterAt(section.Center);
            var level = water ?? atGround(section.Center).Y;
            var bottom = level - (water.HasValue ? 3.2f : 1.15f);
            var top = section.Center.Y - Depth(section, pier - 1, 1) + .21f;
            if (top < bottom + 1) continue;
            var hinge = pier is 3 or 4;
            var width = section.HalfWidth * (hinge ? .90f : .76f);
            var length = hinge ? 5.85f : 3.05f;
            if (!Fits(length))
            {
                length *= .55f;
                if (!Fits(length)) continue;
            }
            var baseRing = Outline(bottom, length, width);
            var band = Outline(Math.Min(level + .42f, top - .38f), length, width);
            var shaft = Outline(top - .36f, length * .82f, width * .95f);
            var head = Outline(top, length * .96f, width * 1.01f);
            concrete.Paint(new Color("#817e73"));
            Join(baseRing, band);
            concrete.Paint(new Color("#a59d90"));
            Join(band, shaft);
            concrete.Paint(new Color("#b7ad9b"));
            Join(shaft, head);
            concrete.ClipPolygon([.. head], block);

            bool Fits(float halfLength)
            {
                var axis = deck.Across * width;
                var a = Flat(section.Center - axis);
                var b = Flat(section.Center + axis);
                foreach (var road in roadside.Around(section.Center, width + halfLength + 6))
                {
                    if (Nevsky.Ways.Contains(road.Way)) continue;
                    var nearest = Geometry2D.GetClosestPointsBetweenSegments(a, b, Flat(road.A), Flat(road.B));
                    var at = road.Nearest(new Vector3(nearest[1].X, 0, nearest[1].Y));
                    if (at.Y + .6f >= bottom && at.Y - .1f < top &&
                        nearest[0].DistanceTo(nearest[1]) < road.HalfWidth + halfLength + .55f) return false;
                }
                return true;
            }

            Vector3[] Outline(float y, float halfLength, float halfWidth)
            {
                var center = section.Center with { Y = y };
                var a = deck.Along * halfLength;
                var b = deck.Across * halfWidth;
                return [center - a - b * .83f, center - a * .53f - b, center + a * .53f - b, center + a - b * .83f,
                    center + a + b * .83f, center + a * .53f + b, center - a * .53f + b, center - a + b * .83f];
            }

            void Join(Vector3[] lower, Vector3[] upper)
            {
                for (var i = 0; i < lower.Length; i++)
                {
                    var next = (i + 1) % lower.Length;
                    Face(concrete, lower[i], lower[next], upper[next], upper[i],
                        (lower[i] + lower[next]) * .5f - section.Center);
                }
            }
        }

        float Depth(Section section, int span, float t)
        {
            if (span == 3) return 2.45f;
            var shoulder = Math.Max(0, span is 0 or 4 ? t : span is 2 or 6 ? 1 - t : Math.Max(t, 1 - t));
            var depth = 2.8f + 4.6f * shoulder * shoulder;
            var level = waterAt(section.Center);
            return level is { } water ? Math.Min(depth, Math.Max(1.7f, section.Center.Y - water - 1.15f)) : .55f;
        }

        void Beam(MeshTriangles mesh, Section a, Section b, int side, float depthA, float depthB)
        {
            var axis = deck.Across * side;
            var outerA = a.Center + axis * (a.HalfWidth * .86f) - Vector3.Up * .39f;
            var outerB = b.Center + axis * (b.HalfWidth * .86f) - Vector3.Up * .39f;
            var innerA = a.Center + axis * (a.HalfWidth * .39f) - Vector3.Up * .39f;
            var innerB = b.Center + axis * (b.HalfWidth * .39f) - Vector3.Up * .39f;
            var lowOuterA = outerA - axis * .56f - Vector3.Up * (depthA - .39f);
            var lowOuterB = outerB - axis * .56f - Vector3.Up * (depthB - .39f);
            var lowInnerA = innerA + axis * .46f - Vector3.Up * (depthA - .39f);
            var lowInnerB = innerB + axis * .46f - Vector3.Up * (depthB - .39f);
            Face(mesh, outerA, outerB, lowOuterB, lowOuterA, axis);
            Face(mesh, innerA, innerB, lowInnerB, lowInnerA, -axis);
            Face(mesh, lowOuterA, lowOuterB, lowInnerB, lowInnerA, Vector3.Down);
        }

        void Face(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal) =>
            mesh.ClipPolygon((c - a).Cross(b - a).Dot(normal) >= 0 ? [a, b, c, d] : [a, d, c, b], block, top: false);
    }

    private static Deck? FindDeck(Site site, CityData city, Rect2 block, StreamRoadside roadside)
    {
        var start = city.ToLocal(site.StartLat, site.StartLon);
        var end = city.ToLocal(site.EndLat, site.EndLon);
        if (!new Rect2(Flat(start), Vector2.Zero).Expand(Flat(end)).Grow(32).Intersects(block)) return null;
        var carriageways = roadside.Roads.Where(road => road.Bridge && site.Ways.Contains(road.Way)).ToArray();
        return carriageways.Length == 0 ? null : new Deck(start, end, carriageways);
    }

    private sealed class Deck(Vector3 start, Vector3 end, StreamRoadside.Road[] roads)
    {
        internal Vector3 Along { get; } = (end - start).Normalized();
        internal Vector3 Across => Along.Cross(Vector3.Up);
        internal float Length { get; } = start.DistanceTo(end);
        internal float StationOf(Vector3 point) => (point - start).Dot(Along);

        internal float[] Stations(float[] spans)
        {
            var result = new float[spans.Length + 1];
            var available = (Length - 4.2f) / spans.Sum();
            result[0] = 2.1f;
            for (var i = 0; i < spans.Length; i++) result[i + 1] = result[i] + spans[i] * available;
            return result;
        }

        internal bool Near(Rect2 block, float a, float b) => new Rect2(Flat(start + Along * a), Vector2.Zero)
            .Expand(Flat(start + Along * b)).Grow(27).Intersects(block);

        internal bool TrySection(float station, out Section section)
        {
            var origin = start + Along * station;
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            var height = float.PositiveInfinity;
            foreach (var road in roads)
            {
                var a = (road.A - origin).Dot(Along);
                var b = (road.B - origin).Dot(Along);
                if (Math.Min(a, b) > .015f || Math.Max(a, b) < -.015f || Math.Abs(b - a) < .001f) continue;
                var t = Mathf.Clamp(-a / (b - a), 0, 1);
                var center = road.A.Lerp(road.B, t);
                var left = road.LeftA.Lerp(road.LeftB, t);
                var shift = (center - origin).Dot(Across);
                var side = left.Dot(Across);
                var leftEdge = shift + side + Math.Sign(side) * (road.WalkLeft ? 1.38f : 0);
                var rightEdge = shift - side - Math.Sign(side) * (road.WalkRight ? 1.38f : 0);
                low = Math.Min(low, Math.Min(leftEdge, rightEdge));
                high = Math.Max(high, Math.Max(leftEdge, rightEdge));
                height = Math.Min(center.Y, height);
            }
            if (!float.IsFinite(height))
            {
                section = default;
                return false;
            }
            section = new Section(origin + Across * ((low + high) * .5f) + Vector3.Up * height, (high - low) * .5f);
            return true;
        }
    }

    private static Vector2 Flat(Vector3 point) => new(point.X, point.Z);
}
