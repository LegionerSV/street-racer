using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial class StreetMapBuilder
{
    internal readonly record struct FuelStyle(string Name, Color Fascia, Color Accent);
    private readonly record struct FuelSite(string Key, Vector3 Point, string Brand, MapArea? Area);

    internal static FuelStyle FuelAppearance(string brand)
    {
        var caption = new string(brand.Trim().Where(c => !char.IsControl(c)).Take(22).ToArray());
        var name = caption.ToUpperInvariant();
        if (name.StartsWith("АЗС ", StringComparison.Ordinal)) name = name[4..];
        return name switch
        {
            "TEBOIL" or "ТЕБОЙЛ" => new("Teboil", new Color("#234892"), new Color("#b92831")),
            _ when name.StartsWith("ЛУКОЙЛ", StringComparison.Ordinal) || name.StartsWith("LUKOIL", StringComparison.Ordinal) =>
                new("Лукойл", new Color("#bd232d"), new Color("#a8202b")),
            _ when name.StartsWith("РОСНЕФТЬ", StringComparison.Ordinal) || name.StartsWith("ROSNEFT", StringComparison.Ordinal) =>
                new("Роснефть", new Color("#2f302f"), new Color("#b57814")),
            _ when name.StartsWith("ГАЗПРОМНЕФТЬ", StringComparison.Ordinal) || name.StartsWith("GAZPROM NEFT", StringComparison.Ordinal) =>
                new("Газпромнефть", new Color("#1663a0"), new Color("#ad541f")),
            _ when name.StartsWith("ТАТНЕФТЬ", StringComparison.Ordinal) || name.StartsWith("TATNEFT", StringComparison.Ordinal) =>
                new("Татнефть", new Color("#2c6950"), new Color("#49772f")),
            "SHELL" or "ШЕЛЛ" => new("Shell", new Color("#b02a21"), new Color("#ac7210")),
            _ => new(caption.Length > 0 ? caption : "АЗС", new Color("#52636a"), new Color("#42585f"))
        };
    }

    private static HashSet<string> AddFuelStations(MapArea[] areas, IEnumerable<MapPoint> points,
        IReadOnlyDictionary<long, MapWay> ways, StreamRoadside roadside, Rect2 block, Func<Vector3, float> ground,
        StreamJunctions.Crossing[] crossings, MeshTriangles structures, MeshTriangles paving, List<StreetProp> props)
    {
        var replaced = new HashSet<string>();
        var stations = areas.Where(area => area.Tag("amenity") == "fuel")
            .Select(area => new FuelSite(area.Key, World(area.Bounds.GetCenter()), FirstName(area), area)).ToList();
        foreach (var point in points.Where(point => point.FuelBrand != null && block.Grow(42).HasPoint(Flat(point.Position))))
            if (!stations.Any(site => site.Area?.Bounds.Grow(1.5f).HasPoint(Flat(point.Position)) == true))
                stations.Add(new FuelSite($"node/{point.Id}", point.Position, point.FuelBrand!, null));
        if (stations.Count == 0) return replaced;

        var hardObstacles = areas.Where(area => IsBuilding(area) && !StreamFacades.RoofOnly(area) || IsWater(area)).ToArray();
        var withCanopy = new HashSet<string>();
        foreach (var roof in areas.Where(StreamFacades.RoofOnly))
        {
            var center = World(roof.Bounds.GetCenter());
            var match = stations.Select(site => (Site: site, Distance: RoofDistance(site, roof, center)))
                .Where(item => item.Distance <= 8).OrderBy(item => item.Distance).FirstOrDefault();
            if (match.Site.Key == null || !TryDrawCanopy(roof, match.Site)) continue;
            replaced.Add(roof.Key);
            withCanopy.Add(match.Site.Key);
        }

        foreach (var site in stations.Where(site => !withCanopy.Contains(site.Key)))
        {
            var access = roadside.Around(site.Point, 18).Where(road => !road.Bridge && !road.Tunnel &&
                    ways.GetValueOrDefault(road.Way)?.Tag("highway") == "service")
                .OrderBy(road => Flat(road.Nearest(site.Point) - site.Point).LengthSquared()).FirstOrDefault();
            if (access.Way == 0 || Flat(access.Nearest(site.Point) - site.Point).Length() > 13) continue;
            var along = World(access.Line.Normalized());
            var across = along.Cross(Vector3.Up);
            var center = site.Point;
            var outline = new[] { center - along * 5 - across * 3, center + along * 5 - across * 3,
                center + along * 5 + across * 3, center - along * 5 + across * 3 };
            if (site.Area != null && !outline.All(site.Area.Contains) ||
                outline.Append(center).Any(p => hardObstacles.Any(area => area.Contains(p)) || roadside.Occupied(p, .4f)))
                continue;
            TryDrawCanopy(new MapArea(site.Key, 0, [], outline, []), site);
        }
        return replaced;

        static Vector3 World(Vector2 point) => new(point.X, 0, point.Y);

        static string FirstName(MapArea area) =>
            new[] { area.Tag("brand"), area.Tag("name"), area.Tag("operator") }.FirstOrDefault(name => name.Length > 0) ?? "";

        static float RoofDistance(FuelSite site, MapArea roof, Vector3 center)
        {
            if (site.Area == null)
                return roof.Contains(site.Point) ? 0 : Flat(center - site.Point).Length();
            if (site.Area.Key == roof.Key || site.Area.Contains(center)) return 0;
            if (!site.Area.Bounds.Grow(2.4f).Intersects(roof.Bounds)) return float.PositiveInfinity;
            var footprint = site.Area.Outer;
            return roof.Outer.Min(point => footprint.Select((a, i) => Geometry2D.GetClosestPointToSegment(
                    Flat(point), Flat(a), Flat(footprint[(i + 1) % footprint.Length]))).Min(p => p.DistanceTo(Flat(point))));
        }

        bool TryDrawCanopy(MapArea roof, FuelSite site)
        {
            var axis = roof.Outer.Select((a, i) => Flat(roof.Outer[(i + 1) % roof.Outer.Length] - a))
                .MaxBy(edge => edge.LengthSquared()).Normalized();
            if (axis == Vector2.Zero) return false;
            var sideways = new Vector2(axis.Y, -axis.X);
            var stationsAlong = roof.Outer.Select(point => Flat(point).Dot(axis)).ToArray();
            var stationsAcross = roof.Outer.Select(point => Flat(point).Dot(sideways)).ToArray();
            var length = stationsAlong.Max() - stationsAlong.Min();
            var width = stationsAcross.Max() - stationsAcross.Min();
            if (length is < 4 or > 65 || width is < 3 or > 40) return false;
            if (!roof.Bounds.Grow(3).Intersects(block)) return true;

            var along = World(axis);
            var across = World(sideways);
            var origin = along * ((stationsAlong.Min() + stationsAlong.Max()) / 2) +
                across * ((stationsAcross.Min() + stationsAcross.Max()) / 2);
            var altitude = ground(origin);
            var y = altitude + Math.Clamp(Number(roof.Tag("min_height"), 4.65f), 3.8f, 7.5f);
            var look = FuelAppearance(site.Brand);
            structures.Paint(new Color("#dadbd4"));
            foreach (var (a, b, c, d) in MapAreas.GroundSlices(roof, block))
            {
                var ceiling = y + .49f;
                structures.ClipQuad(a with { Y = ceiling }, d with { Y = ceiling }, c with { Y = ceiling }, b with { Y = ceiling }, block);
                structures.ClipPolygon([a with { Y = y }, b with { Y = y }, c with { Y = y }, d with { Y = y }], block, top: false);
            }

            var fascia = roof.Outer.Select((a, i) => (From: a, To: roof.Outer[(i + 1) % roof.Outer.Length]))
                .OrderByDescending(edge => Flat(edge.From - edge.To).LengthSquared()).First();
            foreach (var ring in roof.Holes.Prepend(roof.Outer))
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Length];
                Band(a, b, y, y + .055f, new Color("#bfc4c1"));
                Band(a, b, y + .055f, y + .444f, look.Fascia);
                Band(a, b, y + .444f, y + .49f, new Color("#e5e6db"));
            }
            var direction = ((fascia.To - fascia.From) with { Y = 0 }).Normalized();
            var front = direction.Cross(Vector3.Up);
            var middle = fascia.From.Lerp(fascia.To, .48f) with { Y = y + .254f };
            if (roof.Contains(middle + front * .20f)) front = -front;
            var panelWidth = Math.Min(4.4f, Flat(fascia.To - fascia.From).Length() * .52f);
            var panel = middle + front * .022f;
            structures.Paint(look.Accent);
            var half = direction * (panelWidth / 2);
            structures.ClipQuad(panel - half - Vector3.Up * .18f, panel + half - Vector3.Up * .18f,
                panel + half + Vector3.Up * .18f, panel - half + Vector3.Up * .18f, block);
            if (Own(block, middle))
                props.Add(new StreetProp($"fuel-sign/{roof.Key}", "fuel-sign", null, ArrayPoint(panel + front * .019f),
                    Mathf.Atan2(front.X, front.Z), 0, 0, Width: panelWidth, Text: look.Name));

            paving.Paint(new Color("#777777"));
            var shoreOrWall = hardObstacles.Any(area => IsWater(area) && area.Bounds.Intersects(roof.Bounds.Grow(3)));
            var yard = site.Area is { } area && !IsBuilding(area) ? area : shoreOrWall ? roof : new MapArea(
                roof.Key, roof.Id, [], [origin - along * (length / 2 + 1.25f) - across * (width / 2 + 1.25f),
                    origin + along * (length / 2 + 1.25f) - across * (width / 2 + 1.25f),
                    origin + along * (length / 2 + 1.25f) + across * (width / 2 + 1.25f),
                    origin - along * (length / 2 + 1.25f) + across * (width / 2 + 1.25f)], []);
            foreach (var (a, b, c, d) in MapAreas.GroundSlices(yard, block))
                StreamJunctions.AddOutside(paving, [Ground(a), Ground(b), Ground(c), Ground(d)], block, crossings, roadside, 0);

            var supports = (from side in new[] { -1, 1 }
                from aisle in new[] { -1, 1 }
                let point = origin + across * (side * width * .23f) + along * (aisle * length * .265f)
                where Clear(point, .27f)
                select point).ToArray();
            foreach (var support in supports.Where(point => Own(block, point)))
            {
                var foot = Ground(support);
                structures.Paint(new Color("#d1d1c7"));
                structures.Box(foot, along * .195f, across * .195f, y - foot.Y);
            }
            var dispensers = new List<Vector3>(4);
            foreach (var side in new[] { -1, 1 })
            foreach (var entrance in new[] { -1, 1 })
            {
                var spots = from lane in new[] { .27f, .34f, .18f, .40f, .10f }
                    from offset in new[] { .135f, .225f, .06f, .32f }
                    let point = origin + across * (side * width * lane) + along * (entrance * length * offset)
                    where Clear(point, .53f) && supports.All(support => support.DistanceSquaredTo(point) > .84f * .84f) &&
                        dispensers.All(other => other.DistanceSquaredTo(point) > 1.55f * 1.55f)
                    select (Vector3?)point;
                if (spots.FirstOrDefault() is not { } spot) continue;
                dispensers.Add(spot);
                if (!Own(block, spot)) continue;
                var dispenser = Ground(spot);
                structures.Paint(new Color("#a9a8a0"));
                structures.Box(dispenser, along * .83f, across * .52f, .14f);
                structures.Paint(look.Accent);
                structures.Box(dispenser + Vector3.Up * .14f, along * .39f, across * .29f, .92f);
                structures.Paint(new Color("#deded5"));
                structures.Box(dispenser + Vector3.Up * 1.06f, along * .40f, across * .30f, .53f);
                structures.Paint(new Color("#303940"));
                foreach (var face in new[] { -1, 1 })
                    structures.Box(dispenser + Vector3.Up * 1.2f + across * (.31f * face), along * .20f, across * .014f, .25f);
            }
            return true;

            Vector3 Ground(Vector3 p) => p with { Y = ground(p) + .032f };
            bool Clear(Vector3 point, float margin)
            {
                if (!roof.Contains(point) || !roof.Contains(point + along * margin) ||
                    !roof.Contains(point - along * margin) || !roof.Contains(point + across * margin) ||
                    !roof.Contains(point - across * margin) || hardObstacles.Any(area => area.Contains(point))) return false;
                var height = ground(point);
                foreach (var road in roadside.At(point))
                {
                    if (road.Bridge || road.Tunnel) continue;
                    var nearest = road.Nearest(point);
                    if (Math.Abs(nearest.Y - height) > 1.25f) continue;
                    var drive = ways.GetValueOrDefault(road.Way)?.Tag("highway") == "service";
                    var clearance = drive ? Math.Min(1.05f, road.HalfWidth) : road.HalfWidth;
                    if (Flat(nearest - point).Length() < clearance + margin) return false;
                }
                return true;
            }

            void Band(Vector3 a, Vector3 b, float bottom, float top, Color color)
            {
                structures.Paint(color);
                var p = a with { Y = bottom };
                var q = b with { Y = bottom };
                var r = b with { Y = top };
                var s = a with { Y = top };
                structures.ClipPolygon([p, q, r, s], block, top: false);
                structures.ClipPolygon([q, p, s, r], block, top: false);
            }
        }
    }
}
