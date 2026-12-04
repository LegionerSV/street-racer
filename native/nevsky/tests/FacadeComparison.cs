using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Godot;

public partial class FacadeComparison : Node
{
    private sealed record Site(string Id, double Lat, double Lon, float East, float North, float Height,
        float TargetHeight, float TravelEast, float TravelNorth);
    private sealed record Pass(Site Site, StreamFacadeMode Mode, int Run);
    private sealed record BuildInfo(double[] Milliseconds, int FacadeTriangles, int CollisionTriangles,
        int PaneTriangles, int ArchitectureTriangles, int Buildings);

    private readonly StreamScene scene = new();
    private readonly CityDecoration decoration = new();
    private readonly Queue<Pass> passes = new();
    private readonly Dictionary<(string Site, StreamFacadeMode Mode), (StreamGeometry Geometry, BuildInfo Info)> versions = new();
    private readonly Dictionary<string, StreamGeometry[]> surroundings = new();
    private readonly List<object> results = [];
    private readonly List<double> frames = [];
    private readonly List<double> gpu = [];
    private readonly List<double> cpu = [];
    private readonly List<int> triangles = [];
    private readonly List<int> drawCalls = [];
    private Camera3D camera = null!;
    private Rid viewportRid;
    private CityData city = null!;
    private MapTileCache? cache;
    private Pass? current;
    private Node3D? setup;
    private Vector3 focus;
    private ulong lastFrame;
    private int frame;
    private double installMs;
    private string output = "";
    private const int Warmup = 48, Samples = 140;

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var input = Option(args, "--facade-comparison=");
            output = Option(args, "--facade-output=");
            Directory.CreateDirectory(output);
            var sites = JsonSerializer.Deserialize<Site[]>(File.ReadAllText(input), new JsonSerializerOptions
                { PropertyNameCaseInsensitive = true }) ?? [];
            if (sites.Length == 0 || sites.Any(site => string.IsNullOrEmpty(site.Id) ||
                !site.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
                throw new InvalidDataException("Некорректные точки сравнения фасадов.");

            camera = GetParent().GetNode<Camera3D>("Chase");
            city = CityData.Read();
            cache = new MapTileCache(Option(args, "--map-cache="), city.Center);
            var builder = new StreetMapBuilder(cache, city);
            foreach (var site in sites)
            {
                var location = city.ToLocal(site.Lat, site.Lon);
                var cell = new Vector2I(Mathf.FloorToInt(location.X / city.Size), Mathf.FloorToInt(-location.Z / city.Size));
                foreach (var mode in Enum.GetValues<StreamFacadeMode>())
                {
                    var geometry = builder.Build(cell, CancellationToken.None, mode);
                    versions.Add((site.Id, mode), (geometry, Summarize(geometry, [])));
                }
                var times = Enum.GetValues<StreamFacadeMode>().ToDictionary(mode => mode, _ => new List<double>());
                for (var run = 0; run < 6; run++)
                    for (var step = 0; step < 3; step++)
                    {
                        var mode = (StreamFacadeMode)((run + step) % 3);
                        var start = Stopwatch.GetTimestamp();
                        builder.Build(cell, CancellationToken.None, mode);
                        times[mode].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    }
                foreach (var (mode, timing) in times)
                {
                    var geometry = versions[(site.Id, mode)].Geometry;
                    versions[(site.Id, mode)] = (geometry, Summarize(geometry, timing.ToArray()));
                }
                List<StreamGeometry> neighbors = [];
                for (var x = -1; x <= 1; x++)
                    for (var y = -1; y <= 1; y++)
                        if (x != 0 || y != 0)
                            neighbors.Add(builder.Build(cell + new Vector2I(x, y), CancellationToken.None, StreamFacadeMode.Flat));
                surroundings.Add(site.Id, neighbors.ToArray());
                GD.Print($"{site.Id}: квартал {cell}; окон B {versions[(site.Id, StreamFacadeMode.Recessed)].Info.PaneTriangles / 2}; " +
                    $"треугольников декора C {versions[(site.Id, StreamFacadeMode.Architecture)].Info.ArchitectureTriangles}");
            }
            if (DisplayServer.GetName() == "headless")
            {
                Save();
                GetTree().Quit();
                return;
            }
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            viewportRid = GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(viewportRid, true);
            for (var run = 0; run < 3; run++)
                foreach (var site in sites)
                    for (var step = 0; step < 3; step++)
                        passes.Enqueue(new Pass(site, (StreamFacadeMode)((run + step) % 3), run));
            CallDeferred(nameof(Next));
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    public override void _Process(double delta)
    {
        if (current is not { } pass) return;
        var now = Time.GetTicksUsec();
        if (frame >= Warmup && lastFrame != 0)
        {
            frames.Add((now - lastFrame) / 1000d);
            gpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewportRid));
            cpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewportRid) + RenderingServer.GetFrameSetupTimeCpu());
            var viewport = GetViewport();
            triangles.Add(viewport.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.PrimitivesInFrame));
            drawCalls.Add(viewport.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame));
        }
        lastFrame = now;
        if (frames.Count >= Samples)
        {
            results.Add(new { pass.Site.Id, Mode = pass.Mode.ToString(), pass.Run, FrameMs = frames.ToArray(),
                InstallMs = installMs, GpuMs = gpu.ToArray(), RenderCpuMs = cpu.ToArray(),
                Triangles = triangles.ToArray(), DrawCalls = drawCalls.ToArray() });
            current = null;
            if (pass.Run == 0) Photograph(pass);
            else CallDeferred(nameof(Next));
            return;
        }
        SetCamera(pass.Site, Mathf.Clamp((frame++ - Warmup) / (float)(Samples - 1), 0, 1));
    }

    private void Next()
    {
        setup?.Free();
        setup = null;
        if (!passes.TryDequeue(out var pass))
        {
            Save();
            GetTree().Quit();
            return;
        }
        setup = new Node3D { Name = "FacadeComparisonBlock" };
        AddChild(setup);
        foreach (var neighbor in surroundings[pass.Site.Id]) AddGeometry(neighbor);
        var start = Stopwatch.GetTimestamp();
        AddGeometry(versions[(pass.Site.Id, pass.Mode)].Geometry);
        installMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        focus = city.ToLocal(pass.Site.Lat, pass.Site.Lon);
        focus.Y = cache!.Terrain is { } terrain ? terrain.At(focus.X, focus.Z) - cache.Datum : 0;
        SetCamera(pass.Site, 0);
        current = pass;
        frame = 0;
        lastFrame = 0;
        frames.Clear();
        gpu.Clear();
        cpu.Clear();
        triangles.Clear();
        drawCalls.Clear();
    }

    private void AddGeometry(StreamGeometry geometry)
    {
        var block = new Node3D();
        setup!.AddChild(block);
        foreach (var (surface, data) in geometry.Surfaces) scene.AddSurface(block, surface, data);
        decoration.PopulateTrees(block, geometry.Trees);
        decoration.Populate(block, geometry.Props);
    }

    private void SetCamera(Site site, float path)
    {
        var move = (path - .5f) * new Vector3(site.TravelEast, 0, -site.TravelNorth);
        camera.Position = focus + new Vector3(site.East, site.Height, -site.North) + move;
        camera.LookAt(focus + Vector3.Up * site.TargetHeight + move * .55f);
    }

    private async void Photograph(Pass pass)
    {
        SetCamera(pass.Site, .5f);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = GetViewport().GetTexture().GetImage();
        var target = Path.Combine(output, $"{pass.Site.Id}-{pass.Mode.ToString().ToLowerInvariant()}.png");
        if (image.IsEmpty() || image.SavePng(target) != Error.Ok)
        {
            GD.PushError($"Не удалось сохранить кадр {target}.");
            GetTree().Quit(1);
            return;
        }
        CallDeferred(nameof(Next));
    }

    private void Save() => File.WriteAllText(Path.Combine(output, "facades.json"), JsonSerializer.Serialize(new
    {
        Renderer = RenderingServer.GetCurrentRenderingMethod(),
        Adapter = RenderingServer.GetVideoAdapterName(),
        Resolution = new[] { GetViewport().GetVisibleRect().Size.X, GetViewport().GetVisibleRect().Size.Y },
        Build = versions.Select(pair => new { pair.Key.Site, Mode = pair.Key.Mode.ToString(), pair.Value.Info }),
        Frames = results
    }, new JsonSerializerOptions { WriteIndented = true }));

    private static BuildInfo Summarize(StreamGeometry geometry, double[] time)
    {
        var facades = geometry.Surfaces.Where(pair => StreamFacades.Texture(pair.Key) != null || pair.Key is
            MapSurface.FacadeTrim or MapSurface.FacadeWindowTrim or MapSurface.FacadeGlass or MapSurface.FacadeArchitecture).ToArray();
        return new BuildInfo(time, facades.Sum(pair => pair.Value.Indices?.Length ?? pair.Value.Vertices.Length) / 3,
            facades.Where(pair => StreamFacades.Texture(pair.Key) != null)
                .Sum(pair => (pair.Value.CollisionVertices ?? pair.Value.Vertices).Length) / 3,
            geometry.Surfaces.GetValueOrDefault(MapSurface.FacadeGlass)?.Vertices.Length / 3 ?? 0,
            geometry.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices.Length / 3 ?? 0,
            geometry.Buildings.Length);
    }

    private static string Option(string[] args, string name) => args.Single(arg => arg.StartsWith(name, StringComparison.Ordinal))[name.Length..];

    public override void _ExitTree() => cache?.Dispose();
}
