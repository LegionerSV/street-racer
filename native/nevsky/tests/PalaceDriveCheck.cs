using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class PalaceDriveCheck : Node
{
    private static readonly Vector2[] Route =
        [new(48, -228), new(-20, -222), new(-68, -224), new(-91, -206), new(-118, -158),
         new(-154, -109), new(-183, -70), new(-203, -40), new(-194, -23), new(-154, 7),
         new(-107, 44), new(-51, 84), new(44, 153), new(77, 178), new(125, 213), new(168, 237)];
    private static readonly (string Name, Vector2 Camera, Vector2 Target, float Height, float Aim)[] Views =
        [("square", new(70, -163), new(12, -68), 4.8f, 7),
         ("embankment", new(-112, 160), new(-22, 79), 13, 7),
         ("quay", new(-84, 121), new(-40, 113), 3.7f, 1.5f),
         ("garden", new(-174, -83), new(-105, -25), 3.6f, 7)];
    private static readonly (string Name, Vector2 Camera, Vector2 Target, float Height, float Aim)[] FacadeViews =
        [("facade-closeup", new(69, -79), new(68, -61), 7.4f, 10.4f)];
    private const float Speed = 24;
    private readonly float[] distances = new float[Route.Length];
    private readonly List<Sample> samples = [];
    private sealed record Sample(float Distance, double FrameMs, double GpuMs, double CpuRenderMs);
    private CityData city = null!;
    private CityStream stream = null!;
    private Camera3D camera = null!;
    private DirectionalLight3D sun = null!;
    private Godot.Environment sky = null!;
    private Vector3 originalSun;
    private Color originalLight;
    private float originalFog, originalAmbient;
    private Node3D car = null!;
    private string output = "";
    private Vector3 origin;
    private float travelled;
    private double streamWaitSeconds;
    private long clock;
    private ulong deadline;
    private int framesReady;
    private bool running, finishing;
    private bool capture;
    private bool stock;
    private bool stockLook;
    private bool repeat, warm, facadeOnly, inspectRoute;
    private int routeImages;

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            output = args.First(a => a.StartsWith("--palace-drive-check=", StringComparison.Ordinal))[21..];
            Directory.CreateDirectory(output);
            capture = args.Contains("--palace-captures");
            stock = args.Contains("--palace-stock");
            stockLook = stock || args.Contains("--palace-stock-look");
            repeat = args.Contains("--palace-warm-repeat");
            facadeOnly = args.Contains("--palace-closeup-only");
            inspectRoute = args.Contains("--palace-route-frames");
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            var window = GetWindow();
            window.ContentScaleSize = new Vector2I(1920, 1080);
            window.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
            window.ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
            city = CityData.Read();
            city.TileCache = MapTileCache.OpenForGame(city.Center);
            origin = city.ToLocal(59.9404, 30.3137);
            camera = GetParent().GetNode<Camera3D>("Chase");
            sun = GetParent().GetNode<DirectionalLight3D>("Sun");
            sky = GetParent().GetNode<WorldEnvironment>("Day").Environment;
            originalSun = sun.Rotation;
            originalLight = sun.LightColor;
            originalFog = sky.FogDensity;
            originalAmbient = sky.AmbientLightEnergy;
            car = GD.Load<PackedScene>("res://assets/sport.glb").Instantiate<Node3D>();
            AddChild(car);
            AddChild(stream = new CityStream(city, withPalaceArt: !stock, withPalaceLook: !stockLook, withTreeArt: !stock));
            for (int i = 1; i < Route.Length; i++)
                distances[i] = distances[i - 1] + Route[i - 1].DistanceTo(Route[i]);
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
            if (inspectRoute) RenderingServer.FramePostDraw += CaptureRouteFrame;
            deadline = Time.GetTicksMsec() + 100000;
            SetPose(0);
            if (facadeOnly || args.Contains("--palace-frames-only"))
            {
                finishing = true;
                CallDeferred(nameof(CaptureViews));
            }
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (finishing || stream == null) return;
        var point = SetPose(travelled);
        var tangent = Track(Math.Min(distances[^1], travelled + 40)) - Track(travelled);
        var ahead = point + new Vector3(tangent.X, 0, -tangent.Y).Normalized() * 650;
        stream.UpdateAround(point, running ? ahead : point);
        if (Engine.GetPhysicsFrames() % 12 == 0) ApplyLook(camera.Position);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() > deadline)
        {
            finishing = true;
            GD.PushError(stream.ErrorMessage ?? "Контрольный проезд вышел за предел времени.");
            GetTree().Quit(1);
            return;
        }
        if (!running)
        {
            if (stream.SolidCount < stream.StartupCount(point) || !stream.IsReady(point) || ++framesReady < 90) return;
            running = true;
            clock = Stopwatch.GetTimestamp();
        }
        var upcoming = Position(Track(travelled + 5), 0);
        if (!stream.IsReady(point) || (stream.InBounds(upcoming) && !stream.IsReady(upcoming)))
        {
            streamWaitSeconds += delta;
            return;
        }
        travelled = Math.Min(distances[^1], travelled + Speed * (float)delta);
        if (travelled < distances[^1]) return;
        finishing = true;
        running = false;
        CallDeferred(nameof(Finish));
    }

    public override void _Process(double delta)
    {
        if (!running || inspectRoute) return;
        var now = Stopwatch.GetTimestamp();
        var viewport = GetViewport().GetViewportRid();
        samples.Add(new Sample(travelled, Stopwatch.GetElapsedTime(clock, now).TotalMilliseconds,
            RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport),
            RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport)));
        clock = now;
    }

    private Vector3 SetPose(float distance)
    {
        var p = Track(distance);
        var next = Track(distance + 11);
        var from = Track(distance - 4);
        var tangent = (next - from).Normalized();
        var center = Position(p, .22f);
        car.Position = center;
        car.LookAt(center + new Vector3(tangent.X, 0, -tangent.Y), useModelFront: true);
        var behind = p - tangent * 7 - new Vector2(-tangent.Y, tangent.X) * 1.15f;
        camera.Position = Position(behind, 3.7f);
        camera.LookAt(Position(p + tangent * 21, 1.4f));
        return center;
    }

    private Vector2 Track(float distance)
    {
        distance = Mathf.Clamp(distance, 0, distances[^1]);
        var end = 1;
        while (end < distances.Length - 1 && distances[end] < distance) end++;
        var fraction = (distance - distances[end - 1]) / (distances[end] - distances[end - 1]);
        return Route[end - 1].Lerp(Route[end], fraction);
    }

    private Vector3 Position(Vector2 position, float height)
    {
        var p = origin + new Vector3(position.X, 0, -position.Y);
        var cache = city.TileCache!;
        return p with { Y = (cache.Terrain?.At(p.X, p.Z) ?? cache.Datum) - cache.Datum + height };
    }

    private void Finish()
    {
        if (inspectRoute)
        {
            GD.Print($"Контрольный проезд · снято кадров {routeImages}");
            GetTree().Quit();
            return;
        }
        if (samples.Count < 120 || samples.All(sample => sample.GpuMs <= 0))
        {
            GD.PushError("Недостаточно кадров или нет измерения GPU.");
            GetTree().Quit(1);
            return;
        }
        var frames = samples.Select(s => s.FrameMs).Order().ToArray();
        var gpu = samples.Select(s => s.GpuMs).Order().ToArray();
        var cpu = samples.Select(s => s.CpuRenderMs).Order().ToArray();
        var viewport = GetViewport().GetTexture().GetSize();
        var report = new
        {
            distance = distances[^1], speed = Speed, width = viewport.X, height = viewport.Y,
            renderer = RenderingServer.GetCurrentRenderingMethod(), adapter = RenderingServer.GetVideoAdapterName(),
            frames = frames.Length, fps = frames.Length * 1000 / frames.Sum(),
            frameMedian = Percentile(frames, .5), frameP95 = Percentile(frames, .95), frameP99 = Percentile(frames, .99),
            gpuMedian = Percentile(gpu, .5), gpuP95 = Percentile(gpu, .95), cpuRenderP95 = Percentile(cpu, .95),
            blocks = stream.GeneratedCount, detailedTrees = stream.DetailedTrees, streamWaitSeconds, stock, stockLook, warm, samples
        };
        File.WriteAllText(Path.Combine(output, warm ? "frames-warm.json" : "frames.json"), JsonSerializer.Serialize(report));
        GD.Print($"Проезд {report.distance:F1} м, {report.width} × {report.height}, {report.fps:F1} FPS, " +
            $"кадр p95 {report.frameP95:F2} мс, GPU p95 {report.gpuP95:F2} мс, кварталов {report.blocks}");
        if (repeat && !warm)
        {
            warm = true;
            samples.Clear();
            travelled = 0;
            streamWaitSeconds = 0;
            framesReady = 0;
            deadline = Time.GetTicksMsec() + 100000;
            finishing = false;
            return;
        }
        if (capture) CallDeferred(nameof(CaptureViews));
        else GetTree().Quit();
    }

    private void CaptureRouteFrame()
    {
        if (!running || travelled < routeImages * 25) return;
        using var image = GetViewport().GetTexture().GetImage();
        if (image.SavePng(Path.Combine(output, $"route-{routeImages * 25:000}.png")) != Error.Ok)
        {
            finishing = true;
            running = false;
            GD.PushError("Не удалось сохранить кадр контрольного проезда.");
            GetTree().Quit(1);
            return;
        }
        routeImages++;
    }

    private async void CaptureViews()
    {
        car.Hide();
        stream.Radius = 3;
        foreach (var view in facadeOnly ? FacadeViews : Views)
        {
            var point = Position(view.Target, 0);
            camera.Position = Position(view.Camera, view.Height);
            camera.LookAt(point + Vector3.Up * view.Aim);
            var until = Time.GetTicksMsec() + 45000;
            do
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                stream.UpdateAround(camera.Position, point);
            }
            while ((!TargetReady() || !stream.IsReady(camera.Position)) &&
                stream.ErrorMessage == null && Time.GetTicksMsec() < until);
            if (!TargetReady() || !stream.IsReady(camera.Position) || stream.ErrorMessage != null)
            {
                GD.PushError(stream.ErrorMessage ?? $"Не загрузились кварталы для кадра {view.Name} " +
                    $"({stream.Cell(camera.Position)}: {stream.IsReady(camera.Position)}, " +
                    $"{stream.Cell(point)}: {TargetReady()}).");
                GetTree().Quit(1);
                return;
            }
            ApplyLook(camera.Position);
            if (view.Name == "embankment")
                foreach (var water in stream.FindChildren("palace-river*", "MeshInstance3D", owned: false).OfType<MeshInstance3D>())
                    if (water.MaterialOverride is ShaderMaterial material) material.SetShaderParameter("fixed_time", 6f);
            await DrawFrames();
            if ((facadeOnly || view.Name == "square") && !CheckPalace())
            {
                GD.PushError("Контрольная версия сцены не соответствует режиму замера.");
                GetTree().Quit(1);
                return;
            }
            using var image = GetViewport().GetTexture().GetImage();
            if (image.SavePng(Path.Combine(output, view.Name + ".png")) != Error.Ok)
            {
                GetTree().Quit(1);
                return;
            }
            if (!stockLook && view.Name == "embankment" && !await CheckReflection(image))
            {
                GD.PushError("На контрольном кадре не видно отражения.");
                GetTree().Quit(1);
                return;
            }
            if (!stockLook && view.Name == "quay" &&
                stream.FindChildren("palace-quay*", "MeshInstance3D", owned: false).Count == 0)
            {
                GD.PushError("На набережной отсутствуют гранитные блоки.");
                GetTree().Quit(1);
                return;
            }

            bool TargetReady() => facadeOnly ? stream.IsReady(point) && CheckPalace() :
                view.Name == "quay" ? stream.IsReady(point) : stream.RoadSearchReady(point);
        }
        GetTree().Quit();

        bool CheckPalace()
        {
            var palace = stream.GetNodeOrNull<Node3D>("WinterPalace");
            if (stock) return palace == null && stream.DetailedTrees == 0;
            var collision = stream.FindChildren("WinterPalaceCollision", "StaticBody3D", owned: false)
                .OfType<StaticBody3D>().Any(body => body.CollisionLayer == 1);
            if (palace == null || !palace.IsVisibleInTree() || stream.DetailedTrees == 0 || !collision) return false;
            if (stockLook) return true;
            var facade = palace.FindChild("PalaceNear", owned: false) as MeshInstance3D;
            return facade?.GetSurfaceOverrideMaterial(0) is ShaderMaterial &&
                stream.FindChildren("palace-paving*", "MeshInstance3D", owned: false).Count > 0;
        }

        async System.Threading.Tasks.Task<bool> CheckReflection(Image withReflection)
        {
            var reflection = stream.GetNodeOrNull<SubViewport>("PalaceWaterReflection");
            if (reflection?.RenderTargetUpdateMode != SubViewport.UpdateMode.Always ||
                stream.FindChildren("palace-river*", "MeshInstance3D", owned: false).Count == 0)
                return false;
            using var reflectedScene = reflection.GetTexture().GetImage();
            stream.ReflectionEnabled = false;
            await DrawFrames();
            using var withoutReflection = GetViewport().GetTexture().GetImage();
            var changed = 0;
            var size = withReflection.GetSize();
            for (var y = size.Y * 71 / 100; y < size.Y * 94 / 100; y += 6)
            for (var x = size.X / 10; x < size.X * 9 / 10; x += 6)
            {
                var a = withReflection.GetPixel(x, y);
                var b = withoutReflection.GetPixel(x, y);
                if (Mathf.Abs(a.Luminance - b.Luminance) >= .016f) changed++;
            }
            stream.ReflectionEnabled = true;
            GD.Print($"Отражения на воде · изменившихся контрольных точек {changed}");
            if (changed < 40)
            {
                reflectedScene.SavePng(Path.Combine(output, "embankment-mirror-debug.png"));
                withoutReflection.SavePng(Path.Combine(output, "embankment-off-debug.png"));
            }
            return changed >= 40;
        }

        async System.Threading.Tasks.Task DrawFrames()
        {
            for (int i = 0; i < 10; i++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
    }

    private void ApplyLook(Vector3 point)
    {
        sky.SsrEnabled = RenderingServer.GetCurrentRenderingMethod() == "forward_plus" &&
            stream.HasNearbyWater(point);
        if (stream.PalaceLook is not { } style) return;
        var amount = style.Influence(point);
        sun.Rotation = originalSun;
        sun.LightColor = originalLight;
        sky.FogDensity = originalFog;
        sky.AmbientLightEnergy = originalAmbient;
        PalaceSite.Light(sun, sky, amount, 1, 0, 0, 0);
    }

    private static double Percentile(double[] sorted, double p) => sorted[(int)Math.Ceiling(p * sorted.Length) - 1];

    public override void _ExitTree()
    {
        if (inspectRoute) RenderingServer.FramePostDraw -= CaptureRouteFrame;
        city?.TileCache?.Dispose();
    }
}

