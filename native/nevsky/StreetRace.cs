using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class StreetGame
{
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
    private Node3D? raceMarkers;
    private Node3D? raceGate;
    private readonly List<Racer> racers = [];
    private Vector3 racePrevious;
    private int racePosition;
    private float rosterAt;
    private bool RaceHoldsCar => race is { Countdown: > 0 } || stage == Stage.Result;

    private static Node3D Marker(Color color, bool gate = false)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = color, EmissionEnabled = true, Emission = color * .8f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        var marker = new Node3D();
        if (gate)
        {
            foreach (var x in new[] { -3.5f, 3.5f })
                marker.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(.26f, 3.7f, .26f) },
                    Position = new Vector3(x, 1.85f, 0), MaterialOverride = mat });
            marker.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(7.25f, .26f, .28f) },
                Position = new Vector3(0, 3.7f, 0), MaterialOverride = mat });
        }
        else marker.AddChild(new MeshInstance3D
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
        raceGate = Marker(new Color(1, .77f, .28f), true);
        raceMarkers.AddChild(raceGate);
        raceGate.Hide();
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
        raceGate!.Show();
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
        race.Step(racePrevious, car!.Position, dt);
        racePrevious = car.Position;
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
        var from = CityData.Point(race.Route.Points[Mathf.Max(0, race.Next - 1)]);
        var gate = CityData.Point(race.Route.Points[Mathf.Min(race.Next, race.Route.Points.Length - 1)]);
        var course = gate - from;
        var progress = (race.Lap - 1) * path.Length + path.DistanceAt(race.Next - 1) +
            Mathf.Clamp((car.Position - from).Dot(course) / Mathf.Max(.001f, course.LengthSquared()), 0, 1) * course.Length();
        racePosition = 1 + racers.Count(r => r.Distance > progress || race.Finished && r.Driver.Finished);
        raceGate!.Position = gate;
        raceGate.Rotation = new Vector3(0, Mathf.Atan2(-course.X, -course.Z), 0);
        if (race.Finished) ShowResult();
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
        timing.Show();
        var rosterHeading = race.Countdown > 0 ? "Соперники" : "Позиции";
        if (!roster.Visible || seconds >= rosterAt || rosterTitle.Text != rosterHeading)
        {
            ShowRaceRoster(rosterHeading);
            rosterAt = seconds + .15f;
        }
        var remaining = CityData.Point(race.Route.Points[Mathf.Min(race.Next, race.Route.Points.Length - 1)]).DistanceTo(car!.Position);
        timing.Text = race.Countdown > 0 ? $"Приготовься · {Mathf.CeilToInt(race.Countdown)}\n3 соперника" :
            $"{racePosition} / 4    {FormatTime(race.Seconds)}\n" +
            (race.Route.Laps > 1 ? $"Круг {race.Lap} / {race.Route.Laps} · " : "") +
            $"Точка {race.Next} / {race.Route.Points.Length - 1}" + (navigator ? $" · {remaining:0} м" : "");
        mini.NextGate = race.Next;
        mini.Opponents = racers.Where(r => r.Vehicle.Visible).Select(r => (r.Vehicle.Position, r.Color)).ToArray();
        if (navigator && race.Countdown <= 0 && race.Next > 0 && race.Next < race.Route.Points.Length - 1)
        {
            var a = CityData.Point(race.Route.Points[race.Next - 1]);
            var b = CityData.Point(race.Route.Points[race.Next]);
            var c = CityData.Point(race.Route.Points[race.Next + 1]);
            var angle = new Vector2(b.X - a.X, b.Z - a.Z).AngleTo(new Vector2(c.X - b.X, c.Z - b.Z));
            if (Mathf.Abs(angle) > .48f && remaining < 120)
                timing.Text += angle > 0 ? " · Направо" : " · Налево";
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
        mini.Route = null;
        mini.Opponents = [];
        race = null;
        nearby = null;
        racePath = null;
    }
}
