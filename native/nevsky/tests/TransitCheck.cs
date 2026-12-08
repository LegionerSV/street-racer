using System;
using System.Linq;
using Godot;

public partial class TransitCheck : Node3D
{
    private CityData city = null!;
    private CityStream stream = null!;
    private TramTraffic trams = null!;
    private Camera3D camera = null!;
    private Vector3 center;
    private Vector3? first;
    private float moved, checkedFor;
    private ulong began;
    private bool finished;
    private string? capture;

    public override void _Ready()
    {
        if (OS.GetCmdlineUserArgs().Contains("--transit-ring"))
        {
            finished = true;
            var completed = CheckTramRing(true) & CheckTramRing(false);
            if (completed) GD.Print("PASS: трамвай продолжает движение после подгрузки кольца и повторяет остановку на следующем круге.");
            else GD.PushError("Трамвай не проехал два круга с повторной остановкой после подгрузки пути.");
            GetTree().Quit(completed ? 0 : 1);
            return;
        }
        var studio = Argument("--transit-studio=");
        if (studio != null)
        {
            RenderModels(studio);
            return;
        }
        try { CheckModels(); }
        catch (InvalidOperationException failure) { Finish(failure.Message); return; }
        city = CityData.Read();
        city.TileCache = MapTileCache.OpenForGame(city.Center);
        center = city.ToLocal(59.915265, 30.350627);
        stream = new CityStream(city) { Radius = 2 };
        AddChild(stream);
        trams = new TramTraffic(this, stream.IsReady, city);
        camera = new Camera3D { Current = true, Position = center + new Vector3(30, 15, 36), Fov = 52 };
        AddChild(camera);
        camera.LookAt(center);
        capture = Argument("--transit-capture=");
        if (DisplayServer.GetName() != "headless")
        {
            AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-38, -40, 0), LightEnergy = 1.25f });
            AddChild(new WorldEnvironment { Environment = new Godot.Environment
                { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(.57f, .68f, .79f),
                    AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(.68f, .74f, .8f),
                    AmbientLightEnergy = .8f } });
        }
        began = Time.GetTicksMsec();
    }

    private bool CheckTramRing(bool streamed)
    {
        var map = new CityData(new CityCenter(0, 0), 250, [], [], [], [], [], []);
        const int edges = 8;
        var points = Enumerable.Range(0, edges + 1).Select(Point).ToArray();
        var tracks = streamed ? Enumerable.Range(0, edges).Select(i => new RailTrack(i + 100,
                [points[i], points[i + 1]], "", [i + 1, (i + 1) % edges + 1], true, 1,
                i == 2 ? [17] : null)).ToArray()
            : [new RailTrack(100, points, "", Enumerable.Range(1, edges).Append(1).Select(i => (long)i).ToArray(),
                true, 1, [0, new TravelPath(points).Length])];
        var fixture = new Node3D();
        AddChild(fixture);
        var lens = new Camera3D { Position = new Vector3(0, 20, -15) };
        fixture.AddChild(lens);
        lens.LookAt(new Vector3(0, 0, 10));
        var tram = new TramTraffic(fixture, _ => true, map);
        map.AddGenerated(Vector2I.Zero, Block(streamed ? tracks[..^1] : tracks));
        var last = float.NaN;
        var arc = 0f;
        var dwells = 0;
        var moving = false;
        var waitedForTrack = !streamed;
        const int loadAt = 5400;
        var lastPoint = CityData.Point(points[^2]);
        var observer = new Vector3(0, 0, -15);
        var stoppedFor = 0f;
        var longestStop = 0f;
        for (var tick = 0; tick < 14400; tick++)
        {
            if (streamed && tick == loadAt) map.AddGenerated(Vector2I.Right, Block([tracks[^1]]));
            tram.Step(1f / 60, observer, lens, _ => true);
            if (tram.Motion is not { } motion) continue;
            var angle = Mathf.Atan2(motion.Point.Z, motion.Point.X);
            if (!float.IsNaN(last)) arc += Mathf.AngleDifference(last, angle);
            last = angle;
            if (streamed && tick is > loadAt - 600 and < loadAt && motion.Speed < .1f &&
                motion.Point.DistanceTo(lastPoint) < 14) waitedForTrack = true;
            if (!streamed || tick >= loadAt)
            {
                stoppedFor = motion.Speed < .25f ? stoppedFor + 1f / 60 : 0;
                longestStop = Math.Max(longestStop, stoppedFor);
                if (moving && motion.Speed < .1f)
                {
                    dwells++;
                    moving = false;
                }
            }
            if (motion.Speed > 2) moving = true;
        }
        fixture.Free();
        GD.Print($"Трамвай: {arc / Mathf.Tau:F2} круга, остановок {dwells}, самая долгая остановка после загрузки {longestStop:F1} с.");
        return waitedForTrack && arc > 2 * Mathf.Tau && dwells >= 2 && longestStop < 7;

        static float[] Point(int i)
        {
            var angle = (i % edges) * Mathf.Tau / edges;
            return [45 * Mathf.Cos(angle), 0, 45 * Mathf.Sin(angle)];
        }

        static StreamGeometry Block(RailTrack[] rails) => new(new(), [], [], [], [], [], [], new StreamTurnRules([], []), rails);
    }

    private static string? Argument(string prefix) =>
        OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];

    private static void CheckModels()
    {
        var bus = NativeFleet.Instance.Create(NativeFleet.Bus);
        var tram = TransitModels.Tram();
        try
        {
            var spec = NativeFleet.Bus.Spec;
            CheckBody(bus, spec.Length, spec.Width);
            CheckBody(tram, TransitModels.TramLength, TransitModels.TramWidth);
            var wheelbase = Position("Wheel2").Z - Position("Wheel0").Z;
            var center = -(Position("Wheel2").Z + Position("Wheel0").Z) * .5f;
            var track = Position("Wheel1").X - Position("Wheel0").X;
            if (Mathf.Abs(wheelbase - spec.Wheelbase) > .01f || Mathf.Abs(center - spec.AxleCenter) > .01f ||
                Mathf.Abs(track - spec.Track) > .01f || Mathf.Abs(Position("Wheel0").Y + spec.RideHeight - spec.WheelRadius) > .01f ||
                new[] { "BrakeLights", "LeftIndicator", "RightIndicator" }.Any(name => bus.FindChild(name, true, false) == null))
                throw new InvalidOperationException("Точки колёс и огней НефАЗа не совпадают с настройками трафика.");
            GD.Print($"PASS: габариты кузовов и материалы трафика, база НефАЗа {wheelbase:F2} м, колея {track:F3} м");
        }
        finally { bus.Free(); tram.Free(); }

        Vector3 Position(string name) =>
            (bus.FindChild(name, true, false) as Node3D)?.Position ??
            throw new InvalidOperationException($"В модели автобуса отсутствует {name}.");

        static void CheckBody(Node3D model, float length, float width)
        {
            var shell = model.FindChildren("Body*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().FirstOrDefault() ??
                throw new InvalidOperationException("В импортированной сцене транспорта отсутствует кузов.");
            var bounds = shell.GetAabb().Size;
            if (Mathf.Abs(bounds.Z - length) > .04f || Mathf.Abs(bounds.X - width) > .025f ||
                shell.GetActiveMaterial(0)?.ResourceName != "vehicle-paint")
                throw new InvalidOperationException($"Габариты или материал кузова не совпадают: {bounds}.");
        }
    }

    private async void RenderModels(string directory)
    {
        finished = true;
        try
        {
            CheckModels();
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Для кадров требуется рендерер Godot.");
            var sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() };
            AddChild(new WorldEnvironment { Environment = new Godot.Environment
            {
                Sky = sky, BackgroundMode = Godot.Environment.BGMode.Sky,
                AmbientLightSource = Godot.Environment.AmbientSource.Sky, AmbientLightEnergy = .92f,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
                TonemapMode = Godot.Environment.ToneMapper.Agx
            } });
            AddChild(new DirectionalLight3D
                { RotationDegrees = new Vector3(-48, -32, 0), LightEnergy = 1.3f, ShadowEnabled = true });
            AddChild(new DirectionalLight3D
                { RotationDegrees = new Vector3(-28, 145, 0), LightEnergy = .74f });
            AddChild(new MeshInstance3D { Position = Vector3.Down * .07f, Mesh = new BoxMesh
                { Size = new Vector3(110, .1f, 110), Material = new StandardMaterial3D { AlbedoColor = new Color("#3d4248"), Roughness = .86f } } });
            AddChild(camera = new Camera3D { Current = true, Fov = 43 });
            var bus = NativeFleet.Instance.Create(NativeFleet.Bus);
            bus.Freeze = true;
            bus.Position = Vector3.Up * NativeFleet.Bus.Spec.RideHeight;
            var tram = TransitModels.Tram();
            foreach (var (name, model, length) in new (string, Node3D, float)[]
                { ("nefaz", bus, NativeFleet.Bus.Spec.Length), ("lvyonok", tram, TransitModels.TramLength) })
            {
                AddChild(model);
                var target = Vector3.Up * (name == "nefaz" ? 1.5f : 2.2f);
                foreach (var (view, direction) in new[]
                    { ("front", Vector3.Forward), ("side", Vector3.Right), ("rear", Vector3.Back),
                        ("quarter", new Vector3(1, .31f, -1.32f).Normalized()) })
                {
                    var quarter = view == "quarter";
                    camera.Projection = quarter ? Camera3D.ProjectionType.Perspective : Camera3D.ProjectionType.Orthogonal;
                    camera.Size = view == "side" ? length * .64f : name == "nefaz" ? 4.4f : 6.4f;
                    camera.Position = target + direction * (quarter ? length * 1.29f : 27);
                    camera.LookAt(target);
                    for (int frame = 0; frame < 5; frame++)
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage();
                    if (image.SavePng(System.IO.Path.Combine(directory, $"{name}-{view}.png")) != Error.Ok)
                        throw new InvalidOperationException($"Не удалось сохранить кадр {name}-{view}.");
                }
                model.Free();
            }
            GetTree().Quit();
        }
        catch (InvalidOperationException failure)
        {
            GD.PushError(failure.Message);
            GetTree().Quit(1);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (finished) return;
        stream.UpdateAround(center, center);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() - began > 35000)
        {
            Finish(stream.ErrorMessage ?? $"Время проверки истекло. Пройдено трамваем {moved:F1} м.");
            return;
        }
        if (!stream.IsReady(center) || stream.SolidCount < 9) return;
        trams.Step((float)delta, center, camera, static _ => true);
        if (trams.Motion is not { } tram) return;
        checkedFor += (float)delta;
        first ??= tram.Point;
        moved = Mathf.Max(moved, tram.Point.DistanceTo(first.Value));
        if (moved < 28) return;

        var visible = GetNodeOrNull<AnimatableBody3D>("CityTram");
        var tracks = city.GeneratedRailTracks.Where(track => track.Tram).ToArray();
        if (visible is not { Visible: true, CollisionLayer: 4 } ||
            !tracks.Any(track => IsOnTrack(track, tram.Point)))
        {
            Finish("Трамвай отклонился от рельсов или остался без коллизии.");
            return;
        }
        camera.Position = tram.Point + tram.Forward * 23 + tram.Forward.Cross(Vector3.Up) * 19 + Vector3.Up * 7;
        camera.LookAt(tram.Point + Vector3.Up * 1.45f);
        Finish(null);
    }

    private static bool IsOnTrack(RailTrack track, Vector3 point)
    {
        for (var i = 1; i < track.Points.Length; i++)
        {
            var start = CityData.Point(track.Points[i - 1]);
            var end = CityData.Point(track.Points[i]);
            var nearest = Geometry3D.GetClosestPointToSegment(point, start, end);
            if (point.DistanceSquaredTo(nearest) < .75f * .75f) return true;
        }
        return false;
    }

    private async void Finish(string? error)
    {
        finished = true;
        if (error == null)
        {
            GD.Print($"PASS: трамвай с коллизией прошёл {moved:F1} м по рельсам за {checkedFor:F1} с");
            if (capture != null && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                if (image.SavePng(capture) != Error.Ok) error = "Не удалось сохранить кадр трамвая.";
            }
        }
        if (error != null) GD.PushError(error);
        GetTree().Quit(error == null ? 0 : 1);
    }
}
