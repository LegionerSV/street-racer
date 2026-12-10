using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Godot;

internal sealed partial class StreetMapBuilder(MapTileCache cache, CityData city)
{
    private readonly PalaceSite palaceSite = new(city);
    private readonly record struct RoadSegment(RoadPlan Plan, int Index, Vector3[] Profile);
    private readonly record struct AxisLine(Vector3 A, Vector3 B, Vector3 LeftA, Vector3 LeftB, CenterMarking Marking,
        float Station, long Way, long JoinedWay = 0);
    private sealed record BuildingShape(MapArea Area, MapArea? Parent, Vector3 Owner, float Ground,
        float Floor, float Height, float MinHeight, bool Part)
    {
        internal float Top => Ground + Height;
        internal string Group => (Parent ?? Area).Key;
    }

    private static readonly HashSet<string> MotorRoads =
        ["motorway", "motorway_link", "trunk", "trunk_link", "primary", "primary_link", "secondary", "secondary_link",
            "tertiary", "tertiary_link", "unclassified", "residential", "living_street", "service", "road", "track"];

    internal StreamGeometry Build(Vector2I key, CancellationToken token, StreamFacadeMode facadeMode = StreamFacadeMode.Architecture,
        bool replacePalace = false, bool withPalaceLook = false)
    {
        var length = city.Size;
        var block = new Rect2(key.X * length, -(key.Y + 1) * length, length, length);
        var center = new Vector3(block.GetCenter().X, 0, block.GetCenter().Y);
        var id = cache.Source(center);
        var tiles = new Dictionary<TileId, MapTile> { [id] = cache.Read(id) };
        var context = block.Grow(RoadLevels.ApproachReach + 105);
        var northWest = cache.Source(new Vector3(context.Position.X, 0, context.Position.Y));
        var southEast = cache.Source(new Vector3(context.End.X, 0, context.End.Y));
        for (var x = northWest.X; x <= southEast.X; x++)
        for (var z = northWest.Y; z <= southEast.Y; z++)
        {
            var neighbor = new TileId(x, z);
            if (neighbor != id && cache.Contains(neighbor)) tiles[neighbor] = cache.Read(neighbor);
        }
        token.ThrowIfCancellationRequested();
        var points = new Dictionary<long, MapPoint>();
        var ways = new Dictionary<long, MapWay>();
        var sidewalks = new Dictionary<long, MapSidewalk>();
        var relations = new Dictionary<long, MapRelation>();
        foreach (var tile in tiles.Values)
        {
            foreach (var pair in tile.Points) points.TryAdd(pair.Key, pair.Value);
            foreach (var way in tile.Ways) ways.TryAdd(way.Id, way);
            foreach (var walk in tile.Sidewalks) sidewalks.TryAdd(walk.Id, walk);
            foreach (var relation in tile.Relations) relations.TryAdd(relation.Id, relation);
        }
        foreach (var way in ways.Values)
            if (!sidewalks.ContainsKey(way.Id) && StreamSidewalks.IsSeparate(way) &&
                way.Nodes.Length >= 2 && way.Nodes.All(points.ContainsKey))
                sidewalks.Add(way.Id, new MapSidewalk(way.Id, way.Nodes.Select(node => points[node].Position).ToArray(), way.Tags));

        // The source grids use absolute elevations. The existing map uses the elevation at its origin.
        float datum = cache.Datum;
        var role = Enum.GetValues<MapSurface>().ToDictionary(kind => kind,
            kind => new MeshTriangles(indexQuads: kind == MapSurface.FacadeWindowTrim));
        var facadeCollisions = new Dictionary<MapSurface, MeshTriangles>();
        var roads = new List<RoadSegment>();
        var junctionLinks = new List<StreamJunctions.Link>();
        var grade = new StreamGroundGrade();
        var roadside = new StreamRoadside();
        var barriers = new List<(MapWay Way, Vector3[] Points)>();
        var railways = new List<(MapWay Way, MapPoint[] Points)>();
        var lampSites = new List<(string Id, Vector3 Point, long Way, bool Bridge, bool NeedsSupport, Vector3 Outward)>();
        var passages = new List<StreamBuildingCuts.Passage>();
        var bridgeEdges = new List<(string Id, long Way, Vector3 A, Vector3 B)>();
        var tunnelRails = new Dictionary<(long Way, int Side), List<(Vector3 A, Vector3 B)>>();
        var bridgeSections = new List<(StreamRoadside.Road Road, int Segment, int Sample)>();
        var centerlines = new List<AxisLine>();
        var palaceBankEdges = new List<(Vector2 A, Vector2 B)>();
        var sinopBankEdges = new List<(Vector2 A, Vector2 B)>();
        var sinopBank = new Rect2(Flat(city.ToLocal(59.94300, 30.39700)), Vector2.Zero)
            .Expand(Flat(city.ToLocal(59.93970, 30.39910)));
        var tunnelPortals = new List<(long Way, Vector3 Point, Vector3 Side, Vector3 Into)>();
        var props = new List<StreetProp>();
        var trees = new List<StreamTree>();
        var footprints = new List<float[][]>();
        var waters = new List<float[][]>();
        float? palaceFloor = null;
        var bounds = block.Grow(42);
        var junctionBounds = block.Grow(105);
        var areas = StreamLandmarkArt.PrepareAreas(StreamLandmarks.Refine(MapAreas.Read(points, ways, relations.Values)
            .Where(a => a.Bounds.Intersects(bounds)), city.ToLocal(59.94628, 30.39624))
            .Select(area => AdmiraltyArt.WithWingProfile(GeneralStaffArt.WithWingProfile(area))).ToArray(), city, bounds);
        var envelopes = areas.Where(a => a.Tag("building") is not ("" or "no") &&
            a.Tag("building:part") is "" or "no").OrderBy(a => a.Bounds.Size.X * a.Bounds.Size.Y).ToArray();
        var shore = areas.Where(IsWater).Concat(cache.Hydrography.Sea.Where(a => a.Bounds.Intersects(bounds)))
            .Select(a => (Area: a, Level: WaterLevel(a))).ToArray();
        const int terrainStep = 5;
        var terrainSide = length / terrainStep + 1;
        var landMesh = new Vector3[terrainSide * terrainSide];
        var dryLandMesh = shore.Length > 0 ? new Vector3[landMesh.Length] : landMesh;
        var roadPlans = new List<(RoadPlan Plan, MapPoint[] Nodes, bool Draw)>();
        foreach (var way in ways.Values)
        {
            token.ThrowIfCancellationRequested();
            var positions = way.Nodes.Where(points.ContainsKey).Select(n => points[n]).ToArray();
            if (positions.Length < 2 || positions.Length != way.Nodes.Length) continue;
            var limits = new Rect2(Flat(positions[0].Position), Vector2.Zero);
            foreach (var point in positions) limits = limits.Expand(Flat(point.Position));
            if (IsRailway(way))
            {
                if (limits.Grow(1).Intersects(bounds.Grow(350))) railways.Add((way, positions));
                continue;
            }
            var motorRoad = IsMotorRoad(way);
            if (limits.Grow(1).Intersects(context) && motorRoad)
                roadPlans.Add((Plan(way, positions), positions, limits.Grow(1).Intersects(junctionBounds)));
            if (!motorRoad && way.Tag("tunnel") == "building_passage" && MotorRoads.Contains(way.Tag("highway")) &&
                limits.Grow(6).Intersects(bounds))
            {
                var width = StreamLanes.Read(way).Width;
                for (var i = 1; i < positions.Length; i++)
                    AddPassage(way, AtGround(positions[i - 1].Position) + Vector3.Up * .14f,
                        AtGround(positions[i].Position) + Vector3.Up * .14f, width,
                        i == 1, i == positions.Length - 1, unpaved: true);
            }
            if (limits.Grow(1).Intersects(bounds) && Barrier(way) != null)
                barriers.Add((way, positions.Select(p => p.Position).ToArray()));
        }
        var roadLevels = SolveRoadLevels(roadPlans.Select(road => road.Plan), token);
        var tapers = FindRoadTapers(roadPlans.Select(road => road.Plan), roadLevels);
        var lanesByWay = roadPlans.ToDictionary(item => item.Plan.Way.Id, item => item.Plan.Lanes);
        foreach (var (plan, nodes, draw) in roadPlans)
            if (draw) AddRoad(plan, nodes);
        FortressWallsArt.AddAccess(city, block, RoadHeight, passages, role[MapSurface.Sett], role[MapSurface.Structures]);
        var junctionPatches = StreamJunctions.Build(junctionLinks);
        var crossings = junctionPatches.Where(crossing => crossing.Bounds.Intersects(block)).ToArray();
        foreach (var crossing in crossings)
            role[MapSurface.Junction].ClipPolygon(crossing.Polygon.Select(p => p - Vector3.Up * .02f).ToList(), block);
        var joinedPavement = new List<StreamJunctions.Crossing>();
        var joinedTrackSurfaces = new List<(StreamJunctions.Crossing Mask, bool Bridge)>();
        var joins = new Dictionary<StreamRoadside.Road, StreamRoadside.Join>();
        var bridgeEnds = roadPlans.Where(item => item.Plan.Bridge).SelectMany(item => new[]
        {
            (item.Nodes[0].Id, item.Plan.Way.Tag("name")), (item.Nodes[^1].Id, item.Plan.Way.Tag("name"))
        }).ToHashSet();
        var bridgeApproaches = roadPlans.Where(item => !item.Plan.Bridge && !item.Plan.Tunnel &&
            (bridgeEnds.Contains((item.Nodes[0].Id, item.Plan.Way.Tag("name"))) ||
             bridgeEnds.Contains((item.Nodes[^1].Id, item.Plan.Way.Tag("name")))))
            .Select(item => item.Plan.Way.Id).ToHashSet();
        foreach (var road in roadside.Roads)
        {
            if (road.Bridge || roadside.JoinCarriageways(road, ways) is not { } join) continue;
            joins.Add(road, join);
            if (road.Way >= join.Other) continue;
            if (join.HasGap) AddJoinedPavement(join.NearA, join.NearB, join.FarB, join.FarA);
            MarkJoinedRoad(road, join.Other, join.NearA, join.NearB, join.FarA, join.FarB);
        }
        var bridgeJoins = new Dictionary<StreamRoadside.Road, List<StreamRoadside.JoinedSpan>>();
        var pairedTunnelWays = new HashSet<long>();
        var pairedTunnels = new HashSet<(long, long)>();
        var inlineWalkMasks = new List<StreamJunctions.Crossing>();
        var joinedCuts = new List<StreamRoadside.Road>();
        foreach (var road in roadside.Roads)
        {
            if (!road.Bridge && !NevaBridgeArt.IsNevskyApproach(road.Way) && !StreamRoadside.IsSinopQuayRoadway(road.Way)) continue;
            foreach (var join in roadside.BridgeJoins(road, ways, points, bridgeApproaches))
            {
                AddBridgeSpan(join.Near, join.NearSpan);
                AddBridgeSpan(join.Far, join.FarSpan);
                FillBridgeGap(join);
                MarkJoinedRoad(join.Near, join.Far.Way, join.NearA, join.NearB, join.FarA, join.FarB,
                    join.NearSpan.Start);
            }
        }
        foreach (var road in roadside.Roads)
        {
            if (!road.Tunnel || !new Rect2(Flat(road.A), Vector2.Zero).Expand(Flat(road.B))
                .Grow(road.HalfWidth + 4).Intersects(block)) continue;
            foreach (var (join, clearSpan) in roadside.TunnelJoins(road, ways))
            {
                pairedTunnelWays.Add(join.Near.Way);
                pairedTunnelWays.Add(join.Far.Way);
                if (!road.OpenCut) pairedTunnels.Add((join.Near.Way, join.Far.Way));
                AddBridgeSpan(join.Near, join.NearSpan);
                AddBridgeSpan(join.Far, join.FarSpan);
                FillTunnelMedian(join, clearSpan);
            }
        }
        foreach (var cut in joinedCuts) roadside.Add(cut);
        var pavingMasks = crossings.Concat(joinedPavement).ToArray();
        foreach (var line in centerlines) DrawCenterline(line);
        foreach (var (road, segment, sample) in bridgeSections)
        {
            var bridgeId = $"bridge/{road.Way}/{segment}/{sample}";
            var inner = bridgeJoins.TryGetValue(road, out var spans) ? spans[0].Side : 0;
            if (inner != 1) AddBridgeFence(road, bridgeId, 1);
            if (inner != -1) AddBridgeFence(road, bridgeId, -1);
            DrawRoadSpans(road, (slice, joinedSide, part) =>
            {
                DrawBridge(slice, joinedSide);
                if (inner != 0 && joinedSide == 0) AddBridgeFence(slice, $"{bridgeId}/part-{part}", inner);
            });
        }
        NevaBridgeArt.Add(city, block, roadside, AtGround, WaterLevelAt, role);
        foreach (var road in roadside.Roads)
        {
            if (road.Bridge || road.Tunnel) continue;
            var inner = joins.GetValueOrDefault(road).Side;
            DrawRoadSpans(road, (slice, joinedSide, _) => AddPaving(slice,
                inner != 1 && joinedSide != 1, inner != -1 && joinedSide != -1));
        }
        var waterAreas = shore.Select(water => water.Area).ToArray();
        var shoreTerrain = new StreamShoreTerrain(block, terrainStep, waterAreas);
        SampleDryTerrain();
        foreach (var (road, _, _) in bridgeSections)
        {
            var way = ways[road.Way];
            if (!BridgeWalkProtection(way) || !new Rect2(Flat(road.A), Vector2.Zero).Expand(Flat(road.B))
                .Grow(road.HalfWidth + 5).Intersects(block)) continue;
            if (road.Station < .02f) DrawBridgeAbutment(road, start: true);
            if (Flat(road.B).DistanceSquaredTo(Flat(points[way.Nodes[^1]].Position)) < .015f * .015f)
                DrawBridgeAbutment(road, start: false);
        }
        foreach (var (area, level) in shore)
        {
            AreaSurface(area, MapSurface.Water, level);
            var spans = StreamWaterfront.ContourCells(area, block, terrainStep);
            if (StreamWaterfront.IsRiver(area))
                StreamWaterfront.Add(area, level, block, terrainStep, roadside, DryMeshHeight, role[MapSurface.Quay],
                    (a, b) =>
                    {
                        spans.Add(new Rect2(a, Vector2.Zero).Expand(b).Grow(.02f));
                        if (palaceSite.IsQuay(a.Lerp(b, .5f))) palaceBankEdges.Add((a, b));
                        if (sinopBank.HasPoint(a.Lerp(b, .5f))) sinopBankEdges.Add((a, b));
                    },
                    withPalaceLook ? p => role[palaceSite.IsQuay(p) ? MapSurface.PalaceQuay : MapSurface.Quay] : null, waterAreas);
            shoreTerrain.Add(area, level, spans);
            if (area.Tag("water") != "sea" && area.Bounds.Intersects(block))
                waters.Add(area.Outer.Append(area.Outer[0]).Select(p => ArrayPoint(p with { Y = level(p) })).ToArray());
        }
        if (shore.Length > 0)
            for (var i = 0; i < landMesh.Length; i++)
                landMesh[i] = dryLandMesh[i] with { Y = LandHeight(dryLandMesh[i], dryLandMesh[i].Y) };
        WriteTerrain();
        foreach (var road in roadside.Roads)
            if (road.Tunnel && road.Way != 0 && new Rect2(Flat(road.A), Vector2.Zero).Expand(Flat(road.B))
                .Grow(road.HalfWidth + TunnelCutOffset + 2).Intersects(block))
                DrawRoadSpans(road, (slice, sharedSide, _) => BuildTunnelLining(slice, sharedSide));
        foreach (var (side, sections) in tunnelRails)
            foreach (var (a, b) in sections)
                bridgeEdges.Add((FormattableString.Invariant($"tunnel-cut/{side.Way}/{side.Side}/{a.X:F3}/{a.Z:F3}"), side.Way, a, b));
        foreach (var (way, point, side, into) in tunnelPortals)
        {
            DrawTunnelPortal(point - ExpandPortal(side), point + ExpandPortal(side));
            if (!pairedTunnelWays.Contains(way)) continue;
            foreach (var other in tunnelPortals.Where(other => pairedTunnels.Contains((way, other.Way)) &&
                into.Dot(other.Into) > .85f && Math.Abs(Flat(other.Point - point).Dot(Flat(into))) < 6))
            {
                var towardsOther = Math.Sign(side.Dot(other.Point - point));
                var towardsThis = Math.Sign(other.Side.Dot(point - other.Point));
                var first = point + side * towardsOther;
                var second = other.Point + other.Side * towardsThis;
                if (Flat(second - first).Length() > 5) continue;
                DrawTunnelPortal(first - side.Normalized() * towardsOther * .06f,
                    second - other.Side.Normalized() * towardsThis * .06f);
                if (ways[way].Tag("name").Contains("Обводного канала", StringComparison.OrdinalIgnoreCase))
                    AddPortalFence(point - ExpandPortal(side) * towardsOther,
                        other.Point - ExpandPortal(other.Side) * towardsThis, into, way);
            }
        }
        var fuelCanopies = AddFuelStations(areas, points.Values, ways, roadside, block, DryMeshHeight,
            pavingMasks, role[MapSurface.FuelStation], role[MapSurface.Paved], props);
        var roofShells = StreamRoofShells.Assemble(areas.Where(area => !fuelCanopies.Contains(area.Key)).ToArray())
            .Where(CanCloseRoofShell).Select(shell => (Shell: shell,
            Parent: envelopes.FirstOrDefault(candidate => candidate.Bounds.Grow(.25f).Encloses(shell.Bounds) &&
                shell.Outline.All(point => InOutline(candidate, point))))).ToArray();
        var shellParts = roofShells.SelectMany(item => item.Shell.Faces).Select(face => face.Area.Key).ToHashSet();
        var shellsByParent = roofShells.ToLookup(item => item.Parent?.Key, item => item.Shell);
        var aurora = areas.FirstOrDefault(StreamShips.IsAurora);
        var buildings = areas.Where(a => IsBuilding(a) && !StreamShips.IsShip(a.Tags) && !shellParts.Contains(a.Key) &&
            !fuelCanopies.Contains(a.Key) &&
            (aurora == null || !StreamShips.CoveredByAurora(a, aurora)))
            .Select(DescribeBuilding).ToArray();
        var groups = buildings.ToLookup(b => b.Group);
        var plantingBounds = block.Grow(14);
        var parksToPlant = areas.Where(area => area.Tag("leisure") == "park" && area.Bounds.Intersects(plantingBounds)).ToArray();
        foreach (var area in areas)
        {
            token.ThrowIfCancellationRequested();
            if (StreamShips.IsShip(area.Tags)) BuildShip(area);
            else if (IsBuilding(area)) continue;
            else if (IsPaved(area) || withPalaceLook && area.Id == PalaceSite.SquareId)
            {
                var color = area.Tag("surface") switch
                {
                    "asphalt" => new Color("#777d80"),
                    "sett" or "cobblestone" or "unhewn_cobblestone" => new Color("#82776d"),
                    _ => new Color("#938f86")
                };
                var paving = withPalaceLook && area.Id == PalaceSite.SquareId ? MapSurface.PalacePaving
                    : StreamMaterials.Paving(area.Tag("surface"));
                role[paving].Paint(color);
                AreaSurface(area, paving, p => MeshHeight(p) + .035f);
            }
            else if (IsPlatform(area)) BuildPlatform(area);
            else if (IsGreen(area) && area.Tag("leisure") != "park")
                ScatterGreenAreaTrees(area, key, block, MeshHeight, roadside, parksToPlant, trees);
        }
        if (sidewalks.Count != 0)
            StreamSidewalks.Add(sidewalks.Values, block, DryMeshHeight, roadside, pavingMasks.Concat(inlineWalkMasks).ToArray(),
                areas.Where(area => IsPaved(area) || withPalaceLook && area.Id == PalaceSite.SquareId).ToArray(), waterAreas, role);
        foreach (var building in buildings)
        {
            token.ThrowIfCancellationRequested();
            if (Own(block, building.Owner) || FortressWallsArt.Replaces(building.Area)) BuildFoundation(building);
        }
        foreach (var (shell, parent) in roofShells)
        {
            if (!Own(block, shell.Center)) continue;
            var support = parent == null ? null : groups[parent.Key].FirstOrDefault(shape => shape.Area.Key == parent.Key);
            shell.Draw(area => PaintRoof(area, StreamFacades.IsMonument(area, parent), WallFinish(area, parent)),
                support?.Ground ?? MeshHeight(shell.Center));
            footprints.Add(shell.Lower.Select(ArrayPoint).ToArray());
        }
        foreach (var p in points.Values)
            if (p.Natural == "tree" && Own(block, p.Position))
            {
                var position = p.Position with { Y = MeshHeight(p.Position) };
                if (!roadside.Occupied(position, 2) && !shore.Any(w => w.Area.Contains(position)))
                    trees.Add(new StreamTree(p.Id, position, Number(p.Height ?? "", 0), p.TreeSpecies));
            }
        if (parksToPlant.Any(park => park.Bounds.Intersects(block)))
        {
            var blocked = areas.Where(area => area.Bounds.Intersects(plantingBounds) &&
                (IsBuilding(area) || IsPaved(area) || IsWater(area) || IsPlatform(area) ||
                 area.Tag("leisure") is "playground" or "pitch")).ToArray();
            var mappedTrees = points.Values.Where(point => point.Natural == "tree" && plantingBounds.HasPoint(Flat(point.Position)))
                .Select(point => point.Position).ToArray();
            var parkWalks = new List<ParkWalk>();
            foreach (var walk in sidewalks.Values)
                if (walk.Tag("bridge") is "" or "no")
                    AddParkWalk(walk.Points, Number(walk.Tag("width"), 2));
            foreach (var way in ways.Values)
                if (!sidewalks.ContainsKey(way.Id) && way.Tag("highway") is ("footway" or "path" or "pedestrian") &&
                    way.Tag("area") != "yes" && way.Tag("layer") is ("" or "0") &&
                    way.Tag("bridge") is ("" or "no") && way.Tag("tunnel") is ("" or "no") &&
                    way.Nodes.All(points.ContainsKey))
                    AddParkWalk(way.Nodes.Select(node => points[node].Position).ToArray(), Number(way.Tag("width"), 2));
            AddParkTrees(parksToPlant, block, MeshHeight, roadside, blocked, parkWalks, mappedTrees, trees);

            void AddParkWalk(Vector3[] walk, float width)
            {
                var clearance = Mathf.Clamp(width, .5f, 10) / 2 + .65f;
                for (var i = 1; i < walk.Length; i++)
                {
                    var a = Flat(walk[i - 1]);
                    var b = Flat(walk[i]);
                    var bounds = new Rect2(a, Vector2.Zero).Expand(b).Grow(clearance);
                    if (bounds.Intersects(plantingBounds) && parksToPlant.Any(park => bounds.Intersects(park.Bounds)))
                        parkWalks.Add(new ParkWalk(a, b, clearance));
                }
            }
        }
        foreach (var lamp in lampSites)
        {
            var p = lamp.Bridge ? lamp.Point : lamp.Point with { Y = MeshHeight(lamp.Point) };
            if (roadside.LampBlocksRoad(p, CityDecoration.LampHeight) || crossings.Any(c => c.Covers(p, 1.5f))) continue;
            var model = lamp.Bridge ? NevaBridgeArt.LampModel(lamp.Way) : BridgeLamp.None;
            var heading = model == BridgeLamp.None ? Mathf.Atan2(-lamp.Outward.X, -lamp.Outward.Z) : 0;
            props.Add(new StreetProp(lamp.Id, "pole", null, ArrayPoint(p), heading, 2, 0, LampModel: model));
            if (lamp.NeedsSupport)
                AddLampSupport(p, lamp.Outward);
        }
        AddFences(areas, waterAreas, barriers, bridgeEdges, roadside, joins, block, DryMeshHeight,
            props, pavingMasks, palaceBankEdges, palaceSite.IsQuay, sinopBankEdges, sinopBank,
            role[MapSurface.FacadeArchitecture], token, TramClearance(), ways, pairedTunnelWays);
        var signMasks = junctionPatches.Concat(joinedPavement).ToArray();
        var gantryLights = AddStreetSigns(roads, ways.Values, points, block, roadside, tapers, DryMeshHeight,
            signMasks, role[MapSurface.Markings], role[MapSurface.RoadSigns], props);
        if (crossings.Length != 0)
            trees.RemoveAll(tree => crossings.Any(c => c.Covers(tree.Point, 1.5f)));
        var treeAreas = areas.Where(area => StreamTrees.Habitat(area) != TreeHabitat.Street).ToArray();
        for (var i = 0; i < trees.Count; i++)
        {
            var tree = trees[i];
            var palaceGarden = palaceSite.InTreeGarden(tree.Point);
            var habitat = palaceGarden || tree.Species != StreamTreeSpecies.Unknown ?
                TreeHabitat.Street : StreamTrees.HabitatAt(tree.Point, treeAreas, roadside);
            trees[i] = tree with { PalaceGarden = palaceGarden,
                Species = StreamTrees.ChooseSpecies(tree.Id, tree.Point, habitat, palaceGarden, tree.Species) };
            StreamTrees.AddTrunk(tree, role[MapSurface.TreeTrunks]);
            StreamTrees.AddGroundShadow(tree, role[MapSurface.TreeGroundShade], MeshHeight);
        }
        var tracks = BuildRailways(railways, points.Values.Where(p => p.RailStation).Select(p => p.Position), block,
            AtGround, p => LandHeight(p, DryLandHeight(p, Height(p.X, p.Z))), WaterLevelAt, roadside, role, TramSurface);
        var turns = StreamTurnRules.Read(relations.Values);
        var graph = BuildRoads(roads, points, turns.Nodes, tapers, (segment, back) =>
        {
            var index = back ? segment.Index : segment.Index + 1;
            var end = back ? segment.Profile[0] : segment.Profile[^1];
            var previous = back ? segment.Profile[1] : segment.Profile[^2];
            var heading = ((end - previous) with { Y = 0 }).Normalized();
            var width = tapers.PavementWidth(segment.Plan, segment.Plan.Station[index]);
            Vector3? site = null;
            if (heading != Vector3.Zero)
                foreach (var setback in new[] { 4f, 6f, 8.5f, 11f })
                {
                    site = roadside.SignSite(end - heading * setback, heading.Cross(Vector3.Up), width / 2,
                        signMasks, DryMeshHeight, segment.Plan.Bridge);
                    if (site.HasValue) break;
                }
            return (site, gantryLights.GetValueOrDefault((segment.Plan.Way.Id, back)));
        });
        var parks = areas.Where(IsGreen).Where(a => a.Bounds.Intersects(block)).Select(a => a.Outer.Select(ArrayPoint).ToArray()).ToArray();
        return new StreamGeometry(role.Where(x => x.Value.Count != 0).ToDictionary(x => x.Key, x =>
            x.Value.Finish() with { CollisionVertices = facadeCollisions.GetValueOrDefault(x.Key)?.Finish().Vertices }),
            graph, props.ToArray(), trees.ToArray(), footprints.ToArray(), waters.ToArray(), parks, turns, tracks, palaceFloor);

        float Height(float x, float z)
        {
            if (cache.Terrain is { } terrain) return terrain.At(x, z) - datum;
            var tile = tiles.GetValueOrDefault(cache.Source(new Vector3(x, 0, z))) ?? tiles[id];
            var h = tile.Elevation(x, z) * 2 + tile.Elevation(x - 8, z) + tile.Elevation(x + 8, z) +
                tile.Elevation(x, z - 8) + tile.Elevation(x, z + 8);
            return h / 6 - datum;
        }

        float? TramSurface(Vector3 point, bool bridge, Vector3? along, float margin)
        {
            foreach (var (mask, elevated) in joinedTrackSurfaces)
                if (elevated == bridge && mask.Bounds.HasPoint(Flat(point)) && MapArea.Inside(mask.Polygon, point))
                    return mask.HeightAt(point);
            return roadside.RoadHeightAt(point, bridge, along, margin);
        }

        StreamJunctions.Crossing[] TramClearance()
        {
            var clear = new List<StreamJunctions.Crossing>();
            foreach (var (way, nodes) in railways)
            {
                if (way.Tag("railway") != "tram") continue;
                var bridge = way.Tag("bridge") is not ("" or "no");
                for (var i = 1; i < nodes.Length; i++)
                {
                    var a = nodes[i - 1].Position;
                    var b = nodes[i].Position;
                    var extent = new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(3);
                    if (!extent.Intersects(block.Grow(3)) || Flat(b - a).LengthSquared() < .01f) continue;
                    var along = ((b - a) with { Y = 0 }).Normalized();
                    var side = along.Cross(Vector3.Up) * 1.55f;
                    var steps = Mathf.CeilToInt(Flat(b - a).Length() / 8);
                    var p = RailPoint(a);
                    for (var step = 1; step <= steps; step++)
                    {
                        var q = RailPoint(a.Lerp(b, step / (float)steps));
                        clear.Add(new StreamJunctions.Crossing([p + side, p - side, q - side, q + side]));
                        p = q;
                    }

                    Vector3 RailPoint(Vector3 position) => position with
                    {
                        Y = TramSurface(position, bridge, null, .04f) ??
                            (bridge ? TramSurface(position, true, along, 12) : null) ??
                            DryMeshHeight(position)
                    };
                }
            }
            return clear.ToArray();
        }

        Vector3 AtGround(Vector3 p) => p with { Y = Height(p.X, p.Z) };

        float? WaterLevelAt(Vector3 point)
        {
            foreach (var water in shore)
                if (water.Area.Contains(point)) return water.Level(point);
            return null;
        }

        Func<Vector3, float> WaterLevel(MapArea area)
        {
            if (area.Tag("water") == "sea") return _ => -datum;
            if (StreamWaterfront.IsRiver(area) && area.Tag("water") != "canal" && area.Tag("waterway") != "canal")
                return p => Height(p.X, p.Z) - .4f;
            var bank = area.Outer.Select(p => Height(p.X, p.Z)).Order().ToArray();
            if (area.Tag("water") == "canal" || area.Tag("waterway") == "canal" || StreamWaterfront.IsUntypedChannel(area))
            {
                var canal = bank[bank.Length / 2] - .4f;
                return _ => canal;
            }
            var pond = bank[0] - .4f;
            return _ => pond;
        }

        void AddRoad(RoadPlan plan, MapPoint[] nodes)
        {
            var way = plan.Way;
            var lanes = plan.Lanes;
            var width = lanes.Width;
            var bridge = plan.Bridge;
            var tunnel = plan.Tunnel;
            var heights = plan.Points;
            var station = plan.Station;
            var mergeJunction = !bridge && !tunnel && way.Tag("tunnel") != "building_passage" &&
                way.Tag("junction") is not ("roundabout" or "circular") && way.Tag("layer") is "" or "0";
            for (int i = 1; i < heights.Length; i++)
            {
                var a = heights[i - 1]; var b = heights[i];
                if (Flat(a).DistanceSquaredTo(Flat(b)) < .64f) continue;
                var extent = new Rect2(Flat(a), Vector2.Zero).Expand(Flat(b)).Grow(width * .5f + 28);
                if (!extent.Intersects(junctionBounds)) continue;
                var left = tapers.Normal(plan, i - 1, roadLevels.PortalNormal(way.Id, nodes[i - 1].Id, RoadNormal(heights, i - 1)));
                var right = tapers.Normal(plan, i, roadLevels.PortalNormal(way.Id, nodes[i].Id, RoadNormal(heights, i)));
                var distance = Flat(a).DistanceTo(Flat(b));
                var profile = Profile(plan, i, RoadHeight, roadLevels, dense: tapers.Covers(plan, i));
                var startWidth = tapers.PavementWidth(plan, station[i - 1]);
                var endWidth = tapers.PavementWidth(plan, station[i]);
                if (mergeJunction && !roadLevels.OpenCut(plan, i, .5f))
                    junctionLinks.Add(new StreamJunctions.Link(nodes[i - 1].Id, nodes[i].Id, profile[0], profile[^1], Math.Max(startWidth, endWidth), distance));
                if (!extent.Intersects(bounds)) continue;
                var into = ((b - a) with { Y = 0 }).Normalized();
                var startPortal = roadLevels.IsTunnelPortal(nodes[i - 1].Id);
                var endPortal = roadLevels.IsTunnelPortal(nodes[i].Id);
                if (tunnel && i == 1 && startPortal)
                    tunnelPortals.Add((way.Id, profile[0], left * startWidth / 2, into));
                if (tunnel && i == heights.Length - 1 && endPortal)
                    tunnelPortals.Add((way.Id, profile[^1], right * endWidth / 2, -into));
                var count = profile.Length - 1;
                var (walkLeft, walkRight) = tunnel ? (false, false) : StreamRoadside.Sidewalks(way);
                if (bridge && BridgeWalkProtection(way)) walkLeft = walkRight = true;
                if (bridge)
                {
                    walkLeft |= way.Tag("sidewalk:left") == "separate";
                    walkRight |= way.Tag("sidewalk:right") == "separate";
                }
                for (int k = 1; k <= count; k++)
                {
                    var t = k / (float)count;
                    var p = profile[k];
                    var u = (k - 1) / (float)count;
                    var from = station[i - 1] + distance * u;
                    var to = station[i - 1] + distance * t;
                    var fromTaper = tapers.At(plan, from);
                    var toTaper = tapers.At(plan, to);
                    var widthA = tapers.PavementWidth(plan, from);
                    var widthB = tapers.PavementWidth(plan, to);
                    var normalA = left.Lerp(right, u);
                    var normalB = left.Lerp(right, t);
                    var l = normalA * widthA / 2;
                    var r = normalB * widthB / 2;
                    var localWidth = (widthA + widthB) / 2;
                    var q = profile[k - 1];
                    if (way.Id != FortressWallsArt.PetrovskyAccess && way.Tag("tunnel") == "building_passage")
                        AddPassage(way, q, p, localWidth, i == 1 && k == 1, i == nodes.Length - 1 && k == count);
                    if (tunnel && Math.Min(RoadHeight(q.X, q.Z) - q.Y, RoadHeight(p.X, p.Z) - p.Y) < TunnelClearance)
                        passages.Add(new StreamBuildingCuts.Passage(q, p, localWidth + 2 * TunnelWallOffset + .08f,
                            TunnelClearance + .02f, HasLining: true));
                    var openCut = roadLevels.OpenCut(plan, i, (t + u) * .5f);
                    var seamOverlap = (p - q).Normalized() * .025f;
                    var roadPolygon = new List<Vector3>
                        { q - l - seamOverlap, q + l - seamOverlap, p + r + seamOverlap, p - r + seamOverlap };
                    var localAsphalt = !bridge && !tunnel && !openCut && IsLocalAsphalt(way, lanes);
                    var trackable = !lanes.Shared && fromTaper.Taper?.LaneMerge != true && toTaper.Taper?.LaneMerge != true;
                    role[MapSurface.Road].ClipPolygon(roadPolygon, block, texture: point =>
                    {
                        if (!localAsphalt && !trackable) return Vector2.Zero;
                        var axis = Flat(p - q);
                        var span = Mathf.Clamp((Flat(point - q)).Dot(axis) / Math.Max(.0001f, axis.LengthSquared()), 0, 1);
                        var edge = Flat(l.Lerp(r, span));
                        var lateral = Flat(point - q.Lerp(p, span));
                        var fraction = Mathf.Clamp(.5f + .5f * lateral.Dot(edge) / Math.Max(.0001f, edge.LengthSquared()), 0, 1);
                        return new Vector2((1 + fraction * lanes.Total) * (localAsphalt ? -1 : 1), fraction);
                    });
                    var road = new StreamRoadside.Road(q, p, localWidth / 2, way.Id, bridge, tunnel || openCut,
                        walkLeft, walkRight, openCut, l, r, from,
                        LaneHalfWidth: (LaneWidth(plan, from) + LaneWidth(plan, to)) / 4,
                        Covered: way.Tag("covered") == "yes", PortalA: k == 1 && startPortal, PortalB: k == count && endPortal);
                    roadside.Add(road);
                    if (bridge) bridgeSections.Add((road, i, k));
                    if (!bridge && !tunnel && !openCut) grade.Add(q, p, localWidth / 2);
                    if (!lanes.Shared && lanes.Total > 1 && width >= 5 && way.Tag("lane_markings") != "no")
                        AddMarkings(road, normalA, normalB, lanes, fromTaper, toTaper);
                }
                roads.Add(new RoadSegment(plan, i - 1, profile));
                if (!tunnel && LampSpacing(way, width, walkLeft || walkRight) is { } spacing)
                {
                    var side = lanes.OneWay != 0 ? -lanes.OneWay : walkRight && !walkLeft ? -1 : 1;
                    var start = way.Tag("lit") == "yes" ? 0 : Mathf.Min(spacing, station[^1]) / 2;
                    AddLamps(plan, profile, left * side, right * side, station[i - 1], bridge,
                        side == 1 ? walkLeft : walkRight, spacing, start);
                    if (!bridge && lanes.OneWay == 0 && width >= 15 && station[^1] >= spacing)
                        AddLamps(plan, profile, -left * side, -right * side, station[i - 1], false,
                            side == 1 ? walkRight : walkLeft, spacing, start + spacing / 2);
                }
            }
        }

        float LaneWidth(RoadPlan plan, float station)
        {
            var (taper, blend) = tapers.At(plan, station);
            return taper == null ? plan.Lanes.Width : Mathf.Lerp(plan.Lanes.Width, taper.Lanes.Width, blend);
        }

        void AddPassage(MapWay way, Vector3 a, Vector3 b, float width, bool fitA, bool fitB, bool unpaved = false) =>
            passages.Add(new StreamBuildingCuts.Passage(a, b, width + .6f, BuildingPassageClearance(way), unpaved,
                FitA: fitA, FitB: fitB));

        string BridgeMaterial(long way) => ways[way].Tags.GetValueOrDefault("bridge:material", ways[way].Tag("material"));

        void AddPaving(StreamRoadside.Road road, bool leftEdge, bool rightEdge)
        {
            var lip = Vector3.Up * .10f;
            foreach (var sign in new[] { -1, 1 })
            {
                var left = sign == 1;
                if (left ? !leftEdge : !rightEdge) continue;
                var dl = road.LeftA * sign;
                var dr = road.LeftB * sign;
                var curbA = road.A + dl;
                var curbB = road.B + dr;
                if (!(left ? road.WalkLeft : road.WalkRight))
                {
                    if (!StreamRoadside.Shoulder(ways[road.Way], left)) continue;
                    var width = road.HalfWidth >= 4 ? .62f : .48f;
                    var vergeA = curbA + dl.Normalized() * width;
                    var vergeB = curbB + dr.Normalized() * width;
                    vergeA.Y = Mathf.Max(curbA.Y - .03f, DryLandHeight(vergeA, Height(vergeA.X, vergeA.Z))) + .012f;
                    vergeB.Y = Mathf.Max(curbB.Y - .03f, DryLandHeight(vergeB, Height(vergeB.X, vergeB.Z))) + .012f;
                    Pave(MapSurface.RoadShoulder,
                        [curbA + Vector3.Up * .016f, vergeA, vergeB, curbB + Vector3.Up * .016f]);
                    continue;
                }
                var edgeA = curbA + dl.Normalized() * 1.4f + lip;
                var edgeB = curbB + dr.Normalized() * 1.4f + lip;
                Pave(withPalaceLook && palaceSite.IsQuayWalk((edgeA + edgeB) * .5f) ? MapSurface.PalaceSlabs : MapSurface.Sidewalk,
                    [curbA + lip, edgeA, edgeB, curbB + lip]);
                var cap = lip + Vector3.Up * .008f;
                Pave(MapSurface.Curb, [curbA, curbB, curbB + cap, curbA + cap]);
                Pave(MapSurface.Curb, [curbA + cap, curbA + cap + dl.Normalized() * .145f,
                    curbB + cap + dr.Normalized() * .145f, curbB + cap]);
            }

            void Pave(MapSurface surface, List<Vector3> face)
            {
                if (sidewalks.Count != 0 && surface is (MapSurface.Sidewalk or MapSurface.PalaceSlabs))
                {
                    var ring = face.ToArray();
                    if (Flat(ring[1] - ring[0]).Cross(Flat(ring[2] - ring[0])) < 0)
                        Array.Reverse(ring);
                    var mask = new StreamJunctions.Crossing(ring);
                    if (mask.Bounds.Intersects(block))
                        inlineWalkMasks.Add(mask);
                }
                StreamJunctions.AddOutside(role[surface], face, block, pavingMasks, roadside, road.Way,
                    clipSameWay: surface == MapSurface.RoadShoulder);
            }
        }

        void AddBridgeSpan(StreamRoadside.Road road, StreamRoadside.JoinedSpan span)
        {
            if (!bridgeJoins.TryGetValue(road, out var spans)) bridgeJoins[road] = spans = [];
            spans.Add(span);
        }

        void FillBridgeGap(StreamRoadside.BridgeJoin join)
        {
            var (near, _, nearSpan, _, nearA, nearB, farA, farB) = join;
            var normal = near.LeftA.Normalized() * nearSpan.Side;
            var gapA = (farA - nearA).Dot(normal);
            var gapB = (farB - nearB).Dot(normal);
            if (Math.Max(gapA, gapB) <= .01f) return;
            if (gapA < 0) nearA = farA = nearA.Lerp(nearB, gapA / (gapA - gapB));
            if (gapB < 0) nearB = farB = nearB.Lerp(nearA, gapB / (gapB - gapA));
            AddJoinedPavement(nearA, nearB, farB, farA, bridge: near.Bridge && join.Far.Bridge);
            if (near.Bridge || join.Far.Bridge || NevaBridgeArt.IsNevskyApproach(near.Way))
                Deck(nearA, nearB, farB, farA, BridgeMaterial(near.Way), false, false);
            if (near.OpenCut || join.Far.OpenCut)
            {
                var middleA = nearA.Lerp(farA, .5f);
                var middleB = nearB.Lerp(farB, .5f);
                var sideA = (farA - nearA) with { Y = 0 };
                var sideB = (farB - nearB) with { Y = 0 };
                if (Flat(middleB - middleA).Cross(Flat(sideA)) > 0) { sideA = -sideA; sideB = -sideB; }
                joinedCuts.Add(new StreamRoadside.Road(middleA, middleB, (sideA.Length() + sideB.Length()) * .25f,
                    0, false, true, false, false, OpenCut: true, LeftA: sideA * .5f, LeftB: sideB * .5f));
            }
        }

        void AddJoinedPavement(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool bridge = false)
        {
            AddTriangle(a, b, c);
            AddTriangle(a, c, d);

            void AddTriangle(Vector3 first, Vector3 second, Vector3 third)
            {
                var winding = Flat(second - first).Cross(Flat(third - first));
                if (Math.Abs(winding) < .000001f) return;
                var polygon = winding > 0 ? new[] { first, second, third } : new[] { first, third, second };
                var mask = new StreamJunctions.Crossing(polygon);
                joinedTrackSurfaces.Add((mask, bridge));
                if (!mask.Bounds.Intersects(block)) return;
                role[MapSurface.Road].ClipPolygon(polygon.ToList(), block);
                joinedPavement.Add(mask);
            }
        }

        void FillTunnelMedian(StreamRoadside.BridgeJoin join, bool clearSpan)
        {
            var (road, _, span, _, a, b, d, c) = join;
            var middleA = a.Lerp(d, .5f);
            var middleB = b.Lerp(c, .5f);
            var leftA = road.LeftA.Normalized() * Math.Max(.05f, Flat(a - d).Length() / 2);
            var leftB = road.LeftB.Normalized() * Math.Max(.05f, Flat(b - c).Length() / 2);
            joinedCuts.Add(new StreamRoadside.Road(middleA, middleB, (leftA.Length() + leftB.Length()) / 2,
                0, false, true, false, false, road.OpenCut, leftA, leftB));

            var curb = Vector3.Up * .15f;
            var toe = Vector3.Down * .07f;
            var masonry = role[MapSurface.Structures];
            masonry.ClipQuad(a + curb, b + curb, c + curb, d + curb, block);
            masonry.ClipQuad(b + toe, a + toe, a + curb, b + curb, block);
            masonry.ClipQuad(d + toe, c + toe, c + curb, d + curb, block);
            if (road.OpenCut) return;

            var roof = Vector3.Up * TunnelClearance;
            var overlap = road.LeftA.Normalized() * span.Side * .03f;
            masonry.ClipPolygon([a - overlap + roof, d + overlap + roof, c + overlap + roof, b - overlap + roof],
                block, top: false);
            if (clearSpan) return;
            var length = road.Line.Length();
            var start = road.Station + length * span.Start;
            var finish = road.Station + length * span.End;
            for (float station = 2.4f + 5.4f * Mathf.Ceil((start - 2.4f) / 5.4f);
                 station < finish - .001f; station += 5.4f)
            {
                var at = (station - start) / (finish - start);
                var center = middleA.Lerp(middleB, at);
                var clear = Flat(a.Lerp(b, at) - d.Lerp(c, at)).Length();
                if (clear < .43f || !Own(block, center)) continue;
                var radius = Math.Min(.28f, clear * .36f);
                LandmarkMesh.Tube(masonry, [(center + curb, radius), (center + roof - Vector3.Up * .24f, radius),
                    (center + roof - Vector3.Up * .18f, radius * 1.25f), (center + roof, radius * 1.25f)]);
            }
        }

        void DrawRoadSpans(StreamRoadside.Road road, Action<StreamRoadside.Road, int, int> draw)
        {
            if (!bridgeJoins.TryGetValue(road, out var spans))
            {
                draw(road, 0, 0);
                return;
            }
            var pivot = 0f;
            var part = 0;
            foreach (var span in spans.OrderBy(span => span.Start).ThenByDescending(span => span.End))
            {
                if (span.End <= pivot) continue;
                if (span.Start > pivot) Draw(pivot, span.Start, 0);
                Draw(Math.Max(pivot, span.Start), span.End, span.Side);
                pivot = span.End;
            }
            if (pivot < 1) Draw(pivot, 1, 0);

            void Draw(float from, float to, int side)
            {
                if (to - from < .0001f) return;
                var slice = road with
                {
                    A = road.A.Lerp(road.B, from), B = road.A.Lerp(road.B, to),
                    LeftA = road.LeftA.Lerp(road.LeftB, from), LeftB = road.LeftA.Lerp(road.LeftB, to)
                };
                draw(slice, side, part++);
            }
        }

        void DrawBridge(StreamRoadside.Road road, int innerSide)
        {
            var walkLeft = road.WalkLeft && innerSide != 1;
            var walkRight = road.WalkRight && innerSide != -1;
            var outward = NevaBridgeArt.UsesCustomRailing(road.Way) ? 0 : .54f;
            var (a, b) = BridgeEdge(road, 1, walkLeft, innerSide == 1 ? 0 : outward);
            var (d, c) = BridgeEdge(road, -1, walkRight, innerSide == -1 ? 0 : outward);
            Deck(a, b, c, d, BridgeMaterial(road.Way), innerSide != 1, innerSide != -1);
            AddPaving(road, walkLeft, walkRight);
        }

        void AddBridgeFence(StreamRoadside.Road road, string id, int side)
        {
            var protectedWalk = BridgeWalkProtection(ways[road.Way]);
            var outward = NevaBridgeArt.UsesCustomRailing(road.Way) ? 0 : .24f;
            var (a, b) = BridgeEdge(road, side, side == 1 ? road.WalkLeft : road.WalkRight, outward);
            var label = $"{id}/{(side == 1 ? 1 : 2)}";
            bridgeEdges.Add((label, road.Way, a, b));
            if (!protectedWalk) return;
            var curbA = road.A + road.LeftA * side + road.LeftA.Normalized() * (.21f * side);
            var curbB = road.B + road.LeftB * side + road.LeftB.Normalized() * (.21f * side);
            bridgeEdges.Add(($"bridge-road-barrier/{label}", road.Way, curbA, curbB));
        }

        void DrawBridgeAbutment(StreamRoadside.Road road, bool start)
        {
            var end = start ? road.A : road.B;
            var offset = start ? road.LeftA : road.LeftB;
            var intoBank = ((road.B - road.A) with { Y = 0 }).Normalized() * (start ? -1 : 1);
            var stone = role[MapSurface.BridgeStone];
            foreach (var side in new[] { -1, 1 })
            {
                var outward = offset.Normalized() * side;
                var curb = end + offset * side;
                var inside = curb + outward * .12f + Vector3.Up * .1f;
                var outside = curb + outward * 1.8f + Vector3.Up * .1f;
                var post = curb + outward * 1.62f + Vector3.Up * .1f;
                if (Own(block, post))
                {
                    stone.Box(post, outward * .205f, intoBank * .21f, .98f);
                    stone.Box(post + Vector3.Up * .94f, outward * .234f, intoBank * .239f, .1f);
                }
                var bankInside = Land(inside + intoBank * 2.25f);
                var bankOutside = Land(outside + intoBank * 2.25f + outward * .31f);
                StreamJunctions.AddOutside(role[MapSurface.BridgeSidewalk], [inside, outside, bankOutside, bankInside],
                    block, pavingMasks, roadside, road.Way);
                stone.ClipQuad(outside, bankOutside, bankOutside - Vector3.Up * .6f, outside - Vector3.Up * 1.18f, block);
            }

            Vector3 Land(Vector3 p) => p with { Y = Math.Clamp(DryMeshHeight(p) + .10f, p.Y - .46f, p.Y + .16f) };
        }

        static (Vector3 A, Vector3 B) BridgeEdge(StreamRoadside.Road road, int side, bool walk, float outward = 0)
        {
            var lift = Vector3.Up * (walk ? .10f : 0);
            return (road.A + Edge(road.LeftA) * side + lift, road.B + Edge(road.LeftB) * side + lift);

            Vector3 Edge(Vector3 lateral) => lateral + lateral.Normalized() * ((walk ? 1.38f : 0) + outward);
        }

        void Deck(Vector3 a, Vector3 b, Vector3 c, Vector3 d, string material, bool left, bool right)
        {
            var mesh = role[material switch
            {
                "stone" or "masonry" or "granite" => MapSurface.BridgeStone,
                "metal" or "steel" or "iron" => MapSurface.BridgeIron,
                _ => MapSurface.Structures
            }];
            var drop = Vector3.Down * .55f;
            if (left) mesh.ClipQuad(a, b, b + drop, a + drop, block);
            if (right) mesh.ClipQuad(c, d, d + drop, c + drop, block);
            mesh.ClipQuad(a + drop, d + drop, c + drop, b + drop, block);
        }

        void BuildTunnelLining(StreamRoadside.Road road, int sharedSide)
        {
            var from = road.A;
            var to = road.B;
            var left = road.LeftA;
            var right = road.LeftB;
            var innerA = left + left.Normalized() * TunnelWallOffset;
            var innerB = right + right.Normalized() * TunnelWallOffset;
            var walls = role[MapSurface.Structures];
            var toe = Vector3.Down * .025f;
            foreach (var side in new[] { -1, 1 })
            {
                if (side == sharedSide) continue;
                var start = from + innerA * side;
                var end = to + innerB * side;
                walls.ClipQuad(from + left * side + toe, start + toe, end + toe, to + right * side + toe, block);
                if (!road.OpenCut)
                {
                    InsideWall(start, end, start + Vector3.Up * TunnelClearance, end + Vector3.Up * TunnelClearance, side);
                    continue;
                }

                var outerA = Flat(from + (left + left.Normalized() * TunnelCutOffset) * side);
                var outerB = Flat(to + (right + right.Normalized() * TunnelCutOffset) * side);
                var edge = outerB - outerA;
                if (edge.LengthSquared() < .0001f) continue;
                foreach (var (a, b) in StreamWaterfront.Spans(outerA, outerB, terrainStep))
                {
                    var p = start.Lerp(end, (a - outerA).Dot(edge) / edge.LengthSquared());
                    var q = start.Lerp(end, (b - outerA).Dot(edge) / edge.LengthSquared());
                    var outerP = GroundEdge(a, p.Y);
                    var outerQ = GroundEdge(b, q.Y);
                    var span = Flat(q - p);
                    foreach (var (first, last) in roadside.FreeSpans(p, q, road.Way, margin: .10f, minLength: .001f,
                        wallTop: (outerP.Y, outerQ.Y)))
                    {
                        var firstEdge = Rim(first);
                        var lastEdge = Rim(last);
                        var topFirst = first with { Y = firstEdge.Y };
                        var topLast = last with { Y = lastEdge.Y };
                        InsideWall(first, last, topFirst, topLast, side);
                        walls.ClipQuad(topFirst, firstEdge, lastEdge, topLast, block);
                        if (Math.Min(topFirst.Y - first.Y, topLast.Y - last.Y) > .85f)
                            AddTunnelRailing(road.Way, side, firstEdge, lastEdge);
                    }

                    Vector3 Rim(Vector3 point) => outerP.Lerp(outerQ,
                        Math.Clamp(Flat(point - p).Dot(span) / span.LengthSquared(), 0, 1));
                }
            }
            if (!road.OpenCut)
            {
                var roof = Vector3.Up * TunnelClearance;
                var leftA = sharedSide == 1 ? left : innerA;
                var leftB = sharedSide == 1 ? right : innerB;
                var rightA = sharedSide == -1 ? left : innerA;
                var rightB = sharedSide == -1 ? right : innerB;
                walls.ClipPolygon([from - rightA + roof, to - rightB + roof,
                    to + leftB + roof, from + leftA + roof], block, top: false);
            }

            void InsideWall(Vector3 a, Vector3 b, Vector3 topA, Vector3 topB, int side) =>
                walls.ClipPolygon(side == 1 ? [b + toe, a + toe, topA, topB] : [a + toe, b + toe, topB, topA],
                    block, top: false);
        }

        static Vector3 ExpandPortal(Vector3 side) => side + side.Normalized() * TunnelCutOffset;

        void DrawTunnelPortal(Vector3 left, Vector3 right)
        {
            var delta = Flat(right - left);
            if (delta.LengthSquared() < .0001f) return;
            foreach (var (a, b) in StreamWaterfront.Spans(Flat(left), Flat(right), terrainStep))
            {
                var yA = Bottom(a);
                var yB = Bottom(b);
                var topA = GroundEdge(a, yA + .16f);
                var topB = GroundEdge(b, yB + .16f);
                role[MapSurface.Structures].ClipPolygon([topA with { Y = yA }, topB with { Y = yB }, topB, topA], block, top: false);
            }
            float Bottom(Vector2 p) =>
                Mathf.Lerp(left.Y, right.Y, Flat(left).DistanceTo(p) / delta.Length()) + TunnelClearance;
        }

        void AddPortalFence(Vector3 left, Vector3 right, Vector3 into, long way)
        {
            var start = GroundEdge(Flat(left - into * .42f), left.Y + TunnelClearance + .16f);
            var finish = GroundEdge(Flat(right - into * .42f), right.Y + TunnelClearance + .16f);
            foreach (var (a, b) in roadside.FreeSpans(start, finish, way, bridge: true, minLength: .5f,
                margin: .10f, crossings: crossings))
            {
                var center = a.Lerp(b, .5f);
                if (!Own(block, center)) continue;
                var axis = b - a;
                props.Add(new StreetProp(FormattableString.Invariant($"tunnel-portal/{way}/{center.X:F2}/{center.Z:F2}"),
                    "fence", "bridge", ArrayPoint(center), Mathf.Atan2(-axis.X, -axis.Z), Flat(axis).Length(),
                    axis.Y, 1.04f, .12f, SlenderRailing: true));
            }
        }

        void AddTunnelRailing(long way, int side, Vector3 a, Vector3 b)
        {
            if (!tunnelRails.TryGetValue((way, side), out var sections)) tunnelRails[(way, side)] = sections = [];
            if (sections.Count != 0)
            {
                var previous = sections[^1];
                var span = b - previous.A;
                var squared = span.LengthSquared();
                if (previous.B.DistanceSquaredTo(a) < .03f * .03f && squared is > .01f and < 36 &&
                    (previous.B - previous.A).Cross(span).LengthSquared() < .08f * .08f * squared)
                {
                    sections[^1] = (previous.A, b);
                    return;
                }
            }
            sections.Add((a, b));
        }

        Vector3 GroundEdge(Vector2 point, float floor)
        {
            var sample = new Vector3(point.X, 0, point.Y);
            return sample with { Y = Math.Max(floor, DryMeshHeight(sample)) + .025f };
        }

        void AddMarkings(StreamRoadside.Road road, Vector3 left, Vector3 right, StreamLanes lanes,
            (RoadTapers.Taper? Taper, float Blend) from, (RoadTapers.Taper? Taper, float Blend) to)
        {
            var lift = Vector3.Up * .024f;
            for (var index = 1; index < lanes.Total; index++)
            {
                var start = road.A - left * Offset(index, from);
                var end = road.B - right * Offset(index, to);
                if (lanes.OpposingBoundary(index))
                {
                    var marking = StreamLanes.Centerline(lanes.Total, lanes.Width / lanes.Total,
                        road.Bridge || road.Tunnel && !road.OpenCut || ways[road.Way].Tag("overtaking") == "no");
                    centerlines.Add(new AxisLine(start, end, left, right, marking, road.Station, road.Way));
                    continue;
                }
                var divider = lanes.Divider(index);
                var line = right.Normalized() * (divider ? .075f : .055f);
                foreach (var (f, g) in MarkingDashes(road.Station, road.Line.Length()))
                {
                    if (!divider && (from.Taper != null || to.Taper != null))
                    {
                        var fraction = (f + g) / 2;
                        var middle = Mathf.Lerp(Offset(index, from), Offset(index, to), fraction);
                        var lower = Mathf.Lerp(Offset(index - 1, from), Offset(index - 1, to), fraction);
                        var upper = Mathf.Lerp(Offset(index + 1, from), Offset(index + 1, to), fraction);
                        if (Math.Min(middle - lower, upper - middle) < .20f) continue;
                    }
                    var p = start.Lerp(end, f) + lift;
                    var q = start.Lerp(end, g) + lift;
                    role[MapSurface.Markings].ClipQuad(p - line, p + line, q + line, q - line, block);
                }
            }

            float Offset(int i, (RoadTapers.Taper? Taper, float Blend) section) => section.Taper is { } taper
                ? Mathf.Lerp(lanes.Boundary(i), taper.Lanes.Boundary(taper.Boundaries[i]), section.Blend) : lanes.Boundary(i);
        }

        void MarkJoinedRoad(StreamRoadside.Road road, long other, Vector3 nearA, Vector3 nearB, Vector3 farA, Vector3 farB,
            float startFraction = 0)
        {
            if (ways[road.Way].Tag("lane_markings") == "no" || ways[other].Tag("lane_markings") == "no") return;
            var first = lanesByWay[road.Way];
            var second = lanesByWay[other];
            var marking = StreamLanes.Centerline(first.Total + second.Total, Math.Min(first.Width / first.Total, second.Width / second.Total),
                road.Bridge || ways[road.Way].Tag("overtaking") == "no" && ways[other].Tag("overtaking") == "no");
            centerlines.Add(new AxisLine(nearA.Lerp(farA, .5f), nearB.Lerp(farB, .5f), road.LeftA, road.LeftB, marking,
                road.Station + startFraction * road.Line.Length(), road.Way, other));
        }

        void DrawCenterline(AxisLine line)
        {
            var meters = Flat(line.B - line.A).Length();
            if (meters < .001f) return;
            if (line.Marking == CenterMarking.Dashed)
            {
                foreach (var (start, end) in MarkingDashes(line.Station, meters)) DrawStrip(start, end, 0);
                return;
            }
            if (line.Marking == CenterMarking.DoubleSolid)
            {
                DrawStrip(0, 1, -.15f);
                DrawStrip(0, 1, .15f);
            }
            else DrawStrip(0, 1, 0);

            void DrawStrip(float start, float end, float offset)
            {
                var left = line.LeftA.Lerp(line.LeftB, start).Normalized();
                var right = line.LeftA.Lerp(line.LeftB, end).Normalized();
                var lift = Vector3.Up * .024f;
                var a = line.A.Lerp(line.B, start) + left * offset + lift;
                var b = line.A.Lerp(line.B, end) + right * offset + lift;
                StreamJunctions.AddOutside(role[MapSurface.Markings],
                    [a - left * .075f, a + left * .075f, b + right * .075f, b - right * .075f],
                    block, crossings, roadside, line.Way, line.JoinedWay);
            }
        }

        void AddLamps(RoadPlan plan, Vector3[] profile, Vector3 left, Vector3 right, float traveled,
            bool bridge, bool walk, float spacing, float stagger)
        {
            var meters = Flat(profile[0]).DistanceTo(Flat(profile[^1]));
            for (float t = Mathf.PosMod(stagger - traveled, spacing); t < meters; t += spacing)
            {
                var fraction = t / meters;
                var station = fraction * (profile.Length - 1);
                var i = Math.Min(Mathf.FloorToInt(station), profile.Length - 2);
                var side = left.Lerp(right, fraction) * tapers.PavementWidth(plan, traveled + t) / 2;
                var outward = side.Normalized();
                var p = profile[i].Lerp(profile[i + 1], station - i) + side +
                    outward * (bridge && !walk ? .30f : 1.1f) + Vector3.Up * (bridge && walk ? .10f : 0);
                if (!Own(block, p)) continue;
                lampSites.Add(($"map-pole/{plan.Way.Id}/{(int)(traveled + t)}", p, plan.Way.Id, bridge, bridge && !walk, outward));
            }
        }

        void AddLampSupport(Vector3 foot, Vector3 outward)
        {
            var mesh = role[MapSurface.FacadeArchitecture];
            mesh.Paint(new Color("#727673"));
            var along = Vector3.Up.Cross(outward) * .28f;
            var inner = foot - outward * .40f + Vector3.Down * .02f;
            var outer = foot + outward * .27f;
            Vector3[] rim = [inner - along, outer - along, outer + along, inner + along];
            mesh.Quad(rim[0], rim[1], rim[2], rim[3], top: true);
            var drop = Vector3.Down * .21f;
            for (var edge = 0; edge < rim.Length; edge++)
            {
                var a = rim[edge];
                var b = rim[(edge + 1) % rim.Length];
                mesh.Quad(a, b, b + drop, a + drop);
            }
            mesh.Quad(rim[3] + drop, rim[2] + drop, rim[1] + drop, rim[0] + drop);
        }

        void AreaSurface(MapArea area, MapSurface surface, Func<Vector3, float> top)
        {
            if (!area.Bounds.Intersects(block)) return;
            foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, block))
            {
                if (surface == MapSurface.Water)
                {
                    role[surface].ClipPolygon([a, b, c, d], block, surface: AtTop);
                    if (area.Tag("water") == "sea")
                    {
                        var outside = new List<List<Vector3>>();
                        var ring = StreamMeshClip.Keep([a, b, c, d], p => p.X - block.Position.X, outside);
                        ring = StreamMeshClip.Keep(ring, p => block.End.X - p.X, outside);
                        if (ring.Count >= 3)
                            waters.Add(ring.Append(ring[0]).Select(p => ArrayPoint(AtTop(p))).ToArray());
                    }
                }
                else if (surface == MapSurface.PalacePaving)
                    PaveTerrainCells([a, b, c, d]);
                else if (surface is MapSurface.Paved or MapSurface.Sett or MapSurface.PavingSlab)
                    StreamJunctions.AddOutside(role[surface], [AtTop(a), AtTop(b), AtTop(c), AtTop(d)], block, pavingMasks, roadside);
                else role[surface].ClipQuad(AtTop(a), AtTop(b), AtTop(c), AtTop(d), block);
            }

