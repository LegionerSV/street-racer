using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class CityAudit : Node
{
    private sealed record View(string Id, string Label, double Lat, double Lon, float East, float Height, float North,
        float TargetHeight = 0, bool Relative = false, Probe[]? Probes = null);
    private sealed record Probe(float East, float North, float From, float To, string? Surface = null,
        float? ToEast = null, float? ToNorth = null);

    private CityData city = null!;
    private CityStream? stream;
    private View[] views = [];
    private Camera3D camera = null!;
    private Vector3 target;
    private string directory = "";
    private string journal = "";
    private int index, frame, failed;
    private ulong deadline;
    private int radius = 1;
    private ulong blockTimeout = 25000;
    private bool drawing;

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Contains("--audit-single-block")) radius = 0;
            if (radius == 0 || args.Contains("--audit-extended-wait"))
                blockTimeout = 110000;
            var input = args.First(arg => arg.StartsWith("--city-audit=", StringComparison.Ordinal))[13..];
            directory = args.First(arg => arg.StartsWith("--audit-output=", StringComparison.Ordinal))[15..];
            views = JsonSerializer.Deserialize<View[]>(File.ReadAllText(input), new JsonSerializerOptions
                { PropertyNameCaseInsensitive = true }) ?? [];
            if (views.Length == 0 || views.Any(view => view.Id.Length == 0 ||
                !view.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ||
                view.Probes?.Any(probe => probe.From == probe.To && (probe.ToEast ?? probe.East) == probe.East &&
                    (probe.ToNorth ?? probe.North) == probe.North) == true))
                throw new InvalidDataException("Некорректные точки проверки карты.");
            Directory.CreateDirectory(directory);
            journal = Path.Combine(directory, "scenes.txt");
            File.WriteAllText(journal, "");
            city = CityData.Read();
            var cache = args.FirstOrDefault(arg => arg.StartsWith("--map-cache=", StringComparison.Ordinal))?[12..] ??
                Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, MapTileCache.FileName);
            city.TileCache = new MapTileCache(cache, city.Center);
            camera = GetParent().GetNode<Camera3D>("Chase");
            if (args.Contains("--audit-water-reflections") && RenderingServer.GetCurrentRenderingMethod() == "forward_plus")
                GetParent().GetNode<WorldEnvironment>("Day").Environment.SsrEnabled = true;
            CallDeferred(nameof(NextView));
        }
        catch (Exception error)
        {
            GD.PushError(error.Message);
            GetTree().Quit(1);
        }
    }

    private void NextView()
    {
        stream?.QueueFree();
        stream = null;
        if (index >= views.Length)
        {
            GetTree().Quit(failed == 0 ? 0 : 1);
            return;
        }
        var view = views[index++];
        target = city.ToLocal(view.Lat, view.Lon);
        var localHeight = view.Relative && city.TileCache is { Terrain: { } heights } cache
            ? heights.At(target.X, target.Z) - cache.Datum : 0;
        var focus = target + Vector3.Up * localHeight;
        camera.Position = focus + new Vector3(view.East, view.Height, -view.North);
        camera.LookAt(focus + Vector3.Up * view.TargetHeight);
        AddChild(stream = new CityStream(city) { Radius = radius });
        frame = 0;
        deadline = Time.GetTicksMsec() + blockTimeout;
        drawing = false;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (stream == null || drawing) return;
        var view = views[index - 1];
        stream.UpdateAround(target, target);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() >= deadline)
        {
            Record($"FAIL {view.Id} · {stream.ErrorMessage ?? "кварталы не готовы"}");
            failed++;
            drawing = true;
            CallDeferred(nameof(NextView));
            return;
        }
        if (!stream.IsReady(target) || stream.SolidCount < (2 * radius + 1) * (2 * radius + 1) || ++frame < 9) return;
        drawing = true;
        Record($"{view.Id} · {view.Label} · {stream.SolidCount} кварталов · из OSM {stream.GeneratedCount}");
        var fences = stream.FindChildren("*", "StaticBody3D", true, false).OfType<CityObstacle>()
            .Where(p => p.Prop.Fence != null && p.CollisionLayer == 1 &&
                new Vector2(p.GlobalPosition.X - target.X, p.GlobalPosition.Z - target.Z).LengthSquared() < 120 * 120)
            .GroupBy(p => p.Prop.Fence).Select(group => $"{group.Key} {group.Count()}");
        Record("  ограждения с коллизиями в 120 м · " + string.Join(", ", fences.DefaultIfEmpty("нет")));
        if (view.Probes != null)
            foreach (var probe in view.Probes) CheckProbe(probe);
        CallDeferred(nameof(Photograph));
    }

    private async void Photograph()
    {
        var view = views[index - 1];
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = GetViewport().GetTexture().GetImage();
        if (image.IsEmpty() || image.SavePng(Path.Combine(directory, view.Id + ".png")) != Error.Ok)
        {
            failed++;
            Record($"FAIL {view.Id} · кадр не сохранён");
        }
        CallDeferred(nameof(NextView));
    }

    private void CheckProbe(Probe probe)
    {
        var start = target + new Vector3(probe.East, probe.From, -probe.North);
        var end = target + new Vector3(probe.ToEast ?? probe.East, probe.To, -(probe.ToNorth ?? probe.North));
        using var ray = PhysicsRayQueryParameters3D.Create(start, end, 1);
        var hit = camera.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        var surface = hit.Count == 0 ? "нет попадания" : ((Node)hit["collider"]).GetParent().Name.ToString();
        var height = hit.Count == 0 ? "" : $" · {((Vector3)hit["position"]).Y:F2} м";
        Record($"  луч E {probe.East:F1}, N {probe.North:F1}, Y {probe.From:F1} → " +
            $"E {end.X - target.X:F1}, N {target.Z - end.Z:F1}, Y {probe.To:F1} · {surface}{height}");
        if (probe.Surface != null && !surface.StartsWith(probe.Surface, StringComparison.Ordinal))
        {
            failed++;
            Record($"  FAIL · ожидалось {probe.Surface}");
        }
    }

    private void Record(string message)
    {
        GD.Print(message);
        File.AppendAllText(journal, message + "\n");
    }

    public override void _ExitTree() => city?.TileCache?.Dispose();
}
