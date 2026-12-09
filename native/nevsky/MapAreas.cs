using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed record MapArea(string Key, long Id, Dictionary<string, string> Tags, Vector3[] Outer, Vector3[][] Holes)
{
    internal MapEntrance[] Entrances { get; init; } = [];
    internal Rect2 Bounds { get; } = Outer.Aggregate(new Rect2(Flat(Outer[0]), Vector2.Zero), (bounds, p) => bounds.Expand(Flat(p)));
    internal string Tag(string key) => Tags.GetValueOrDefault(key, "");
    internal bool Contains(Vector3 point) => Bounds.HasPoint(Flat(point)) && Inside(Outer, point) && Holes.All(ring => !Inside(ring, point));

    internal static bool Inside(Vector3[] ring, Vector3 p)
    {
        var inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            var a = ring[j]; var b = ring[i];
            if ((a.Z > p.Z) != (b.Z > p.Z) && p.X < (b.X - a.X) * (p.Z - a.Z) / (b.Z - a.Z) + a.X)
                inside = !inside;
        }
        return inside;
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}

internal readonly record struct MapEntrance(Vector3 Position, bool Shop);

internal static class MapAreas
{
    private readonly record struct Ring(Vector3[] Positions, MapEntrance[] Entrances);
    internal static IEnumerable<(Vector3 A, Vector3 B, Vector3 C, Vector3 D)> GroundSlices(MapArea area, Rect2 bounds)
    {
        var edges = new List<(Vector3 A, Vector3 B)>();
        var rings = area.Holes.Prepend(area.Outer);
        var cuts = new SortedSet<float> { bounds.Position.Y, bounds.End.Y };
        foreach (var ring in rings)
        for (var i = 0; i < ring.Length; i++)
        {
            var a = ring[i]; var b = ring[(i + 1) % ring.Length];
            if (a.Z > b.Z) (a, b) = (b, a);
            if (b.Z <= bounds.Position.Y || a.Z >= bounds.End.Y || b.Z - a.Z < .0001f) continue;
            edges.Add((a, b));
            cuts.Add(Math.Max(a.Z, bounds.Position.Y));
            cuts.Add(Math.Min(b.Z, bounds.End.Y));
        }
        var z = cuts.ToArray();
        var crossings = new List<(Vector3 A, Vector3 B)>();
        for (var i = 1; i < z.Length; i++)
        {
            var near = z[i - 1]; var far = z[i]; var middle = (near + far) / 2;
            crossings.Clear();
            foreach (var edge in edges)
                if (edge.A.Z < middle && edge.B.Z > middle) crossings.Add(edge);
            crossings.Sort((a, b) => At(a, middle).CompareTo(At(b, middle)));
            for (var j = 1; j < crossings.Count; j += 2)
            {
                var left = crossings[j - 1]; var right = crossings[j];
                yield return (new Vector3(At(left, near), 0, near), new Vector3(At(right, near), 0, near),
                    new Vector3(At(right, far), 0, far), new Vector3(At(left, far), 0, far));
            }
        }

        static float At((Vector3 A, Vector3 B) edge, float z) =>
            Mathf.Lerp(edge.A.X, edge.B.X, (z - edge.A.Z) / (edge.B.Z - edge.A.Z));
    }

    internal static IEnumerable<MapArea> Read(IReadOnlyDictionary<long, MapPoint> points, IReadOnlyDictionary<long, MapWay> ways,
        IEnumerable<MapRelation> relations)
    {
        var members = new HashSet<long>();
        foreach (var relation in relations.OrderBy(r => r.Id))
        {
            if (relation.Tags.GetValueOrDefault("type") != "multipolygon" || !IsArea(relation.Tags)) continue;
            var outer = Rings(relation.Members.Where(m => m.Type == "way" && m.Role != "inner"));
            if (outer.Count == 0) continue;
            var inner = Rings(relation.Members.Where(m => m.Type == "way" && m.Role == "inner"));
            foreach (var member in relation.Members.Where(m => m.Type == "way" && m.Role != "inner")) members.Add(member.Ref);
            for (var i = 0; i < outer.Count; i++)
            {
                var ring = outer[i];
                var holes = inner.Where(hole => MapArea.Inside(ring.Positions, hole.Positions[0])).ToArray();
                yield return new MapArea($"relation/{relation.Id}/{i}", relation.Id, relation.Tags, ring.Positions,
                    holes.Select(hole => hole.Positions).ToArray())
                    { Entrances = [.. ring.Entrances, .. holes.SelectMany(hole => hole.Entrances)] };
            }
        }
        foreach (var way in ways.Values)
        {
            if (way.Nodes.Length < 4 || way.Nodes[0] != way.Nodes[^1] || members.Contains(way.Id) || !IsArea(way.Tags)) continue;
            if (Positions(way.Nodes) is { } ring)
                yield return new MapArea($"way/{way.Id}", way.Id, way.Tags, ring.Positions, []) { Entrances = ring.Entrances };
        }

        Ring? Positions(IReadOnlyList<long> ring)
        {
            if (ring.Count < 4 || ring[0] != ring[^1]) return null;
            var positions = new Vector3[ring.Count - 1];
            List<MapEntrance>? entrances = null;
            for (var i = 0; i < positions.Length; i++)
            {
                if (!points.TryGetValue(ring[i], out var item)) return null;
                positions[i] = item.Position;
                if (item.Entrance is { } kind)
                    (entrances ??= []).Add(new MapEntrance(item.Position, kind is "shop" or "restaurant"));
            }
            return new Ring(positions, entrances?.ToArray() ?? []);
        }

        List<Ring> Rings(IEnumerable<MapMember> input)
        {
            var remaining = input.Select(m => ways.GetValueOrDefault(m.Ref)?.Nodes).OfType<long[]>()
                .Where(row => row.Length >= 2).ToList();
            var result = new List<Ring>();
            while (remaining.Count != 0)
            {
                var chain = new List<long>(remaining[0]);
                remaining.RemoveAt(0);
                while (chain[0] != chain[^1])
                {
                    var tail = chain[^1];
                    var joint = remaining.FindIndex(row => row[0] == tail || row[^1] == tail);
                    if (joint < 0) break;
                    var row = remaining[joint];
                    remaining.RemoveAt(joint);
                    chain.AddRange(row[0] == tail ? row.Skip(1) : row.Reverse().Skip(1));
                }
                if (Positions(chain) is { } ring) result.Add(ring);
            }
            return result;
        }
    }

    private static bool IsArea(Dictionary<string, string> tags) =>
        tags.GetValueOrDefault("amenity") == "fuel" ||
        tags.GetValueOrDefault("building", "") is not ("" or "no") || tags.GetValueOrDefault("building:part", "") is not ("" or "no") ||
        tags.GetValueOrDefault("natural") is "water" or "wood" || tags.GetValueOrDefault("waterway") == "riverbank" ||
        tags.GetValueOrDefault("landuse") is "reservoir" or "basin" or "grass" or "forest" or "recreation_ground" or "meadow" ||
        tags.GetValueOrDefault("leisure") is "park" or "playground" or "pitch" || tags.GetValueOrDefault("railway") == "platform" ||
        tags.GetValueOrDefault("public_transport") == "platform" || tags.GetValueOrDefault("place") == "square" ||
        tags.ContainsKey("area:highway") || tags.GetValueOrDefault("highway") == "pedestrian" && tags.GetValueOrDefault("area") == "yes" ||
        tags.GetValueOrDefault("man_made") is "tower" or "lighthouse" or "water_tower" or "ship" || StreamShips.IsShip(tags);
}