            Vector3 AtTop(Vector3 p) => p with { Y = top(p) };

            void PaveTerrainCells(List<Vector3> face)
            {
                var bounds = face.Aggregate(new Rect2(Flat(face[0]), Vector2.Zero), (rect, p) => rect.Expand(Flat(p)));
                var first = ((bounds.Position - block.Position) / terrainStep).Floor().Clamp(Vector2.Zero, Vector2.One * (terrainSide - 2));
                var last = ((bounds.End - block.Position) / terrainStep).Floor().Clamp(Vector2.Zero, Vector2.One * (terrainSide - 2));
                var outside = new List<List<Vector3>>();
                for (var row = (int)first.Y; row <= last.Y; row++)
                for (var column = (int)first.X; column <= last.X; column++)
                {
                    var x = block.Position.X + column * terrainStep;
                    var z = block.Position.Y + row * terrainStep;
                    outside.Clear();
                    var cell = StreamMeshClip.Keep(face, p => p.X - x, outside);
                    cell = StreamMeshClip.Keep(cell, p => x + terrainStep - p.X, outside);
                    cell = StreamMeshClip.Keep(cell, p => p.Z - z, outside);
                    cell = StreamMeshClip.Keep(cell, p => z + terrainStep - p.Z, outside);
                    if (cell.Count < 3) continue;
                    outside.Clear();
                    var east = StreamMeshClip.Keep(cell, p => (p.X - x) - (p.Z - z), outside);
                    if (outside.Count != 0) Pave(outside[0]);
                    Pave(east);
                }

                void Pave(List<Vector3> polygon) =>
                    StreamJunctions.AddOutside(role[surface], polygon.ConvertAll(AtTop), block, pavingMasks, roadside);
            }
        }

        void BuildPlatform(MapArea area)
        {
            var height = Math.Clamp(Number(area.Tag("height"), 1.1f), .15f, 3.5f);
            float Top(Vector3 p) => MeshHeight(p) + height;
            AreaSurface(area, MapSurface.Platform, Top);
            foreach (var ring in area.Holes.Prepend(area.Outer))
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % ring.Length];
                role[MapSurface.Platform].ClipQuad(a with { Y = MeshHeight(a) - .10f }, b with { Y = MeshHeight(b) - .10f },
                    b with { Y = Top(b) }, a with { Y = Top(a) }, block);
            }
        }

        void BuildShip(MapArea area)
        {
            var center = area.Outer.Aggregate(Vector3.Zero, (sum, p) => sum + p) / area.Outer.Length;
            if (!Own(block, center)) return;
            var water = Height(center.X, center.Z) - .4f;
            foreach (var slice in shore)
                if (slice.Area.Contains(center))
                {
                    water = slice.Level(center);
                    break;
                }
            if (StreamShips.Add(area, center, water, role[MapSurface.Vessels]))
                footprints.Add(area.Outer.Select(ArrayPoint).ToArray());
        }

        BuildingShape DescribeBuilding(MapArea area)
        {
            var polygon = area.Outer;
            var owner = polygon.Aggregate(Vector3.Zero, (sum, point) => sum + point) / polygon.Length;
            var part = area.Tag("building:part") is not ("" or "no");
            var parent = part ? envelopes.FirstOrDefault(candidate => candidate.Key != area.Key &&
                candidate.Bounds.Grow(.25f).Encloses(area.Bounds) && polygon.All(p => InOutline(candidate, p))) : null;
            var profile = polygon.Select(MeshHeight).Order().ToArray();
            var monument = StreamFacades.IsMonument(area, parent);
            var anchor = (parent ?? area).Bounds.GetCenter();
            var ground = monument ? MeshHeight(new Vector3(anchor.X, 0, anchor.Y)) : profile[profile.Length / 2];
            var tag = area.Tag("height");
            var defaultLevels = area.Tag("building") == "kiosk" ? 1 : 3;
            var height = tag.Trim() == "0" ? .1f : Math.Clamp(Number(tag,
                Math.Clamp(Number(area.Tag("building:levels"), defaultLevels), 1, 100) * 3.1f), .1f, 400);
            var minHeight = Math.Clamp(Number(area.Tag("min_height"), Number(area.Tag("building:min_level"), 0) * 3.1f), 0, Math.Max(0, height - .1f));
            var baseY = minHeight > .01f ? ground + minHeight : Math.Min(ground, profile[0]) - .7f;
            if (minHeight < 4.5f && Number(area.Tag("layer"), 0) > 0 && !StreamFacades.RoofOnly(area))
            {
                var crossing = BuildingRoads(area, owner).Where(road => CrossesBuilding(area, road))
                    .Select(road => Math.Max(road.A.Y, road.B.Y) + 4.5f).DefaultIfEmpty(baseY).Max();
                if (crossing > baseY)
                {
                    baseY = crossing;
                    minHeight = Math.Max(0, baseY - ground);
                    height = tag.Length == 0 && area.Tag("building:levels").Length == 0
                        ? minHeight + 3.2f : Math.Max(height, minHeight + .1f);
                }
            }
            return new BuildingShape(area, parent, owner, ground, baseY, height, minHeight, part);
        }

        void BuildFoundation(BuildingShape shape)
        {
            var (area, parent, owner, ground, baseY, height, minHeight, part) = shape;
            if (KlodtHorseArt.At(area.Key) is { } horseGroup)
            {
                var deck = roadside.Around(owner, 38).Where(road => road.Bridge && !road.Tunnel)
                    .Select(road => road.Nearest(owner)).OrderBy(point => Flat(point - owner).LengthSquared())
                    .Select(point => (Vector3?)point).FirstOrDefault();
                if (deck is { } bridge && Flat(bridge - owner).LengthSquared() < 36 * 36)
                {
                    KlodtHorseArt.Add(horseGroup, owner with { Y = bridge.Y + .10f }, role[MapSurface.MonumentStone],
                        role[MapSurface.MonumentBronze]);
                    footprints.Add(area.Outer.Select(ArrayPoint).ToArray());
                }
                return;
            }
            if (StreamLandmarkArt.TryAdd(area, owner with { Y = ground }, role))
            {
                footprints.Add(area.Outer.Select(ArrayPoint).ToArray());
                return;
            }
            var useModel = replacePalace && PalaceArt.Replaces(area.Id);
            if (useModel && area.Id == PalaceArt.BuildingId) palaceFloor = ground;
            var polygon = area.Outer;
            var members = groups[shape.Group];
            var monument = StreamFacades.IsMonument(area, parent);
            if (!part && monument && area.Tag("building:parts") == "vertical" &&
                members.Any(member => member.Part && member.MinHeight < .02f && member.Height < 3 &&
                    member.Area.Bounds.Size.LengthSquared() >= area.Bounds.Size.LengthSquared() * .60f) &&
                (members.Any(member => member.Part && member.Height >= height * .92f) ||
                    shellsByParent[area.Key].Any(shell => shell.Top >= height * .92f))) return;
            var cuts = new StreamBuildingCuts();
            var cutBounds = area.Bounds.Grow(.18f);
            var buildingPassages = passages.Where(passage => passage.Bounds.Grow(.25f).Intersects(cutBounds))
                .Select(passage => passage.FitToFacades(area)).ToArray();
            foreach (var passage in buildingPassages)
                if (passage.Vaulted) cuts.AddVaultedPassage(passage, StreamBuildingCuts.PassageOverlap);
                else cuts.AddPassage(passage, passage.Clearance, approach: StreamBuildingCuts.PassageOverlap);
            if (baseY < ground + 4.5f && !StreamFacades.RoofOnly(area))
                foreach (var road in BuildingRoads(area, owner))
                    if (ways[road.Way].Tag("tunnel") != "building_passage" && CrossesBuilding(area, road) &&
                        !buildingPassages.Any(passage => passage.CoversApproach(road.A, road.B)))
                        cuts.AddPassage(new StreamBuildingCuts.Passage(road.A, road.B, road.HalfWidth * 2 + .6f), 4.5f, .12f);
            NevaBridgeArt.CutObukhovskyApproach(area, owner, roadside, cuts);
            if (area.Tag("building") == "triumphal_arch") cuts.AddArchedOpening(area, baseY, height);
            if (FortressWallsArt.Replaces(area))
            {
                var anchor = area.Bounds.GetCenter();
                var wallGround = Height(anchor.X, anchor.Y);
                FortressWallsArt.Add(area, block, wallGround, cuts, buildingPassages, role);
                if (Own(block, owner)) footprints.Add(polygon.Select(ArrayPoint).ToArray());
                var localPassages = buildingPassages.Where(passage => Own(block, (passage.A + passage.B) / 2)).ToArray();
                if (localPassages.Length > 0)
                    AddPassageLining(area, baseY, wallGround + FortressWallsArt.Height(area), new Color("#736255"), localPassages);
                return;
            }
            if (area.Key == MikhailovskyCastleArt.AreaKey)
            {
                MikhailovskyCastleArt.Add(area, owner with { Y = ground }, role, cuts);
                footprints.Add(polygon.Select(ArrayPoint).ToArray());
                if (buildingPassages.Length > 0)
                    AddPassageLining(area, baseY, ground + 24.36f, new Color("#996f5a"), buildingPassages);
                return;
            }
            foreach (var member in members)
            {
                if (!member.Part || member.Area.Key == area.Key || StreamFacades.RoofOnly(member.Area) ||
                    part && string.CompareOrdinal(member.Area.Key, area.Key) >= 0 || !member.Area.Bounds.Grow(.01f).Intersects(cutBounds)) continue;
                cuts.AddPart(member.Area, member.Floor, member.Top, cutBounds);
            }

            var surfaceHeight = height;
            if (!part)
            {
                var upper = members.Where(member => member.Part && member.MinHeight >= 3).ToArray();
                var lowTier = upper.Where(member => member.MinHeight <= 10).ToArray();
                var largest = upper.Length == 0 ? 0 : upper.Max(member => Math.Abs(Area(member.Area.Outer)));
                var broad = largest >= Math.Abs(Area(polygon)) * .15f
                    ? upper.Where(member => Math.Abs(Area(member.Area.Outer)) >= largest * .70f) : [];
                var supports = lowTier.Length > 0 ? lowTier : broad;
                var levels = supports.Select(member => member.MinHeight).Where(level => level < height).ToArray();
                if (levels.Length > 0 && members.Any(member => member.Part && member.Height >= height * .8f))
                    surfaceHeight = Math.Max(minHeight, levels.Min());
                foreach (var shell in shellsByParent[area.Key])
                    if (shell.Top >= height * .8f && Math.Abs(Area(shell.Lower)) >= Math.Abs(Area(polygon)) * .15f)
                        surfaceHeight = Math.Min(surfaceHeight, Math.Max(minHeight, shell.Bottom));
            }
            var top = ground + surfaceHeight;
            var (material, wall) = StreamFacades.WallFinish(area, parent, (float)Seed((parent ?? area).Id), out var fromMap);
            var mesh = useModel ? role[MapSurface.PalaceCollision] : PaintRoof(area, monument, (material, wall));
            var roofArea = surfaceHeight == height ? area : area with { Tags = new(area.Tags) { ["roof:shape"] = "flat" } };
            var roof = StreamRoof.Read(roofArea, top, surfaceHeight, Number(area.Tag("roof:height"), Math.Min(surfaceHeight * .35f, 2.8f)),
                Number(area.Tag("roof:direction"), -1));
            roof.Add(area, mesh, cuts);
            footprints.Add(polygon.Select(ArrayPoint).ToArray());
            if (StreamFacades.RoofOnly(area)) return;
            var kind = area.Tag("building");
            var facadeArea = area;
            if (kind.Length == 0 && area.Tag("building:part") == "yes" && parent is { } envelope)
            {
                kind = envelope.Tag("building");
                facadeArea = area with { Tags = new(area.Tags) { ["building"] = kind } };
            }
            var windowed = !useModel && StreamFacades.HasWindows(area, parent);
            var facadeSurface = monument && !windowed && material != "marble"
                ? StreamMaterials.Monument(material) : StreamFacades.Surface(material, kind, windowed);
            var styled = facadeMode == StreamFacadeMode.Architecture && !useModel && !monument && kind is not ("construction" or "ruins");
            if (styled) wall = StreamFacades.RefinedColour(facadeSurface, wall, fromMap);
            if (buildingPassages.Length > 0)
                AddPassageLining(area, baseY, roof.Eaves, wall.Darkened(.28f), buildingPassages);
            var facade = useModel ? role[MapSurface.PalaceCollision] : role[facadeSurface];
            var bare = windowed ? role[StreamFacades.Surface(material, kind, false)] : facade;
            var recessedSurface = StreamFacades.Recessed(facadeSurface, material);
            var classical = styled && windowed && StreamFacades.HasClassicalDetails(area, parent);
            StreamFacades.Profile? profile = styled && windowed ? StreamFacades.WindowProfile(facadeSurface, wall) : null;
            facade.Paint(wall);
            bare.Paint(wall);
            var floorHeight = Math.Max(2.5f, (roof.Eaves - baseY) /
                Math.Max(1, Number(area.Tag("building:levels"), Mathf.Round((roof.Eaves - baseY) / 3.2f))));
            var hasStoneBase = !useModel && !part && StreamFacades.HasStoneBase(area);
            var stoneBaseColour = new Color(styled ? "#625d55" : "#626970");
            Func<Vector3, float>? frontageHeight = !part && minHeight < .3f ? MeshHeight : null;
            foreach (var ring in area.Holes.Prepend(polygon))
            {
                var exterior = ring == polygon;
                var reverse = (Area(ring) > 0) == exterior;
                var hasCustomFacade = exterior && StreamLandmarkArt.HasCustomFacade(area);
                var stoneBase = hasStoneBase && exterior;
                var retail = exterior && profile.HasValue && frontageHeight != null && StreamFacadeWindows.IsRetail(area);
                foreach (var span in StreamFacadeWindows.WallSpans(ring, profile.HasValue && !hasCustomFacade))
                {
                    var a = ring[span.Start]; var b = ring[(span.Start + span.Edges) % ring.Length];
                    if (reverse) (a, b) = (b, a);
                    var distance = Flat(a).DistanceTo(Flat(b));
                    if (distance < .01f) continue;
                    if (hasCustomFacade && StreamLandmarkArt.TryAddFacade(area, a, b, ground, city, role, cuts)) continue;
                    var recessed = facadeMode != StreamFacadeMode.Flat && windowed && kind is not ("construction" or "ruins") &&
                        StreamFacadeWindows.TryAdd(facadeArea, a, b, baseY, roof.Eaves,
                            floorHeight, wall, classical, role[recessedSurface], role[MapSurface.FacadeWindowTrim],
                            role[MapSurface.FacadeGlass], role[MapSurface.FacadeArchitecture], cuts, frontageHeight,
                            stoneBase ? new(role[MapSurface.StoneRecessedFacade], stoneBaseColour) : null,
                            profile, streetFacing: retail && FacesStreet(a, b));
                    var wallMesh = facade;
                    if (recessed)
                    {
                        if (!facadeCollisions.TryGetValue(recessedSurface, out var hull))
                            facadeCollisions.Add(recessedSurface, hull = new MeshTriangles());
                        wallMesh = hull;
                    }
                    var lowerFacade = stoneBase && !recessed
                        ? role[windowed ? MapSurface.StoneFacade : MapSurface.BareStoneFacade] : null;
                    lowerFacade?.Paint(stoneBaseColour);
                    for (var i = 0; i < span.Edges; i++)
                    {
                        var index = (span.Start + i) % ring.Length;
                        var from = ring[index]; var to = ring[(index + 1) % ring.Length];
                        if (reverse) (from, to) = (to, from);
                        DrawFacadeEdge(from, to, wallMesh, lowerFacade, stoneBase);
                    }
                }
            }

            void DrawFacadeEdge(Vector3 a, Vector3 b, MeshTriangles wallMesh, MeshTriangles? lowerFacade, bool stoneBase)
            {
                var distance = Flat(a).DistanceTo(Flat(b));
                if (distance < .01f) return;
                var wallFloor = baseY;
                var slices = roof.Raised ? Math.Clamp(Mathf.CeilToInt(distance / 5), 1, 64) : 1;
                for (var j = 0; j < slices; j++)
                {
                    var p = a.Lerp(b, j / (float)slices); var q = a.Lerp(b, (j + 1) / (float)slices);
                    var topA = roof.At(p);
                    var topB = roof.At(q);
                    var from = j * distance / slices;
                    var to = (j + 1) * distance / slices;
                    var wallTop = windowed ? Math.Max(baseY, roof.Eaves) : Math.Max(topA, topB);
                    if (lowerFacade != null)
                    {
                        wallFloor = Math.Min(baseY + floorHeight, wallTop);
                        StreamFacades.AddWall(lowerFacade, p, q, baseY, Math.Min(topA, wallFloor), Math.Min(topB, wallFloor),
                            from, to, baseY, floorHeight, cuts);
                    }
                    StreamFacades.AddWall(wallMesh, p, q, wallFloor, Math.Min(topA, wallTop), Math.Min(topB, wallTop),
                        from, to, baseY, floorHeight, cuts);
                    if (windowed)
                        StreamFacades.AddWall(bare, p, q, wallTop, Math.Max(topA, wallTop), Math.Max(topB, wallTop),
                            from, to, baseY, floorHeight, cuts);
                }
                if (!windowed || part || members.Count() > 1) return;
                var edge = b - a;
                var outside = new Vector3(-edge.Z, 0, edge.X) * (.14f / distance);
                var trim = role[MapSurface.FacadeTrim];
                StreamFacades.AddTrim(trim, a, b, outside, baseY, Math.Min(baseY + .55f, roof.Eaves),
                    (stoneBase ? stoneBaseColour : wall).Darkened(.35f), cuts);
                StreamFacades.AddTrim(trim, a, b, outside, Math.Max(baseY + .55f, roof.Eaves - .2f), roof.Eaves, wall.Lightened(.12f), cuts);
            }
        }

        bool FacesStreet(Vector3 a, Vector3 b)
        {
            var center = a.Lerp(b, .5f);
            var along = Flat(b - a).Normalized();
            var outside = new Vector2(-along.Y, along.X);
            var ground = MeshHeight(center);
            return roadside.Around(center, 36).Any(road =>
            {
                if (road.Tunnel || road.Bridge || Math.Abs(road.Line.Normalized().Dot(along)) < .72f) return false;
                var nearest = road.Nearest(center);
                var offset = Flat(nearest - center);
                return offset.Dot(outside) > .5f && offset.Length() <= road.HalfWidth + 15 &&
                    Math.Abs(nearest.Y - ground) < 2.5f;
            });
        }

        void AddPassageLining(MapArea area, float floor, float eaves, Color colour, StreamBuildingCuts.Passage[] buildingPassages)
        {
            var lining = role[MapSurface.BuildingPassage];
            lining.Paint(colour);
            foreach (var passage in buildingPassages)
                if (!passage.HasLining && !passage.Vaulted)
                    StreamBuildingCuts.AddLining(passage, area, floor, eaves, lining, role[MapSurface.Paved], MeshHeight);
        }

        static (string Material, Color Colour) WallFinish(MapArea area, MapArea? parent) =>
            StreamFacades.WallFinish(area, parent, (float)Seed((parent ?? area).Id));

        MeshTriangles PaintRoof(MapArea area, bool monument, (string Material, Color Colour) wall)
        {
            var surface = monument ? StreamMaterials.Monument(area.Tags.GetValueOrDefault("roof:material", wall.Material))
                : StreamMaterials.Roof(area);
            var mesh = role[surface];
            mesh.Paint(StreamFacades.RoofColour(area, wall.Colour));
            return mesh;
        }

        bool CanCloseRoofShell(StreamRoofShells.Shell shell) =>
            !passages.Any(passage => passage.Bounds.Grow(5).Intersects(shell.Bounds)) &&
            (shell.Bottom >= 4.5f || !shell.Faces.Any(CrossesRoad));

        bool CrossesRoad(StreamRoofShells.Facet face)
        {
            var center = face.Area.Bounds.GetCenter();
            return BuildingRoads(face.Area, new Vector3(center.X, 0, center.Y)).Any(road => CrossesBuilding(face.Area, road));
        }

        static bool CrossesBuilding(MapArea area, StreamRoadside.Road road)
        {
            if (area.Contains(road.A) || area.Contains(road.B) || area.Contains(road.A.Lerp(road.B, .5f))) return true;
            var start = Flat(road.A);
            var end = Flat(road.B);
            var direction = end - start;
            var length = direction.Length();
            if (length <= .05f) return false;
            var unit = direction / length;
            foreach (var ring in area.Holes.Prepend(area.Outer))
            for (var i = 0; i < ring.Length; i++)
            {
                var hit = Geometry2D.SegmentIntersectsSegment(start, end, Flat(ring[i]), Flat(ring[(i + 1) % ring.Length]));
                if (hit.VariantType != Variant.Type.Vector2) continue;
                var t = (hit.AsVector2() - start).Dot(unit);
                if (Inside(t - .05f) || Inside(t + .05f)) return true;
            }
            return false;

            bool Inside(float t) => t > 0 && t < length && area.Contains(road.A.Lerp(road.B, t / length));
        }

        IEnumerable<StreamRoadside.Road> BuildingRoads(MapArea area, Vector3 owner) =>
            roadside.Around(owner, area.Bounds.Size.Length() * .5f + 20).Where(road => !road.Bridge && !road.Tunnel &&
                road.Way != FortressWallsArt.PetrovskyAccess &&
                new Rect2(Flat(road.A), Vector2.Zero).Expand(Flat(road.B)).Grow(road.HalfWidth + .3f).Intersects(area.Bounds));

        static bool InOutline(MapArea area, Vector3 point)
        {
            if (area.Contains(point)) return true;
            var p = Flat(point);
            foreach (var hole in area.Holes)
            {
                if (NearRing(hole)) return true;
                if (MapArea.Inside(hole, point)) return false;
            }
            return NearRing(area.Outer);

            bool NearRing(Vector3[] ring)
            {
                for (var i = 0; i < ring.Length; i++)
                {
                    var a = Flat(ring[i]);
                    var edge = Flat(ring[(i + 1) % ring.Length]) - a;
                    var squared = edge.LengthSquared();
                    if (squared < .0001f) continue;
                    var nearest = a + edge * Math.Clamp((p - a).Dot(edge) / squared, 0, 1);
                    if (p.DistanceSquaredTo(nearest) < .25f * .25f) return true;
                }
                return false;
            }
        }

        void SampleDryTerrain()
        {
            for (int z = 0; z < terrainSide; z++)
            for (int x = 0; x < terrainSide; x++)
            {
                var p = new Vector3(block.Position.X + x * terrainStep, 0, block.Position.Y + z * terrainStep);
                var i = z * terrainSide + x;
                dryLandMesh[i] = p with { Y = DryLandHeight(p, Height(p.X, p.Z)) };
            }
        }

        void WriteTerrain()
        {
            for (int z = 0; z < terrainSide - 1; z++)
            for (int x = 0; x < terrainSide - 1; x++)
            {
                var i = z * terrainSide + x;
                var grid = shoreTerrain.Cuts(new Vector2I(x, z)) ? dryLandMesh : landMesh;
                shoreTerrain.AddCell(role[MapSurface.Terrain], new Vector2I(x, z),
                    grid[i], grid[i + 1], grid[i + terrainSide + 1], grid[i + terrainSide], roadside);
            }
        }

        float DryLandHeight(Vector3 p, float y) => roadside.ClearGroundUnderBridge(p, grade.At(p.X, p.Z, y));

        float LandHeight(Vector3 p, float dry)
        {
            foreach (var water in shore)
                if (water.Area.Contains(p)) return shoreTerrain.BedHeight(p, dry, water.Level(p));
            return dry;
        }

        float DryMeshHeight(Vector3 p) => InterpolateTerrain(p, dryLandMesh, dry: true);
        float MeshHeight(Vector3 p) => InterpolateTerrain(p, landMesh, dry: false);

        float InterpolateTerrain(Vector3 p, Vector3[] grid, bool dry)
        {
            var x = (p.X - block.Position.X) / terrainStep;
            var z = (p.Z - block.Position.Y) / terrainStep;
            if (x < 0 || z < 0 || x > terrainSide - 1 || z > terrainSide - 1)
            {
                var raw = Height(p.X, p.Z);
                var ground = DryLandHeight(p, raw);
                return dry ? ground : LandHeight(p, ground);
            }
            var ix = Math.Min(terrainSide - 2, Mathf.FloorToInt(x));
            var iz = Math.Min(terrainSide - 2, Mathf.FloorToInt(z));
            if (!dry && shoreTerrain.Cuts(new Vector2I(ix, iz)))
            {
                var ground = InterpolateTerrain(p, dryLandMesh, dry: true);
                return LandHeight(p, ground);
            }
            var u = x - ix; var v = z - iz;
            var i = iz * terrainSide + ix;
            var a = grid[i].Y; var d = grid[i + terrainSide + 1].Y;
            if (u >= v) return a * (1 - u) + grid[i + 1].Y * (u - v) + d * v;
            return a * (1 - v) + grid[i + terrainSide].Y * (v - u) + d * u;
        }
    }

    private static IEnumerable<(float Start, float End)> MarkingDashes(float station, float length)
    {
        const float dash = 3, period = 12;
        if (length < .001f) yield break;
        for (var t = -(station % period); t < length; t += period)
        {
            var from = Math.Clamp(t / length, 0, 1);
            var to = Math.Clamp((t + dash) / length, 0, 1);
            if (to > from) yield return (from, to);
        }
    }

    internal static bool IsLocalAsphalt(MapWay way, StreamLanes lanes) => lanes.Total <= 2 && lanes.Width <= 7.2f &&
        way.Tag("highway") is "residential" or "living_street" or "service" or "unclassified";

    internal static float? LampSpacing(MapWay way, float width, bool sidewalk)
    {
        var lit = way.Tag("lit");
        if (width < 5 || lit == "no") return null;
        var main = way.Tag("highway") is "primary" or "secondary" or "tertiary";
        var local = way.Tag("highway") is "residential" or "living_street" or "unclassified";
        if (lit != "yes" && !main && !(local && sidewalk)) return null;
        return main || width >= 11 || way.Tag("bridge") is not ("" or "no") ? 32 : 28;
    }

    internal static float BuildingPassageClearance(MapWay way)
    {
        var tag = way.Tag("maxheight");
        var nominal = Number(tag, tag == "below_default" ? 3.15f : 4.0f);
        return Math.Clamp(Number(way.Tag("maxheight:physical"), nominal), 2, 6.5f);
    }

    private static bool IsMotorRoad(MapWay way) => MotorRoads.Contains(way.Tag("highway")) && way.Tag("area") != "yes" &&
        way.Tag("access") is not ("private" or "no") && way.Tag("motor_vehicle") != "no" && way.Tag("motorcar") != "no";

    private static RoadInfo[] BuildRoads(List<RoadSegment> segments, Dictionary<long, MapPoint> points, NodeRestriction[] restrictions,
        RoadTapers tapers, Func<RoadSegment, bool, (Vector3? Site, Vector3? Gantry)>? signalSites = null)
    {
        var edges = new List<RoadInfo>();
        var laneTurns = new Dictionary<(long Way, bool Reverse), LaneTurn[]>();
        foreach (var segment in segments)
        {
            if (segment.Plan.Lanes.Travels(false)) Add(segment, false);
            if (segment.Plan.Lanes.Travels(true)) Add(segment, true);
        }
        var adjacency = edges.ToLookup(edge => edge.From);
        var turns = restrictions.ToLookup(rule => (rule.Via, rule.From));
        return edges.Select(edge => edge with
        {
            Next = adjacency[edge.To].Where(next => edge.From != next.To &&
                Math.Abs(edge.Points[^1][1] - next.Points[0][1]) < .55f &&
                turns[(edge.To, edge.Way)].All(rule => rule.Allows(next.Way))).Select(next => next.Id).ToArray()
        }).ToArray();

        void Add(RoadSegment s, bool back)
        {
            var plan = s.Plan;
            var way = plan.Way;
            var from = way.Nodes[s.Index + (back ? 1 : 0)];
            var to = way.Nodes[s.Index + (back ? 0 : 1)];
            var last = back ? s.Profile[0] - s.Profile[1] : s.Profile[^1] - s.Profile[^2];
            var target = points.GetValueOrDefault(to);
            var signal = target?.Highway == "traffic_signals" &&
                target.SignalDirection?.Trim().ToLowerInvariant() != (back ? "forward" : "backward")
                ? (Math.Abs(last.X) > Math.Abs(last.Z) ? 1 : 0) : -1;
            var location = signal >= 0 && !plan.Tunnel ? signalSites?.Invoke(s, back) : null;
            var speedTag = way.Tag("maxspeed");
            var speed = Number(speedTag, way.Tag("highway") switch
            { "motorway" => 90, "living_street" => 20, "service" => 25, _ => 50 }) / 3.6f;
            speed = Math.Clamp(speed * (speedTag.Contains("mph", StringComparison.OrdinalIgnoreCase) ? 1.609344f : 1), 5, 36);
            var name = way.Tag("name");
            var offsets = plan.Lanes.Offsets(back);
            if (!laneTurns.TryGetValue((way.Id, back), out var turnsForDirection))
                laneTurns[(way.Id, back)] = turnsForDirection = LaneTurns(way, plan.Lanes, back, includeReverse: true);
            var before = s.Index == 0 && tapers.AtEnd(plan, false) is { LaneMerge: true } start ? start.Other : 0;
            var after = s.Index + 1 == plan.Points.Length - 1 && tapers.AtEnd(plan, true) is { LaneMerge: true } end ? end.Other : 0;
            edges.Add(new RoadInfo($"{way.Id}/{from}/{to}/{s.Index}", name.Length == 0 ? "Безымянная улица" : name,
                plan.Lanes.PavedWidth, plan.Lanes.Total, plan.Lanes.Estimated, offsets, speed, plan.Bridge, plan.Tunnel,
                (back ? s.Profile.Reverse() : s.Profile).Select(ArrayPoint).ToArray(), signal, [], from, to, way.Id, way.Tag("highway"),
                plan.Lanes.Shared)
            {
                Reverse = back,
                BusStop = target?.BusStop == true,
                TurnLanes = turnsForDirection.Length > 0 ? turnsForDirection : null,
                TaperFrom = back ? after : before,
                TaperTo = back ? before : after,
                SignalSite = location?.Site,
                GantrySignalSite = location?.Gantry,
                LaneVariation = tapers.Covers(plan, s.Index + 1, laneMergesOnly: true) ? LaneVariation(s, offsets, back) : null,
                PavementWidths = tapers.Covers(plan, s.Index + 1) ? PavementWidths(s, back) : null
            });
        }

        float[] PavementWidths(RoadSegment segment, bool reverse)
        {
            var plan = segment.Plan;
            var stations = plan.Station;
            return Enumerable.Range(0, segment.Profile.Length).Select(i =>
            {
                var fraction = i / (float)(segment.Profile.Length - 1);
                var station = Mathf.Lerp(stations[segment.Index], stations[segment.Index + 1], reverse ? 1 - fraction : fraction);
                return tapers.PavementWidth(plan, station);
            }).ToArray();
        }

        float[][] LaneVariation(RoadSegment segment, float[] offsets, bool reverse)
        {
            var plan = segment.Plan;
            var samples = offsets.Select(_ => new float[segment.Profile.Length]).ToArray();
            var targets = new Dictionary<RoadTapers.Taper, float[]>();
            for (var i = 0; i < segment.Profile.Length; i++)
            {
                var fraction = i / (float)(segment.Profile.Length - 1);
                var station = Mathf.Lerp(plan.Station[segment.Index], plan.Station[segment.Index + 1], reverse ? 1 - fraction : fraction);
                var (taper, blend) = tapers.At(plan, station);
                var narrow = taper == null ? offsets : Target(taper);
                var dropFromLeft = taper != null && (reverse ? taper.BackwardLeft : taper.ForwardLeft);
                var drop = dropFromLeft ? offsets.Length - narrow.Length : 0;
                for (var lane = 0; lane < samples.Length; lane++)
                    samples[lane][i] = Mathf.Lerp(offsets[lane], narrow[Math.Clamp(lane - drop, 0, narrow.Length - 1)], blend);
            }
            return samples;

            float[] Target(RoadTapers.Taper taper)
            {
                if (!targets.TryGetValue(taper, out var offsets)) targets[taper] = offsets = taper.Lanes.Offsets(reverse);
                return offsets;
            }
        }
    }

    internal static Vector3 RoadNormal(Vector3[] points, int i)
    {
        if (i == 0) return Lateral(points[0], points[1]);
        if (i == points.Length - 1) return Lateral(points[^2], points[^1]);
        var a = Lateral(points[i - 1], points[i]);
        var b = Lateral(points[i], points[i + 1]);
        var middle = (a + b).Normalized();
        return middle == Vector3.Zero ? b : middle / Math.Max(.62f, middle.Dot(b));
    }

    private static Vector3 Lateral(Vector3 a, Vector3 b) => new Vector3(b.Z - a.Z, 0, a.X - b.X).Normalized();
    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
    private static bool Own(Rect2 block, Vector3 point) => block.HasPoint(Flat(point));
    internal static float[] ArrayPoint(Vector3 p) => [p.X, p.Y, p.Z];
    private static float Number(string tag, float fallback)
    {
        var raw = tag.Split(' ', ';')[0];
        return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) && n > 0
            ? n : fallback;
    }

    private static float Area(Vector3[] polygon)
    {
        var offset = Flat(polygon[0]);
        float area = 0;
        for (int i = 1; i < polygon.Length - 1; i++)
            area += (Flat(polygon[i]) - offset).Cross(Flat(polygon[i + 1]) - offset);
        return area;
    }
}
