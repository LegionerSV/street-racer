using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class StreetGame : Node3D
{
    private enum Stage { Select, Loading, Driving, Pause, RegionMap, Failed, Result }
    private static readonly string[] drivingActions = ["accelerate", "brake", "left", "right", "handbrake", "boost", "touch_boost"];
    private Stage stage;
    private CityData? city;
    private CityStream? stream;
    private PlayerCar? car;
    private int selected;
    private float[]? districtStart;
    private float[]? lastPose;
    private RoadInfo? road;
    private Vector3 lastPosition;
    private Vector3 heldVelocity;
    private Vector3 heldAngular;
    private bool streamHolding;
    private (Vector3 Linear, Vector3 Angular)? pauseMotion;
    private float hudUpdate;
    private float odometer;
    private float seconds;
    private float cloudPhase;
    private Vector3 visibleSkySun, targetSkySun;
    private bool focus = true;
    private readonly HashSet<Key> freshKeys = new();
    private bool sawPartial;
    private float belowSurfaceFor;
    private float deepWaterFor;
    private float upsideDownFor;
    private bool roadStartPending;
    private bool alignRoadStart;
    private bool quitting;
    private readonly bool wetSunsetRequested = OS.GetCmdlineUserArgs().Contains(WetSunset.Argument);
    private WetSunset? wetSunset;
    internal Drive View { get; set; } = null!;
    internal static readonly CarHandling PlayerHandling = CarHandling.Parabola;
    internal Rx7Differential PlayerDifferential { get; init; } = Rx7Differential.Torsen;

    public override void _Ready()
    {
        BuildInterface();
        ReadCity();
        GetTree().AutoAcceptQuit = false;
        GetWindow().FocusExited += LostFocus;
        GetWindow().FocusEntered += GainedFocus;
        GetWindow().CloseRequested += CloseWindow;
    }

    public override void _ExitTree()
    {
        GetWindow().FocusExited -= LostFocus;
        GetWindow().FocusEntered -= GainedFocus;
        GetWindow().CloseRequested -= CloseWindow;
        city?.TileCache?.Dispose();
    }

    private void ReadCity()
    {
        try
        {
            city = CityData.Read();
            city.TileCache = MapTileCache.OpenForGame(city.Center);
            map.City = city;
            selectedPoint = null;
            LoadProfile();
            if (BeginTrafficDriveCheck()) return;
            if (OS.GetCmdlineUserArgs().Contains("--sound-drive"))
            {
                var start = city.ToLocal(59.93898065, 30.311587);
                if (TestRun) weather = OS.GetCmdlineUserArgs().Contains("--sound-rain") ? 3 : 1;
                BeginAt([start.X, start.Y, start.Z, .63f], findRoad: true, alignSpawn: true);
                return;
            }
            if (wetSunsetRequested)
            {
                var start = city.ToLocal(WetSunset.Latitude, WetSunset.Longitude);
                wetSunset = new WetSunset(start);
                if (!TestRun)
                {
                    BeginAt([start.X, start.Y, start.Z, 0], findRoad: true);
                    return;
                }
            }
            ShowDistricts();
        }
        catch (Exception ex)
        {
            if (OS.GetCmdlineUserArgs().Contains("--port-check=traffic-drive"))
            {
                GD.PushError(ex.Message);
                GetTree().Quit(1);
            }
            city?.TileCache?.Dispose();
            city = null;
            ShowError(ex.Message);
        }
    }

    private void LostFocus()
    {
        if (TestRun && !OS.GetCmdlineUserArgs().Contains("--port-check=focus")) return;
        focus = false;
        ReleaseDrivingInput();
        if (stage == Stage.Driving) OpenPause();
    }

    private void GainedFocus()
    {
        focus = true;
        ReleaseDrivingInput();
    }

    private void ReleaseDrivingInput()
    {
        freshKeys.Clear();
        foreach (var action in drivingActions) Input.ActionRelease(action);
    }

    private void CloseWindow() => RequestQuit();

    public async void RequestQuit(int exitCode = 0)
    {
        if (quitting) return;
        quitting = true;
        var tree = GetTree();
        if (car != null) SaveProfile();
        stage = Stage.Select;
        SetPhysicsProcess(false);
        SetProcess(false);
        ClearDistrict();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        tree.Quit(exitCode);
    }

    public void BeginDistrict(int index)
    {
        if (city == null || index < 0 || index >= city.Districts.Length) return;
        selected = index;
        BeginAt(city.Districts[index].Start, findRoad: true, alignSpawn: true);
    }

    private void BeginAt(float[] start, bool findRoad = false, bool alignSpawn = false)
    {
        ClearDistrict();
        districtStart = start;
        roadStartPending = findRoad;
        alignRoadStart = alignSpawn;
        if (!city!.HasCoverage(CityData.Point(start)))
        {
            ShowError("Эта точка вне сохранённого района Петербурга.");
            return;
        }
        stage = Stage.Loading;
        ShowLoading();
        stream = new CityStream(city!) { Name = "City", Radius = QualityRadius, SplitFacadeUploads = measureSplit };
        if (TestRun && OS.GetCmdlineUserArgs().Contains("--delay-collisions")) stream.PhysicsDelay = 35;
        AddChild(stream);
        lastPose = start;
    }

    private void StartDriving()
    {
        try { _ = NativeFleet.Instance; }
        catch (Exception error) { ShowError(error.Message); return; }
        var model = GD.Load<PackedScene>("res://assets/traffic/player.glb");
        if (model == null) { ShowError("Модель машины отсутствует."); return; }
        car = CreatePlayerCar(stream!.WaterLevel);
        var body = model.Instantiate<Node3D>();
        VehicleMaterials.Apply(body);
        car.AddChild(body);
        AddChild(car);
        ResetCar(lastPose!);
        city!.TryRoadPose(car.Position, car.Rotation.Y, out _, out road);
        stage = Stage.Driving;
        SaveProfile();
        StartCitySystems();
        SpawnTraffic(car.Position, TrafficFlow.Budget(1000000, density, quality == 3), initial: true);
        nextSpawn = .45f;
        ShowDriving();
    }

    internal PlayerCar CreatePlayerCar(Func<Vector3, float?>? waterLevel) => new()
    {
        Name = "Car", StreetMode = true, Handling = PlayerHandling, Rx7CombinedTyres = true, RearDifferential = PlayerDifferential,
        Rx7Abs = absEnabled, Rx7Esp = espEnabled ? Rx7EspMode.Auto : Rx7EspMode.Off, WaterLevel = waterLevel
    };

    private void ClearDistrict()
    {
        ReleaseDrivingInput();
        EndCitySystems();
        if (car != null) { RemoveChild(car); car.QueueFree(); }
        if (stream != null) { RemoveChild(stream); stream.QueueFree(); }
        car = null;
        stream = null;
        road = null;
        streamHolding = false;
        pauseMotion = null;
        sawPartial = false;
        odometer = 0;
        seconds = 0;
        hudUpdate = 0;
    }

    private void ResetCar(float[] pose, bool raceStart = false)
    {
        var point = CityData.Point(pose);
        if (raceStart)
        {
            car!.Freeze = true;
            car.StartExercise(point, pose[3], 0);
        }
        else car!.ResetPose(point, pose[3]);
        cityEngine.Reset();
        driveAudio?.ResetDrive();
        instruments.Reset();
        lastPose = pose;
        lastPosition = point;
        streamHolding = false;
        pauseMotion = null;
        belowSurfaceFor = upsideDownFor = deepWaterFor = 0;
        if (!raceStart) car.Freeze = false;
        View.FollowPlayer(car, 1, true);
    }

    public override void _Process(double delta)
    {
        trafficDriveCheck?.Frame(this);
        stream?.Frame(stage == Stage.Driving);
        if (stage == Stage.Driving)
        {
            if (visualDisplay)
            {
                cloudPhase = Mathf.PosMod(cloudPhase + (float)delta * .0012f, 1);
                RenderingServer.GlobalShaderParameterSet("street_cloud_phase", cloudPhase);
                visibleSkySun = visibleSkySun.Lerp(targetSkySun, 1 - Mathf.Exp(-(float)delta * 12)).Normalized();
                RenderingServer.GlobalShaderParameterSet("street_visible_sun", visibleSkySun);
            }
            foreach (var driver in traffic) driver.Vehicle?.FlushVisuals((float)delta);
            driveAudio?.Pump();
            var camera = View.GetNode<Camera3D>("Chase");
            weatherEffects?.Follow(camera, stream);
            horizonLayer?.Follow(camera);
            TickReflections();
        }
        if (stage != Stage.Loading || stream == null || lastPose == null) return;
        var spawn = CityData.Point(lastPose);
        stream.UpdateAround(spawn, spawn);
        if (stream.ErrorMessage != null) { ShowError(stream.ErrorMessage); return; }
        loadingProgress.Text = $"Геометрия: {stream.VisibleCount} · Коллизии: {stream.SolidCount}";
        if (stream.IsVisibleAt(spawn) && !stream.IsReady(spawn)) sawPartial = true;
        if (!stream.IsReady(spawn) || stream.SolidCount < stream.StartupCount(spawn)) return;
        if (roadStartPending)
        {
            if (!city!.TryRoadPose(spawn, lastPose[3], out var pose, out _, forSpawn: true,
                    alignSpawn: alignRoadStart, eligible: stream.InBounds) ||
                new Vector2(pose[0] - spawn.X, pose[2] - spawn.Z).Length() > 180)
            {
                if (!stream.RoadSearchReady(spawn)) return;
                ShowError("Рядом с этой точкой нет улиц для выезда.");
                return;
            }
            if (!stream.IsReady(CityData.Point(pose))) return;
            lastPose = pose;
            roadStartPending = false;
        }
        StartDriving();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (stage != Stage.Driving || car == null || stream == null) return;
        var dt = (float)delta;
        var p = car.Position;
        belowSurfaceFor = !car.TouchingWater && !car.Grounded && p.Y < (lastPose?[1] ?? 0) - 3 ? belowSurfaceFor + dt : 0;
        if (!car.Freeze) deepWaterFor = StreetWater.DeepFor(deepWaterFor, car.WaterDepth, dt);
        upsideDownFor = car.Basis.Y.Y < .2f && (car.Grounded || car.BodyContact) && car.LinearVelocity.Length() < 5
            ? upsideDownFor + dt : 0;
        if (!p.IsFinite() || !stream.InBounds(p) || belowSurfaceFor >= .15f || upsideDownFor >= 1.49f ||
            deepWaterFor >= StreetWater.RecoveryDelay ||
            !RaceHoldsCar && Input.IsActionJustPressed("recover"))
        {
            Recover();
            DiscontinueRacePosition();
            p = car.Position;
        }
        var velocity = streamHolding ? heldVelocity : car.LinearVelocity;
        var planar = velocity with { Y = 0 };
        var forward = -car.GlobalBasis.Z;
        var heading = planar.LengthSquared() > 1 ? planar.Normalized() : (forward with { Y = 0 }).Normalized();
        var reach = quality == 3 ? Mathf.Clamp(planar.Length() * 11, 340, 650)
            : Mathf.Clamp(660 + planar.Length() * 6, 660, 1050);
        var ahead = p + heading * reach;
        stream.UpdateAround(p, ahead);
        if (stream.ErrorMessage != null) { car.Freeze = true; ShowError(stream.ErrorMessage); return; }

        var next = p + heading * Mathf.Clamp(velocity.Length() * .26f, 3, 25);
        var wait = !stream.IsReady(p) || (stream.InBounds(next) && !stream.IsReady(next)) ||
            race is { Countdown: > 0 } && racers.Any(racer =>
                stream.InBounds(racer.Vehicle.Position) && !stream.IsReady(racer.Vehicle.Position));
        if (wait && !streamHolding)
        {
            heldVelocity = car.LinearVelocity;
            heldAngular = car.AngularVelocity;
            car.Freeze = true;
            HoldTraffic();
            streamHolding = true;
        }
        if (wait && stream.IsVisibleAt(next)) sawPartial = true;
        if (!wait && streamHolding)
        {
            car.Freeze = RaceHoldsCar;
            car.LinearVelocity = heldVelocity;
            car.AngularVelocity = heldAngular;
            streamHolding = false;
        }
        roadWait.Visible = wait;
        if (wait)
        {
            trafficDriveCheck?.Tick(this, dt);
            UpdateDrivingAudio(dt, held: true);
            instruments.Suspend(cityEngine);
            stream.Held();
            return;
        }
        var distance = p.DistanceTo(lastPosition);
        if (distance < 4) odometer += distance;
        lastPosition = car.Position;
        seconds += dt;
        hudUpdate += dt;
        if (hudUpdate > .18f)
        {
            hudUpdate = 0;
            var found = city!.TryRoadPose(car.Position, car.Rotation.Y, out var pose, out road);
            car.InTunnel = found && road!.Tunnel && Mathf.Abs(car.Position.Y - pose[1]) < 1.6f;
            if (found && car.Grounded && !car.TouchingWater && car.Position.DistanceTo(CityData.Point(pose)) < 11)
                lastPose = pose;
        }
        TickCity(dt);
        trafficDriveCheck?.Tick(this, dt);
        if (stage == Stage.Driving)
        {
            UpdateDrivingAudio(dt, car.Freeze);
            instruments.Step(car, cityEngine, dt);
        }
        View.FollowPlayer(car, dt, false);
        UpdateDrivingHud();
    }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey key) return;
        foreach (var action in drivingActions)
        {
            if (!key.IsAction(action)) continue;
            if (!key.Pressed) freshKeys.Remove(key.PhysicalKeycode);
            else if (!key.Echo && focus && stage == Stage.Driving) freshKeys.Add(key.PhysicalKeycode);
            else if (!freshKeys.Contains(key.PhysicalKeycode)) Input.ActionRelease(action);
        }
        if (!focus) return;
        if (MoveMenuFocus(key))
            GetViewport().SetInputAsHandled();
        if (!AndroidMenu && key.Pressed && !key.Echo && key.PhysicalKeycode == Key.M &&
            stage is Stage.Driving or Stage.RegionMap)
        {
            if (stage == Stage.Driving) OpenRegionMap();
            else CloseRegionMap();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input.IsActionPressed("pause", false) && focus)
        {
            if (stage == Stage.Pause)
            {
                if (settingsPage == SettingsPage.Sound) CloseSoundSettings();
                else if (settingsPage == SettingsPage.General) ShowPauseMenu();
                else Resume();
            }
            else if (stage == Stage.RegionMap) CloseRegionMap();
            else if (stage == Stage.Driving) OpenPause();
            else if (stage is Stage.Loading or Stage.Failed) ReturnToDistricts();
            GetViewport().SetInputAsHandled();
        }
        if (input.IsActionPressed("race", false))
        {
            if (stage == Stage.Driving) BeginNearbyRace();
            else if (stage == Stage.Result) CloseResult();
            GetViewport().SetInputAsHandled();
        }
        if (stage == Stage.Pause && settingsPage == SettingsPage.None && input.IsActionPressed("recover", false))
        {
            RecoverFromMenu();
            GetViewport().SetInputAsHandled();
        }
    }

    private void Recover()
    {
        var pose = lastPose ?? districtStart!;
        if (car!.Position.IsFinite() && stream!.InBounds(car.Position) &&
            city!.TryRoadPose(car.Position, car.Rotation.Y, out var nearest, out var nearestRoad))
        {
            var point = CityData.Point(nearest);
            var unsafeWater = car.TouchingWater && nearestRoad?.Tunnel != true && stream.WaterLevel(point) is { } level &&
                level > point.Y - .72f;
            if (!unsafeWater && car.Position.DistanceTo(point) < 45 && stream.IsReady(point))
                pose = nearest;
        }
        ResetCar(pose);
    }

    private void ReturnToDistricts()
    {
        ClearDistrict();
        districtStart = null;
        ShowDistricts();
    }

    public Vector3 GetDriveTarget(Vector3 p, float look) => city!.Drive
        .Where(q => q[0] > p.X + look).Select(CityData.Point).DefaultIfEmpty(CityData.Point(city.Drive[^1])).First();
    public bool SawPartialCollision() => sawPartial;
    public int ReleasedBlocks() => stream?.ReleasedCount ?? 0;
    public int GeneratedBlocks() => stream?.GeneratedCount ?? 0;
    public Vector2 VerificationMapPoint(double lat, double lon) => TestRun && city != null
        ? map.SelectionPoint(city.ToLocal(lat, lon)) : Vector2.Zero;
    public float VerificationSpawnDistance(double lat, double lon)
    {
        if (!TestRun || city == null || car == null) return float.PositiveInfinity;
        var target = city.ToLocal(lat, lon);
        return new Vector2(car.Position.X - target.X, car.Position.Z - target.Z).Length();
    }
    public bool IsGeneratedRoadReady(Vector3 point) => stream?.IsGeneratedAt(point) == true;
    public string VerificationFocus() => TestRun ? $"фокус {focus}, окно {GetWindow().HasFocus()}, этап {stage}, ожидание дороги {streamHolding}" : "";
    public Vector4 VerificationAudio() => TestRun && driveAudio != null ? driveAudio.Measure() : Vector4.Zero;
    public float VerificationRainAudio() => TestRun && driveAudio != null ? driveAudio.Rain : 0;
    public bool VerificationSupraAudio() => TestRun && driveAudio?.UsesRecordedEngine == true;
    private static bool TestRun => OS.GetCmdlineUserArgs().Any(arg => arg.StartsWith("--port-check") ||
        arg == "--delay-collisions");
}
