using System;
using System.Collections.Generic;
using Godot;

internal readonly record struct CitySound(float City, float Gulf, float River, float Canal, float Pan, float Park, float Station);

internal sealed class StreetSoundMap(CityHydrography water, Vector3? centre = null)
{
    private const float GulfReach = 270;
    private const float RiverReach = 43;
    internal const float CanalReach = 22;

    internal CitySound At(Vector3 point, Vector3 right, Vector3? localWater, float park, float station, bool underCover)
    {
        var (seaDistance, seaPoint) = Shore(water.Sea, point, GulfReach);
        var (riverDistance, riverPoint) = Shore(water.Rivers, point, RiverReach);
        var gulf = DriveAudioState.Ease(1 - seaDistance / GulfReach);
        var river = .68f * DriveAudioState.Ease((RiverReach - riverDistance) / 35) * (1 - gulf * .8f);
        var local = localWater ?? point;
        var sameShore = seaDistance < GulfReach && PlanarDistance(local, seaPoint) < 14 ||
            riverDistance < RiverReach && PlanarDistance(local, riverPoint) < 14;
        var canal = localWater.HasValue && !sameShore ? .55f * DriveAudioState.Ease((CanalReach - PlanarDistance(local, point)) / 18) *
            (1 - Math.Max(gulf, river)) : 0;
        var acousticDirection = Direction(seaPoint) * gulf + Direction(riverPoint) * river + Direction(local) * canal;
        var waterWeight = gulf + river + canal;
        var pan = waterWeight > .0001f ? right.Dot(acousticDirection) / waterWeight : 0;
        var open = underCover ? .15f : 1;
        var central = centre is { } location ? .17f * DriveAudioState.Ease(1 - PlanarDistance(location, point) / 1450) : 0;
        var city = (.74f - .51f * gulf) * (1 - .63f * park) * (1 - .26f * river) +
            central * (1 - park) * (1 - Math.Max(gulf, Math.Max(river, canal)));
        return new CitySound(city * (underCover ? .55f : 1), gulf * open, river * open, canal * open, pan, park * open, station * open);

        Vector3 Direction(Vector3 from) => new Vector3(from.X - point.X, 0, from.Z - point.Z).Normalized();
    }

    private static (float Distance, Vector3 Point) Shore(MapArea[] areas, Vector3 p, float reach)
    {
        var horizontal = new Vector2(p.X, p.Z);
        var best = reach * reach;
        var result = p;
        foreach (var area in areas)
        {
            if (!area.Bounds.Grow(reach).HasPoint(horizontal)) continue;
            Ring(area.Outer);
            foreach (var hole in area.Holes) Ring(hole);
        }
        return (MathF.Sqrt(best), result);

        void Ring(Vector3[] ring)
        {
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                var a = ring[j];
                var b = ring[i];
                if (Math.Min(a.X, b.X) - reach > p.X || Math.Max(a.X, b.X) + reach < p.X ||
                    Math.Min(a.Z, b.Z) - reach > p.Z || Math.Max(a.Z, b.Z) + reach < p.Z) continue;
                var q = Closest(p, a, b);
                var distance = PlanarDistanceSquared(p, q);
                if (distance >= best) continue;
                best = distance;
                result = q;
            }
        }
    }

    internal static (Vector3? Point, float Distance) NearLocal(Vector3 p, IEnumerable<float[][]> rings, float reach, bool includeInterior = false)
    {
        var best = reach * reach;
        Vector3? result = null;
        foreach (var ring in rings)
        {
            if (ring.Length < 3) continue;
            bool inside = false;
            var a = CityData.Point(ring[^1]);
            foreach (var vertex in ring)
            {
                var b = CityData.Point(vertex);
                if (includeInterior && (a.Z > p.Z) != (b.Z > p.Z) && p.X < (b.X - a.X) * (p.Z - a.Z) / (b.Z - a.Z) + a.X)
                    inside = !inside;
                var q = Closest(p, a, b);
                var distance = PlanarDistanceSquared(p, q);
                if (distance < best)
                {
                    best = distance;
                    result = q;
                }
                a = b;
            }
            if (inside) return (p, 0);
        }
        return (result, MathF.Sqrt(best));
    }

    private static Vector3 Closest(Vector3 point, Vector3 a, Vector3 b)
    {
        var x = b.X - a.X;
        var z = b.Z - a.Z;
        var length = x * x + z * z;
        if (length <= .0001f) return a;
        var along = Math.Clamp(((point.X - a.X) * x + (point.Z - a.Z) * z) / length, 0, 1);
        return a.Lerp(b, along);
    }

    private static float PlanarDistanceSquared(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared();
    private static float PlanarDistance(Vector3 a, Vector3 b) => MathF.Sqrt(PlanarDistanceSquared(a, b));
}
