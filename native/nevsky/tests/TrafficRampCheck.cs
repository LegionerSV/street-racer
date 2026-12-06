using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class TrafficRampCheck : Node3D
{
    private CityData city = null!;
    private CityStream stream = null!;
    private TravelPath ramp = null!;
    private PlayerCar? player;
    private TrafficVehicle? truck;
    private StreetWeatherEffects? effects;
    private Camera3D? camera;
    private float from, station, finish, passing, elapsed, contact;
    private float railingOffset;
    private float touchedBody, peakOffset;
    private float railingStation, scrapeTime;
    private bool passed, scraping, touchedTruck;
    private CityObstacle? guardrail;
    private bool captured, done;
    private string? capture;

    public override void _Ready()
    {
        try
        {
            city = CityData.Read();
            city.TileCache = MapTileCache.OpenForGame(city.Center);
            var builder = new StreetMapBuilder(city.TileCache, city);
            var probes = new[] { city.ToLocal(59.93163, 30.2114785), city.ToLocal(59.8536055, 30.4877705) };
            foreach (var target in probes)
            {
                var nearby = builder.RoadNetwork(target, 2200, CancellationToken.None).Roads;
                var links = nearby.Where(road => road.Category is "motorway_link" or "trunk_link" or "primary_link" &&
                        road.Offsets.Length == 1 && road.Width >= 6.7f &&
                        CityData.RouteFits(road.Points.Select(CityData.Point).ToArray(), city.Size, city.HasSourceCell))
                    .ToDictionary(road => road.Id);
                foreach (var candidate in links.Values.OrderByDescending(road => road.Bridge)
                    .ThenByDescending(road => Math.Min(road.Points[0][1], road.Points[^1][1]))
                    .ThenBy(road => CityData.Point(road.Points[0]).DistanceSquaredTo(target)))
                {
                    var trace = new List<float[]>();
                    var visited = new HashSet<string>();
                    RoadInfo? edge = candidate;
                    while (edge != null && visited.Add(edge.Id))
                    {
                        trace.AddRange(edge.Points.Skip(trace.Count == 0 ? 0 : 1));
                        edge = edge.Next.Where(links.ContainsKey).Select(id => links[id])
                            .Where(next => !visited.Contains(next.Id)).OrderByDescending(next => next.Way == edge.Way).FirstOrDefault();
                    }
                    var path = new TravelPath(trace.ToArray());
                    if (path.Length < 50) continue;
                    ramp = path;
                    GD.Print($"Проверка съезда · участок {candidate.Id} · проезжая часть {candidate.Width:F1} м");
                    break;
                }
                if (ramp != null) break;
            }
            if (ramp == null) throw new InvalidOperationException("В кэше нет непрерывного уширенного съезда длиной 50 м.");
            from = station = Math.Min(7, ramp.Length * .1f);
            finish = Math.Min(55, ramp.Length - 6);
            stream = new CityStream(city) { Radius = 1 };
            AddChild(stream);
            capture = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--traffic-capture=", StringComparison.Ordinal))?[18..];
            if (DisplayServer.GetName() != "headless")
            {
                AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-38, -40, 0), LightEnergy = 1.25f });
                AddChild(new WorldEnvironment { Environment = new Godot.Environment
                    { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(.53f, .66f, .8f),
                        AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(.65f, .73f, .83f),
                        AmbientLightEnergy = .84f } });
                camera = new Camera3D { Current = true, Fov = 58 };
                AddChild(camera);
                effects = new StreetWeatherEffects();
                AddChild(effects);
            }
        }
        catch (Exception error)
        {
            Finish(false, error.Message);
        }
    }

    public override void _ExitTree() => city?.TileCache?.Dispose();

    public override void _Process(double delta) => stream?.Frame(player != null);

    public override void _PhysicsProcess(double delta)
    {
        if (done) return;
        var dt = (float)delta;
        elapsed += dt;
        var start = ramp.Sample(from);
        var lead = ramp.Sample((from + finish) * .5f);
        var end = ramp.Sample(finish);
        stream.UpdateAround(start.Point, end.Point);
        if (elapsed > 35 || stream.ErrorMessage != null)
        {
            Finish(false, stream.ErrorMessage ?? $"Не удалось завершить объезд, пройдено {station - from:F1} м");
            return;
        }
        if (player == null)
        {
            if (!stream.IsReady(start.Point) || !stream.IsReady(lead.Point) || !stream.IsReady(end.Point)) return;
            var left = Clearance(1);
            var right = Clearance(-1);
            if (left.Width < 3.22f && right.Width < 3.22f)
            {
                Finish(false, $"Между центром съезда и ограждением осталось {Mathf.Max(left.Width, right.Width):F2} м");
                return;
            }
            var leftRail = left.Guardrail != null && left.Width >= 3.22f;
            var rightRail = right.Guardrail != null && right.Width >= 3.22f;
            passing = leftRail != rightRail ? (leftRail ? 1 : -1) : left.Width >= right.Width ? 1 : -1;
            railingOffset = passing > 0 ? left.Railing : right.Railing;
            railingStation = passing > 0 ? left.At : right.At;
            guardrail = passing > 0 ? left.Guardrail : right.Guardrail;
            GD.Print($"Свободный габарит слева {left.Width:F2} м, справа {right.Width:F2} м. Ограждение на стороне объезда {railingOffset:F2} м.");
            truck = NativeFleet.Instance.ForModel("box-truck", new Color("#637c95"));
            AddChild(truck);
            truck.Follow(lead.Point, lead.Forward, 0, true, lead.Point + Vector3.Up * 90, dt, true);
            player = new PlayerCar { StreetMode = true, DrivingInputEnabled = true, Name = "RampTrafficPlayer" };
            player.AddChild(GD.Load<PackedScene>("res://assets/traffic/player.glb").Instantiate<Node3D>());
            AddChild(player);
            player.BodyEntered += other => touchedTruck |= other == truck;
            player.StartExercise(start.Point + start.Forward.Cross(Vector3.Up) * passing * 2.34f + Vector3.Up * .88f,
                Mathf.Atan2(-start.Forward.X, -start.Forward.Z), 9);
            return;
        }
        var body = player;
        if (scraping)
        {
            scrapeTime += dt;
            if (scrapeTime >= .15f && scrapeTime < .15f + dt)
            {
                var position = body.GlobalPosition;
                var rail = guardrail!;
                var normal = rail.GlobalBasis.X;
                var deltaToRail = position - rail.GlobalPosition;
                var lateral = deltaToRail.Dot(normal);
                var origin = position - body.GlobalBasis.Y * .14f;
                using var ray = PhysicsRayQueryParameters3D.Create(origin, origin - normal * Mathf.Sign(lateral) * 1.2f, 1);
                var hit = body.GetWorld3D().DirectSpaceState.IntersectRay(ray);
                var obstacle = hit.Count == 0 ? null : hit["collider"].AsGodotObject() as CityObstacle;
                GD.Print($"Кузов у ограждения · поперёк {lateral:F2} м · высота {deltaToRail.Y:F2} м · скорость {body.LinearVelocity.Length():F2} м/с · " +
                    $"луч {obstacle?.Prop.Id ?? "мимо"} · контактов {body.GetContactCount()}.");
            }
            body.ComputerControls = new DriverControls(passing * .07f, .20f, 0);
            Observe(body, -body.Basis.Z, dt);
            if (scrapeTime >= 1)
                Finish(passed && contact > 0,
                    $"объезд без контакта с грузовиком · отдельное касание ограждения {contact:F3} с");
            return;
        }
        var at = station;
        var best = float.PositiveInfinity;
        for (var candidate = Math.Max(from, at - 5); candidate <= Math.Min(finish + 3, at + 6); candidate += .35f)
        {
            var frame = ramp.Sample(candidate);
            var expected = frame.Point + frame.Forward.Cross(Vector3.Up) * passing * 2.4f;
            var error = expected.DistanceSquaredTo(body.Position);
            if (error >= best) continue;
            best = error;
            station = candidate;
        }
        var observer = body.Position;
        var velocity = body.LinearVelocity;
        var front = -body.Basis.Z;
        var (point, heading) = ramp.Sample(station + 5.2f);
        var side = heading.Cross(Vector3.Up) * passing;
        var afterTruck = station >= (from + finish) * .5f + 4.2f;
        var offset = afterTruck && railingOffset > 0 ? Mathf.Clamp(railingOffset - .13f, 2.95f, 3.4f) : 2.35f;
        var aim = point + side * offset - observer;
        var angle = Mathf.Atan2(aim.Dot(body.Basis.X), Mathf.Max(.8f, aim.Dot(front)));
        body.ComputerControls = new DriverControls(Mathf.Clamp(angle * 2.8f, -1, 1),
            Mathf.Clamp((10 - velocity.Length()) * .45f, 0, 1), 0);
        var surface = ramp.Sample(station);
        peakOffset = Mathf.Max(peakOffset, (observer - surface.Point).Dot(surface.Forward.Cross(Vector3.Up) * passing));
        Observe(body, front, dt);
        if (station >= finish)
        {
            passed = body.Grounded && !touchedTruck && (observer - lead.Point).Dot(lead.Forward) > 8;
            GD.Print($"Проезд {station - from:F1} м мимо грузовика по центру, боковое смещение до {peakOffset:F2} м.");
            if (!passed)
            {
                Finish(false, $"объезд не завершён чисто · машина на дороге {body.Grounded} · контакт с грузовиком {touchedTruck}");
                return;
            }
            if (contact > 0 || guardrail == null)
            {
                Finish(contact > 0, $"объезд без контакта с грузовиком с касанием ограждения {contact:F3} с");
                return;
            }
            var center = ramp.Sample(railingStation);
            var guard = guardrail.GlobalPosition;
            var laneSide = guardrail.GlobalBasis.X;
            if ((center.Point - guard).Dot(laneSide) < 0) laneSide = -laneSide;
            var tangent = guardrail.GlobalBasis.Z;
            if (tangent.Dot(center.Forward) < 0) tangent = -tangent;
            var alongRail = (tangent - laneSide * .12f).Normalized();
            var scrapeForward = Mathf.Atan2(-alongRail.X, -alongRail.Z);
            var onRoad = guard + laneSide * (.80f + guardrail.Prop.Width * .5f) -
                tangent * Mathf.Min(.7f, guardrail.Prop.Length * .2f);
            onRoad.Y = center.Point.Y;
            using var support = PhysicsRayQueryParameters3D.Create(onRoad + Vector3.Up * .22f, onRoad + Vector3.Down * .42f, 1);
            var supportHit = GetWorld3D().DirectSpaceState.IntersectRay(support);
            if (supportHit.Count != 0) onRoad.Y = ((Vector3)supportHit["position"]).Y;
            body.StartExercise(onRoad + Vector3.Up * .88f, scrapeForward, 9);
            GD.Print($"Касательный проезд у секции {guardrail.Prop.Id} · длина {guardrail.Prop.Length:F2} м · " +
                $"слой {guardrail.CollisionLayer} · высота полотна относительно секции {onRoad.Y - guard.Y:F2} м.");
            scraping = true;
            Observe(body, alongRail, dt);
        }

        (float Width, float Railing, float At, CityObstacle? Guardrail) Clearance(int side)
        {
            var world = GetWorld3D().DirectSpaceState;
            var width = 3.4f;
            var railing = 0f;
            var at = 0f;
            CityObstacle? guard = null;
            for (float sample = from + 1; sample < finish; sample += 3)
            {
                var (center, direction) = ramp.Sample(sample);
                var normal = direction.Cross(Vector3.Up) * side;
                var middle = center + Vector3.Up * .62f;
                using var ray = PhysicsRayQueryParameters3D.Create(middle, middle + normal * 4.25f, 1);
                var hit = world.IntersectRay(ray);
                if (hit.Count != 0)
                {
                    var gap = ((Vector3)hit["position"]).DistanceTo(middle);
                    width = Mathf.Min(width, gap);
                    if (sample >= (from + finish) * .5f + 4 &&
                        hit["collider"].AsGodotObject() is CityObstacle { Prop.Fence: "bridge" } obstacle &&
                        Mathf.Abs(center.Y - obstacle.GlobalPosition.Y) < .3f &&
                        OpenAbove(center + normal * (gap - .9f)) &&
                        (railing == 0 || gap < railing))
                    {
                        railing = gap;
                        at = sample;
                        guard = obstacle;
                    }
                }
                using var tyre = PhysicsRayQueryParameters3D.Create(center + normal * 3.12f + Vector3.Up,
                    center + normal * 3.12f + Vector3.Down, 1);
                if (world.IntersectRay(tyre).Count == 0) return (0, 0, 0, null);
            }
            return (width, railing, at, guard);

            bool OpenAbove(Vector3 point)
            {
                using var ray = PhysicsRayQueryParameters3D.Create(point + Vector3.Up * .22f, point + Vector3.Up * 5, 1);
                ray.HitBackFaces = true;
                return world.IntersectRay(ray).Count == 0;
            }
        }
    }

    private void Observe(PlayerCar body, Vector3 front, float dt)
    {
        var closeToRail = body.GuardrailScrape != null;
        var bursts = effects?.GuardrailBursts ?? 0;
        if (body.BodyContact) touchedBody += dt;
        var point = body.Position;
        var rig = front.Cross(Vector3.Up) * passing * (contact > 0 ? 1.65f : 0);
        camera?.SetGlobalPosition(point - front * 6.9f + Vector3.Up * 2.65f + rig);
        camera?.LookAt(point + front * 6, Vector3.Up);
        effects?.Spray(dt, body, 0);
        closeToRail |= (effects?.GuardrailBursts ?? 0) > bursts;
        if (bursts == 0 && effects?.GuardrailBursts > 0)
        {
            var origin = effects.GuardrailSparkOrigin;
            GD.Print($"Искры: источник {origin}, кузов {point}, расстояние {origin.DistanceTo(point):F2} м.");
        }
        if (closeToRail) contact += dt;
        if (closeToRail && contact >= .095f && !captured && camera != null && capture != null)
        {
            captured = true;
            Capture();
        }
    }

    private async void Capture()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        for (var frame = 0; frame < 3; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            var path = frame == 0 ? capture! : System.IO.Path.ChangeExtension(capture, null) + $"-{frame + 1}.png";
            image.SavePng(path);
        }
    }

    private void Finish(bool pass, string message)
    {
        done = true;
        GD.Print($"{(pass ? "PASS" : "FAIL")}: {message}");
        GetTree().Quit(pass ? 0 : 1);
    }
}
