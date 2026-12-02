using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class StreetGame
{
    private sealed class Racer
    {
        internal required TrafficVehicle Vehicle;
        internal int Number;
        internal float Distance;
        internal float Speed;
        internal RacerTraits Traits;
        internal Color Color;
        internal float Lane;
    }

    private RaceRun? race;
    public int VerificationGate() => TestRun ? race?.Next ?? 0 : 0;
    public string VerificationRoute() => TestRun ? race?.Route.Id ?? "" : "";
    public string VerificationRaceState() => TestRun ? $"{stage}, отсчёт {race?.Countdown:F2}, ожидание дороги {streamHolding}" : "";
    private RaceInfo? nearby;
    private TravelPath? racePath;
    private StationPath? raceLine;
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
        raceLine = new StationPath(route.Points.Select(CityData.Point), 7f);
        racePrevious = pose;
        racePosition = 4;
        rosterAt = 0;
        car.Freeze = true;
        var colors = new[] { Colors.OrangeRed, Colors.Goldenrod, Colors.Violet };
        for (int i = 0; i < 3; i++)
        {
            var vehicle = NativeFleet.Instance.Racer(colors[i]);
            AddChild(vehicle);
            var racer = new Racer
            {
                Vehicle = vehicle, Number = i + 1, Distance = 18 + i * 13,
                Color = colors[i], Traits = RacerTraits.Create(random)
            };
            racers.Add(racer);
            PlaceRacer(racer, 0, true);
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
            if (racer.Distance >= path.Length * race.Route.Laps) continue;
            var at = racer.Distance % path.Length;
            var current = raceLine!.Sample(at);
            var traits = racer.Traits;
            var look = 14 + traits.Reaction * 18;
            var before = raceLine.Sample(at - look).Forward;
            var after = raceLine.Sample(at + look).Forward;
            var pastTurn = before.SignedAngleTo(current.Forward, Vector3.Up);
            var nextTurn = current.Forward.SignedAngleTo(after, Vector3.Up);
            var threshold = .035f + (1 - traits.Reaction) * .035f;
            var side = Mathf.Abs(nextTurn) > threshold ? Math.Sign(nextTurn) : -Math.Sign(pastTurn);
            if (Mathf.Abs(pastTurn) > threshold && Mathf.Abs(nextTurn) > threshold &&
                Math.Sign(pastTurn) == Math.Sign(nextTurn)) side = -Math.Sign(nextTurn);
            var lane = side * (1.4f + .8f * traits.Accuracy) +
                Mathf.Sin(at * .035f + i * 2.17f) * (1 - traits.Accuracy) * .8f;
            racer.Lane = Mathf.MoveToward(racer.Lane, lane, dt * 1.5f);
            var target = Mathf.Lerp(44, 9, Mathf.Clamp(Mathf.Abs(nextTurn) / 1.4f, 0, 1)) *
                (.84f + traits.Accuracy * .20f);
            var lead = traffic.Select(t => t.Vehicle).Concat(racers.Where(r => r != racer).Select(r => r.Vehicle))
                .Where(t => t.Visible).Select(t => t.Position - racer.Vehicle.Position)
                .Where(rel => Mathf.Abs(rel.Y) < 2 && rel.Dot(current.Forward) > 0 &&
                    Mathf.Abs(rel.Dot(current.Forward.Cross(Vector3.Up))) < 2.1f)
                .Select(rel => rel.Dot(current.Forward)).DefaultIfEmpty(100).Min();
            target = Mathf.Min(target, Mathf.Max(0, (lead - 4) / (1.1f - traits.Aggression * .45f)));
            racer.Speed = Mathf.MoveToward(racer.Speed, target, (racer.Speed > target ? 11 : 7.92f * (1 - racer.Speed / 90)) * dt);
            racer.Distance = Mathf.Min(path.Length * race.Route.Laps, racer.Distance + racer.Speed * dt);
            PlaceRacer(racer, dt);
        }
        var from = CityData.Point(race.Route.Points[Mathf.Max(0, race.Next - 1)]);
        var gate = CityData.Point(race.Route.Points[Mathf.Min(race.Next, race.Route.Points.Length - 1)]);
        var course = gate - from;
        var progress = (race.Lap - 1) * path.Length + path.DistanceAt(race.Next - 1) +
            Mathf.Clamp((car.Position - from).Dot(course) / Mathf.Max(.001f, course.LengthSquared()), 0, 1) * course.Length();
        racePosition = 1 + racers.Count(r => r.Distance > progress ||
            (race.Finished && r.Distance >= path.Length * race.Route.Laps));
        raceGate!.Position = gate;
        raceGate.Rotation = new Vector3(0, Mathf.Atan2(-course.X, -course.Z), 0);
        if (race.Finished) ShowResult();
    }

    private void PlaceRacer(Racer racer, float dt, bool held = false)
    {
        var path = racePath!;
        var routeEnd = path.Length * race!.Route.Laps;
        var distance = racer.Distance >= routeEnd ? path.Length : racer.Distance % path.Length;
        var p = raceLine!.Sample(distance);
        var lane = p.Forward.Cross(Vector3.Up) * racer.Lane;
        racer.Vehicle.Follow(p.Point + lane, p.Forward, racer.Speed,
            racer.Distance < routeEnd && stream!.IsReady(p.Point), car!.Position, dt, held: held);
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
        stage = Stage.Result;
        car!.Freeze = true;
        HoldTraffic();
        ReleaseDrivingInput();
        SetTouchVisible(false);
        MuteAudio(true);
        Menu(racePosition == 1 ? "Первое место" : $"{racePosition}-е место", height: 230);
        menu.AddChild(LabelFor($"{race.Route.Title} · {FormatTime(elapsed)}", 22));
        menu.AddChild(LabelFor(improved ? "Новый личный рекорд" : $"Лучшее время: {FormatTime(old)}"));
        menu.AddChild(ButtonFor("E · Вернуться на улицы", CloseResult, true));
        menu.AddChild(ButtonFor("Выбрать район", ReturnToDistricts));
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
        raceLine = null;
    }
}
