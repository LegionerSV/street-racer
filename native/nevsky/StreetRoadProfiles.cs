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
        bool corrected = true, bool dense = false)
    {
        var a = road.Points[i - 1]; var b = road.Points[i];
        var distance = road.Station[i] - road.Station[i - 1];
        var structure = road.Bridge || road.Tunnel;
        var count = Math.Clamp(Mathf.CeilToInt(distance / (dense || structure || corrected && levels.NeedsDenseProfile(road, i) ? 2.5f : 12)), 1, 256);
        var points = new Vector3[count + 1];
        for (var j = 0; j <= count; j++)
        {
            var t = j / (float)count;
            var p = a.Lerp(b, t);
            var station = road.Station[i - 1] + t * distance;
            var h = structure ? levels.StructureHeight(road, station) :
                levels.SurfaceHeight(road, station, p, terrain(p.X, p.Z));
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

    private RoadLevels SolveRoadLevels(IEnumerable<RoadPlan> local, CancellationToken token)
    {
        var plans = local.ToDictionary(plan => plan.Way.Id);
        var structures = new Queue<RoadPlan>(plans.Values.Where(plan => plan.Bridge || plan.Tunnel));
        var inspected = new HashSet<long>();
        var sources = new Dictionary<TileId, (MapTile Tile, ILookup<long, MapWay> Connections)>();
        var tunnelEnds = new Dictionary<long, Vector3>();
        while (structures.TryDequeue(out var structure))
        {
            token.ThrowIfCancellationRequested();
            if (structure.Tunnel)
            {
                tunnelEnds.TryAdd(structure.Way.Nodes[0], structure.Points[0]);
                tunnelEnds.TryAdd(structure.Way.Nodes[^1], structure.Points[^1]);
            }
            for (var i = 0; i < structure.Points.Length; i++)
            {
                var node = structure.Way.Nodes[i];
                if (!inspected.Add(node)) continue;
                if (SourceRoads(cache.Source(structure.Points[i])) is not { } source) continue;
                foreach (var way in source.Connections[node])
                {
                    if (ReadPlan(way, source.Tile) is not { } plan) continue;
                    if (plan.Bridge || plan.Tunnel) structures.Enqueue(plan);
                }
            }
        }
        foreach (var (node, point) in tunnelEnds)
        {
            if (SourceRoads(cache.Source(point)) is not { } source || !source.Connections[node].Any(IsSurfaceRoad)) continue;
            var reach = Vector3.One * RoadLevels.ApproachReach;
            var northWest = cache.Source(point - reach);
            var southEast = cache.Source(point + reach);
            var bounds = new Rect2(Flat(point - reach), Flat(reach * 2));
            for (var x = northWest.X; x <= southEast.X; x++)
            for (var y = northWest.Y; y <= southEast.Y; y++)
            {
                token.ThrowIfCancellationRequested();
                if (SourceRoads(new TileId(x, y)) is not { } neighbor) continue;
                foreach (var way in neighbor.Tile.Ways)
                {
                    if (plans.ContainsKey(way.Id) || !IsSurfaceRoad(way) || !IsMotorRoad(way) ||
                        way.Nodes.Length < 2 || !way.Nodes.All(neighbor.Tile.Points.ContainsKey)) continue;
                    var nodes = way.Nodes.Select(key => neighbor.Tile.Points[key]).ToArray();
                    var limits = nodes.Aggregate(new Rect2(Flat(nodes[0].Position), Vector2.Zero),
                        (rect, mapPoint) => rect.Expand(Flat(mapPoint.Position)));
                    if (limits.Grow(1).Intersects(bounds)) plans.Add(way.Id, Plan(way, nodes));
                }
            }
        }
        return RoadLevels.Find(plans.Values, RoadHeight, NevaBridgeArt.RoadGrades(city, cache, plans.Keys.ToHashSet()));

        RoadPlan? ReadPlan(MapWay way, MapTile tile)
        {
            if (plans.ContainsKey(way.Id) || !way.Nodes.All(tile.Points.ContainsKey)) return null;
            var plan = Plan(way, way.Nodes.Select(key => tile.Points[key]).ToArray());
            plans.Add(way.Id, plan);
            return plan;
        }

        (MapTile Tile, ILookup<long, MapWay> Connections)? SourceRoads(TileId id)
        {
            if (sources.TryGetValue(id, out var source)) return source;
            if (!cache.Contains(id)) return null;
            var tile = cache.Read(id);
            var connections = tile.Ways.Where(way => IsMotorRoad(way) && way.Nodes.Length >= 2)
                .SelectMany(way => way.Nodes.Select(key => (Node: key, Way: way)))
                .ToLookup(link => link.Node, link => link.Way);
            return sources[id] = (tile, connections);
        }

        static bool IsSurfaceRoad(MapWay way) => way.Tag("bridge") is "" or "no" &&
            way.Tag("tunnel") is "" or "no" or "building_passage";
    }

    private float RoadHeight(float x, float z)
    {
        if (cache.Terrain is { } terrain) return terrain.At(x, z, road: true) - cache.Datum;
        var id = cache.Source(new Vector3(x, 0, z));
        if (!cache.Contains(id)) return 0;
        var tile = cache.Read(id);
        var height = tile.Elevation(x, z) * 2 + tile.Elevation(x - 8, z) + tile.Elevation(x + 8, z) +
            tile.Elevation(x, z - 8) + tile.Elevation(x, z + 8);
        return height / 6 - cache.Datum;
    }

    private RoadTapers FindRoadTapers(IEnumerable<RoadPlan> plans, RoadLevels levels) => RoadTapers.Find(plans, (road, end) =>
        end ? Profile(road, road.Points.Length - 1, RoadHeight, levels)[^1].Y : Profile(road, 1, RoadHeight, levels)[0].Y);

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
        var levels = SolveRoadLevels(plans, token);
        var tapers = FindRoadTapers(plans, levels);
        foreach (var plan in plans)
        {
            token.ThrowIfCancellationRequested();
            var nodes = plan.Way.Nodes.Select(id => points[id]).ToArray();
            for (var i = 1; i < nodes.Length; i++)
            {
                var a = nodes[i - 1]; var b = nodes[i];
                if (plan.Station[i] - plan.Station[i - 1] < .8f || !area.HasPoint(Flat(a.Position)) || !area.HasPoint(Flat(b.Position))) continue;
                segments.Add(new RoadSegment(plan, i - 1, Profile(plan, i, RoadHeight, levels, dense: tapers.Covers(plan, i))));
            }
        }
        var rules = StreamTurnRules.Read(relations.Values);
        return (BuildRoads(segments, points, rules.Nodes, tapers), rules);
    }
}
