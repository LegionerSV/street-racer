using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class StreetGame
{
    private sealed record SignalPost(Node3D Node, StandardMaterial3D[] Lamps);
    private readonly Dictionary<string, SignalPost> signalPosts = new();
    private readonly Random noiseRandom = new(2631);
    private sealed class Driver
    {
        internal required TrafficVehicle Vehicle;
        internal int Id;
        internal required RoadInfo Road;
        internal required TravelPath Path;
        internal readonly List<long> Ways = [];
        internal float Travel;
        internal float Speed;
        internal int Lane;
        internal float Offset;
        internal required TrafficLaneChange LaneChange;
        internal RoadInfo? Next;
        internal RoadInfo? Previous;
        internal StationPath? Guide;
        internal int GuideNetworkVersion;
        internal float GuideOffset;
        internal Vector3 Point;
        internal Vector3 Forward;
        internal int? AvoidanceLane;
        internal float DecisionAt;
    }

    private readonly List<Driver> traffic = [];
    private readonly Random random = new(7307);
    private int trafficSequence = 10;
    private TrafficTurns trafficTurns = null!;
    private int trafficNetworkVersion;
    private readonly Dictionary<long, (int Occupant, float Until)> junctions = new();
    private AudioStreamPlayer? engine;
    private RailTraffic? trains;
    private AudioStreamGeneratorPlayback? sound;
    private readonly bool visualDisplay = DisplayServer.GetName() != "headless";
    private readonly bool forwardPlus = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
    private double audioPhase;
    private float rollingNoise, rollingBass;
    private float lastSystems;
    private float nextSpawn;
    private StreetWeatherEffects? weatherEffects;
    private Color baseFog = new(.78f, .84f, .85f);
    private const float BaseSun = 1.15f;
    private DirectionalLight3D Sun => View.GetNode<DirectionalLight3D>("Sun");
    private Godot.Environment Sky => View.GetNode<WorldEnvironment>("Day").Environment;

    private void StartCitySystems()
    {
        trafficTurns = new TrafficTurns(city!.ActiveWayRestrictions.ToArray());
        trafficNetworkVersion = city.NetworkVersion;
        lastSystems = nextSpawn = saveAt = 0;
        rollingNoise = rollingBass = 0;
        trafficSequence = 10;
        AddRaceMarkers();
        trains = new RailTraffic(this, stream!, [], () => city.GeneratedRailTracks);
        if (visualDisplay)
        {
            weatherEffects = new StreetWeatherEffects { Name = "WeatherEffects" };
            AddChild(weatherEffects);
        }
        ApplyQuality();
        Sky.TonemapMode = Godot.Environment.ToneMapper.Agx;
        AdjustWeather();
        if (!visualDisplay) return;
        var generator = new AudioStreamGenerator { MixRate = 22050, BufferLength = .22f };
        engine = new AudioStreamPlayer { Stream = generator };
        AddChild(engine);
        engine.Play();
        sound = engine.GetStreamPlayback() as AudioStreamGeneratorPlayback;
    }

    private void EndCitySystems()
    {
        if (forwardPlus) Sky.SsrEnabled = false;
        ResetStreamedRaceStarts();
        EndRace();
        raceMarkers?.QueueFree();
        raceMarkers = raceGate = null;
        foreach (var driver in traffic) driver.Vehicle.QueueFree();
        traffic.Clear();
        junctions.Clear();
        trains?.Clear();
        trains = null;
        foreach (var signal in signalPosts.Values) signal.Node.QueueFree();
        signalPosts.Clear();
        engine?.QueueFree();
        engine = null;
        sound = null;
        if (weatherEffects != null)
        {
            RemoveChild(weatherEffects);
            weatherEffects.QueueFree();
            weatherEffects = null;
        }
    }

    private void TickCity(float dt)
    {
        TickRace(dt);
        if (stage != Stage.Driving) return;
        TickTraffic(dt);
        var player = car!;
        weatherEffects?.Spray(dt, player, quality);
        trains?.Step(dt, player.Position, View.GetNode<Camera3D>("Chase"));
        if (visualDisplay)
            stream?.UpdateLighting(player.Position, seconds, CityWeather.At(seconds, hour, weather).Daylight,
                quality < 2, -player.GlobalBasis.Z, dt);
        if (seconds - lastSystems < .10f) return;
        lastSystems = seconds;
        AdjustWeather();
        UpdateSignals();
    }

    private void HoldTraffic()
    {
        car?.HideNitro();
        foreach (var driver in traffic) driver.Vehicle.Hold();
        foreach (var racer in racers) HoldRival(racer);
    }

    private void TickTraffic(float dt)
    {
        if (trafficNetworkVersion != city!.NetworkVersion)
        {
            trafficTurns = new TrafficTurns(city.ActiveWayRestrictions.ToArray());
            trafficNetworkVersion = city.NetworkVersion;
        }
        var p = car!.Position;
        var capacity = TrafficFlow.Budget(1000000, density, quality == 3);
        if (seconds >= nextSpawn && traffic.Count < capacity)
        {
            nextSpawn = seconds + 1;
            SpawnTraffic(p, capacity);
        }
        var playerHeading = -car.Basis.Z;
        var playerMotion = new TrafficMotion(p, playerHeading, car.LinearVelocity.Length());
        var motion = traffic.ToDictionary(t => t.Id, t => t.Vehicle.Motion(t.Point, t.Forward, t.Speed));
        var bins = new Dictionary<Vector2I, List<KeyValuePair<int, TrafficMotion>>>();
        foreach (var item in motion)
        {
            var key = TrafficCell(item.Value.Point);
            if (!bins.TryGetValue(key, out var bin)) bins[key] = bin = [];
            bin.Add(item);
        }
        for (int i = traffic.Count - 1; i >= 0; i--)
        {
            var t = traffic[i];
            var own = motion[t.Id];
            var distanceToPlayer = own.Point.DistanceTo(p);
            var inFront = (own.Point - p).Dot(playerHeading) >= distanceToPlayer * .3f;
            if (distanceToPlayer > (quality == 3 ? 340 : 460) || i >= capacity && !t.Vehicle.Visible)
            { t.Vehicle.QueueFree(); traffic.RemoveAt(i); continue; }
            var remaining = t.Path.Length - t.Travel;
            var stop = TrafficFlow.StopAtSignal(t.Travel, t.Path.Length, t.Road.Signal, seconds);
            EnsureGuide(t);
            var frame = t.Guide!.Sample(t.Travel + t.GuideOffset);
            if (t.Next == null)
            {
                if (remaining < 6 && !t.Vehicle.Visible)
                { t.Vehicle.QueueFree(); traffic.RemoveAt(i); continue; }
                stop = Math.Min(stop, Math.Max(t.Travel, t.Path.Length - 3));
            }
            else if (!stream!.IsReady(CityData.Point(t.Next.Points[0])) ||
                !stream.IsReady(t.Guide.Sample(t.GuideOffset + t.Path.Length + 3).Point))
                stop = Math.Min(stop, Math.Max(t.Travel, t.Path.Length - 3));
            var look = Mathf.Max(12, 1.3f * t.Speed);
            var pathHead = t.Guide.Sample(t.Travel + t.GuideOffset + look).Forward;
            var change = -frame.Forward.SignedAngleTo(t.Guide.Sample(t.Travel + t.GuideOffset + 12).Forward, Vector3.Up);
            var turnDirection = Mathf.Abs(change) > .18f ? Math.Sign(change) : 0;
            var curve = Mathf.Abs(frame.Forward.SignedAngleTo(pathHead, Vector3.Up)) / look;
            var desired = Mathf.Min(t.Road.Speed * (.8f + .2f * (float)NativeFleet.Seed(t.Id)),
                Mathf.Sqrt(3.4f * (1 - car.Wetness * .4f) / Mathf.Max(.001f, curve)));
            var gap = float.PositiveInfinity;
            var leadSpeed = float.PositiveInfinity;
            var conflict = float.PositiveInfinity;
            bool yielding = false;
            Sense(playerMotion, true);
            var near = Neighbors(own.Point).ToArray();
            foreach (var other in near)
                if (other.Key != t.Id) Sense(other.Value, false);
            if (seconds >= t.DecisionAt && !t.Road.Bridge && !t.Road.Tunnel && t.Road.Offsets.Length > 1)
            {
                t.DecisionAt = seconds + .05f;
                if (leadSpeed < t.Speed + 3 && gap < 36)
                {
                    for (int lane = 0; lane < t.Road.Offsets.Length; lane++)
                    {
                        if (lane == (t.AvoidanceLane ?? t.Lane) % t.Road.Offsets.Length) continue;
                        if (!LaneClear(t.Road.LaneOffset(t.Path, t.Travel, lane))) continue;
                        t.AvoidanceLane = lane;
                        break;
                    }
                }
                else if (t.AvoidanceLane != null && LaneClear(t.Road.LaneOffset(t.Path, t.Travel, t.Lane)))
                    t.AvoidanceLane = null;
            }
            if (t.Next?.Shared == true && traffic.Any(other => other != t && other.Road.Way == t.Next.Way &&
                other.Forward.Dot(frame.Forward) < 0))
                stop = Math.Min(stop, Math.Max(t.Travel, t.Path.Length - 5));
            if (t.Road.To != 0 && t.Road.Next.Length > 2 &&
                remaining < Mathf.Min(65, Mathf.Max(22, t.Speed * t.Speed / 7 + 12)))
            {
                var reserved = junctions.TryGetValue(t.Road.To, out var claim) && claim.Until > seconds && claim.Occupant != t.Id;
                var playerInJunction = CityData.Point(t.Road.Points[^1]).DistanceSquaredTo(p) < 81;
                if (reserved || playerInJunction) stop = Math.Min(stop, Math.Max(t.Travel, t.Path.Length - 5));
                yielding |= playerInJunction;
                if (!reserved && !playerInJunction && float.IsPositiveInfinity(stop) && gap > 12 && conflict >= remaining)
                {
                    junctions[t.Road.To] = (t.Id, seconds + 4);
                }
            }
            desired = Mathf.Min(desired, Mathf.Sqrt(8 * Mathf.Max(0, Math.Min(stop - t.Travel, conflict) - 1)));
            desired = Mathf.Min(desired, Mathf.Max(0, (gap - 5) / 1.4f));
            var wasMoving = t.Speed;
            t.Speed = Mathf.MoveToward(t.Speed, desired, (t.Speed > desired ? 7 : 2.7f * (1 - car.Wetness * .35f)) * dt);
            if (t.Vehicle.ReactingToImpact)
                t.Speed = Mathf.Max(0, t.Vehicle.LinearVelocity.Dot(frame.Forward));
            var advance = t.Speed * dt;
            if (!stream!.IsReady(t.Guide.Sample(t.Travel + t.GuideOffset + advance + 1.5f).Point))
            {
                t.Speed = 0;
                t.Vehicle.Follow(t.Point, t.Forward, 0, t.Vehicle.Visible && stream.IsReady(own.Point), p, dt, true, held: true);
                continue;
            }
            t.LaneChange.Advance(Mathf.Min(advance, stop - t.Travel));
            t.Travel += advance;
            if (t.Travel >= stop) { t.Travel = stop; t.Speed = 0; }
            if (t.Travel >= t.Path.Length && t.Next is { } next)
            {
                var nextPath = new TravelPath(next.Points);
                var lane = next.ContinuingLane(t.Road, t.Path, nextPath, t.AvoidanceLane ?? t.Lane);
                if (next.ContinuesTaper(t.Road))
                {
                    t.Lane = lane;
                    var nominal = next.Offsets.Length == 0 ? 0 : next.Offsets[lane % next.Offsets.Length];
                    t.LaneChange = new TrafficLaneChange(nominal);
                }
                t.Travel = Mathf.Max(0, t.Travel - t.Path.Length);
                t.Previous = t.Road;
                t.Road = next;
                trafficTurns.Enter(t.Ways, next.Way);
                t.Path = nextPath;
                t.Next = null;
                t.AvoidanceLane = null;
                t.Guide = null;
                EnsureGuide(t);
            }
            var station = t.Travel + t.GuideOffset;
            frame = t.Guide!.Sample(station);
            var laneIndex = t.AvoidanceLane ?? t.Lane;
            var offset = t.Road.Offsets.Length == 0 ? 0 : t.Road.Offsets[laneIndex % t.Road.Offsets.Length];
            t.LaneChange.SetTarget(offset, t.Speed);
            var laneMotion = TrafficLaneMotion(t.Road, t.Path, t.LaneChange, t.Travel);
            t.Offset = laneMotion.Offset;
            var forward = laneMotion.Forward(frame.Forward);
            var point = frame.Point + frame.Forward.Cross(Vector3.Up) * laneMotion.Offset;
            t.Point = point;
            t.Forward = forward;
            var distance = t.Vehicle.Visible ? distanceToPlayer : point.DistanceTo(p);
            var ahead = t.Vehicle.Visible ? inFront : (point - p).Dot(playerHeading) >= distance * .3f;
            var visible = distance <= (ahead ? quality == 3 ? 280 : 420 : t.Vehicle.Visible ? 245 : 220);
            var roadCurvature = t.Guide.Sample(station - 2).Forward.SignedAngleTo(
                t.Guide.Sample(station + 2).Forward, Vector3.Up) * .25f;
            t.Vehicle.Follow(point, forward, t.Speed, visible && stream!.IsReady(frame.Point), p, dt,
                t.Speed < wasMoving - .015f || desired < .2f, turnDirection, seconds, yielding: yielding,
                steer: laneMotion.Steering(t.Vehicle.Spec.Wheelbase, roadCurvature));

            void Sense(TrafficMotion other, bool player)
            {
                var delta = other.Point - own.Point;
                if (Mathf.Abs(delta.Y) >= 2.5f || delta.LengthSquared() > 65 * 65) return;
                var aligns = other.Forward.Dot(own.Forward) > .45f;
                var along = delta.Dot(own.Forward);
                var across = Mathf.Abs(delta.Dot(own.Forward.Cross(Vector3.Up)));
                if ((aligns || player) && along > 0 && along < gap && across < (player ? 3 : 2.05f))
                {
                    leadSpeed = other.Speed;
                    gap = along;
                    yielding |= player;
                }
                if (!aligns || player)
                {
                    var crossing = TrafficFlow.ConflictDistance(own, other);
                    if (!float.IsFinite(crossing) || (!player && other.Speed < .3f && t.Speed < .3f)) return;
                    conflict = Mathf.Min(conflict, Mathf.Max(0, crossing - (player ? 7 : 6)));
                    yielding |= player;
                }
            }

            bool LaneClear(float lane)
            {
                var shift = lane - t.Offset;
                if (TrafficFlow.OccupiesLane(own, own.Forward, p, shift)) return false;
                return !near.Any(other => other.Key != t.Id &&
                    TrafficFlow.OccupiesLane(own, own.Forward, other.Value.Point, shift));
            }
        }

        IEnumerable<KeyValuePair<int, TrafficMotion>> Neighbors(Vector3 point)
        {
            var cell = TrafficCell(point);
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
                if (bins.TryGetValue(cell + new Vector2I(x, z), out var near))
                    foreach (var item in near) yield return item;
        }
    }

    private static TrafficLaneSample TrafficLaneMotion(RoadInfo road, TravelPath path, TrafficLaneChange lane, float station)
    {
        if (road.LaneVariation == null || road.Offsets.Length == 0) return lane.Sample();
        var center = Offset(0);
        var before = Offset(-1);
        var after = Offset(1);
        return new TrafficLaneSample(center, (after - before) * .5f, before + after - 2 * center);

        float Offset(float ahead)
        {
            var nominal = lane.Sample(ahead).Offset;
            int lower = -1, upper = -1;
            for (int i = 0; i < road.Offsets.Length; i++)
            {
                var edge = road.Offsets[i];
                if (edge <= nominal && (lower < 0 || edge > road.Offsets[lower])) lower = i;
                if (edge >= nominal && (upper < 0 || edge < road.Offsets[upper])) upper = i;
            }
            if (lower < 0 || upper < 0 || lower == upper)
            {
                var nearest = Math.Max(lower, upper);
                return nominal + road.LaneOffset(path, station + ahead, nearest) - road.Offsets[nearest];
            }
            return Mathf.Lerp(road.LaneOffset(path, station + ahead, lower), road.LaneOffset(path, station + ahead, upper),
                Mathf.InverseLerp(road.Offsets[lower], road.Offsets[upper], nominal));
        }
    }

    private static Vector2I TrafficCell(Vector3 point) =>
        new(Mathf.FloorToInt(point.X / 66), Mathf.FloorToInt(point.Z / 66));

    private void SpawnTraffic(Vector3 player, int capacity)
    {
        var heading = -car!.Basis.Z;
        var radius = quality == 3 ? 280 : 420;
        var frontier = quality == 3 ? 180f : 280f;
        var roads = city!.Near(player, 2).Where(r => r.Next.Length > 0 &&
            CityData.Point(r.Points[0]).DistanceSquaredTo(player) < radius * radius).ToArray();
        if (roads.Length == 0) return;
        foreach (var driver in traffic.Where(t => t.Vehicle.Visible))
        {
            var relative = driver.Vehicle.Position - player;
            var forward = relative.Dot(heading);
            var lateral = Mathf.Abs(relative.Dot(heading.Cross(Vector3.Up)));
            if (Mathf.Abs(relative.Y) < 6 && forward > 0 && lateral < forward * 1.25f + 25)
                frontier = Mathf.Max(frontier, forward + 25);
        }
        var weights = roads.Select(r => RoadLength(r, player, radius)).ToArray();
        capacity = Math.Min(capacity, TrafficFlow.Budget(weights.Sum(), density, quality == 3));
        var main = roads.Select((r, i) => (Road: r, Weight: weights[i])).Where(x => x.Weight >= 8 &&
            (road?.Way != 0 && x.Road.Way == road?.Way ||
                road?.Name is { Length: > 0 } name && name != "Безымянная улица" && x.Road.Name == name)).ToArray();
        var mainIds = main.Select(x => x.Road.Id).ToHashSet();
        var side = roads.Select((r, i) => (Road: r, Weight: weights[i])).Where(x => x.Weight >= 8 &&
            !mainIds.Contains(x.Road.Id)).ToArray();
        var onMain = traffic.Count(t => mainIds.Contains(t.Road.Id));
        var mainLimit = quality == 3 ? 18 : density == 2 ? 48 : density == 1 ? 32 : 16;
        var missing = Math.Min(24, capacity - traffic.Count);
        int spawned = 0;
        for (int j = 0; j < 96 && spawned < missing; j++)
        {
            var id = ++trafficSequence;
            var fraction = NativeFleet.Seed(id * 799);
            var choices = main.Length > 0 && onMain < mainLimit && (side.Length == 0 || fraction < .7) ? main : side;
            if (choices.Length == 0) break;
            var ticket = fraction * choices.Sum(x => x.Weight);
            var entry = choices.FirstOrDefault(x => (ticket -= x.Weight) < 0).Road ?? choices[^1].Road;
            var path = new TravelPath(entry.Points);
            if (path.Length < 8) continue;
            var station = path.Length * (.1f + .8f * (float)NativeFleet.Seed(id * 113));
            var sample = path.Sample(station);
            var lane = id % Math.Max(1, entry.Offsets.Length);
            var offset = entry.LaneOffset(path, station, lane);
            var point = sample.Point + sample.Forward.Cross(Vector3.Up) * offset;
            var delta = point - player;
            if (delta.LengthSquared() < 38 * 38 || Mathf.Abs(delta.Y) > 8 ||
                !TrafficFlow.EnterOutsideView(point, player, heading, frontier) ||
                !stream!.IsReady(point) || traffic.Any(t => t.Point.DistanceSquaredTo(point) < 95)) continue;
            var vehicle = NativeFleet.Instance.Create(id, city.Center.Lat > 58);
            AddChild(vehicle);
            var speed = entry.Speed * .7f;
            vehicle.Follow(point, sample.Forward, speed, true, player, 0);
            var driver = new Driver { Id = id, Road = entry, Path = path, Vehicle = vehicle,
                Travel = station, Lane = lane, Offset = offset, LaneChange = new TrafficLaneChange(entry.Offsets.ElementAtOrDefault(lane)),
                Speed = speed, Point = point, Forward = sample.Forward };
            trafficTurns.Enter(driver.Ways, entry.Way);
            traffic.Add(driver);
            if (mainIds.Contains(entry.Id)) onMain++;
            spawned++;
        }
    }

    private static float RoadLength(RoadInfo road, Vector3 player, float radius)
    {
        var length = 0f;
        for (int i = 1; i < road.Points.Length; i++)
        {
            var a = CityData.Point(road.Points[i - 1]) - player;
            var b = CityData.Point(road.Points[i]) - player;
            if (Mathf.Abs(a.Y) >= 8 && Mathf.Abs(b.Y) >= 8) continue;
            var origin = new Vector2(a.X, a.Z);
            var direction = new Vector2(b.X - a.X, b.Z - a.Z);
            var meters = direction.Length();
            if (meters < .01f) continue;
            var along = -origin.Dot(direction) / meters;
            var reach = Mathf.Sqrt(Mathf.Max(0, radius * radius - Mathf.Max(0, origin.LengthSquared() - along * along)));
            length += Mathf.Max(0, Mathf.Min(meters, along + reach) - Mathf.Max(0, along - reach));
        }
        return length;
    }

    private RoadInfo? SelectContinuation(Driver driver)
    {
        var current = city!.GeneratedRoad(driver.Road.Id) ?? driver.Road;
        var options = current.Next.Select(city.GeneratedRoad)
            .OfType<RoadInfo>().Where(r => r.To != driver.Road.From && trafficTurns.Allows(driver.Ways, driver.Road.Way, r.Way)).ToArray();
        return options.Length == 0 ? null : options[(int)(NativeFleet.Seed(driver.Id * 91 + driver.Road.Id.Length) * options.Length)];
    }

    private void EnsureGuide(Driver driver)
    {
        if (driver.Guide != null && (driver.Next != null || driver.GuideNetworkVersion == city!.NetworkVersion)) return;
        driver.Next = SelectContinuation(driver);
        driver.GuideNetworkVersion = city!.NetworkVersion;
        var points = driver.Previous?.Points.Select(CityData.Point).ToList() ?? [];
        driver.GuideOffset = driver.Previous == null ? 0 : new TravelPath(driver.Previous.Points).Length;
        points.AddRange(driver.Road.Points.Skip(points.Count == 0 ? 0 : 1).Select(CityData.Point));
        if (driver.Next != null) points.AddRange(driver.Next.Points.Skip(1).Select(CityData.Point));
        driver.Guide = new StationPath(points, Mathf.Min(10, driver.Road.Width * .75f));
    }

    private void UpdateSignals()
    {
        var p = car!.Position;
        var approaches = city!.Near(p, 1).Where(r => r.Signal >= 0 && r.Points.Length >= 2)
            .Where(r => CityData.Point(r.Points[^1]).DistanceSquaredTo(p) < 170 * 170)
            .GroupBy(r => (r.Signal, CityData.Point(r.Points[^1]).Snapped(new Vector3(2, 1, 2))))
            .Select(g => g.First()).ToArray();
        var keys = approaches.Select(r => r.Id).ToHashSet();
        foreach (var id in signalPosts.Keys.Where(id => !keys.Contains(id)).ToArray())
        {
            signalPosts[id].Node.QueueFree();
            signalPosts.Remove(id);
        }
        foreach (var road in approaches)
        {
            var end = CityData.Point(road.Points[^1]);
            if (!stream!.IsReady(end)) continue;
            if (!signalPosts.TryGetValue(road.Id, out var post))
                signalPosts[road.Id] = post = MakeSignal(road, end);
            var phase = (seconds - road.Signal * 24 + 48) % 48;
            int active = phase < 18 ? 2 : phase < 21 ? 1 : 0;
            for (int i = 0; i < post.Lamps.Length; i++) post.Lamps[i].EmissionEnabled = i == active;
        }
    }

    private SignalPost MakeSignal(RoadInfo road, Vector3 end)
    {
        var prev = CityData.Point(road.Points[^2]);
        var direction = new Vector3(end.X - prev.X, 0, end.Z - prev.Z).Normalized();
        var point = end - direction * 4 + direction.Cross(Vector3.Up) * (road.Width * .53f);
        var pole = new Node3D { Position = point, Rotation = new Vector3(0, Mathf.Atan2(-direction.X, -direction.Z), 0) };
        var casing = new StandardMaterial3D { AlbedoColor = new Color(.08f, .10f, .10f) };
        pole.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(.12f, 3.2f, .12f) }, Position = Vector3.Up * 1.6f, MaterialOverride = casing
        });
        pole.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(.36f, .90f, .26f) }, Position = Vector3.Up * 3.4f, MaterialOverride = casing
        });
        var colors = new[] { Colors.Red, Colors.Gold, Colors.LimeGreen };
        var lamps = colors.Select(color => new StandardMaterial3D { AlbedoColor = color.Darkened(.65f),
            Emission = color, EmissionEnergyMultiplier = 1.3f }).ToArray();
        for (int i = 0; i < lamps.Length; i++)
            pole.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = .095f, Height = .19f, RadialSegments = 12, Rings = 4 },
                Position = new Vector3(0, 3.66f - i * .26f, .135f), MaterialOverride = lamps[i]
            });
        AddChild(pole);
        return new SignalPost(pole, lamps);
    }

    private void ApplyQuality()
    {
        Sun.ShadowEnabled = quality < 2;
        GetViewport().Msaa3D = quality == 0 ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
        View.GetNode<Camera3D>("Chase").Far = quality == 3 ? 850 : quality == 2 ? 1200 : 1700;
        stream?.SetMaterialQuality(quality);
        stream?.SetWaterQuality(quality);
    }

    private void AdjustWeather()
    {
        var conditions = CityWeather.At(seconds, hour, weather);
        car!.Wetness = conditions.Wetness;
        car.RainIntensity = conditions.Rain;
        weatherLine.Text = conditions.Caption;
        var daylight = conditions.Daylight;
        var showcase = wetSunset?.Strength(car.Position) ?? 0;
        var sunset = Mathf.Lerp(conditions.Sunset, 1, showcase);
        var wetness = Mathf.Lerp(conditions.Wetness, 1, showcase);
        stream?.SetRoadWetness(wetness, conditions.Rain);
        car.SetHeadlight(daylight < .52f || road?.Tunnel == true, quality < 2);
        Sun.LightEnergy = Mathf.Lerp(BaseSun * (.18f + daylight * .82f) * (1 - conditions.Clouds * .64f), .82f, sunset);
        Sky.AmbientLightEnergy = Mathf.Lerp(.25f + daylight * .42f, .46f, sunset);
        var fog = baseFog.Lerp(new Color(.16f, .23f, .34f), (1 - daylight) * .70f + conditions.Clouds * .20f);
        Sky.FogLightColor = fog.Lerp(new Color("#b7a9a5"), sunset);
        Sky.FogDensity = Mathf.Lerp(.00055f + conditions.Rain * .0031f, .00072f, sunset);
        AdjustCityLight(sunset, wetness, daylight, conditions.Clouds);
        if (Sky.Sky.SkyMaterial is ProceduralSkyMaterial skyMaterial)
        {
            var skyTop = new Color(.03f, .05f, .13f).Lerp(new Color(.31f, .57f, .79f), daylight * (1 - conditions.Clouds * .7f));
            var top = skyTop.Lerp(new Color("#536e9d"), sunset);
            var horizon = fog.Lerp(new Color("#f0a877"), sunset);
            var ground = fog.Lerp(new Color("#d6a686"), sunset);
            if (!skyMaterial.SkyTopColor.IsEqualApprox(top)) skyMaterial.SkyTopColor = top;
            if (!skyMaterial.SkyHorizonColor.IsEqualApprox(horizon)) skyMaterial.SkyHorizonColor = horizon;
            if (!skyMaterial.GroundHorizonColor.IsEqualApprox(ground)) skyMaterial.GroundHorizonColor = ground;
            stream?.SetWaterLight(horizon, .08f + .72f * daylight);
        }
        weatherEffects?.SetRain(conditions.Rain, quality, View.GetNode<Camera3D>("Chase"), stream);
    }

    private void AdjustCityLight(float strength, float wetness, float daylight, float clouds)
    {
        var localWater = quality == 0 && stream?.HasNearbyWater(car!.Position) == true;
        var useReflections = visualDisplay && forwardPlus && quality < 2 && (wetness > .07f || localWater);
        if (Sky.SsrEnabled != useReflections) Sky.SsrEnabled = useReflections;
        Sun.Rotation = new Vector3(-.96f, -.63f, 0).Lerp(new Vector3(-.14f, -2.76f, 0), strength);
        Sun.LightColor = new Color(1, .94f, .83f).Lerp(new Color("#ffb982"), strength);
        Sky.AmbientLightColor = new Color(.87f, .92f, 1).Lerp(new Color("#bacce7"), strength);
        Sky.AmbientLightSkyContribution = Mathf.Lerp(.24f, .62f, strength);
        Sky.FogSkyAffect = Mathf.Lerp(.72f, .12f, strength);
        PalaceSite.Light(Sun, Sky, stream?.PalaceLook?.Influence(car!.Position) ?? 0, daylight, clouds, strength, quality);
    }

    private void MuteAudio(bool mute)
    {
        if (engine != null) engine.StreamPaused = mute;
    }

    private void UpdateEngine()
    {
        if (sound == null || car == null) return;
        var speed = car.LinearVelocity.Length();
        var load = Input.IsActionPressed("accelerate") || car.Boosting;
        var gear = Mathf.Clamp((int)(speed / 10) + 1, 1, 6);
        var rpm = 33 + speed / gear * 7 + (load ? 15 : 0);
        var gain = (load ? .19f : .095f) * volume;
        var impact = car.Impact;
        var count = sound.GetFramesAvailable();
        for (int i = 0; i < count; i++)
        {
            audioPhase = (audioPhase + rpm * Math.Tau / 22050) % Math.Tau;
            var signal = Math.Sin(audioPhase) * .46 + Math.Sin(audioPhase * 2) * .32 + Math.Sin(audioPhase * 4) * .12;
            var noise = (noiseRandom.NextSingle() - .5f) * Mathf.Clamp(speed / 160 + Math.Abs(car.Slip) * .12f, 0, .3f);
            rollingNoise = Mathf.Lerp(rollingNoise, noise, .075f);
            rollingBass = Mathf.Lerp(rollingBass, rollingNoise, .05f);
            var value = (float)signal * gain + rollingBass * volume * .13f + (float)Math.Sin(audioPhase * .4) * impact * .20f * volume;
            sound.PushFrame(new Vector2(value, value));
        }
    }

}
