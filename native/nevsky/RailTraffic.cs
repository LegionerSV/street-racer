using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class RailTraffic
{
    private sealed record Line(RailTrack Track, TravelPath Path);
    private readonly Node3D owner;
    private readonly CityStream stream;
    private readonly Line[] lines;
    private readonly System.Func<IEnumerable<RailTrack>>? streamedTracks;
    private readonly List<AnimatableBody3D> cars = [];
    private readonly Random random = new(922);
    private Line? active;
    private float elapsed;
    private float nextAt = 480;
    private float traveled;
    private int direction;
    internal Node3D? AudibleTrain => cars.FirstOrDefault(car => car.Visible);

    internal RailTraffic(Node3D owner, CityStream stream, RailTrack[] tracks, System.Func<IEnumerable<RailTrack>>? streamedTracks = null)
    {
        this.owner = owner;
        this.stream = stream;
        this.streamedTracks = streamedTracks;
        lines = BuildLines(tracks).ToArray();
    }

    private static IEnumerable<Line> BuildLines(IEnumerable<RailTrack> tracks) => tracks
        .Where(t => !t.Tram && string.IsNullOrEmpty(t.Service) && t.Points.Length > 1)
        .Select(t => new Line(t, new TravelPath(t.Points))).Where(t => t.Path.Length >= 300);

    internal void Step(float dt, Vector3 player, Camera3D camera)
    {
        elapsed += dt;
        if (active == null && elapsed >= nextAt)
        {
            nextAt = elapsed + 5;
            var candidates = streamedTracks == null ? lines : lines.Concat(BuildLines(streamedTracks())).DistinctBy(track => track.Track.Id);
            foreach (var line in candidates)
            {
                var points = Enumerable.Range(0, Mathf.CeilToInt(line.Path.Length / 40) + 1)
                    .Select(i => line.Path.Sample(i * 40).Point).ToArray();
                if (!points.Any(Visible) || !points.All(stream.InBounds)) continue;
                var forward = !Visible(points[0]) && !Visible(line.Path.Sample(65).Point);
                var reverse = !Visible(points[^1]) && !Visible(line.Path.Sample(line.Path.Length - 65).Point);
                if (!forward && !reverse) continue;
                Start(line, forward ? 1 : -1);
                break;
            }
        }
        if (active == null) return;
        traveled += dt * 14;
        var length = active.Path.Length;
        if (traveled > length + cars.Count * 18)
        {
            Clear();
            nextAt = elapsed + 480 + random.NextSingle() * 420;
            return;
        }
        for (int i = 0; i < cars.Count; i++)
        {
            var distance = traveled - i * 18;
            var body = cars[i];
            if (distance < 0 || distance > length)
            {
                body.Hide();
                body.CollisionLayer = 0;
                continue;
            }
            var sample = active.Path.Sample(direction == 1 ? distance : length - distance);
            var loaded = stream.IsReady(sample.Point);
            body.Visible = loaded;
            body.CollisionLayer = loaded ? 4u : 0u;
            body.Position = sample.Point + Vector3.Up * (i == 0 ? 1.8f : 1.5f);
            var heading = sample.Forward * direction;
            body.Rotation = new Vector3(0, Mathf.Atan2(-heading.X, -heading.Z), 0);
        }

        bool Visible(Vector3 point)
        {
            var relative = point + Vector3.Up * 2 - camera.GlobalPosition;
            return point.DistanceSquaredTo(player) < 850 * 850 && relative.LengthSquared() > 1 &&
                relative.Normalized().Dot(-camera.GlobalBasis.Z) > .55f;
        }
    }

    private void Start(Line line, int heading)
    {
        active = line;
        direction = heading;
        traveled = 65;
        var freight = new StandardMaterial3D { AlbedoColor = new Color(.39f, .2f, .14f), Roughness = .8f };
        var engine = new StandardMaterial3D { AlbedoColor = new Color(.2f, .31f, .35f), Roughness = .8f };
        for (int i = 0; i < 4; i++)
        {
            var size = new Vector3(2.9f, i == 0 ? 3.6f : 3, i == 0 ? 15 : 12);
            var car = new AnimatableBody3D
            {
                Name = i == 0 ? "TrainEngine" : "TrainWagon", SyncToPhysics = false, CollisionLayer = 0, CollisionMask = 0,
                PhysicsMaterialOverride = new PhysicsMaterial { Friction = .7f, Bounce = .02f }
            };
            car.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = i == 0 ? engine : freight } });
            using var shape = new BoxShape3D { Size = size };
            car.AddChild(new CollisionShape3D { Shape = shape });
            owner.AddChild(car);
            cars.Add(car);
        }
    }

    internal void Clear()
    {
        foreach (var car in cars) car.QueueFree();
        cars.Clear();
        active = null;
    }
}
