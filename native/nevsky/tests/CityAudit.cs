using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class CityAudit : Node
{
    private sealed record View(string Id, string Label, double Lat, double Lon, float East, float Height, float North,
        float TargetHeight = 0, bool Relative = false, Probe[]? Probes = null, bool LoadFromCamera = false,
        bool StreamTarget = true, string? LakhtaDetail = null, Travel? Drive = null, bool OnRoad = false);
    private sealed record Probe(float East, float North, float From, float To, string? Surface = null,
        float? ToEast = null, float? ToNorth = null);
    private sealed record Travel(float East, float North, float Speed = 12);

    private CityData city = null!;
    private CityStream? stream;
    private View[] views = [];
    private Camera3D camera = null!;
    private Vector3 target;
    private Vector3 streamOrigin;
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
            if (args.Contains("--audit-wide")) radius = 2;
            if (radius == 0 || args.Contains("--audit-extended-wait"))
                blockTimeout = 110000;
            var input = args.First(arg => arg.StartsWith("--city-audit=", StringComparison.Ordinal))[13..];
            directory = args.First(arg => arg.StartsWith("--audit-output=", StringComparison.Ordinal))[15..];
            views = JsonSerializer.Deserialize<View[]>(File.ReadAllText(input), new JsonSerializerOptions
                { PropertyNameCaseInsensitive = true }) ?? [];
            if (views.Length == 0 || views.Any(view => view.Id.Length == 0 ||
                !view.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ||
                view.Drive is { } drive && (drive.Speed <= 0 || drive.East == view.East && drive.North == view.North) ||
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
        var cameraGround = target + new Vector3(view.East, 0, -view.North);
        streamOrigin = view.LoadFromCamera ? cameraGround : target;
        Aim(view, cameraGround, streamOrigin);
        AddChild(stream = new CityStream(city) { Radius = radius });
        frame = 0;
        deadline = Time.GetTicksMsec() + blockTimeout;
        drawing = false;

    }

    private bool Aim(View view, Vector3 cameraGround, Vector3 heightOrigin, bool snapToRoad = false)
    {
        var height = Elevation(heightOrigin);
        var foundRoad = false;
        if (snapToRoad && view.OnRoad)
        {
            using var ray = PhysicsRayQueryParameters3D.Create(cameraGround + Vector3.Up * 45,
                cameraGround - Vector3.Up * 60, 1);
            var space = camera.GetWorld3D().DirectSpaceState;
            var hits = new Godot.Collections.Array<Rid>();
            for (var layer = 0; layer < 5; layer++)
            {
                ray.Exclude = hits;
                var hit = space.IntersectRay(ray);
                if (hit.Count == 0) break;
                var surface = ((Node)hit["collider"]).GetParent().Name.ToString();
                if (surface is "road" or "junction")
                {
                    height = ((Vector3)hit["position"]).Y;
                    foundRoad = true;
                    break;
                }
                hits.Add(hit["rid"].AsRid());
            }
        }
        camera.Position = cameraGround + Vector3.Up * (view.Height + height);
        camera.LookAt(target + Vector3.Up * (view.TargetHeight + Elevation(target)));
        return foundRoad;

        float Elevation(Vector3 point) => view.Relative && city.TileCache is { Terrain: { } heights } cache
            ? heights.At(point.X, point.Z) - cache.Datum : 0;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (stream == null || drawing) return;
        var view = views[index - 1];
        stream.UpdateAround(streamOrigin, view.StreamTarget ? target : streamOrigin);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() >= deadline)
        {
            Record($"FAIL {view.Id} · {stream.ErrorMessage ?? "кварталы не готовы"}");
            failed++;
            drawing = true;
            CallDeferred(nameof(NextView));
            return;
        }
        if (!stream.IsReady(streamOrigin) || view.StreamTarget && !stream.IsReady(target) ||
            stream.SolidCount < (2 * radius + 1) * (2 * radius + 1) || ++frame < 9) return;
        drawing = true;
        if (view.OnRoad)
        {
            var cameraGround = target + new Vector3(view.East, 0, -view.North);
            if (!Aim(view, cameraGround, cameraGround, snapToRoad: true))
            {
                Record($"FAIL {view.Id} · под камерой нет дорожного полотна");
                failed++;
            }
        }
        Record($"{view.Id} · {view.Label} · {stream.SolidCount} кварталов · из OSM {stream.GeneratedCount}");
        var fences = stream.FindChildren("*", "StaticBody3D", true, false).OfType<CityObstacle>()
            .Where(p => p.Prop.Fence != null && p.CollisionLayer == 1 &&
                new Vector2(p.GlobalPosition.X - target.X, p.GlobalPosition.Z - target.Z).LengthSquared() < 120 * 120)
            .GroupBy(p => p.Prop.Fence).Select(group => $"{group.Key} {group.Count()}");
        Record("  ограждения с коллизиями в 120 м · " + string.Join(", ", fences.DefaultIfEmpty("нет")));
        if (view.Probes != null)
            foreach (var probe in view.Probes) CheckProbe(probe);
        if (view.LakhtaDetail != null)
        {
            var fallback = stream.GetNodeOrNull<Node3D>("LakhtaDistance");
            var visible = stream.FindChildren("lakhta-glass", "MeshInstance3D", true, false).OfType<Node3D>()
                .Where(mesh => mesh.IsVisibleInTree()).ToArray();
            var detail = visible.Length == 1 ? (visible[0].GetParent() == fallback ? "far" : "near") : "unknown";
            Record("  детализация башни · " + detail);
            if (detail != view.LakhtaDetail)
            {
                Record("  FAIL · ожидался режим " + view.LakhtaDetail);
                failed++;
            }
        }
        CallDeferred(nameof(Photograph));
    }

    private async void Photograph()
    {
        var view = views[index - 1];
        if (view.Drive is { } drive)
        {
            var start = target + new Vector3(view.East, 0, -view.North);
            var end = target + new Vector3(drive.East, 0, -drive.North);
            var distance = start.DistanceTo(end);
            await SaveFrame(view.Id + "-start");
            for (var leg = 1; leg <= 2; leg++)
            {
                var half = leg == 1 ? start : start.Lerp(end, .5f);
                var destination = leg == 1 ? start.Lerp(end, .5f) : end;
                var motion = CreateTween();
                if (view.OnRoad) motion.SetProcessMode(Tween.TweenProcessMode.Physics);
                motion.TweenMethod(Callable.From((Vector3 point) =>
                {
                    stream!.UpdateAround(point, view.StreamTarget ? target : point);
                    Aim(view, point, point, snapToRoad: view.OnRoad);
                }), half, destination, distance * .5f / drive.Speed);
                await ToSignal(motion, Tween.SignalName.Finished);
                await SaveFrame(view.Id + (leg == 1 ? "-middle" : "-end"));
            }
            if (stream!.ErrorMessage != null || !stream.IsReady(end))
            {
                failed++;
                Record($"FAIL {view.Id} · {stream.ErrorMessage ?? "конечный квартал не готов"}");
            }
            else Record($"  камера прошла {distance:F1} м со скоростью {drive.Speed * 3.6f:F1} км/ч");
        }
        else await SaveFrame(view.Id);
        CallDeferred(nameof(NextView));
    }

    private async System.Threading.Tasks.Task SaveFrame(string id)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (!image.IsEmpty() && image.SavePng(Path.Combine(directory, id + ".png")) == Error.Ok) return;
        failed++;
        Record($"FAIL {id} · кадр не сохранён");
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
