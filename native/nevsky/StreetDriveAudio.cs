using System;
using Godot;

internal sealed class StreetDriveAudio : IDisposable
{
    private readonly AudioStreamPlayer player;
    private readonly AudioStreamGeneratorPlayback playback;
    private readonly PhysicsRayQueryParameters3D ray = new() { HitBackFaces = true };
    private readonly StreetAudioSynth synth;
    private readonly StreetSoundMap soundMap;
    private readonly SidePassAudio leftPass = new(), rightPass = new();
    private readonly NearbyVehicleAudio[] nearby = new NearbyVehicleAudio[7];
    private readonly Vector2[] buffer = new Vector2[StreetAudioSynth.BufferSize];
    private readonly Vector3 station;
    private Vector3 origin, right, velocity;
    private CitySound ambient;
    private float left, rightEdge, coverTime, probeTime, ambientTime;
    private bool roof;
    private int count;
    private float audibleRain;

    internal StreetDriveAudio(Node owner, CityData city)
    {
        var bank = EngineGrainBank.Load();
        if (bank == null) GD.PushWarning("Записи двигателя Supra недоступны. Работает резервный синтез.");
        else GD.Print($"Двигатель Toyota Supra · {bank.MinimumRpm}–{bank.MaximumRpm} об/мин");
        synth = new StreetAudioSynth(bank);
        soundMap = new StreetSoundMap(city.TileCache!.Hydrography, city.ToLocal(59.9368, 30.3190));
        station = city.ToLocal(59.91973, 30.32948);
        var generator = new AudioStreamGenerator { MixRate = StreetAudioSynth.SampleRate, BufferLength = .16f };
        player = new AudioStreamPlayer { Name = "DrivingAudio", Stream = generator };
        owner.AddChild(player);
        player.Play();
        playback = (AudioStreamGeneratorPlayback)player.GetStreamPlayback();
    }

    internal void BeginFrame(PlayerCar car, bool held)
    {
        origin = car.GlobalPosition;
        right = (car.GlobalBasis.X with { Y = 0 }).Normalized();
        velocity = held ? Vector3.Zero : car.LinearVelocity with { Y = 0 };
        count = 0;
    }

    internal void AddVehicle(TrafficVehicle vehicle, float routeSpeed, bool rival, long? identity = null)
    {
        if (!vehicle.Visible || vehicle.CollisionLayer == 0) return;
        var motion = vehicle.ReactingToImpact ? vehicle.LinearVelocity : -vehicle.GlobalBasis.Z * routeSpeed;
        var kind = rival ? TrafficSound.Rival : vehicle.Spec.Kind switch
        {
            "truck" => TrafficSound.Heavy,
            "van" => TrafficSound.Van,
            _ => TrafficSound.Car
        };
        Consider(vehicle, motion, kind, identity);
    }

    internal void AddRival(PlayerCar vehicle)
    {
        if (vehicle.Visible && vehicle.CollisionLayer != 0) Consider(vehicle, vehicle.LinearVelocity, TrafficSound.Rival);
    }

    internal void AddTrain(Node3D locomotive) => Consider(locomotive, -locomotive.GlobalBasis.Z * 14, TrafficSound.Rail);

    private void Consider(Node3D source, Vector3 motion, TrafficSound kind, long? identity = null)
    {
        var difference = source.GlobalPosition - origin;
        var radius = kind == TrafficSound.Rival ? 88 : kind == TrafficSound.Rail ? 135 : 66;
        var distanceSquared = difference.LengthSquared();
        if (distanceSquared >= radius * radius) return;
        var distance = MathF.Sqrt(distanceSquared);
        var direction = difference / Math.Max(1, distance);
        var pace = DriveAudioState.Ease(motion.Length() / (kind == TrafficSound.Rail ? 17 : 30));
        var distanceGain = 1 / (1 + distance / 11);
        var vertical = 1 - .75f * DriveAudioState.Ease((Math.Abs(difference.Y) - 2) / 8);
        var level = distanceGain * DriveAudioState.Ease(1 - distance / radius) * vertical * (.58f + pace * .42f);
        if (count == nearby.Length && level <= nearby[count - 1].Level) return;
        var approaching = (velocity - motion).Dot(direction);
        var pan = Mathf.Clamp(direction.Dot(right), -1, 1);
        var doppler = Mathf.Clamp(343 / (343 - approaching), .82f, 1.21f);
        var voice = new NearbyVehicleAudio(identity ?? unchecked((long)source.GetInstanceId()), kind, level, pan, pace, doppler);
        var index = Math.Min(nearby.Length - 1, count);
        while (index > 0 && nearby[index - 1].Level < level)
        {
            nearby[index] = nearby[index - 1];
            index--;
        }
        nearby[index] = voice;
        count = Math.Min(nearby.Length, count + 1);
    }

