using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

internal sealed partial class StreetMapBuilder
{
    private sealed record RoadPlan(MapWay Way, Vector3[] Points, float[] Station, StreamLanes Lanes, bool Bridge, bool Tunnel);

    private static RoadPlan Plan(MapWay way, IReadOnlyList<MapPoint> nodes)
    {
        var points = nodes.Select(n => n.Position).ToArray();
        var stations = new float[points.Length];
        for (int i = 1; i < points.Length; i++) stations[i] = stations[i - 1] + Flat(points[i]).DistanceTo(Flat(points[i - 1]));
        return new RoadPlan(way, points, stations, StreamLanes.Read(way), way.Tag("bridge") is not ("" or "no"),
            way.Tag("tunnel") is not ("" or "no" or "building_passage"));
    }

    private Vector3[] Profile(RoadPlan road, int i, Func<float, float, float> terrain, RoadLevels? correction = null)
    {
        var a = road.Points[i - 1]; var b = road.Points[i];
        var distance = road.Station[i] - road.Station[i - 1];
        var span = road.Station[^1];
        var count = Math.Clamp(Mathf.CeilToInt(distance / (road.Bridge || road.Tunnel || correction?.Covered(road) == true ? 2.5f : 12)), 1, 256);
        var points = new Vector3[count + 1];
        for (var j = 0; j <= count; j++)
        {
            var t = j / (float)count;
            var p = a.Lerp(b, t);
            var station = road.Station[i - 1] + t * distance;
            var h = terrain(p.X, p.Z);
            if (road.Bridge || road.Tunnel)
            {
                var first = road.Points[0]; var last = road.Points[^1];
                var start = terrain(first.X, first.Z); var end = terrain(last.X, last.Z);
                var level = Mathf.Lerp(start, end, station / Math.Max(1, span));
                var ramp = Math.Min(span * .40f, 90);
                var rise = road.Tunnel ? -Math.Min(6.5f, ramp * .24f / 1.875f) :
                    Math.Min(6.5f, ramp * .08f / 1.875f);
                h = level + rise * Smoother(Math.Min(station, span - station) / Math.Max(.1f, ramp));
            }
            var elevated = h + .14f + (correction?.Lift(road, station) ?? 0);
            p.Y = city.NearOriginalMap(p, 120) ? city.BlendRoadHeight(road.Way.Id, p, elevated) : elevated;
            points[j] = p;
        }
        return points;
    }

    private static float Smoother(float value)
    {
        var t = Math.Clamp(value, 0, 1);
        return t * t * t * (t * (t * 6 - 15) + 10);
    }

    internal (RoadInfo[] Roads, StreamTurnRules Rules) RoadNetwork(Vector3 center, float radius, CancellationToken token)
    {
        var points = new Dictionary<long, MapPoint>();
        var ways = new Dictionary<long, MapWay>();
        var relations = new Dictionary<long, MapRelation>();
        var area = new Rect2(Flat(center) - Vector2.One * radius, Vector2.One * (radius * 2));
        var northWest = cache.Source(new Vector3(area.Position.X, 0, area.Position.Y));
        var southEast = cache.Source(new Vector3(area.End.X, 0, area.End.Y));
        for (var x = northWest.X; x <= southEast.X; x++)
        for (var z = northWest.Y; z <= southEast.Y; z++)
        {
            token.ThrowIfCancellationRequested();
            var id = new TileId(x, z);
            if (!cache.Contains(id)) continue;
            var tile = cache.Read(id);
            foreach (var way in tile.Ways)
            {
                if (ways.ContainsKey(way.Id) || !IsMotorRoad(way) || way.Nodes.Length < 2) continue;
                if (!way.Nodes.All(tile.Points.ContainsKey)) continue;
                var nodes = way.Nodes.Select(n => tile.Points[n]).ToArray();
                if (!nodes.Any(n => area.Grow(120).HasPoint(Flat(n.Position)))) continue;
                ways.Add(way.Id, way);
                foreach (var node in nodes) points.TryAdd(node.Id, node);
            }
            foreach (var relation in tile.Relations)
                if (relation.Tags.GetValueOrDefault("type") == "restriction") relations.TryAdd(relation.Id, relation);
        }

        var segments = new List<RoadSegment>();
        var plans = ways.Values.Select(way => Plan(way, way.Nodes.Select(id => points[id]).ToArray())).ToArray();
        var levels = RoadLevels.Find(this, plans, Height);
        foreach (var plan in plans)
        {
            token.ThrowIfCancellationRequested();
            var nodes = plan.Way.Nodes.Select(id => points[id]).ToArray();
            for (var i = 1; i < nodes.Length; i++)
            {
                var a = nodes[i - 1]; var b = nodes[i];
                if (plan.Station[i] - plan.Station[i - 1] < .8f || !area.HasPoint(Flat(a.Position)) || !area.HasPoint(Flat(b.Position))) continue;
                segments.Add(new RoadSegment(plan.Way, i - 1, a.Id, b.Id, plan.Lanes, plan.Bridge,
                    plan.Tunnel || levels.Covered(plan), Profile(plan, i, Height, levels)));
            }
        }
        var rules = StreamTurnRules.Read(relations.Values);
        return (BuildRoads(segments, points, rules.Nodes), rules);

        float Height(float x, float z)
        {
            if (cache.Terrain is { } terrain) return terrain.At(x, z, road: true) - cache.Datum;
            var id = cache.Source(new Vector3(x, 0, z));
            return cache.Contains(id) ? cache.Read(id).Elevation(x, z) - cache.Datum : 0;
        }
    }
}
