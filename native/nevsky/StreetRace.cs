using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class StreetGame
{
    private const float GateBarThickness = .24f;
    private const float GateBeaconHeight = 3.25f;
    private sealed class Racer
    {
        internal required PlayerCar Vehicle;
        internal required RivalDriver Driver;
        internal int Number;
        internal float Distance => Driver.Distance;
        internal float Speed => Driver.Speed;
        internal RacerTraits Traits => Driver.Traits;
        internal Color Color;
        internal float Lane;
        internal float SurfaceAt;
        internal bool Physical;
        internal (Vector3 Linear, Vector3 Angular)? HeldMotion;
    }

    private RaceRun? race;
    public int VerificationGate() => TestRun ? race?.Next ?? 0 : 0;
    public string VerificationRoute() => TestRun ? race?.Route.Id ?? "" : "";
    public string VerificationRaceState() => TestRun ? $"{stage}, отсчёт {race?.Countdown:F2}, ожидание дороги {streamHolding}" : "";
    private RaceInfo? nearby;
    private TravelPath? racePath;
    private RaceTurn[] raceTurns = [];
    private Node3D? raceMarkers;
    private Node3D? raceGate;
    private MeshInstance3D gateBar = null!, gateLeft = null!, gateRight = null!;
    private RaceCheckpoint? checkpoint;
    private int checkpointIndex, checkpointVersion;
    private readonly List<Racer> racers = [];
    private Vector3 racePrevious;
    private int racePosition;
    private float raceTravel;
    private double checkpointAt = double.NegativeInfinity;
    private int passedCheckpoint;
    private float rosterAt;
    private bool RaceHoldsCar => race is { Countdown: > 0 } || stage == Stage.Result;

    private static Node3D Marker(Color color)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = color, EmissionEnabled = true, Emission = color * .8f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        var marker = new Node3D();
        marker.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = .86f, OuterRadius = 1.32f },
            Position = new Vector3(0, 1.8f, 0), RotationDegrees = new Vector3(90, 0, 0), MaterialOverride = mat
        });
        return marker;
    }

    private void AddRaceMarkers()
    {
        raceMarkers = new Node3D { Name = "RaceMarkers" };
        AddChild(raceMarkers);
        foreach (var route in city!.CoveredRoutes)
        {
            var n = Marker(new Color(.34f, .92f, .60f));
            raceMarkers.AddChild(n);
            n.Position = city.RaceMarker(route);
        }
        raceGate = new Node3D { Name = "RaceCheckpoint" };
        var material = new StandardMaterial3D
        {
            AlbedoColor = new Color("#53f5ae"),
            EmissionEnabled = true, Emission = new Color("#5af9ae"), EmissionEnergyMultiplier = 1.35f,
            DisableFog = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        gateBar = Part(new Vector3(1, GateBarThickness, 1.45f));
        gateLeft = Part(new Vector3(.42f, GateBeaconHeight, .55f));
        gateRight = Part(new Vector3(.42f, GateBeaconHeight, .55f));
        raceMarkers.AddChild(raceGate);
        raceGate.Hide();

        MeshInstance3D Part(Vector3 size)
        {
            var part = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            raceGate.AddChild(part);
            return part;
        }
    }

    private void RefreshCheckpoint()
    {
        if (race == null || race.Finished || city == null) return;
        if (checkpointIndex != race.Next || checkpointVersion != city.NetworkVersion)
        {
            checkpointIndex = race.Next;
            checkpointVersion = city.NetworkVersion;
            var previous = CityData.Point(race.Route.Points[race.Next - 1]);
            var point = RaceCheckpoint.ApproachPoint(race.Route, race.Next);
            checkpoint = RaceCheckpoint.At(previous, point, city.Near(point, 1)) ?? RaceCheckpoint.Unmapped(previous, point);
            if (checkpoint is { } span)
            {
                raceGate!.Position = span.Center + Vector3.Up * (GateBarThickness * .5f + .025f);
                raceGate.Rotation = new Vector3(0, Mathf.Atan2(-span.Forward.X, -span.Forward.Z), 0);
                gateBar.Scale = new Vector3(span.Width, 1, 1);
                gateLeft.Position = new Vector3(-span.Width / 2, GateBeaconHeight / 2, 0);
                gateRight.Position = new Vector3(span.Width / 2, GateBeaconHeight / 2, 0);
            }
        }
        raceGate!.Visible = checkpoint.HasValue && race.Countdown <= 0;
    }

    private void BeginNearbyRace()
    {
        if (car == null || stream == null || nearby == null || race != null) return;
        var route = nearby;
        var start = CityData.Point(route.Points[0]);
        if (!stream.IsReady(start)) return;
        var tangent = (CityData.Point(route.Points[1]) - start).Normalized();
        var yaw = Mathf.Atan2(-tangent.X, -tangent.Z);
        var pose = start + Vector3.Up * .88f;
        ResetCar([pose.X, pose.Y, pose.Z, yaw]);
        ReleaseDrivingInput();
        race = new RaceRun(route);
        racePath = new TravelPath(route.Points);
        raceTurns = RaceTurn.Along(racePath, route);
        raceTravel = 0;
        checkpointAt = double.NegativeInfinity;
        var line = new StationPath(route.Points.Select(CityData.Point), 7f);
        racePrevious = pose;
        racePosition = 4;
        rosterAt = 0;
        car.Freeze = true;
        var colors = new[] { Colors.OrangeRed, Colors.Goldenrod, Colors.Violet };
        for (int i = 0; i < 3; i++)
        {
            var vehicle = NativeFleet.Instance.Racer(colors[i], stream.WaterLevel);
            AddChild(vehicle);
            var racer = new Racer
            {
                Vehicle = vehicle, Number = i + 1, Color = colors[i],
                Driver = new RivalDriver(line, route.Laps, RacerTraits.Create(random), 18 + i * 13),
            };
            racers.Add(racer);
            racer.Driver.Place(vehicle, racer.Lane);
            vehicle.Freeze = true;
            vehicle.Visible = stream.IsReady(vehicle.Position);
            vehicle.CollisionLayer = vehicle.Visible ? 4u : 0u;
        }
        mini.Route = route;
        if (raceMarkers != null)
            foreach (var marker in raceMarkers.GetChildren().OfType<Node3D>())
                if (marker != raceGate) marker.Hide();
        checkpointIndex = 0;
        RefreshCheckpoint();
    }

    private void DiscontinueRacePosition()
    {
        if (car != null) racePrevious = car.Position;
    }

    private void TickRace(float dt)
    {
        if (race == null)
        {
            UpdateStreamedRaceStarts();
            nearby = city!.AvailableRaces.Where(r => city.RaceMarker(r).DistanceTo(car!.Position) < 32)
                .OrderBy(r => city.RaceMarker(r).DistanceSquaredTo(car!.Position)).FirstOrDefault();
            return;
        }
        var waiting = race.Countdown > 0;
        var oldCheckpoint = race.Next;
        RefreshCheckpoint();
        race.Step(racePrevious, car!.Position, dt, checkpoint);
        racePrevious = car.Position;
        if (race.Next != oldCheckpoint)
        {
            passedCheckpoint = oldCheckpoint;
            checkpointAt = race.Seconds;
        }
        if (waiting)
        {
            if (race.Countdown <= 0) { ReleaseDrivingInput(); car.Freeze = false; }
            return;
        }
        var path = racePath!;
        for (int i = 0; i < racers.Count; i++)
        {
            var racer = racers[i];
            if (racer.Driver.Finished) continue;
            var at = racer.Distance;
            var traits = racer.Traits;
            var look = 14 + traits.Reaction * 18;
            var current = racer.Driver.Sample(at);
            var before = racer.Driver.Sample(at - look).Forward;
            var after = racer.Driver.Sample(at + look).Forward;
            var pastTurn = before.SignedAngleTo(current.Forward, Vector3.Up);
            var nextTurn = current.Forward.SignedAngleTo(after, Vector3.Up);
            var threshold = .035f + (1 - traits.Reaction) * .035f;
            var side = Mathf.Abs(nextTurn) > threshold ? Math.Sign(nextTurn) : -Math.Sign(pastTurn);
            if (Mathf.Abs(pastTurn) > threshold && Mathf.Abs(nextTurn) > threshold &&
                Math.Sign(pastTurn) == Math.Sign(nextTurn)) side = -Math.Sign(nextTurn);
            var lane = side * (1.4f + .8f * traits.Accuracy) +
                Mathf.Sin(at * .035f + i * 2.17f) * (1 - traits.Accuracy) * .8f;
            racer.Lane = Mathf.MoveToward(racer.Lane, lane, dt * 1.5f);
            var position = racer.Driver.PositionForGap(racer.Vehicle, racer.Physical, racer.Lane);
            var lead = traffic.Select(t => t.Vehicle is { Visible: true, VisualOnly: false } body ? body.Position : t.Point)
                .Concat(racers.Where(r => r != racer && r.Vehicle.Visible).Select(r => r.Vehicle.Position))
                .Select(point => point - position)
                .Where(rel => Mathf.Abs(rel.Y) < 2 && rel.Dot(current.Forward) > 0 &&
                    Mathf.Abs(rel.Dot(current.Forward.Cross(Vector3.Up))) < 2.1f)
                .Select(rel => rel.Dot(current.Forward)).DefaultIfEmpty(100).Min();
            DriveRival(racer, lead, dt);
        }
        raceTravel = race.Finished ? RaceCheckpoint.FinishStation(race.Route, path.Length) :
            path.ProgressNear(car.Position, race.Next, race.Lap > 1 && race.Next == 1);
        var progress = (race.Lap - 1) * path.Length + raceTravel;
        racePosition = 1 + racers.Count(r => race.Finished ? r.Distance >= progress : r.Distance > progress);
        if (race.Finished)
        {
            raceGate!.Hide();
            ShowResult();
        }
        else RefreshCheckpoint();
    }

    private static void HoldRival(Racer racer)
    {
        if (racer.Physical && !racer.Vehicle.Freeze)
            racer.HeldMotion = (racer.Vehicle.LinearVelocity, racer.Vehicle.AngularVelocity);
        racer.Vehicle.Freeze = true;
    }

    private void DriveRival(Racer racer, float lead, float dt)
    {
        var vehicle = racer.Vehicle;
        var driver = racer.Driver;
        var position = driver.Sample(racer.Distance).Point;
        vehicle.Visible = stream!.IsReady(position);
        var look = driver.Sample(racer.Distance + Mathf.Max(8, racer.Speed * .65f)).Point;
        var physical = vehicle.Visible && position.DistanceSquaredTo(car!.Position) < 140 * 140 &&
            stream.IsReady(look) && (!racer.Physical || stream.IsReady(vehicle.Position));
        vehicle.CollisionLayer = physical ? 4u : 0u;
        vehicle.Freeze = !physical;
        vehicle.Wetness = car!.Wetness;
        vehicle.RainIntensity = car.RainIntensity;
        if (physical)
        {
            if (!racer.Physical) driver.Place(vehicle, racer.Lane);
            else if (racer.HeldMotion is { } motion)
            {
                vehicle.LinearVelocity = motion.Linear;
                vehicle.AngularVelocity = motion.Angular;
            }
            if (seconds >= racer.SurfaceAt)
            {
                racer.SurfaceAt = seconds + .2f;
                vehicle.InTunnel = city!.TryRoadPose(vehicle.Position, vehicle.Rotation.Y, out var pose, out var road) &&
                    road!.Tunnel && Mathf.Abs(vehicle.Position.Y - pose[1]) < 1.6f;
            }
            driver.Step(vehicle, racer.Lane, lead, dt);
        }
        else
        {
            driver.StepVirtual(lead, vehicle.Wetness, dt);
            if (vehicle.Visible) driver.Place(vehicle, racer.Lane, dt);
        }
        racer.Physical = physical;
        racer.HeldMotion = null;
        if (driver.Finished)
        {
            vehicle.Freeze = true;
            vehicle.Hide();
            vehicle.CollisionLayer = 0;
        }
    }

    private void UpdateRaceHud()
    {
        raceCountdown.Hide();
        maneuver.Hide();
        checkpointNotice.Hide();
        if (stage != Stage.Driving) return;
        if (race == null)
        {
            roster.Hide();
            timing.Hide();
            invitation.Visible = nearby != null;
            if (nearby != null)
            {
                var type = nearby.Kind == "sprint" ? "Спринт · 3 соперника" : "Кольцевой заезд · 3 круга";
                var record = Best(nearby.Id);
                invitation.Text = $"{type} · {nearby.Length / 1000:F2} км\nE · Начать заезд" +
                    (record > 0 ? $" · Рекорд {FormatTime(record)}" : "");
            }
            return;
        }
        invitation.Hide();
        var starting = race.Countdown > 0 || race.Seconds < .80;
        timing.Visible = !starting;
        if (starting)
        {
            raceCountdown.Text = race.Countdown > 0 ? Mathf.CeilToInt(race.Countdown).ToString() : "Гони!";
            raceCountdown.Show();
        }
        var rosterHeading = race.Countdown > 0 ? "Соперники" : "Позиции";
        if (!roster.Visible || seconds >= rosterAt || rosterTitle.Text != rosterHeading)
        {
            ShowRaceRoster(rosterHeading);
            rosterAt = seconds + .15f;
        }
        timing.Text = $"{racePosition} / 4 · {FormatTime(race.Seconds)}\n" +
            (race.Route.Laps > 1 ? $"Круг {race.Lap} / {race.Route.Laps} · " : "") +
            $"Точка {race.Next} / {race.Route.Points.Length - 1}";
        mini.NextGate = race.Next;
        mini.Opponents = racers.Where(r => r.Vehicle.Visible).Select(r => (r.Vehicle.Position, r.Color)).ToArray();
        if (navigator && !starting && !race.Finished)
        {
            var (arrow, meters) = RaceTurn.Ahead(raceTurns, raceTravel, racePath!.Length, race.Lap < race.Route.Laps);
            if (race.Seconds - checkpointAt < .95 && (arrow == "↑" || meters > 60))
            {
                checkpointNotice.Text = $"Точка {passedCheckpoint} из {race.Route.Points.Length - 1} пройдена";
                checkpointNotice.Show();
            }
            else if (meters >= 1)
            {
                maneuver.Text = $"{arrow}  {meters:0} м";
                maneuver.Show();
            }
        }
    }

    private void ShowResult()
    {
        var elapsed = race!.Seconds;
        var old = Best(race.Route.Id);
        var improved = old <= 0 || elapsed < old;
        if (improved) profile.SetValue("records", race.Route.Id, elapsed);
        profile.SetValue("ride", "last_record", race.Route.Id);
        SaveProfile();
        HoldPlayerForMenu();
        stage = Stage.Result;
        ReleaseDrivingInput();
        SetTouchVisible(false);
        MuteAudio(true);
        Menu(racePosition == 1 ? "Первое место" : $"{racePosition}-е место");
        menu.AddChild(LabelFor($"{race.Route.Title} · {FormatTime(elapsed)}", 22));
        menu.AddChild(LabelFor(improved ? "Новый личный рекорд" : $"Лучшее время: {FormatTime(old)}"));
        MenuButton(AndroidMenu ? "Вернуться на улицы" : "Вернуться на улицы (E)", CloseResult, true);
        MenuButton("К карте", ReturnToDistricts);
    }

    private void CloseResult()
    {
        EndRace();
        Resume();
    }

    private void EndRace()
    {
        foreach (var racer in racers) racer.Vehicle.QueueFree();
        racers.Clear();
        roster.Hide();
        raceGate?.Hide();
        if (raceMarkers != null)
            foreach (var marker in raceMarkers.GetChildren().OfType<Node3D>())
                if (marker != raceGate) marker.Show();
        mini.Route = null;
        mini.Opponents = [];
        raceCountdown.Hide();
        maneuver.Hide();
        checkpointNotice.Hide();
        raceTurns = [];
        race = null;
        nearby = null;
        racePath = null;
    }
}
