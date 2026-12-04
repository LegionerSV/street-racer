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

    private static Vector3[] Profile(RoadPlan road, int i, Func<float, float, float> terrain, RoadLevels levels,
        bool corrected = true)
    {
        var a = road.Points[i - 1]; var b = road.Points[i];
        var distance = road.Station[i] - road.Station[i - 1];
        var structure = road.Bridge || road.Tunnel;
        var count = Math.Clamp(Mathf.CeilToInt(distance / (structure || corrected && levels.HasCut(road, i) ? 2.5f : 12)), 1, 256);
        var points = new Vector3[count + 1];
        for (var j = 0; j <= count; j++)
        {
            var t = j / (float)count;
            var p = a.Lerp(b, t);
            var station = road.Station[i - 1] + t * distance;
            var h = structure ? levels.StructureHeight(road, station) : terrain(p.X, p.Z);
            p.Y = h + .14f + (corrected ? levels.Lift(road, i, t) : 0);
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
        var context = area.Grow(RoadLevels.ApproachReach);
        var northWest = cache.Source(new Vector3(context.Position.X, 0, context.Position.Y));
        var southEast = cache.Source(new Vector3(context.End.X, 0, context.End.Y));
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
                var limits = nodes.Aggregate(new Rect2(Flat(nodes[0].Position), Vector2.Zero),
                    (bounds, node) => bounds.Expand(Flat(node.Position)));
                if (!limits.Grow(1).Intersects(context)) continue;
                ways.Add(way.Id, way);
                foreach (var node in nodes) points.TryAdd(node.Id, node);
            }
            foreach (var relation in tile.Relations)
                if (relation.Tags.GetValueOrDefault("type") == "restriction") relations.TryAdd(relation.Id, relation);
        }

        var segments = new List<RoadSegment>();
        var plans = ways.Values.Select(way => Plan(way, way.Nodes.Select(id => points[id]).ToArray())).ToArray();
        var levels = RoadLevels.Find(plans, Height);
        foreach (var plan in plans)
        {
            token.ThrowIfCancellationRequested();
            var nodes = plan.Way.Nodes.Select(id => points[id]).ToArray();
            for (var i = 1; i < nodes.Length; i++)
            {
                var a = nodes[i - 1]; var b = nodes[i];
                if (plan.Station[i] - plan.Station[i - 1] < .8f || !area.HasPoint(Flat(a.Position)) || !area.HasPoint(Flat(b.Position))) continue;
                segments.Add(new RoadSegment(plan.Way, i - 1, a.Id, b.Id, plan.Lanes, plan.Bridge,
                    plan.Tunnel, Profile(plan, i, Height, levels)));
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