    internal void Step(PlayerCar car, CityData city, RoadInfo? road, CityWeather weather, DriveAudioMix mix, bool held, float dt)
    {
        var speed = velocity.Length();
        var forward = -car.GlobalBasis.Z;
        var signedSpeed = velocity.Dot(forward) >= 0 ? speed : -speed;
        var space = car.GetWorld3D().DirectSpaceState;
        var underCover = car.InTunnel || roof;
        coverTime -= dt;
        if (coverTime <= 0)
        {
            var start = origin + Vector3.Up * .9f;
            roof = ObstacleDistance(space, ray, start, start + Vector3.Up * 16, vertical: true).HasValue;
            coverTime = .12f;
            if (underCover != (car.InTunnel || roof)) ambientTime = 0;
            underCover = car.InTunnel || roof;
        }

        probeTime += dt;
        if (probeTime >= .030f)
        {
            var leftClearance = default(SideClearance);
            var rightClearance = default(SideClearance);
            if (speed > SidePassAudio.MinimumSpeed)
            {
                var heading = velocity / speed;
                var lateral = heading.Cross(Vector3.Up);
                if (lateral.Dot(right) < 0) lateral = -lateral;
                var height = origin - Vector3.Up * .12f;
                var sight = heading * Math.Clamp(speed * .116f, 1.5f, 5);
                var swept = velocity * probeTime;
                leftClearance = Clearance(space, height, sight, swept, -lateral);
                rightClearance = Clearance(space, height, sight, swept, lateral);
            }
            left = leftPass.Step(speed, leftClearance, probeTime);
            rightEdge = rightPass.Step(speed, rightClearance, probeTime);
            probeTime = 0;
        }
        ambientTime -= dt;
        if (ambientTime <= 0)
        {
            var water = StreetSoundMap.NearLocal(origin, city.NearbyGeneratedWater(origin), StreetSoundMap.CanalReach).Point;
            var parkDistance = StreetSoundMap.NearLocal(origin, city.NearbyGeneratedParks(origin), 78, includeInterior: true).Distance;
            var park = DriveAudioState.Ease(1 - parkDistance / 78);
            var rail = DriveAudioState.Ease(1 - (origin with { Y = 0 }).DistanceTo(station) / 195);
            ambient = soundMap.At(origin, right, water, park, rail, underCover);
            if (road != null) ambient = ambient with { City = ambient.City * Mathf.Lerp(.66f, 1.28f, Mathf.InverseLerp(2, 6, Math.Clamp(road.Lanes, 2, 6))) };
            ambientTime = .20f;
        }

        var throttle = held ? 0 : car.AudioThrottle;
        var input = new DriveAudioInput(signedSpeed, throttle, held || car.Grounded, held ? 0 : car.Slip,
            car.Wetness, car.OffRoad, !held && car.Boosting, held ? 0 : car.Impact, held ? 0 : car.RearBrakeForce);
        audibleRain = weather.Rain * (underCover ? .15f : 1);
        synth.SetFrame(input, ambient, left, rightEdge, nearby.AsSpan(0, count), 1 - weather.Daylight, mix, dt, audibleRain);
    }

    private SideClearance Clearance(PhysicsDirectSpaceState3D space, Vector3 centre, Vector3 sight, Vector3 swept, Vector3 side)
    {
        var rayOffset = side * SidePassAudio.Reach;
        var beside = Probe(centre) ?? Probe(centre - swept * .34f) ?? Probe(centre - swept * .67f);
        return new SideClearance(Probe(centre + sight), beside, Probe(centre - sight));

        float? Probe(Vector3 at) => ObstacleDistance(space, ray, at, at + rayOffset);
    }

    internal static float? ObstacleDistance(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D ray,
        Vector3 from, Vector3 to, bool vertical = false)
    {
        ray.CollisionMask = vertical ? 1u : 5u;
        ray.From = from;
        ray.To = to;
        var hit = space.IntersectRay(ray);
        if (hit.Count == 0) return null;
        if (!vertical && Math.Abs(hit["normal"].AsVector3().Y) > .40f) return null;
        return from.DistanceTo(hit["position"].AsVector3());
    }

    internal void Pump()
    {
        if (player.StreamPaused) return;
        var free = playback.GetFramesAvailable();
        while (free >= buffer.Length)
        {
            synth.Fill(buffer);
            if (!playback.PushBuffer(buffer)) break;
            free -= buffer.Length;
        }
    }

    internal void Pause(bool pause) => player.StreamPaused = pause;

    internal Vector4 Measure() => new(synth.Gear, Math.Max(ambient.Canal, Math.Max(ambient.River, ambient.Gulf)), Math.Max(left, rightEdge),
        count > 0 ? nearby[0].Level : 0);

    internal float Rain => audibleRain;
    internal bool UsesRecordedEngine => synth.UsesRecordedEngine;

    internal void ResetDrive()
    {
        leftPass.Reset();
        rightPass.Reset();
        left = rightEdge = 0;
        coverTime = ambientTime = 0;
        synth.ResetDrive();
    }

    public void Dispose()
    {
        player.Stop();
        player.QueueFree();
        ray.Dispose();
    }
}
