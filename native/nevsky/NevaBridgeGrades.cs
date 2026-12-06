using System;
using System.Collections.Generic;
using Godot;

internal static partial class NevaBridgeArt
{
    internal readonly record struct RoadGrade(Vector3 Start, Vector3 Axis, float Length,
        float Crest, float Level, float HalfCrest)
    {
        internal float Height(Vector3 point, float baseline, float original)
        {
            var station = (point - Start).Dot(Axis);
            var edgeDistance = Math.Min(station, Length - station);
            if (edgeDistance <= 0) return original;
            var before = station <= Crest;
            var toward = before ? station : Length - station;
            var ramp = (before ? Crest : Length - Crest) - HalfCrest;
            var weight = Ramp(toward / ramp);
            var adjustment = Math.Max(0, Level - baseline) * weight;
            return Math.Max(original, baseline + adjustment);
        }

        private static float Ramp(float progress)
        {
            const float ease = .15f;
            var t = Mathf.Clamp(progress, 0, 1);
            if (t <= ease) return t * t / (2 * ease * (1 - ease));
            if (t >= 1 - ease) return 1 - (1 - t) * (1 - t) / (2 * ease * (1 - ease));
            return (t - ease * .5f) / (1 - ease);
        }
    }

    internal static Dictionary<long, RoadGrade> RoadGrades(CityData city, MapTileCache cache, IReadOnlySet<long> ways)
    {
        var grades = new Dictionary<long, RoadGrade>();
        if (cache.Terrain is not { } terrain) return grades;
        Register(Nevsky, 13.60f, 27);
        Register(Liteyny, 9.95f, 25);
        Register(Volodarsky with { StartLat = 59.8766200, StartLon = 30.4489100,
            Ways = [.. Volodarsky.Ways, 770630904, 53796630, 157076917, 157076927, 23084400, 53797598] },
            14.05f, 22, city.ToLocal(59.877677, 30.453003));
        Register(Palace, 7.28f, 22);
        Register(Blagoveshchensky, 7.16f, 26);
        Register(Trinity, 7.95f, 30);
        Register(Bolsheokhtinsky, 9.70f, 24);
        Register(Obukhovsky with { StartLat = 59.8536446, StartLon = 30.4848800, EndLat = 59.8548070, EndLon = 30.5058600 },
            32.62f, 51, city.ToLocal(59.8541667, 30.4936111));
        return grades;

        void Register(Site site, float deckAboveWater, float crestWidth, Vector3? channelCenter = null)
        {
            if (!Array.Exists(site.Ways, ways.Contains)) return;
            var start = city.ToLocal(site.StartLat, site.StartLon);
            var end = city.ToLocal(site.EndLat, site.EndLon);
            var axis = (end - start).Normalized();
            var peak = channelCenter ?? start.Lerp(end, .5f);
            var water = terrain.At(peak.X, peak.Z) - cache.Datum - .4f;
            var grade = new RoadGrade(start, axis, start.DistanceTo(end), (peak - start).Dot(axis),
                water + deckAboveWater - .14f, crestWidth);
            foreach (var way in site.Ways)
                if (ways.Contains(way)) grades.Add(way, grade);
        }
    }
}
