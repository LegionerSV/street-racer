using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class TramTraffic(Node3D owner, CityStream stream, CityData city)
{
    private const float Half = TransitModels.TramLength * .5f;
    private sealed record Track(RailTrack Source, TravelPath Path, bool Reverse)
    {
        internal long Start => Source.Nodes[Reverse ? ^1 : 0];
        internal long End => Source.Nodes[Reverse ? 0 : ^1];

        internal (Vector3 Point, Vector3 Forward) Sample(float station)
        {
            var (point, heading) = Path.Sample(Reverse ? Path.Length - station : station);
            return (point, Reverse ? -heading : heading);
        }
    }

    private AnimatableBody3D? body;
    private StationPath? route;
    private readonly List<Track> legs = [];
    private readonly HashSet<long> used = [];
    private float[] stops = [];
    private int stopIndex;
    private int network = -1;
    private int extendedAt = -1;
    private ILookup<long, Track>? starts;
    private float searchAt;
    private float station;
    private float speed;
    private float leaveAt;
    private float clock;
    internal TrafficMotion? Motion { get; private set; }

    internal void Step(float delta, Vector3 player, Camera3D camera, Func<TrafficFootprint, bool> clear)
    {
        clock += delta;
        if (body == null)
        {
            if (clock < searchAt) return;
            searchAt = clock + 1.5f;
            Spawn(player, camera, clear);
            if (body == null) return;
        }

        var current = route!.Sample(station);
        if (current.Point.DistanceSquaredTo(player) > 430 * 430)
        {
            Clear();
            searchAt = clock + 5;
            return;
        }
        if (route.Length - station < 115 && extendedAt != city.NetworkVersion)
        {
            if (Extend(115 + station, IndexTracks())) BuildRoute();
            else extendedAt = city.NetworkVersion;
        }
        var end = route.Length - Half - 1;
        var limit = end;
        if (stopIndex < stops.Length && stops[stopIndex] < end)
        {
            limit = stops[stopIndex];
            if (limit - station < .45f && speed < .25f && leaveAt == 0) leaveAt = clock + 5;
            if (leaveAt > 0 && clock >= leaveAt)
            {
                leaveAt = 0;
                stopIndex++;
                limit = stopIndex < stops.Length ? Mathf.Min(end, stops[stopIndex]) : end;
            }
        }
        var brakingDistance = speed * speed / 4.8f;
        var reach = Mathf.Min(15, brakingDistance + 2.5f);
        var ahead = route.Sample(station + Half + reach * .5f);
        if (!clear(new TrafficFootprint(ahead.Point, ahead.Forward, reach, TransitModels.TramWidth)))
            limit = Mathf.Min(limit, station + Mathf.Max(0, brakingDistance - 2));
        var heading = route.Sample(station + 13).Forward;
        var bend = Mathf.Abs(current.Forward.SignedAngleTo(heading, Vector3.Up));
        var cruise = Mathf.Min(11, Mathf.Sqrt(20 / Mathf.Max(.12f, bend)));
        var target = Mathf.Min(cruise, Mathf.Sqrt(4.5f * Mathf.Max(0, limit - station - .18f)));
        speed = Mathf.MoveToward(speed, target, delta * (speed > target ? 3.2f : 1.05f));
        var next = Mathf.Min(limit, station + speed * delta);
        if (!stream.IsReady(route.Sample(next + Half).Point)) { next = station; speed = 0; }
        station = next;
        Place();
        if (end - station < .45f && !Visible(current.Point, camera) &&
            current.Point.DistanceSquaredTo(player) > 105 * 105)
        {
            Clear();
            searchAt = clock + 4;
        }
    }

    private void Spawn(Vector3 player, Camera3D camera, Func<TrafficFootprint, bool> clear)
    {
        var index = IndexTracks();
        var entries = index.SelectMany(group => group).SelectMany(track =>
            Enumerable.Range(0, Mathf.CeilToInt(track.Path.Length / 35))
                .Select(i => (Track: track, At: Mathf.Min(track.Path.Length - 1, Half + 3 + i * 35))))
            .Where(item => item.At > Half)
            .Select(item => (item.Track, item.At, Frame: item.Track.Sample(item.At)))
            .Where(item => item.Frame.Point.DistanceSquaredTo(player) is >= 2500 and <= 125000 &&
                stream.IsReady(item.Frame.Point))
            .OrderBy(item => Visible(item.Frame.Point, camera)).ThenBy(item => item.Frame.Point.DistanceSquaredTo(player))
            .Take(20);
        foreach (var (track, at, frame) in entries)
        {
            if (clock > 12 && Visible(frame.Point, camera) ||
                !clear(new TrafficFootprint(frame.Point, frame.Forward, TransitModels.TramLength, TransitModels.TramWidth)))
                continue;
            legs.Clear();
            used.Clear();
            legs.Add(track);
            used.Add(track.Source.Id);
            Extend(at + 140, index);
            if (legs.Sum(leg => leg.Path.Length) - at < 90) continue;

            station = at;
            BuildRoute();
            stopIndex = Array.FindIndex(stops, stop => stop > station + 8);
            if (stopIndex < 0) stopIndex = stops.Length;
            body = new AnimatableBody3D { Name = "CityTram", SyncToPhysics = false, CollisionLayer = 0, CollisionMask = 0 };
            body.AddChild(TransitModels.Tram());
            var height = TransitModels.TramHeight - .4f;
            body.AddChild(new CollisionShape3D
            {
                Position = Vector3.Up * (.34f + height * .5f),
                Shape = new BoxShape3D { Size = new Vector3(TransitModels.TramWidth, height, TransitModels.TramLength) }
            });
            owner.AddChild(body);
            speed = 5;
            Place();
            return;
        }
    }

    private ILookup<long, Track> IndexTracks()
    {
        if (starts != null && network == city.NetworkVersion) return starts;
        network = city.NetworkVersion;
        starts = city.GeneratedRailTracks.Where(track => track.Tram && track.Points.Length > 1 && track.Nodes.Length > 1 &&
                track.Service is not ("yard" or "siding" or "spur" or "crossover"))
            .SelectMany(track =>
            {
                var path = new TravelPath(track.Points);
                return track.OneWay switch
                {
                    1 => new[] { new Track(track, path, false) },
                    -1 => new[] { new Track(track, path, true) },
                    _ => [new Track(track, path, false), new Track(track, path, true)]
                };
            }).Where(track => track.Path.Length > 1).ToLookup(track => track.Start);
        return starts;
    }

    private bool Extend(float minimum, ILookup<long, Track> index)
    {
        var count = legs.Count;
        var length = legs.Sum(leg => leg.Path.Length);
        while (length < minimum && legs.Count < 120)
        {
            var last = legs[^1];
            var frame = last.Sample(last.Path.Length);
            var next = index[last.End].Where(track => !used.Contains(track.Source.Id))
                .Select(track => (Track: track, Frame: track.Sample(0)))
                .Where(item => item.Frame.Point.DistanceSquaredTo(frame.Point) < .7f * .7f &&
                    item.Frame.Forward.Dot(frame.Forward) > -.18f)
                .OrderByDescending(item => item.Frame.Forward.Dot(frame.Forward)).ThenBy(item => item.Track.Source.Id)
                .Select(item => item.Track).FirstOrDefault();
            if (next == null) break;
            legs.Add(next);
            used.Add(next.Source.Id);
            length += next.Path.Length;
        }
        return legs.Count > count;
    }

    private void BuildRoute()
    {
        var points = new List<Vector3>();
        var markers = new List<float>();
        float distance = 0;
        foreach (var leg in legs)
        {
            if (leg.Source.Stops is { } stopMarkers)
                markers.AddRange(stopMarkers.Select(stop => distance + (leg.Reverse ? leg.Path.Length - stop : stop)).ToArray());
            var samples = leg.Reverse ? leg.Source.Points.Reverse() : leg.Source.Points;
            points.AddRange(samples.Skip(points.Count == 0 ? 0 : 1).Select(CityData.Point));
            distance += leg.Path.Length;
        }
        stops = markers.Distinct().Order().ToArray();
        route = new StationPath(points, 1.5f);
    }

    private void Place()
    {
        var front = route!.Sample(station + TransitModels.TramBogieHalfBase).Point;
        var rear = route.Sample(station - TransitModels.TramBogieHalfBase).Point;
        var point = (front + rear) * .5f;
        var direction = (front - rear).Normalized();
        var loaded = stream.IsReady(point);
        body!.Visible = loaded;
        body.CollisionLayer = loaded ? 4u : 0u;
        body.Transform = new Transform3D(Basis.LookingAt(direction), point);
        Motion = loaded ? new TrafficMotion(point, (direction with { Y = 0 }).Normalized(), speed) : null;
    }

    private static bool Visible(Vector3 point, Camera3D camera) =>
        (point - camera.GlobalPosition).Normalized().Dot(-camera.GlobalBasis.Z) > .58f && camera.IsPositionInFrustum(point + Vector3.Up * 2);

    internal void Clear()
    {
        body?.QueueFree();
        body = null;
        route = null;
        Motion = null;
        extendedAt = -1;
        stopIndex = 0;
        leaveAt = 0;
    }
}
