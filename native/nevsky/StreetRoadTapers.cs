using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial class StreetMapBuilder
{
    private sealed class RoadTapers
    {
        private readonly Dictionary<(long Way, bool End), Taper> tapers = new();
        private readonly Dictionary<(long Way, bool End), Vector3> normals = new();

        private readonly record struct End(RoadPlan Road, bool Last)
        {
            internal long Node => Road.Way.Nodes[Last ? ^1 : 0];
            internal Vector3 Inward => Last ? Road.Points[^2] - Road.Points[^1] : Road.Points[1] - Road.Points[0];
        }

        internal sealed record Taper(long Other, StreamLanes Lanes, float Reach, int[] Boundaries,
            bool ForwardLeft, bool BackwardLeft, bool LaneMerge = true);

        internal static RoadTapers Find(IEnumerable<RoadPlan> plans, Func<RoadPlan, bool, float> height)
        {
            var result = new RoadTapers();
            var ends = plans.Where(road => road.Station[^1] >= .8f && road.Way.Nodes[0] != road.Way.Nodes[^1] &&
                road.Way.Tag("junction") is not ("roundabout" or "circular"))
                .SelectMany(road => new[] { new End(road, false), new End(road, true) }).ToLookup(end => end.Node);
            foreach (var group in ends)
            foreach (var wide in group)
            {
                var matches = group.Where(other => Continues(wide, other, group.Count() == 2)).Take(2).ToArray();
                if (matches.Length != 1) continue;
                var narrow = matches[0];
                var source = wide.Road.Lanes;
                var target = narrow.Road.Lanes;
                if (source.SingleOneWay && target.SingleOneWay)
                {
                    var difference = target.PavedWidth - source.PavedWidth;
                    if (source.CanVaryPavedWidth && Math.Abs(difference) > .05f &&
                        (difference > 0 || !target.CanVaryPavedWidth) && ConnectedAtSameLevel())
                    {
                        var span = Math.Min(wide.Road.Station[^1], Math.Clamp(10 * Math.Abs(difference), 20, 72));
                        result.tapers[(wide.Road.Way.Id, wide.Last)] = new Taper(narrow.Road.Way.Id,
                            source with { PavedWidth = target.PavedWidth }, span, [], false, false, LaneMerge: false);
                        result.SetNormals(wide, narrow);
                    }
                    continue;
                }
                if (source.Total <= target.Total || source.Estimated || target.Estimated || source.Shared || target.Shared) continue;
                if (!ConnectedAtSameLevel()) continue;
                if (wide.Last == narrow.Last)
                    target = target with { Forward = target.Backward, Backward = target.Forward, OneWay = -target.OneWay };
                if (source.OneWay != target.OneWay || source.Forward < target.Forward || source.Backward < target.Backward ||
                    source.Travels(false) != target.Travels(false) || source.Travels(true) != target.Travels(true)) continue;

                var forwardLeft = DropsLeft(wide.Road.Way, source.OneWay, reverse: false);
                var backwardLeft = DropsLeft(wide.Road.Way, source.OneWay, reverse: true);
                var boundaries = Enumerable.Range(0, source.Total + 1).Select(MapBoundary).ToArray();
                var reach = Math.Min(wide.Road.Station[^1], Math.Clamp(12f * (source.Total - target.Total) + 22, 34, 72));
                result.tapers[(wide.Road.Way.Id, wide.Last)] = new Taper(narrow.Road.Way.Id, target, reach, boundaries, forwardLeft, backwardLeft);

                result.SetNormals(wide, narrow);

                bool ConnectedAtSameLevel() => group.Count(other => Continues(narrow, other, group.Count() == 2)) == 1 &&
                    Math.Abs(height(wide.Road, wide.Last) - height(narrow.Road, narrow.Last)) <= .25f;

                int MapBoundary(int i)
                {
                    if (i == 0) return 0;
                    if (i == source.Total) return target.Total;
                    if (source.Backward > 0 && i <= source.Backward)
                        return Math.Clamp(i - (backwardLeft ? 0 : source.Backward - target.Backward), 0, target.Backward);
                    if (source.BothWays > 0 && i <= source.Backward + source.BothWays)
                        return target.Backward + (int)Math.Round((i - source.Backward) * target.BothWays / (double)source.BothWays);
                    return target.Backward + target.BothWays + Math.Clamp(i - source.Backward - source.BothWays -
                        (forwardLeft ? source.Forward - target.Forward : 0), 0, target.Forward);
                }
            }
            foreach (var end in ends.SelectMany(group => group).Where(end => !end.Last))
            {
                var way = end.Road.Way.Id;
                if (!result.tapers.TryGetValue((way, false), out var start) || !result.tapers.TryGetValue((way, true), out var finish)) continue;
                var usable = end.Road.Station[^1] / (start.Reach + finish.Reach);
                if (usable >= 1) continue;
                result.tapers[(way, false)] = start with { Reach = start.Reach * usable };
                result.tapers[(way, true)] = finish with { Reach = finish.Reach * usable };
            }
            return result;
        }

        private void SetNormals(End first, End second)
        {
            var firstSide = Lateral(Vector3.Zero, first.Inward) * (first.Last ? -1 : 1);
            var secondSide = Lateral(Vector3.Zero, second.Inward) * (first.Last ? 1 : -1);
            var shared = (firstSide + secondSide).Normalized();
            shared /= Math.Max(.7f, shared.Dot(firstSide));
            normals[(first.Road.Way.Id, first.Last)] = shared;
            normals[(second.Road.Way.Id, second.Last)] = first.Last == second.Last ? -shared : shared;
        }

        private static bool Continues(End a, End b, bool onlyPair)
        {
            if (a.Road == b.Road) return false;
            var name = a.Road.Way.Tag("name");
            var route = a.Road.Way.Tag("ref");
            var flipped = a.Last == b.Last;
            var sameName = (name.Length > 0 || onlyPair) && b.Road.Way.Tag("name") == name;
            var sameRoute = route.Length > 0 && b.Road.Way.Tag("ref") == route;
            var sameClass = a.Road.Way.Tag("highway") == b.Road.Way.Tag("highway");
            var single = a.Road.Lanes.SingleOneWay && b.Road.Lanes.SingleOneWay;
            var portal = onlyPair && single && a.Road.Tunnel != b.Road.Tunnel;
            return ((sameName || sameRoute) && (sameClass || single) || portal) &&
                a.Road.Lanes.Travels(false) == b.Road.Lanes.Travels(flipped) &&
                a.Road.Lanes.Travels(true) == b.Road.Lanes.Travels(!flipped) &&
                Flat(a.Inward).Normalized().Dot(Flat(b.Inward).Normalized()) < -.92f;
        }

        private static bool DropsLeft(MapWay way, int oneway, bool reverse)
        {
            var tag = way.Tag(reverse ? "turn:lanes:backward" : "turn:lanes:forward");
            if (tag.Length == 0 && oneway == (reverse ? -1 : 1)) tag = way.Tag("turn:lanes");
            return tag.Split('|')[0].Split(';').Contains("merge_to_right");
        }

        internal Taper? AtEnd(RoadPlan road, bool end) => tapers.GetValueOrDefault((road.Way.Id, end));

        internal bool Covers(RoadPlan road, int index, bool laneMergesOnly = false) =>
            (AtEnd(road, false) is { } start && (!laneMergesOnly || start.LaneMerge) && road.Station[index - 1] < start.Reach) ||
            (AtEnd(road, true) is { } end && (!laneMergesOnly || end.LaneMerge) && road.Station[^1] - road.Station[index] < end.Reach);

        internal (Taper? Taper, float Blend) At(RoadPlan road, float station)
        {
            if (AtEnd(road, false) is { } start && station < start.Reach)
                return (start, Smoother(1 - station / start.Reach));
            var remaining = road.Station[^1] - station;
            return AtEnd(road, true) is { } end && remaining < end.Reach
                ? (end, Smoother(1 - remaining / end.Reach)) : (null, 0);
        }

        internal float PavementWidth(RoadPlan road, float station)
        {
            var (taper, blend) = At(road, station);
            return taper == null ? road.Lanes.PavedWidth : Mathf.Lerp(road.Lanes.PavedWidth, taper.Lanes.PavedWidth, blend);
        }

        internal Vector3 Normal(RoadPlan road, int index, Vector3 normal)
        {
            if (index == 0 || index == road.Points.Length - 1)
                return normals.GetValueOrDefault((road.Way.Id, index != 0), normal);
            return normal;
        }
    }
}
