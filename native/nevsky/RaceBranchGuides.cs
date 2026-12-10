using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class RaceBranchGuides(Node3D owner, string[] route, bool circuit)
{
    private const float Height = 2.45f;
    private const int Limit = 5;
    private const float DrawDistance = 115;

    internal readonly record struct Panel(Vector3 Position, Vector3 Forward, float Width, float Arrow);

    private readonly Dictionary<string, string> continuation = RouteContinuations(route, circuit);
    private readonly HashSet<string> routeEdges = new(route, StringComparer.Ordinal);
    private readonly List<MeshInstance3D> meshes = [];
    private Panel[] panels = [];
    private Vector2I lastCell;
    private int network = -1;

    internal void Update(CityData city, CityStream stream, Vector3 position)
    {
        var cell = stream.Cell(position);
        if (network != city.NetworkVersion || cell != lastCell)
        {
            lastCell = cell;
            network = city.NetworkVersion;
            panels = Find(city, city.Near(position, 1));
        }

        var selected = panels
            .Where(panel => panel.Position.DistanceSquaredTo(position) < DrawDistance * DrawDistance)
            .OrderBy(panel => panel.Position.DistanceSquaredTo(position)).Take(Limit).ToArray();
        for (var i = 0; i < selected.Length; i++)
        {
            if (i == meshes.Count) meshes.Add(Create());
            var panel = selected[i];
            var node = meshes[i];
            node.Position = panel.Position + Vector3.Up * (Height * .5f + .12f);
            node.Basis = Basis.LookingAt(panel.Forward, Vector3.Up).ScaledLocal(new Vector3(panel.Width, Height, 1));
            ((ShaderMaterial)node.MaterialOverride!).SetShaderParameter("arrow_side", panel.Arrow);
            node.Visible = stream.IsReady(panel.Position);
        }
        for (var i = selected.Length; i < meshes.Count; i++) meshes[i].Hide();
    }

    internal void Hide()
    {
        foreach (var mesh in meshes) mesh.Hide();
    }

    internal void Clear()
    {
        foreach (var mesh in meshes)
        {
            owner.RemoveChild(mesh);
            mesh.QueueFree();
        }
        meshes.Clear();
    }

    internal Panel[] Find(CityData city, IEnumerable<RoadInfo> roads)
    {
        var local = new List<Panel>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var localRoads = roads.ToArray();
        var departures = localRoads.ToLookup(road => road.From);
        foreach (var road in localRoads)
        {
            if (!continuation.TryGetValue(road.Id, out var nextId) || city.GeneratedRoad(nextId) is not { } next) continue;
            foreach (var branch in OpenDepartures(road))
                if (!routeEdges.Contains(branch.Id) &&
                    TryPlace(road, next, branch, FollowBranch, edge => OppositeCarriageway(road, edge)) is { } panel &&
                    placed.Add(branch.Id) &&
                    local.All(other => other.Position.DistanceSquaredTo(panel.Position) > 16))
                    local.Add(panel);
        }
        return local.ToArray();

        IEnumerable<RoadInfo> OpenDepartures(RoadInfo road) => road.To == 0 || road.Points.Length < 2
            ? [] : departures[road.To].Where(next => road.From != next.To && next.Points.Length >= 2 &&
                next.Offsets.Length > 0 && Math.Abs(road.Points[^1][1] - next.Points[0][1]) < .55f);

        RoadInfo? OppositeCarriageway(RoadInfo approach, RoadInfo branch)
        {
            if (approach.Name is "" or "Безымянная улица") return null;
            var forward = approach.TrafficPath.Sample(approach.TrafficPath.Length).Forward;
            return OpenDepartures(branch).FirstOrDefault(next => next.Name == approach.Name &&
                next.Bridge == branch.Bridge && next.Tunnel == branch.Tunnel &&
                forward.Dot(next.TrafficPath.Sample(0).Forward) < -.8f);
        }

        RoadInfo? FollowBranch(RoadInfo road)
        {
            var forward = road.TrafficPath.Sample(road.TrafficPath.Length).Forward;
            return OpenDepartures(road)
                .Where(next => !routeEdges.Contains(next.Id) && next.Bridge == road.Bridge && next.Tunnel == road.Tunnel &&
                    (next.Way == road.Way || road.Name != "Безымянная улица" && road.Name == next.Name))
                .Select(next => (Road: next, Alignment: forward.Dot(next.TrafficPath.Sample(0).Forward)))
                .Where(next => next.Alignment > .45f).OrderByDescending(next => next.Alignment)
                .FirstOrDefault().Road;
        }
    }

    internal static Panel? TryPlace(RoadInfo incoming, RoadInfo next, RoadInfo branch,
        Func<RoadInfo, RoadInfo?>? follow = null, Func<RoadInfo, RoadInfo?>? opposite = null)
    {
        if (incoming.To == 0 || incoming.To != branch.From || incoming.From == branch.To ||
            next.From != branch.From || branch.Id == next.Id || incoming.Points.Length < 2 ||
            next.Points.Length < 2 || branch.Points.Length < 2 || branch.Offsets.Length == 0 ||
            branch.Bridge != next.Bridge || branch.Tunnel != next.Tunnel ||
            Math.Abs(branch.Points[0][1] - next.Points[0][1]) > .55f)
            return null;

        var setback = Math.Clamp(Math.Max(incoming.Width, next.Width) * .5f + 4, 8, 24);
        var station = setback;
        var traversed = 0f;
        RoadInfo? farCurb = null;
        for (var edge = 0; edge < 6; edge++)
        {
            var length = branch.TrafficPath.Length;
            var crossing = farCurb == null && traversed + length <= setback + 14 ? opposite?.Invoke(branch) : null;
            if (crossing == null && length >= station + 2.5f) break;
            if (follow?.Invoke(branch) is not { } link) return null;
            traversed += length;
            station = Math.Max(0, station - length);
            branch = link;
            if (crossing == null) continue;
            var acrossRoad = crossing.TrafficPath.Sample(0).Forward.Cross(Vector3.Up);
            var crossingAlignment = Math.Abs(branch.TrafficPath.Sample(0).Forward.Dot(acrossRoad));
            if (crossingAlignment < .55f) return null;
            station = Math.Max(station, (crossing.Width * .5f + .5f) / crossingAlignment);
            farCurb = crossing;
        }
        var path = branch.TrafficPath;
        if (path.Length < station + 2.5f) return null;
        var (point, forward) = path.Sample(station);
        if (forward.LengthSquared() < .9f) return null;
        var across = forward.Cross(Vector3.Up);
        var nextPath = next.TrafficPath;
        var nextPoint = nextPath.Sample(setback).Point;
        var side = (nextPoint - point).Dot(across);
        if (Math.Abs(side) < Math.Max(1.5f, next.Width * .23f)) return null;
        var width = WidthAt(station);
        var approach = incoming.TrafficPath.Sample(incoming.TrafficPath.Length);
        var exit = nextPath.Sample(0);
        var sidewalk = farCurb?.TrafficPath.Sample(0) ??
            (Math.Abs(across.Dot(approach.Forward)) > Math.Abs(across.Dot(exit.Forward)) ? approach : exit);
        var alignment = across.Dot(sidewalk.Forward);
        if (Math.Abs(alignment) >= .55f)
        {
            var alignedAcross = sidewalk.Forward * Math.Sign(alignment);
            var alignedForward = Vector3.Up.Cross(alignedAcross);
            var curb = (farCurb?.Width ?? Math.Max(incoming.Width, next.Width)) * .5f + .5f;
            var clearance = (point - sidewalk.Point).Dot(alignedForward);
            var alignedStation = station + Math.Max(0, curb - clearance) / Math.Abs(alignment);
            if (alignedStation + 2.5f <= path.Length && WidthAt(alignedStation) / Math.Abs(alignment) <= 27)
            {
                point = path.Sample(alignedStation).Point;
                forward = alignedForward;
                width = WidthAt(alignedStation) / Math.Abs(alignment);
                var ahead = Math.Max(setback, (point - exit.Point).Dot(exit.Forward) + 2.5f);
                var alignedSide = (nextPath.Sample(ahead).Point - point).Dot(alignedAcross);
                if (Math.Abs(alignedSide) >= .15f) side = alignedSide;
            }
        }
        return new Panel(point, forward, Math.Clamp(width, 2.8f, 27), Math.Sign(side));

        float WidthAt(float distance) => branch.PavementWidths is { Length: var count } widths && count == branch.Points.Length
            ? path.Interpolate(widths, distance) : branch.Width;
    }

    private MeshInstance3D Create()
    {
        var mesh = new MeshInstance3D
        {
            Name = "RaceBranchGuide",
            Mesh = new QuadMesh { Size = Vector2.One },
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://RaceBranchGuide.gdshader") },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false
        };
        mesh.AddToGroup("race_branch_guide");
        owner.AddChild(mesh);
        return mesh;
    }

    private static Dictionary<string, string> RouteContinuations(string[] edges, bool circuit)
    {
        var next = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < edges.Length; i++) next.TryAdd(edges[i - 1], edges[i]);
        if (circuit && edges.Length > 0) next.TryAdd(edges[^1], edges[0]);
        return next;
    }
}
