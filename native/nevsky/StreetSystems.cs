using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class StreetGame
{
    private sealed record SignalPost(Node3D Node, StandardMaterial3D[] Lamps);
    private readonly Dictionary<string, SignalPost> signalPosts = new();
    private ArrayMesh? signalVisor;
    private sealed class Driver
    {
        internal TrafficVehicle? Vehicle;
        internal required TrafficAppearance Appearance;
        internal bool Bus => Appearance.Spec.Kind == "bus";
        internal float BusDeparture;
        internal float NextBusStopDistance;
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
        internal TrafficExit? Exit;
        internal (int Lanes, float Beyond, float Buffer, bool Required)? Approach;
        internal RoadInfo? Previous;
        internal StationPath? Guide;
        internal int GuideNetworkVersion;
        internal int JunctionSize;
        internal float GuideOffset;
        internal Vector3 Point;
        internal Vector3 Forward;
        internal readonly TrafficManeuver Maneuver = new();
        internal float DecisionAt;
        internal float DistanceDriven;
        internal float LastTick;
        internal string? StopReason;
        internal TrafficMotion Observed;
        internal float SenseAt;
        internal float Gap = float.PositiveInfinity;
        internal float LeadSpeed = float.PositiveInfinity;
        internal float Conflict = float.PositiveInfinity;
        internal bool Yielding;
    }

    private readonly List<Driver> traffic = [];
    private readonly Dictionary<Vector2I, List<Driver>> trafficBins = new();
    private readonly Stack<List<Driver>> emptyTrafficBins = new();
    private readonly List<Driver> trafficNeighbors = [];
    private readonly Dictionary<(RoadInfo? Previous, RoadInfo Current, RoadInfo? Next), StationPath> trafficGuides = new();
    private readonly Random random = new(7307);
    private int trafficSequence = 10;
    private TrafficTurns trafficTurns = null!;
    private int trafficNetworkVersion;
    private sealed record JunctionPass(Driver Driver, RoadInfo Approach, RoadInfo Exit, int Lane,
        TrafficFootprint[] Movement, float ClearAt, float RetryAt);
    private readonly Dictionary<long, List<JunctionPass>> junctions = new();
    private readonly DriveAudioState cityEngine = new();
    private StreetDriveAudio? driveAudio;
    private RailTraffic? trains;
    private TramTraffic? trams;
    private readonly bool visualDisplay = DisplayServer.GetName() != "headless";
    private readonly bool forwardPlus = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
    private float lastSystems;
    private float nextSpawn;
    private StreetWeatherEffects? weatherEffects;
    private StreetReflections? reflections;
    private StreetHorizon? horizonLayer;
    private (Vector3 Sun, float Clouds, float Wetness) reflectionLight;
    private int lastSkyRenderFrame;
    private ShaderMaterial? streetSky;
    private bool clearPanoramaAvailable;
    private float lastSkyUpdate;
    private DirectionalLight3D Sun => View.GetNode<DirectionalLight3D>("Sun");
    private Godot.Environment Sky => View.GetNode<WorldEnvironment>("Day").Environment;

    private void StartCitySystems()
    {
        trafficTurns = new TrafficTurns(city!.ActiveWayRestrictions.ToArray());
        trafficNetworkVersion = city.NetworkVersion;
        lastSystems = nextSpawn = saveAt = 0;
        trafficSequence = 10;
        StartTrafficView();
        AddRaceMarkers();
        trains = new RailTraffic(this, stream!, [], () => city.GeneratedRailTracks);
        trams = new TramTraffic(this, stream!.IsReady, city);
        if (visualDisplay)
        {
            weatherEffects = new StreetWeatherEffects { Name = "WeatherEffects" };
            AddChild(weatherEffects);
            horizonLayer = StreetHorizon.Open(city.TileCache!, city.ToLocal(LakhtaTowerArt.Latitude, LakhtaTowerArt.Longitude));
            if (horizonLayer != null) AddChild(horizonLayer);
            if (forwardPlus)
                reflections = new StreetReflections(this, stream!.IsReflectionAreaReady) { SeparateUploads = measureSeparated };
        }
        ApplyQuality();
        Sky.TonemapMode = Godot.Environment.ToneMapper.Agx;
        streetSky ??= StreetDaylight.CreateSky(Sky, forwardPlus, out clearPanoramaAvailable);
        visibleSkySun = Vector3.Zero;
        lastSkyUpdate = float.NegativeInfinity;
        AdjustWeather();
        if (visualDisplay) driveAudio = new StreetDriveAudio(this, city);
    }

    private void EndCitySystems()
    {
        if (forwardPlus) Sky.SsrEnabled = false;
        reflections?.Reset();
        reflections = null;
        if (horizonLayer != null)
        {
            RemoveChild(horizonLayer);
            horizonLayer.QueueFree();
            horizonLayer = null;
        }
        ResetStreamedRaceStarts();
        EndRace();
        raceMarkers?.QueueFree();
        raceMarkers = raceGate = null;
        foreach (var driver in traffic) driver.Vehicle?.QueueFree();
        traffic.Clear();
        trafficBins.Clear();
        emptyTrafficBins.Clear();
        trafficNeighbors.Clear();
        trafficGuides.Clear();
        foreach (var parked in parkedTraffic.Values)
            foreach (var vehicle in parked) vehicle.QueueFree();
        parkedTraffic.Clear();
        junctions.Clear();
        trains?.Clear();
        trains = null;
        trams?.Clear();
        trams = null;
        foreach (var signal in signalPosts.Values) signal.Node.QueueFree();
        signalPosts.Clear();
        driveAudio?.Dispose();
        driveAudio = null;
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
        var trafficStarted = trafficDriveCheck == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        var player = car!;
        trams?.Step(dt, player.Position, trafficCamera, ClearTramPosition);
        TickTraffic(dt);
        trafficDriveCheck?.TrafficStep(trafficStarted);
        weatherEffects?.Spray(dt, player, quality);
        trains?.Step(dt, player.Position, View.GetNode<Camera3D>("Chase"));
        if (visualDisplay)
            stream?.UpdateLighting(player.Position, seconds, CityWeather.At(seconds, hour, weather).Daylight,
                true, previousTrafficCamera, dt, mobile: quality == 3);
        if (seconds - lastSystems < .10f) return;
        lastSystems = seconds;
        AdjustWeather();
        UpdateSignals();
    }

    private void HoldTraffic()
    {
        car?.HideNitro();
        foreach (var driver in traffic) driver.Vehicle?.Hold();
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
        var playerHeading = (-car.Basis.Z with { Y = 0 }).Normalized();
        var playerSpeed = (car.LinearVelocity with { Y = 0 }).Length();
        var night = visualDisplay && CityWeather.At(seconds, hour, weather).Daylight < .52f;
        UpdateTrafficView(p, dt);
        var capacity = TrafficFlow.Budget(1000000, density, quality == 3);
        if (seconds >= nextSpawn && traffic.Count < capacity)
        {
            nextSpawn = seconds + 1;
            SpawnTraffic(p, capacity);
        }
        var playerMotion = new TrafficMotion(p, playerHeading, playerSpeed);
        foreach (var bin in trafficBins.Values)
        {
            bin.Clear();
            emptyTrafficBins.Push(bin);
        }
        trafficBins.Clear();
        foreach (var driver in traffic)
        {
            driver.Observed = driver.Vehicle?.Motion(driver.Point, driver.Forward, driver.Speed) ??
                new TrafficMotion(driver.Point, driver.Forward, driver.Speed);
            var key = TrafficCell(driver.Observed.Point);
            if (!trafficBins.TryGetValue(key, out var bin))
                trafficBins[key] = bin = emptyTrafficBins.TryPop(out var empty) ? empty : [];
            bin.Add(driver);
        }
        PruneJunctionPasses();
        for (int i = traffic.Count - 1; i >= 0; i--)
        {
            var t = traffic[i];
            var own = t.Observed;
            var relative = own.Point - p;
            if (relative.LengthSquared() > (quality == 3 ? 365 * 365 : 500 * 500) ||
                t.Vehicle == null && relative.Dot(playerHeading) < (quality == 3 ? -190 : -245) ||
                i >= capacity && t.Vehicle?.Visible != true)
            { RemoveTrafficDriverAt(i); continue; }
            var wantsBody = t.Vehicle != null || WantsTrafficBody(t.Point, p, playerHeading, playerSpeed, false);
            if (!wantsBody && seconds - t.LastTick < .10f) continue;
            if (t.Vehicle is { VisualOnly: true } && relative.LengthSquared() > 120 * 120 && seconds - t.LastTick < .031f)
                continue;
            var step = Mathf.Clamp(seconds - t.LastTick, dt, .15f);
            t.LastTick = seconds;
            var remaining = t.Path.Length - t.Travel;
            var stop = JunctionSignalLimit(t);
            t.StopReason = float.IsFinite(stop) ? "светофор" : null;
            EnsureGuide(t);
            var frame = t.Guide!.Sample(t.Travel + t.GuideOffset);
            if (t.Next == null)
            {
                if (remaining < 4 && t.Vehicle?.Visible != true && t.Road.Next.Length == 0 &&
                    (stream!.IsReady(CityData.Point(t.Road.Points[^1])) || !stream.InBounds(CityData.Point(t.Road.Points[^1]))))
                { RemoveTrafficDriverAt(i); continue; }
                stop = Math.Min(stop, Math.Max(t.Travel, t.Path.Length - 3));
                t.StopReason ??= t.Road.Next.Length == 0 ? "нет продолжения в графе" : "продолжение не загружено";
            }
            else if (t.Vehicle?.Visible == true && (!stream!.IsReady(CityData.Point(t.Next.Points[0])) ||
                !stream.IsReady(t.Guide.Sample(t.GuideOffset + t.Path.Length + 3).Point)))
            {
                stop = Math.Min(stop, Math.Max(t.Travel, t.Path.Length - 3));
                t.StopReason ??= "коллизии продолжения";
            }
            var look = Mathf.Max(12, 1.3f * t.Speed);
            var pathHead = t.Guide.Sample(t.Travel + t.GuideOffset + look).Forward;
            var change = -frame.Forward.SignedAngleTo(t.Guide.Sample(t.Travel + t.GuideOffset + 12).Forward, Vector3.Up);
            var turnDirection = remaining < 55 && t.Exit is { } exit ? exit.Turn switch
            {
                StreetMapBuilder.LaneTurn.Left => -1,
                StreetMapBuilder.LaneTurn.Right => 1,
                _ => 0
            } : Mathf.Abs(change) > .18f ? Math.Sign(change) : 0;
            var curve = Mathf.Abs(frame.Forward.SignedAngleTo(pathHead, Vector3.Up)) / look;
            var cruise = t.Road.Speed * (.8f + .2f * (float)NativeFleet.Seed(t.Id));
            if (t.Bus) cruise = Mathf.Min(13, cruise);
            var desired = Mathf.Min(cruise, Mathf.Sqrt((t.Bus ? 1.65f : 3.4f) *
                (1 - car.Wetness * .4f) / Mathf.Max(.001f, curve)));
            var gap = t.Gap;
            var leadSpeed = t.LeadSpeed;
            var conflict = t.Conflict;
            var yielding = t.Yielding;
            var deciding = seconds >= t.DecisionAt;
            if (deciding || relative.LengthSquared() < 105 * 105 || remaining < 32 || seconds >= t.SenseAt)
            {
                t.SenseAt = seconds + .06f;
                gap = leadSpeed = conflict = float.PositiveInfinity;
                yielding = false;
                Sense(playerMotion, true, 4.3f);
                if (trams?.Motion is { } tram) Sense(tram, false, TransitModels.TramLength);
                NearbyTraffic(own.Point);
                foreach (var other in trafficNeighbors)
                    if (other != t) Sense(other.Observed, false, other.Appearance.Spec.Length);
                t.Gap = gap;
                t.LeadSpeed = leadSpeed;
                t.Conflict = conflict;
                t.Yielding = yielding;
            }
            else
            {
                t.Gap = gap = Mathf.Max(0, gap - Mathf.Max(0, t.Speed - leadSpeed) * step);
                t.Conflict = conflict = Mathf.Max(0, conflict - t.Speed * step);
            }
            var preparing = PrepareTrafficApproach(t, deciding, ClearToLane, RearClear, ref stop,
                out var reverseTo, out var approachSpeed);
            if (deciding) t.DecisionAt = seconds + .18f;
            if (deciding && !preparing)
            {
                var maneuver = t.Maneuver;
                var multiLane = !t.Road.Bridge && !t.Road.Tunnel && t.Road.Offsets.Length > 1;
                if (!multiLane || t.Bus || t.Vehicle?.ReactingToImpact == true)
                {
                    if (maneuver.Phase != TrafficManeuverPhase.Following) maneuver.Cancel(seconds);
                }
                else if (maneuver.Phase == TrafficManeuverPhase.Following &&
                    maneuver.CanStart(seconds, desired - leadSpeed, gap < 37 && gap > 7 && desired > 5 &&
                        float.IsPositiveInfinity(stop)))
                {
                    for (var shift = -1; shift <= 1; shift += 2)
                    {
                        var lane = t.Lane + shift;
                        if (lane < 0 || lane >= t.Road.Offsets.Length ||
                            !LaneClear(t.Road.LaneOffset(t.Path, t.Travel, lane))) continue;
                        maneuver.Start(lane, t.DistanceDriven);
                        break;
                    }
                }
                else if (maneuver.CanReturn(t.DistanceDriven, true) &&
                    LaneClear(t.Road.LaneOffset(t.Path, t.Travel, t.Lane)))
                    maneuver.Return();
            }
            var busStop = BusStopLimit(t, seconds);
            if (float.IsFinite(busStop))
            {
                stop = Mathf.Min(stop, busStop);
                t.StopReason ??= "остановка автобуса";
            }
            if (t.Next?.Shared == true && traffic.Any(other => other != t && other.Road.Way == t.Next.Way &&
                other.Forward.Dot(frame.Forward) < 0))
                stop = Math.Min(stop, Math.Max(t.Travel, t.Path.Length - 5));
            if (t.Road.To != 0 && (t.Road.Signal >= 0 || t.JunctionSize > 2) && t.Next != null &&
                remaining < Mathf.Min(50, Mathf.Max(18, t.Speed * t.Speed / 12 + 8)))
            {
                var limit = JunctionLimit(t, gap, conflict, remaining, stop, playerMotion);
                if (limit != null)
                {
                    stop = Mathf.Min(stop, Mathf.Max(t.Travel, t.Path.Length - 5));
                    t.StopReason ??= limit;
                }
            }
            desired = Mathf.Min(desired, approachSpeed);
            desired = Mathf.Min(desired, Mathf.Sqrt(8 * Mathf.Max(0, Math.Min(stop - t.Travel, conflict) - 1)));
            desired = Mathf.Min(desired, Mathf.Max(0, (gap - 5 - (t.Bus ? 3.8f : 0)) / 1.4f));
            if (desired < .65f)
                t.StopReason ??= gap < 6 ? "попутная машина" : float.IsFinite(conflict) ? "пересечение траекторий" : null;
            var wasMoving = t.Speed;
            t.Speed = Mathf.MoveToward(t.Speed, desired, (t.Speed > desired ? 7 :
                (t.Bus ? 1.35f : 2.7f) * (1 - car.Wetness * .35f)) * step);
            if (t.Vehicle is { ReactingToImpact: true } reacting)
                t.Speed = Mathf.Max(0, reacting.LinearVelocity.Dot(frame.Forward));
            var advance = TrafficAdvance(t, step, wasMoving, reverseTo);
            if (t.Vehicle is { Visible: true } following &&
                !stream!.IsReady(t.Guide.Sample(t.Travel + t.GuideOffset + advance + (advance < 0 ? -1.5f : 1.5f)).Point))
            {
                t.StopReason = "коллизии маршрута";
                t.Speed = 0;
                following.Follow(t.Point, t.Forward, 0, stream.IsReady(own.Point), p, step, true, held: true);
                continue;
            }
            AdvanceTraffic(t, advance, stop);
            if (t.Travel >= t.Path.Length && t.Next is { } next)
            {
                if (t.Exit is { } actual) trafficDriveCheck?.Crossing(t, actual);
                CrossTrafficEdge(t, next);
            }
            var station = t.Travel + t.GuideOffset;
            frame = t.Guide!.Sample(station);
            var laneIndex = t.Maneuver.Lane ?? t.Lane;
            var offset = t.Road.Offsets.Length == 0 ? 0 : t.Road.Offsets[laneIndex % t.Road.Offsets.Length];
            if (advance >= 0) t.LaneChange.SetTarget(offset, t.Speed);
            var laneMotion = t.LaneChange.OnRoad(t.Road, t.Path, t.Travel);
            t.Maneuver.Observe(seconds, t.LaneChange.Sample().Offset, offset, t.DistanceDriven);
            t.Offset = laneMotion.Offset;
            var forward = laneMotion.Forward(frame.Forward);
            var point = frame.Point + frame.Forward.Cross(Vector3.Up) * laneMotion.Offset;
            t.Point = point;
            t.Forward = forward;
            if (!WantsTrafficBody(point, p, playerHeading, playerSpeed, t.Vehicle != null) &&
                t.Vehicle?.ReactingToImpact != true)
            {
                ReleaseTrafficBody(t);
                continue;
            }
            if (t.Vehicle == null && !ActivateTrafficBody(t)) continue;
            if (!t.Vehicle!.Visible && !MayShowTrafficBody(t, p)) continue;
            var roadCurvature = t.Guide.Sample(station - 2).Forward.SignedAngleTo(
                t.Guide.Sample(station + 2).Forward, Vector3.Up) * .25f;
            t.Vehicle!.Follow(point, forward, advance < 0 ? advance / step : t.Speed, stream!.IsReady(frame.Point), p, step,
                advance >= 0 && (t.Speed < wasMoving - .015f || desired < .2f), turnDirection, seconds, yielding: yielding && advance >= 0,
                steer: laneMotion.Steering(t.Appearance.Spec.Wheelbase, roadCurvature),
                collidable: relative.LengthSquared() < 74 * 74 || race != null || t.Vehicle.ReactingToImpact);
            t.Vehicle.SetHeadlights(visualDisplay && (night || t.Road.Tunnel));
            if (!t.Vehicle.Visible) ReleaseTrafficBody(t);

            void Sense(TrafficMotion other, bool player, float length)
            {
                var delta = other.Point - own.Point;
                if (Mathf.Abs(delta.Y) >= 2.5f || delta.LengthSquared() > 65 * 65) return;
                var aligns = other.Forward.Dot(own.Forward) > .45f;
                var along = delta.Dot(own.Forward);
                var across = Mathf.Abs(delta.Dot(own.Forward.Cross(Vector3.Up)));
                var extension = Mathf.Max(0, length - 4.3f) * .5f;
                var clearance = Mathf.Max(0, along - extension);
                if ((aligns || player) && along > 0 && clearance < gap && across < (player ? 3 : 2.05f))
                {
                    leadSpeed = other.Speed;
                    gap = clearance;
                    yielding |= player;
                }
                if (!aligns || player)
                {
                    var crossing = TrafficFlow.ConflictDistance(own, other);
                    if (extension > 1)
                    {
                        crossing = Mathf.Min(crossing, TrafficFlow.ConflictDistance(own,
                            other with { Point = other.Point + other.Forward * extension }));
                        crossing = Mathf.Min(crossing, TrafficFlow.ConflictDistance(own,
                            other with { Point = other.Point - other.Forward * extension }));
                    }
                    if (!float.IsFinite(crossing) || (!player && other.Speed < .3f && t.Speed < .3f)) return;
                    conflict = Mathf.Min(conflict, Mathf.Max(0, crossing - (player ? 7 : 6)));
                    yielding |= player;
                }
            }

            bool LaneClear(float lane)
            {
                var shift = lane - t.Offset;
                var heading = own.Forward.Dot(frame.Forward) < 0 ? frame.Forward : own.Forward;
                var motion = own with { Forward = heading, Speed = Mathf.Max(0, own.Speed * own.Forward.Dot(heading)) };
                if (TrafficFlow.OccupiesLane(motion, heading, p, shift, playerSpeed,
                    playerHeading.Dot(heading))) return false;
                if (trams?.Motion is { } tram && InLane(tram, TransitModels.TramLength)) return false;
                foreach (var other in trafficNeighbors)
                    if (other != t && InLane(other.Observed, other.Appearance.Spec.Length)) return false;
                return true;

                bool InLane(TrafficMotion other, float length)
                {
                    var alignment = other.Forward.Dot(heading);
                    if (TrafficFlow.OccupiesLane(motion, heading, other.Point, shift, other.Speed, alignment)) return true;
                    var end = other.Forward * ((length - 4.3f) * .5f);
                    return length > 6 && (TrafficFlow.OccupiesLane(motion, heading, other.Point + end, shift, other.Speed, alignment) ||
                        TrafficFlow.OccupiesLane(motion, heading, other.Point - end, shift, other.Speed, alignment));
                }
            }

            bool ClearToLane(int from, int to)
            {
                if (from == to) return LaneClear(t.Road.LaneOffset(t.Path, t.Travel, to));
                var direction = Math.Sign(to - from);
                for (var lane = from + direction; ; lane += direction)
                {
                    if (!LaneClear(t.Road.LaneOffset(t.Path, t.Travel, lane))) return false;
                    if (lane == to) return true;
                }
            }

            bool RearClear(float distance)
            {
                NearbyTraffic(own.Point);
                var span = Mathf.Min(distance, 8);
                var sweep = new TrafficFootprint(own.Point - frame.Forward * (span * .5f), frame.Forward,
                    t.Appearance.Spec.Length + span, t.Appearance.Spec.Width);
                if (TrafficFlow.Overlaps(sweep, new TrafficFootprint(p, playerHeading, 4.3f, 1.88f))) return false;
                if (trams?.Motion is { } tram && TrafficFlow.Overlaps(sweep,
                    new TrafficFootprint(tram.Point, tram.Forward, TransitModels.TramLength, TransitModels.TramWidth))) return false;
                return !trafficNeighbors.Any(other => other != t && TrafficFlow.Overlaps(sweep, Footprint(other)));
            }
        }

    }

    private void NearbyTraffic(Vector3 point)
    {
        trafficNeighbors.Clear();
        var cell = TrafficCell(point);
        for (int x = -1; x <= 1; x++)
        for (int z = -1; z <= 1; z++)
            if (trafficBins.TryGetValue(cell + new Vector2I(x, z), out var near))
                trafficNeighbors.AddRange(near);
    }

    private float JunctionSignalLimit(Driver driver)
    {
        var stop = TrafficFlow.StopAtSignal(driver.Travel, driver.Path.Length, driver.Road.Signal, seconds);
        if (float.IsFinite(stop) && driver.Travel > driver.Path.Length - 5 &&
            junctions.TryGetValue(driver.Road.To, out var passes) &&
            passes.Any(pass => pass.Driver == driver && pass.Approach == driver.Road))
            return float.PositiveInfinity;
        return stop;
    }

    private string? JunctionLimit(Driver driver, float gap, float conflict, float remaining, float stop, TrafficMotion player)
    {
        var next = driver.Next!;
        var approach = driver.Road;
        junctions.TryGetValue(approach.To, out var passes);
        var passIndex = passes?.FindIndex(pass => pass.Driver == driver) ?? -1;
        if (!float.IsPositiveInfinity(stop) || passIndex >= 0 && driver.Travel > driver.Path.Length - 5) return null;

        var spec = driver.Appearance.Spec;
        var (outgoingLane, _, _, _) = TrafficDeparture(driver, next);
        var length = Mathf.Min(next.TrafficPath.Length, Mathf.Max(approach.Width, next.Width) * .5f + spec.Length + 4);
        NearbyTraffic(CityData.Point(next.Points[0]));
        var departure = next.TrafficPath.Sample(length * .5f);
        var exitLane = next.LaneOffset(next.TrafficPath, length * .5f, outgoingLane);
        var exitPoint = departure.Point + departure.Forward.Cross(Vector3.Up) * exitLane;
        var exitSpace = new TrafficFootprint(exitPoint, departure.Forward, length, spec.Width);
        if (trafficNeighbors.Any(other => other != driver && other.Observed.Speed < 2.5f &&
            (other.Road.Id == next.Id || other.Observed.Forward.Dot(departure.Forward) > .72f) &&
            TrafficFlow.Overlaps(exitSpace, Footprint(other))))
        {
            if (passIndex >= 0)
            {
                passes!.RemoveAt(passIndex);
                if (passes.Count == 0) junctions.Remove(approach.To);
            }
            return "нет места за перекрёстком";
        }

        if (passIndex >= 0 || remaining > 11 && junctions.Count == 0) return null;
        var movement = new TrafficFootprint[5];
        var guideEnd = driver.GuideOffset + driver.Path.Length;
        for (var i = 0; i < movement.Length; i++)
        {
            var station = Mathf.Lerp(-5, length, i / (float)(movement.Length - 1));
            var frame = driver.Guide!.Sample(guideEnd + station);
            var offset = Mathf.Lerp(driver.Offset, exitLane, Mathf.Clamp((station + 5) / (length + 5), 0, 1));
            movement[i] = new TrafficFootprint(frame.Point + frame.Forward.Cross(Vector3.Up) * offset,
                frame.Forward, spec.Length, spec.Width);
        }
        if (TrafficFlow.MovementsConflict(movement, new TrafficFootprint(player.Point, player.Forward, 4.3f, 1.88f)))
            return "игрок на перекрёстке";
        foreach (var activePasses in junctions.Values)
        foreach (var pass in activePasses)
        {
            if (pass.Driver == driver) continue;
            if (pass.Exit.Id == next.Id && pass.Lane == outgoingLane ||
                pass.Movement.Any(footprint => TrafficFlow.MovementsConflict(movement, footprint)))
                return "занят перекрёсток";
        }

        if (remaining > 11 || gap < remaining + 2 || conflict < Mathf.Max(0, remaining - 6))
            return null;
        if (passes == null) junctions[approach.To] = passes = [];
        passes.Add(new JunctionPass(driver, approach, next, outgoingLane, movement,
            driver.DistanceDriven + remaining + length, seconds + 2.5f));
        return null;
    }

    private void RemoveTrafficDriverAt(int index)
    {
        var driver = traffic[index];
        foreach (var passes in junctions.Values)
            passes.RemoveAll(pass => pass.Driver == driver);
        ReleaseTrafficBody(driver);
        traffic.RemoveAt(index);
    }

    private void PruneJunctionPasses()
    {
        foreach (var (node, passes) in junctions)
        {
            passes.RemoveAll(pass => pass.Driver.DistanceDriven >= pass.ClearAt ||
                pass.Driver.Road == pass.Approach && pass.Driver.Travel <= pass.Driver.Path.Length - 5 &&
                (seconds >= pass.RetryAt || pass.Driver.Next != pass.Exit ||
                    float.IsFinite(TrafficFlow.StopAtSignal(pass.Driver.Travel, pass.Driver.Path.Length, pass.Approach.Signal, seconds))));
            if (passes.Count == 0) junctions.Remove(node);
        }
    }

    private bool PrepareTrafficApproach(Driver t, bool deciding, Func<int, int, bool> clearToLane,
        Func<float, bool> rearClear, ref float stop, out float reverseTo, out float speedLimit)
    {
        reverseTo = t.Travel;
        speedLimit = float.PositiveInfinity;
        if (t.Approach is not { } upcoming) return false;
        var distance = t.Path.Length - t.Travel + upcoming.Beyond;
        if (distance > 105) return false;
        var lateral = t.LaneChange.Sample();
        var occupied = TrafficRouting.NearestLane(t.Road, TrafficRouting.AllLanes(t.Road), lateral.Offset);
        var target = TrafficRouting.NearestLane(t.Road, upcoming.Lanes, lateral.Offset);
        var targetOffset = t.Road.NominalLaneOffset(target);
        var displacement = targetOffset - lateral.Offset;
        var settled = Mathf.Abs(displacement) < .28f && Mathf.Abs(lateral.Slope) < .055f;
        var room = distance - upcoming.Buffer;
        var shiftLength = TrafficLaneChange.Distance(displacement, t.Speed);
        var needsTurnLane = upcoming.Required && !settled;
        var minimum = Mathf.Max(4, Mathf.Abs(displacement) * 2.4f);
        if (needsTurnLane)
            minimum = Mathf.Min(minimum, (t.Path.Length + upcoming.Beyond - upcoming.Buffer) * .9f);
        else if (!settled && room < minimum && !upcoming.Required)
            return true;
        if (settled || Mathf.IsEqualApprox(t.LaneChange.Target, targetOffset) && t.LaneChange.Remaining <= room + .04f &&
            t.LaneChange.Remaining > 0)
        {
            if (settled) t.Lane = target;
            else if (needsTurnLane && room < shiftLength) speedLimit = 3;
            if (t.Maneuver.Phase != TrafficManeuverPhase.Following) t.Maneuver.Cancel(seconds);
            return true;
        }
        if (deciding && room >= minimum &&
            t.Vehicle?.ReactingToImpact != true && clearToLane(occupied, target))
        {
            t.Maneuver.Cancel(seconds);
            t.Lane = target;
            t.LaneChange.SetTarget(targetOffset, t.Speed, Mathf.Max(.01f, room - .08f));
            if (needsTurnLane && room < shiftLength) speedLimit = 3;
        }
        else if (needsTurnLane && room < shiftLength + 4 && upcoming.Beyond == 0 &&
            t.Exit is { } planned && !planned.AllowsLane(occupied) &&
            Mathf.Abs(lateral.Offset - t.Road.Offsets[occupied]) < .28f &&
            t.BusDeparture <= seconds && SelectContinuation(t, occupied) is { } alternative)
        {
            t.Maneuver.Cancel(seconds);
            t.Lane = occupied;
            SetGuide(t, alternative);
        }
        else if (needsTurnLane && room < minimum)
        {
            var rear = Mathf.Max(0, t.Travel + room - minimum - .6f);
            if (rear < t.Travel && t.Vehicle?.ReactingToImpact != true &&
                rearClear(t.Travel - rear) && clearToLane(occupied, target))
            {
                t.Maneuver.Cancel(seconds);
                t.Lane = occupied;
                if (t.LaneChange.Remaining > 0) t.LaneChange = new TrafficLaneChange(lateral.Offset);
                reverseTo = rear;
            }
            stop = t.Travel;
            t.StopReason ??= "перестроение перед обязательным поворотом";
        }
        else if (room < shiftLength + 9)
        {
            var hold = t.Travel + room - Mathf.Max(5, Mathf.Abs(displacement) * 2.5f);
            if (hold < t.Path.Length)
            {
                stop = Mathf.Min(stop, Mathf.Max(t.Travel, hold));
                t.StopReason ??= "перестроение перед поворотом";
            }
        }
        return true;
    }

    private static float TrafficAdvance(Driver driver, float step, float wasMoving, float reverseTo) =>
        reverseTo < driver.Travel && wasMoving < .3f
            ? -Mathf.Min(1.6f * step, driver.Travel - reverseTo) : driver.Speed * step;

    private static void AdvanceTraffic(Driver driver, float advance, float stop)
    {
        if (advance < 0)
        {
            driver.Speed = 0;
            driver.Travel += advance;
            return;
        }
        var step = Mathf.Clamp(stop - driver.Travel, 0, advance);
        driver.LaneChange.Advance(step);
        driver.DistanceDriven += step;
        driver.Travel += step;
        if (driver.Travel >= stop) driver.Speed = 0;
    }

    private static (int EffectiveLane, int HomeLane, bool Taper, bool EndPass) TrafficDeparture(Driver driver, RoadInfo next)
    {
        var passing = driver.Maneuver.Lane;
        if (next.ContinuesTaper(driver.Road))
        {
            var lane = next.ContinuingLane(driver.Road, driver.Path, next.TrafficPath, passing ?? driver.Lane);
            return (lane, lane, true, passing.HasValue);
        }
        if (driver.Exit is { Turn: not StreetMapBuilder.LaneTurn.Through } crossing)
        {
            var lane = crossing.DepartureLane(passing ?? driver.Lane);
            return (lane, lane, false, true);
        }
        var home = Math.Clamp(driver.Lane, 0, Math.Max(0, next.Offsets.Length - 1));
        if (passing is { } candidate && candidate < next.Offsets.Length && !next.Bridge && !next.Tunnel)
            return (candidate, home, false, false);
        return (home, home, false, passing.HasValue);
    }

    private void CrossTrafficEdge(Driver driver, RoadInfo next)
    {
        var path = next.TrafficPath;
        var previous = driver.Road;
        var (_, home, taper, endPass) = TrafficDeparture(driver, next);
        if (endPass) driver.Maneuver.Cancel(seconds);
        var station = Mathf.Max(0, driver.Travel - driver.Path.Length);
        driver.Lane = home;
        if (taper)
            driver.LaneChange = driver.LaneChange.CrossTaper(previous, driver.Path, next, path, station, home, driver.Speed);
        driver.Travel = station;
        driver.Previous = previous;
        driver.Road = next;
        trafficTurns.Enter(driver.Ways, next.Way);
        driver.Path = path;
        driver.Next = null;
        driver.Exit = null;
        driver.Guide = null;
        EnsureGuide(driver);
    }

    private static float BusStopLimit(Driver driver, float clock)
    {
        if (!driver.Bus || !driver.Road.BusStop || driver.DistanceDriven < driver.NextBusStopDistance ||
            driver.Exit?.AllowsLane(driver.Road.Offsets.Length - 1) == false ||
            Mathf.Abs(driver.LaneChange.Sample().Offset - driver.Road.Offsets[^1]) >= .3f)
            return float.PositiveInfinity;
        var at = Mathf.Max(driver.Travel, driver.Path.Length - 1);
        if (driver.BusDeparture == 0 && driver.Speed < .3f && at - driver.Travel < 1.5f)
            driver.BusDeparture = clock + 5;
        if (driver.BusDeparture == 0 || clock < driver.BusDeparture) return at;
        driver.BusDeparture = 0;
        driver.NextBusStopDistance = driver.DistanceDriven + 40;
        return float.PositiveInfinity;
    }

    private static Vector2I TrafficCell(Vector3 point) =>
        new(Mathf.FloorToInt(point.X / 66), Mathf.FloorToInt(point.Z / 66));

    private void SpawnTraffic(Vector3 player, int capacity, bool initial = false)
    {
        var heading = (-car!.Basis.Z with { Y = 0 }).Normalized();
        var playerSpeed = (car.LinearVelocity with { Y = 0 }).Length();
        var right = heading.Cross(Vector3.Up);
        var drawRange = quality == 3 ? 280 : 420;
        var radius = initial ? 300 : drawRange + 95;
        var roads = city!.Near(player, 3).Where(r => r.Offsets.Length > 0)
            .Select(r => (Road: r, Meters: RoadLength(r, player, radius)))
            .Where(item => item.Meters >= 6 && (item.Road.Next.Length > 0 || city.TrafficContinuations(item.Road).Any())).ToArray();
        if (roads.Length == 0) return;
        var laneGroups = new Dictionary<(string Name, long Way, bool Reverse), float>();
        var roadGroups = new Dictionary<(string Name, long Way, bool Reverse), int>();
        var laneCounts = new Dictionary<((string Name, long Way, bool Reverse) Group, int Lane), int>();
        var choices = new List<(RoadInfo Road, float Weight, int Flow)>();
        foreach (var item in roads)
        {
            var group = Group(item.Road);
            var center = CityData.Point(item.Road.Points[item.Road.Points.Length / 2]);
            var direction = (CityData.Point(item.Road.Points[^1]) - CityData.Point(item.Road.Points[0])).Normalized();
            if (measureClearDirection && item.Road.Category == "motorway" && direction.Dot(heading) > .6f) continue;
            var flow = Flow(item.Road, center, direction);
            var meters = TrafficFlow.LaneMeters(item.Meters, item.Road.Offsets.Length, item.Road.Shared);
            laneGroups[group] = laneGroups.GetValueOrDefault(group) + meters;
            choices.Add((item.Road, meters * (TrafficRouting.IsAccess(item.Road) ? .015f : 1), flow));
        }
        if (choices.Count == 0) return;
        var sectors = choices.GroupBy(x => x.Flow).ToDictionary(group => group.Key, group =>
            (Choices: group.ToArray(), Weight: group.Sum(item => item.Weight)));
        capacity = Math.Min(capacity, TrafficFlow.Budget(choices.Sum(x => x.Weight), density, quality == 3));
        var counts = new int[3];
        var imminent = 0;
        foreach (var driver in traffic)
        {
            var flow = Flow(driver.Road, driver.Point, driver.Forward);
            counts[flow]++;
            var ahead = (driver.Point - player).Dot(heading);
            if (flow == 1 && ahead > 0 && ahead <= TrafficFlow.MeetingDistance(playerSpeed, driver.Speed) + 35) imminent++;
            var group = Group(driver.Road);
            roadGroups[group] = roadGroups.GetValueOrDefault(group) + 1;
            var laneKey = (group, driver.Maneuver.Lane ?? driver.Lane);
            laneCounts[laneKey] = laneCounts.GetValueOrDefault(laneKey) + 1;
        }
        var missing = Math.Min(initial ? 16 : 24, capacity - traffic.Count);
        var buses = traffic.Count(t => t.Bus);
        int spawned = 0;
        for (var j = 0; j < 144 && spawned < missing; j++)
        {
            var id = ++trafficSequence;
            var flow = counts[1] <= counts[0] || imminent < (density == 2 ? 4 : 2) && counts[1] < counts[0] + 8 ? 1 : 0;
            if (j % 5 == 3) flow = 1 - flow;
            if (j % 5 == 4 && !initial) flow = 2;
            if (!sectors.TryGetValue(flow, out var sector))
            {
                if (!sectors.TryGetValue(1 - flow, out sector) && !sectors.TryGetValue(2, out sector)) continue;
                flow = sector.Choices[0].Flow;
            }
            if (flow == 2 && counts[2] >= capacity * .34f && sectors.Count > 1) continue;
            var ticket = NativeFleet.Seed(id * 799 + 9) * sector.Weight;
            var entry = sector.Choices.FirstOrDefault(x => (ticket -= x.Weight) < 0).Road ?? sector.Choices[^1].Road;
            var key = Group(entry);
            var lanes = entry.Offsets.Length;
            var gap = TrafficFlow.SpawnGap(density, lanes);
            var groupLimit = Math.Max(1, Mathf.CeilToInt(laneGroups[key] / gap));
            if (roadGroups.GetValueOrDefault(key) >= groupLimit) continue;
            var path = entry.TrafficPath;
            var station = path.Length * (.12f + .76f * (float)NativeFleet.Seed(id * 113 + 17));
            var sample = path.Sample(station);
            var bus = buses < (quality == 3 ? 2 : 4) && TrafficRouting.BusStreet(entry) &&
                (buses == 0 || NativeFleet.Seed(id * 347 + 41) < .055);
            var firstLane = (int)(NativeFleet.Seed(id * 997 + 49) * lanes);
            var lane = firstLane;
            var least = laneCounts.GetValueOrDefault((key, lane));
            for (var shift = 1; shift < lanes; shift++)
            {
                var other = (firstLane + shift) % lanes;
                var count = laneCounts.GetValueOrDefault((key, other));
                if (count >= least) continue;
                lane = other;
                least = count;
            }
            if (bus)
                lane = lanes - 1;
            var appearance = bus ? NativeFleet.Bus : NativeFleet.Instance.Pick(id, city.Center.Lat > 58);
            var speed = entry.Speed * .7f;
            var driver = new Driver { Id = id, Road = entry, Path = path, Appearance = appearance,
                Travel = station, Lane = lane, LaneChange = new TrafficLaneChange(entry.NominalLaneOffset(lane)),
                Speed = speed, Forward = sample.Forward, LastTick = seconds - (initial ? 0 : (id % 6) / 60f) };
            trafficTurns.Enter(driver.Ways, entry.Way);
            if (!PrepareSpawnLane(driver)) continue;
            lane = driver.Lane;
            least = laneCounts.GetValueOrDefault((key, lane));
            var offset = entry.LaneOffset(path, station, lane);
            var point = sample.Point + sample.Forward.Cross(Vector3.Up) * offset;
            var delta = point - player;
            var distance = delta.Length();
            var ahead = delta.Dot(heading);
            if (distance < 38 || distance > radius || Mathf.Abs(delta.Y) > 8 || !stream!.InBounds(point)) continue;
            if (lanes > 1 && !TrafficFlow.InFlowWindow(point.Dot(sample.Forward), lane, density)) continue;
            if (initial)
            {
                if (ahead < 35 || Mathf.Abs(delta.Dot(right)) > 43 || !stream.IsReady(point)) continue;
            }
            else
            {
                var cameraRay = point - trafficCameraPosition;
                if (distance < drawRange && cameraRay.Dot(previousTrafficCamera) > cameraRay.Length() * .57f) continue;
                if (flow == 1 && ahead > 0 &&
                    ahead < Mathf.Min(drawRange, TrafficFlow.MeetingDistance(playerSpeed, entry.Speed * .9f) + 25)) continue;
            }
            if (traffic.Any(t => Mathf.Abs(point.Y - t.Point.Y) < 2.4f &&
                Mathf.Abs((t.Point - point).Dot(sample.Forward)) < gap &&
                Mathf.Abs((t.Point - point).Dot(sample.Forward.Cross(Vector3.Up))) < 2.1f)) continue;
            if (!ClearTrafficPosition(new TrafficFootprint(point, sample.Forward, appearance.Spec.Length, appearance.Spec.Width))) continue;
            driver.Point = point;
            driver.Offset = offset;
            traffic.Add(driver);
            if (bus) buses++;
            if (initial && ActivateTrafficBody(driver) && MayShowTrafficBody(driver, player))
                driver.Vehicle!.Follow(point, sample.Forward, speed, true, player, 0);
            else if (!initial && WantsTrafficBody(point, player, heading, playerSpeed, false))
                ActivateTrafficBody(driver);
            counts[flow]++;
            roadGroups[key] = roadGroups.GetValueOrDefault(key) + 1;
            laneCounts[(key, lane)] = least + 1;
            spawned++;
        }

        int Flow(RoadInfo candidate, Vector3 point, Vector3 direction)
        {
            var relative = point - player;
            var along = relative.Dot(heading);
            var across = Mathf.Abs(relative.Dot(right));
            var alignment = direction.Dot(heading);
            var same = road != null && (road.Way == candidate.Way ||
                road.Name != "Безымянная улица" && road.Name == candidate.Name);
            var parallel = road?.Category == "motorway" && candidate.Category == "motorway" && across < 75;
            if (along < -35 || Mathf.Abs(alignment) < .48f || !same && !parallel && across > 35 + Mathf.Max(0, along) * .075f)
                return 2;
            return alignment < 0 ? 1 : 0;
        }

        static (string Name, long Way, bool Reverse) Group(RoadInfo road) =>
            road.Shared || road.Name == "Безымянная улица" ? ("", road.Way, !road.Shared && road.Reverse) : (road.Name, 0, road.Reverse);
    }

    private bool PrepareSpawnLane(Driver driver)
    {
        var road = driver.Road;
        var remaining = driver.Path.Length - driver.Travel;
        if (road.Offsets.Length < 2 || remaining > 48) return true;
        EnsureGuide(driver);
        if (driver.Next == null && road.Next.Length > 0) return false;
        if (driver.Approach is not { } upcoming) return true;
        var offset = driver.LaneChange.Target;
        var lane = TrafficRouting.NearestLane(road, upcoming.Lanes, offset);
        var target = road.NominalLaneOffset(lane);
        if (lane != driver.Lane && remaining + upcoming.Beyond - upcoming.Buffer < TrafficLaneChange.Distance(target - offset, driver.Speed))
        {
            driver.Lane = lane;
            driver.LaneChange = new TrafficLaneChange(target);
        }
        return true;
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

    private TrafficExit? SelectContinuation(Driver driver, int? onlyLane = null)
    {
        var current = city!.GeneratedRoad(driver.Road.Id) ?? driver.Road;
        var exits = TrafficExits(current, driver.Ways, out var junction, out var missing);
        driver.JunctionSize = junction;
        var offset = driver.LaneChange.Sample().Offset;
        if (onlyLane is { } lane)
            return TrafficRouting.Choose(current, exits.Where(exit => exit.AllowsLane(lane) && !TrafficRouting.IsAccess(exit.Road))
                .ToArray(), driver.Id, driver.Bus, missing);
        if (driver.Next is { } cached)
        {
            foreach (var exit in exits)
                if (exit.Road.Id == cached.Id) return exit;
            if (city.GeneratedRoad(cached.Id) == null && city.TrafficConnects(current, cached) &&
                trafficTurns.Allows(driver.Ways, current.Way, cached.Way))
            {
                var committed = TrafficRouting.Describe(current, cached, exits.Length > 0 && !TrafficRouting.IsAccess(cached));
                if (committed.Lanes != 0) return committed;
            }
        }
        var remaining = driver.Path.Length - driver.Travel;
        var reachable = exits.Where(exit =>
        {
            if (driver.Bus && !TrafficRouting.BusStreet(exit.Road)) return false;
            var nearest = TrafficRouting.NearestLane(current, exit.Lanes, offset);
            var shift = Mathf.Abs(offset - current.NominalLaneOffset(nearest));
            return shift < .28f || remaining >= TrafficRouting.TurnBuffer(current) + TrafficLaneChange.Distance(shift, driver.Speed);
        }).ToArray();
        if (reachable.Length > 0 && (reachable.Any(exit => !TrafficRouting.IsAccess(exit.Road)) ||
            exits.All(exit => TrafficRouting.IsAccess(exit.Road)))) exits = reachable;
        return TrafficRouting.Choose(current, exits, driver.Id, driver.Bus, missing);
    }

    private TrafficExit[] TrafficExits(RoadInfo road, IReadOnlyList<long> history, out int junction, out bool missing)
    {
        var options = city!.TrafficContinuations(road)
            .Where(next => next.Offsets.Length > 0 && trafficTurns.Allows(history, road.Way, next.Way)).ToArray();
        junction = options.Length;
        missing = road.Next.Any(id => city.GeneratedRoad(id) == null);
        var hasBranch = HasStreetBranch(road, options);
        return options.Select(next => TrafficRouting.Describe(road, next, hasBranch)).Where(exit => exit.Lanes != 0).ToArray();
    }

    private static bool HasStreetBranch(RoadInfo road, RoadInfo[] options) =>
        options.Length > 1 && options.Any(next => next.Way != road.Way && !TrafficRouting.IsAccess(next));

    private (int Lanes, float Beyond, float Buffer, bool Required)? TrafficApproach(Driver driver, TrafficExit? exit)
    {
        var road = driver.Road;
        var ahead = 0f;
        List<long>? history = null;
        for (var step = 0; step < 24; step++)
        {
            var curb = 1 << (road.Offsets.Length - 1);
            if (driver.Bus && road.BusStop && (exit == null || exit.Value.Lanes == TrafficRouting.AllLanes(road)))
                return (curb, ahead, TrafficRouting.TurnBuffer(road), false);
            if (exit is not { } next) break;
            if (next.Lanes != TrafficRouting.AllLanes(road))
            {
                var length = road.TrafficPath.Length;
                var trim = Mathf.Min(10, Mathf.Min(road.Width * .75f, Mathf.Min(length, next.Road.TrafficPath.Length) * .45f));
                var buffer = Mathf.Min(TrafficRouting.TurnBuffer(road), trim + Mathf.Min(1.6f, length * .15f));
                return (next.Lanes, ahead, buffer, true);
            }
            road = next.Road;
            if (road.Offsets.Length != driver.Road.Offsets.Length || road.ContinuesTaper(driver.Road)) break;
            ahead += road.TrafficPath.Length;
            if (ahead > 105) break;
            history ??= new List<long>(driver.Ways);
            trafficTurns.Enter(history, road.Way);
            var options = TrafficExits(road, history, out _, out var missing);
            exit = TrafficRouting.Choose(road, options, driver.Id, driver.Bus, missing);
        }
        return null;
    }

    private void EnsureGuide(Driver driver)
    {
        if (driver.Guide != null && driver.GuideNetworkVersion == city!.NetworkVersion) return;
        driver.GuideNetworkVersion = city!.NetworkVersion;
        SetGuide(driver, SelectContinuation(driver));
    }

    private void SetGuide(Driver driver, TrafficExit? exit)
    {
        driver.Approach = TrafficApproach(driver, exit);
        driver.Exit = exit;
        var next = exit?.Road;
        if (driver.Guide != null && driver.Next?.Id == next?.Id) return;
        driver.Next = next;
        driver.GuideOffset = driver.Previous?.TrafficPath.Length ?? 0;
        var key = (driver.Previous, driver.Road, driver.Next);
        if (trafficGuides.TryGetValue(key, out var cached))
        {
            driver.Guide = cached;
            return;
        }
        var points = driver.Previous?.Points.Select(CityData.Point).ToList() ?? [];
        points.AddRange(driver.Road.Points.Skip(points.Count == 0 ? 0 : 1).Select(CityData.Point));
        if (driver.Next != null) points.AddRange(driver.Next.Points.Skip(1).Select(CityData.Point));
        driver.Guide = new StationPath(points, Mathf.Min(10, driver.Road.Width * .75f));
        if (trafficGuides.Count >= 512) trafficGuides.Clear();
        trafficGuides.Add(key, driver.Guide);
    }

    private void UpdateSignals()
    {
        var p = car!.Position;
        var approaches = city!.Near(p, 1).Where(r => r.Signal >= 0 && r.Points.Length >= 2 && r.SignalSite.HasValue)
            .Where(r => CityData.Point(r.Points[^1]).DistanceSquaredTo(p) < 170 * 170 &&
                stream!.IsReady(r.SignalSite!.Value) && (r.GantrySignalSite is not { } upper || stream.IsReady(upper)))
            .GroupBy(r => (r.Signal, r.SignalSite!.Value.Snapped(new Vector3(1, .5f, 1))))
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
        var signal = new Node3D();
        var heading = new Vector3(0, Mathf.Atan2(-direction.X, -direction.Z), 0);
        var casing = new StandardMaterial3D { AlbedoColor = new Color("#25292b"), Roughness = .82f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        var postPaint = new StandardMaterial3D { AlbedoColor = new Color("#707776"), Roughness = .78f };
        var pole = new Node3D { Position = road.SignalSite!.Value, Rotation = heading };
        signal.AddChild(pole);
        pole.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = .054f, BottomRadius = .068f, Height = 3.3f, RadialSegments = 8 },
            Position = Vector3.Up * 1.65f, MaterialOverride = postPaint
        });
        var colors = new[] { new Color("#ff3428"), new Color("#ffb32b"), new Color("#48df68") };
        var lamps = colors.Select(color => new StandardMaterial3D { AlbedoColor = color.Darkened(.78f), Roughness = .48f,
            Emission = color, EmissionEnergyMultiplier = 1.3f }).ToArray();
        var lens = new CylinderMesh { TopRadius = .10f, BottomRadius = .10f, Height = .022f, RadialSegments = 18 };
        signalVisor ??= CreateSignalVisor();
        AddHead(pole, Vector3.Up * 3.45f);
        if (road.GantrySignalSite is { } upper)
        {
            var gantry = new Node3D { Position = upper, Rotation = heading };
            AddHead(gantry, Vector3.Zero);
            signal.AddChild(gantry);
        }
        AddChild(signal);
        return new SignalPost(signal, lamps);

        void AddHead(Node3D mount, Vector3 center)
        {
            mount.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(.35f, .93f, .19f) },
                Position = center + Vector3.Back * .02f, MaterialOverride = casing
            });
            for (int i = 0; i < lamps.Length; i++)
            {
                var lensPosition = center + new Vector3(0, .28f - i * .28f, .121f);
                mount.AddChild(new MeshInstance3D
                {
                    Mesh = lens, RotationDegrees = Vector3.Right * 90, Position = lensPosition, MaterialOverride = lamps[i]
                });
                mount.AddChild(new MeshInstance3D { Mesh = signalVisor, Position = lensPosition, MaterialOverride = casing });
            }
        }
    }

    private static ArrayMesh CreateSignalVisor()
    {
        var mesh = new MeshTriangles();
        const int subdivisions = 14;
        for (var i = 0; i < subdivisions; i++)
        {
            var a = Rim(i);
            var b = Rim(i + 1);
            mesh.Quad(a, b, Tip(b), Tip(a));
        }
        return StreamScene.UploadSurface(mesh.Finish());

        static Vector3 Rim(int i)
        {
            var angle = Mathf.Lerp(-.24f, Mathf.Pi + .24f, i / (float)subdivisions);
            return new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0) * .119f;
        }
        static Vector3 Tip(Vector3 point)
        {
            var reach = Mathf.Lerp(.08f, .27f, Mathf.Clamp(point.Y / .119f, 0, 1));
            return point + new Vector3(0, -reach * .065f, reach);
        }
    }

    private void ApplyQuality()
    {
        Sun.ShadowEnabled = quality < 2;
        GetViewport().Msaa3D = quality == 0 ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
        var cameraFar = quality == 3 ? 850 : quality == 2 ? 1200 : 1700;
        View.GetNode<Camera3D>("Chase").Far = cameraFar;
        horizonLayer?.SetViewRange(cameraFar);
        stream?.SetMaterialQuality(quality);
        stream?.SetWaterQuality(quality);
        if (quality >= 2) reflections?.Reset();
    }

    private void AdjustWeather()
    {
        var conditions = CityWeather.At(seconds, hour, weather);
        car!.Wetness = conditions.Wetness;
        car.RainIntensity = conditions.Rain;
        weatherLine.Text = conditions.Caption;
        var showcase = wetSunset?.Strength(car.Position) ?? 0;
        var wetness = Mathf.Lerp(conditions.Wetness, 1, showcase);
        stream?.SetRoadWetness(wetness, conditions.Rain);
        car.SetHeadlight(conditions.Daylight < .52f || road?.Tunnel == true, quality < 2);
        AdjustCityLight(conditions, showcase, wetness);
        weatherEffects?.SetRain(conditions.Rain, quality, View.GetNode<Camera3D>("Chase"), stream);
    }

    private void AdjustCityLight(CityWeather conditions, float showcase, float wetness)
    {
        var localWater = quality == 0 && stream?.HasNearbyWater(car!.Position) == true;
        var useReflections = visualDisplay && forwardPlus && quality < 2 && (wetness > .07f || localWater);
        if (Sky.SsrEnabled != useReflections) Sky.SsrEnabled = useReflections;
        var location = city!.Center;
        var visualHour = Mathf.Lerp(conditions.Hour, StreetDaylight.WetSunsetHour, showcase);
        var direction = StreetDaylight.SunDirection(location.Lat, location.Lon, visualHour);
        targetSkySun = direction;
        if (visibleSkySun == Vector3.Zero) visibleSkySun = direction;
        var clouds = StreetDaylight.CloudCover(conditions.Clouds) * (1 - showcase);
        var daylight = Mathf.SmoothStep(-.105f, .18f, direction.Y);
        var directLight = Mathf.SmoothStep(0, .26f, direction.Y);
        var twilight = (1 - Mathf.SmoothStep(.06f, .28f, direction.Y)) * daylight;
        var clearPhoto = StreetDaylight.ClearPhotoWeight(direction.Y, showcase, clearPanoramaAvailable);
        var photoLight = clearPhoto * (1 - clouds);

        Sun.Basis = Basis.LookingAt(-direction, Vector3.Up);
        Sun.LightEnergy = 1.24f * directLight * Mathf.Lerp(1, .14f, clouds) * Mathf.Lerp(1, .89f, photoLight);
        Sun.LightColor = new Color("#fff1da").Lerp(new Color("#ffb982"), twilight * (1 - clouds))
            .Lerp(new Color("#e5e9f2"), clouds).Lerp(new Color("#fff5e8"), photoLight);
        Sun.LightAngularDistance = .52f * photoLight;
        Sky.AmbientLightSource = Godot.Environment.AmbientSource.Bg;
        Sky.AmbientLightColor = new Color("#a8b7c8").Lerp(new Color("#d0d5da"), photoLight);
        Sky.AmbientLightEnergy = Mathf.Lerp(Mathf.Lerp(.09f, .72f, daylight), .86f, photoLight);
        Sky.AmbientLightSkyContribution = Mathf.Lerp(Mathf.Lerp(.62f, .87f, clouds), .87f, photoLight);
        var horizon = new Color("#343d56").Lerp(new Color("#bed0e1").Lerp(new Color("#aaaeb4"), clouds), daylight)
            .Lerp(new Color("#ddac91"), twilight * (1 - clouds) * .42f).Lerp(new Color("#b7c5cf"), photoLight);
        Sky.FogLightColor = horizon;
        var weatherFog = Mathf.Lerp(.00055f + conditions.Rain * .0031f, .00072f, showcase);
        Sky.FogDensity = Mathf.Lerp(weatherFog, horizonLayer == null ? .00043f : .00022f, photoLight);
        Sky.FogSkyAffect = Mathf.Lerp(.52f, .06f, photoLight);
        Sky.AdjustmentEnabled = true;
        Sky.AdjustmentContrast = Mathf.Lerp(1, 1.055f, clouds);
        Sky.AdjustmentSaturation = Mathf.Lerp(1, .97f, clouds);
        horizonLayer?.ApplyWeather(conditions, horizon, daylight, quality, mobile: !forwardPlus);
        PalaceSite.Light(Sun, Sky, stream?.PalaceLook?.Influence(car!.Position) ?? 0, daylight, clouds, twilight, quality);
        stream?.SetWaterLight(horizon, .08f + .72f * daylight);
        if (streetSky == null || seconds >= lastSkyUpdate && seconds - lastSkyUpdate < .32f) return;
        lastSkyUpdate = seconds;
        streetSky.SetShaderParameter("sun_direction", direction);
        streetSky.SetShaderParameter("daylight", daylight);
        streetSky.SetShaderParameter("twilight", twilight);
        streetSky.SetShaderParameter("cloud_cover", clouds);
        streetSky.SetShaderParameter("clear_photo_weight", clearPhoto);
        reflectionLight = (direction, clouds, wetness);
        lastSkyRenderFrame = Engine.GetFramesDrawn();
    }

    private void TickReflections()
    {
        if (reflections == null || quality >= 2 || car == null || stream == null) return;
        var frame = Engine.GetFramesDrawn();
        var (sun, clouds, wetness) = reflectionLight;
        reflections.Update(car.GlobalPosition, car.LinearVelocity, sun, clouds, wetness, frame,
            frame != lastSkyRenderFrame && frame != stream.LastInstallRenderFrame);
        if (measureSeparated && reflections.LastCaptureFrame == frame)
            stream.DeferLargeUploadThrough = frame + 2;
    }

    private void MuteAudio(bool mute) => driveAudio?.Pause(mute);

    private void UpdateDrivingAudio(float dt, bool held)
    {
        if (car == null || city == null) return;
        var velocity = held ? Vector3.Zero : car.LinearVelocity with { Y = 0 };
        var speed = velocity.Length() * (velocity.Dot(-car.GlobalBasis.Z) >= 0 ? 1 : -1);
        var input = new DriveAudioInput(speed, held ? 0 : car.AudioThrottle, held || car.Grounded, held ? 0 : car.Slip,
            car.Wetness, car.OffRoad, !held && car.Boosting, held ? 0 : car.Impact, held ? 0 : car.RearBrakeForce);
        cityEngine.Step(input, dt);
        if (driveAudio == null) return;
        driveAudio.BeginFrame(car, held);
        if (!held)
        {
            var observer = car.Position;
            foreach (var driver in traffic)
                if (driver.Vehicle is { } vehicle && driver.Observed.Point.DistanceSquaredTo(observer) < 70 * 70)
                    driveAudio.AddVehicle(vehicle, driver.Speed, rival: false, identity: -driver.Id);
            foreach (var racer in racers) driveAudio.AddRival(racer.Vehicle);
            if (trains?.AudibleTrain is { } train) driveAudio.AddTrain(train);
        }
        driveAudio.Step(car, city, road, CityWeather.At(seconds, hour, weather), input with { Powertrain = cityEngine.Frame }, audioMix, dt);
    }

}
