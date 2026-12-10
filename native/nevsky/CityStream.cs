using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;

internal partial class CityStream : Node3D
{
    private sealed class Block(string path)
    {
        internal string Path { get; } = path;
        internal Node3D? Scene { get; set; }
        internal StaticBody3D[] Bodies { get; set; } = [];
        internal CityObstacle[] Props { get; set; } = [];
        internal ulong VisibleFrame { get; set; }
        internal ulong SolidFrame { get; set; }
        internal bool Installed { get; set; }
        internal bool HasLakhtaTower { get; set; }
        internal Rect2? WaterBounds { get; set; }
        internal StreamWaterSurface? Water { get; set; }
        internal int RainGeometryVersion { get; set; }
        internal Node3D? TreeVisuals { get; set; }
        internal StreamTree[]? PendingTrees { get; set; }
        internal int TreeVersion { get; set; }
        internal int DetailedTrees { get; set; }
    }

    private sealed record BuiltBlock(Vector2I Key, StreamGeometry Geometry, StreamWaterSurface? Water, double BuildMs,
        (MapSurface Surface, SurfaceData Data)[]? Slices);
    private sealed class Installation(BuiltBlock source, Block block)
    {
        internal BuiltBlock Source { get; } = source;
        internal Block Block { get; } = block;
        internal Queue<(MapSurface Surface, SurfaceData Data)> Surfaces { get; } =
            new(source.Slices ?? source.Geometry.Surfaces.Select(pair => (pair.Key, pair.Value)).ToArray());
        internal List<StaticBody3D> Bodies { get; } = [];
        internal double Milliseconds;
        internal double MaxSliceMs;
        internal string? MaxSlicePart;
    }

    private readonly CityData city;
    private readonly Vector3 lakhtaLocation;
    private Node3D? distantLakhta;
    private bool lakhtaExamined;
    private readonly Dictionary<Vector2I, Block> active = new();
    private readonly CityDecoration decoration;
    private readonly StreamScene scene = new();
    private readonly StreetMapBuilder builder;
    private readonly LandmarkLighting landmarkLighting;
    private readonly PalaceArt? palaceArt;
    private readonly CityTreeArt? treeArt;
    private PalaceWaterReflection? palaceReflection;
    internal PalaceSite? PalaceLook { get; }
    private readonly CancellationTokenSource cancellation = new();
    private readonly StreamReport report;
    private Task<BuiltBlock>? preparing;
    private Vector2I preparingKey;
    private Installation? installation;
    private OmniLight3D[] lamps = [];
    private Vector3?[] lampTargets = [];
    private float nextLighting;
    private const float LampEnergy = 3.2f;
    private readonly int size;
    private int rainGeometryVersion;
    internal int PhysicsDelay { get; set; } = 2;
    internal int Radius { get; set; } = 2;
    internal string? ErrorMessage { get; private set; }
    internal int VisibleCount => active.Values.Count(b => b.Scene != null);
    internal int SolidCount => active.Values.Count(HasSolid);
    internal int ReleasedCount { get; private set; }
    internal int GeneratedCount { get; private set; }
    internal int LastInstallRenderFrame { get; private set; } = -1;
    internal int DeferLargeUploadThrough { get; set; } = -1;
    internal bool SplitFacadeUploads { get; init; }
    internal int DetailedTrees { get; private set; }
    internal bool IsGeneratedAt(Vector3 p) => IsReady(p);

    internal CityStream(CityData city, bool withPalaceArt = true, bool withPalaceLook = true, bool withTreeArt = true)
    {
        this.city = city;
        size = city.Size;
        lakhtaLocation = city.ToLocal(LakhtaTowerArt.Latitude, LakhtaTowerArt.Longitude);
        var cache = city.TileCache ?? throw new InvalidOperationException("Кэш карты Петербурга не открыт.");
        builder = new StreetMapBuilder(cache, city);
        landmarkLighting = new LandmarkLighting(this, city);
        PalaceLook = withPalaceLook ? new PalaceSite(city) : null;
        palaceArt = withPalaceArt && DisplayServer.GetName() != "headless" ? new PalaceArt(city, withPalaceLook) : null;
        treeArt = withTreeArt && DisplayServer.GetName() != "headless" ? new CityTreeArt() : null;
        decoration = new CityDecoration(scene.Finishes);
        report = new StreamReport(cache.Count);
    }

    internal void SetRoadWetness(float wetness, float rain = 0) => scene.SetRoadWetness(wetness, rain);
    internal void SetMaterialQuality(int quality) => scene.Finishes.SetQuality(quality);
    internal void SetWaterQuality(int quality) => scene.SetWaterQuality(quality);
    internal void SetWaterLight(Color horizon, float energy) => scene.SetWaterLight(horizon, energy);
    internal bool ReflectionEnabled { get; set; } = true;
    internal bool HasNearbyWater(Vector3 point)
    {
        var planar = new Vector2(point.X, point.Z);
        return active.Values.Any(block => block.WaterBounds is { } bounds && bounds.Grow(115).HasPoint(planar));
    }

    internal float? WaterLevel(Vector3 point) =>
        point.IsFinite() && active.TryGetValue(Cell(point), out var block) && HasSolid(block) ? block.Water?.At(point) : null;

    internal int RainGeometryVersion(Vector3 center, float radius)
    {
        var first = Cell(center + new Vector3(-radius, 0, radius));
        var last = Cell(center + new Vector3(radius, 0, -radius));
        var version = 0;
        for (var x = first.X; x <= last.X; x++)
        for (var z = first.Y; z <= last.Y; z++)
            if (active.TryGetValue(new Vector2I(x, z), out var block) && block.RainGeometryVersion != 0)
                version = HashCode.Combine(version, block.RainGeometryVersion);
        return version;
    }

    public override void _ExitTree()
    {
        cancellation.Cancel();
        foreach (var key in active.Keys) city.RemoveGenerated(key);
        active.Clear();
        installation = null;
        if (preparing != null)
            _ = preparing.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        preparing = null;
        report.Dispose();
        cancellation.Dispose();
    }

    public override void _Ready()
    {
        if (palaceArt == null || PalaceLook is not { } site) return;
        palaceReflection = new PalaceWaterReflection(this, scene, site, city.TileCache!);
        AddChild(palaceReflection);
    }

    internal void Frame(bool driving)
    {
        if (driving) report.Frame();
        else report.PauseFrames();
    }
    internal void Held() => report.Hold();

    internal void UpdateLighting(Vector3 player, float seconds, float daylight, bool localLights, Vector3 forward = default,
        float dt = .1f, bool mobile = false)
    {
        decoration.Night = daylight < .35f;
        var dusk = 1 - Mathf.SmoothStep(.15f, .52f, daylight);
        scene.SetWindowLight(dusk);
        landmarkLighting.Update(player, seconds, localLights ? dusk : 0, mobile);
        if (!localLights || dusk <= 0)
        {
            foreach (var light in lamps) light.Hide();
            Array.Clear(lampTargets);
            nextLighting = 0;
            return;
        }
        if (lamps.Length == 0)
        {
            lamps = new OmniLight3D[24];
            lampTargets = new Vector3?[lamps.Length];
            for (int i = 0; i < lamps.Length; i++)
            {
                var light = new OmniLight3D
                {
                    Name = "StreetLamp" + i, LightColor = new Color(1, .78f, .45f),
                    OmniRange = 30, OmniAttenuation = 1.15f, Visible = false,
                    DistanceFadeEnabled = true, DistanceFadeBegin = 210, DistanceFadeLength = 65
                };
                AddChild(light);
                lamps[i] = light;
            }
        }
        if (seconds >= nextLighting)
        {
            nextLighting = seconds + .25f;
            var points = active.Values.SelectMany(block => block.Props)
                .Where(prop => GodotObject.IsInstanceValid(prop) && !prop.IsQueuedForDeletion() && prop.Lamp.HasValue)
                .Select(prop => prop.Lamp.GetValueOrDefault());
            var selected = SelectLamps(points, player, forward, mobile ? 8 : lamps.Length).ToHashSet();
            for (int i = 0; i < lamps.Length; i++)
                lampTargets[i] = lamps[i].Visible && selected.Remove(lamps[i].Position) ? lamps[i].Position : null;
            using var replacements = selected.GetEnumerator();
            for (int i = 0; i < lamps.Length; i++)
                if (!lampTargets[i].HasValue && replacements.MoveNext()) lampTargets[i] = replacements.Current;
        }
        var energy = LampEnergy * dusk;
        for (var i = 0; i < lamps.Length; i++)
        {
            var light = lamps[i];
            var target = lampTargets[i];
            if (light.Visible && light.Position != target)
            {
                light.LightEnergy = Mathf.MoveToward(light.LightEnergy, 0, dt * 5);
                if (light.LightEnergy > 0) continue;
                light.Hide();
            }
            if (target is not { } point) continue;
            if (!light.Visible)
            {
                light.Position = point;
                light.LightEnergy = 0;
                light.Show();
            }
            light.LightEnergy = Mathf.MoveToward(light.LightEnergy, energy, dt * 5);
        }
    }

    internal static Vector3[] SelectLamps(IEnumerable<Vector3> points, Vector3 player, Vector3 forward, int count)
    {
        var heading = new Vector2(forward.X, forward.Z).Normalized();
        var position = new Vector2(player.X, player.Z);
        var look = position + heading * 65;
        return points.Where(point => new Vector2(point.X, point.Z).DistanceSquaredTo(position) < 280 * 280)
            .OrderBy(point => new Vector2(point.X, point.Z).DistanceSquaredTo(look) +
                .24f * new Vector2(point.X, point.Z).DistanceSquaredTo(position)).Take(count).ToArray();
    }

    internal Vector2I Cell(Vector3 p) => new(Mathf.FloorToInt(p.X / size), Mathf.FloorToInt(-p.Z / size));
    internal bool InBounds(Vector3 p) => HasSource(Cell(p));
    private bool HasSource(Vector2I key) => city.HasSourceCell(key);
    internal int StartupCount(Vector3 point)
    {
        var key = Cell(point);
        return Math.Min(4, new[] { key, key + Vector2I.Left, key + Vector2I.Right, key + Vector2I.Up,
            key + Vector2I.Down }.Count(HasSource));
    }

    internal bool RoadSearchReady(Vector3 point)
    {
        var key = Cell(point);
        for (var x = -1; x <= 1; x++)
        for (var z = -1; z <= 1; z++)
        {
            var candidate = key + new Vector2I(x, z);
            if (HasSource(candidate) && (!active.TryGetValue(candidate, out var block) || !HasSolid(block))) return false;
        }
        return true;
    }
    private static bool HasSolid(Block b) => b.SolidFrame != 0 && Engine.GetPhysicsFrames() >= b.SolidFrame;
    internal bool IsReady(Vector3 p) => active.TryGetValue(Cell(p), out var b) && HasSolid(b);
    internal bool IsVisibleAt(Vector3 p) => active.TryGetValue(Cell(p), out var b) && b.Scene != null;

    internal bool IsReflectionAreaReady(Vector3 point, float range)
    {
        if (!InBounds(point) || ErrorMessage != null) return false;
        var min = Cell(point + new Vector3(-range, 0, range));
        var max = Cell(point + new Vector3(range, 0, -range));
        for (var x = min.X; x <= max.X; x++)
        for (var z = min.Y; z <= max.Y; z++)
        {
            var key = new Vector2I(x, z);
            if (HasSource(key) && (!active.TryGetValue(key, out var block) || !block.Installed)) return false;
        }
        return true;
    }

    internal void UpdateAround(Vector3 position, Vector3 lookAhead)
    {
        if (ErrorMessage != null) return;
        palaceArt?.Update(this, position);
        treeArt?.Update();
        var here = Cell(position);
        var ahead = Cell(lookAhead);
        var candidates = new HashSet<Vector2I>();
        AddSquare(here, Radius);
        var steps = Math.Max(Math.Abs(ahead.X - here.X), Math.Abs(ahead.Y - here.Y));
        for (int i = 1; i <= steps; i++)
            AddSquare(new Vector2I(Mathf.RoundToInt(Mathf.Lerp(here.X, ahead.X, i / (float)steps)),
                Mathf.RoundToInt(Mathf.Lerp(here.Y, ahead.Y, i / (float)steps))), 1);
        var wanted = candidates.Where(HasSource)
            .OrderBy(k => k.DistanceSquaredTo(here))
            .ThenBy(k => k.DistanceSquaredTo(ahead)).ThenBy(k => k.X).ThenBy(k => k.Y).ToArray();
        foreach (var key in active.Keys.Where(k => !InRadius(k, here, Radius + 1) && !InRadius(k, ahead, 2)).ToArray())
        {
            var block = active[key];
            if (candidates.Contains(key)) continue;
            if (installation?.Source.Key == key) installation = null;
            block.Scene?.QueueFree();
            active.Remove(key);
            city.RemoveGenerated(key);
            ReleasedCount++;
        }
        UpdateDistantLakhta(position);
        RefreshTrees();
        var frame = Engine.GetPhysicsFrames();
        foreach (var b in active.Values)
        {
            if (b.Installed && b.SolidFrame == 0 && frame >= b.VisibleFrame + (ulong)PhysicsDelay)
            {
                var started = Stopwatch.GetTimestamp();
                foreach (var body in b.Bodies) body.CollisionLayer = 1;
                b.SolidFrame = frame + 2;
                report.Record("collision", new { block = b.Path, elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds });
            }
            if (b.SolidFrame != 0 && (frame % 12 == 0 || b.SolidFrame == frame + 2))
                foreach (var prop in b.Props)
                    if (GodotObject.IsInstanceValid(prop) && !prop.IsQueuedForDeletion())
                        prop.CollisionLayer = prop.GlobalPosition.DistanceSquaredTo(position) <= 150 * 150 ? 1u : 0u;
        }
        if (installation != null)
        {
            InstallSlice(frame);
            return;
        }
        if (preparing is { IsCompleted: true } result)
        {
            preparing = null;
            try
            {
                var built = result.GetAwaiter().GetResult();
                if (candidates.Contains(built.Key))
                {
                    var path = $"stream_{built.Key.X}_{built.Key.Y}";
                    var block = new Block(path) { Scene = new Node3D { Name = path }, VisibleFrame = frame };
                    AddChild(block.Scene);
                    active[built.Key] = block;
                    installation = new Installation(built, block);
                    InstallSlice(frame);
                    return;
                }
            }
            catch (Exception e)
            {
                if (candidates.Contains(preparingKey))
                {
                    ErrorMessage = $"Не удалось собрать квартал {preparingKey}. {e.Message}";
                    report.Record("error", new { x = preparingKey.X, z = preparingKey.Y, message = e.ToString() });
                    return;
                }
            }
        }
        if (preparing == null)
        {
            foreach (var key in wanted)
            {
                if (active.ContainsKey(key) || palaceArt?.AwaitingBlock(key, size) == true) continue;
                preparingKey = key;
                var token = cancellation.Token;
                var replacePalace = palaceArt?.HasPalace == true;
                preparing = Task.Run(() =>
                {
                    var start = Stopwatch.GetTimestamp();
                    var data = builder.Build(key, token, replacePalace: replacePalace, withPalaceLook: PalaceLook != null);
                    var water = data.Surfaces.TryGetValue(MapSurface.Water, out var surface)
                        ? new StreamWaterSurface(surface.Vertices) : null;
                    var slices = SplitFacadeUploads ? data.Surfaces.SelectMany(pair =>
                        (pair.Key is MapSurface.FacadeArchitecture or MapSurface.FacadeWindowTrim
                            ? SplitMesh(pair.Value) : [pair.Value]).Select(mesh => (pair.Key, mesh))).ToArray() : null;
                    return new BuiltBlock(key, data, water, Stopwatch.GetElapsedTime(start).TotalMilliseconds, slices);
                }, token);
                break;
            }
        }

        void AddSquare(Vector2I center, int radius)
        {
            for (int x = -radius; x <= radius; x++)
            for (int z = -radius; z <= radius; z++)
                candidates.Add(center + new Vector2I(x, z));
        }
    }

    private void InstallSlice(ulong frame)
    {
        var part = installation!;
        var renderFrame = Engine.GetFramesDrawn();
        if (renderFrame <= DeferLargeUploadThrough && part.Surfaces.TryPeek(out var queued) &&
            queued.Data.Vertices.Length > 12000) return;
        LastInstallRenderFrame = renderFrame;
        var data = part.Source.Geometry;
        var node = part.Block.Scene!;
        var start = Stopwatch.GetTimestamp();
        if (part.Surfaces.TryDequeue(out var item))
        {
            var (surface, geometry) = item;
            if (surface == MapSurface.Water && geometry.Vertices.Length > 0)
            {
                var bounds = new Rect2(geometry.Vertices[0].X, geometry.Vertices[0].Z, 0, 0);
                foreach (var vertex in geometry.Vertices) bounds = bounds.Expand(new Vector2(vertex.X, vertex.Z));
                part.Block.WaterBounds = bounds;
            }
            var key = part.Source.Key;
            var center = new Vector2((key.X + .5f) * size, -(key.Y + .5f) * size);
            var palaceRiver = surface == MapSurface.Water && PalaceLook?.IsRiverBlock(center) == true;
            if (scene.AddSurface(node, surface, geometry, palaceRiver) is { } body)
            {
                part.Bodies.Add(body);
                if (surface != MapSurface.TreeTrunks) part.Block.RainGeometryVersion = ++rainGeometryVersion;
            }
            if (surface == MapSurface.LakhtaGlazing && geometry.Vertices.Length > 0)
            {
                part.Block.HasLakhtaTower = true;
                distantLakhta?.Hide();
            }
            RecordSlice(surface);
            return;
        }
        if (data.PalaceFloor is { } floor) palaceArt?.Place(this, floor);
        PopulateTrees(part.Block, data.Trees);
        if (data.Props.Length > 0)
        {
            decoration.Populate(node, data.Props, collisionLayer: 0);
            part.Block.Props = node.GetChildren().OfType<CityObstacle>().ToArray();
        }
        city.AddGenerated(part.Source.Key, data);
        part.Block.Bodies = part.Bodies.ToArray();
        part.Block.Water = part.Source.Water;
        part.Block.VisibleFrame = frame;
        part.Block.Installed = true;
        RecordSlice();
        GeneratedCount++;
        report?.Record("built", new { x = part.Source.Key.X, z = part.Source.Key.Y, buildMs = part.Source.BuildMs,
            installMs = part.Milliseconds, maxInstallSliceMs = part.MaxSliceMs, maxInstallPart = part.MaxSlicePart,
            vertices = data.Surfaces.Values.Sum(g => g.Vertices.Length), roads = data.Roads.Length });
        installation = null;

        void RecordSlice(MapSurface? surface = null)
        {
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            part.Milliseconds += elapsed;
            if (elapsed <= part.MaxSliceMs) return;
            part.MaxSliceMs = elapsed;
            part.MaxSlicePart = surface?.ToString() ?? "scenery";
        }
    }

    private static IEnumerable<SurfaceData> SplitMesh(SurfaceData surface)
    {
        const int partitionSize = 48000;
        var indices = surface.Indices;
        var count = indices?.Length ?? surface.Vertices.Length;
        if (count <= partitionSize || surface.CollisionVertices != null)
        {
            yield return surface;
            yield break;
        }
        for (var start = 0; start < count; start += partitionSize)
        {
            var length = Math.Min(partitionSize, count - start);
            if (indices == null)
            {
                var span = start..(start + length);
                yield return new SurfaceData(surface.Vertices[span], surface.Normals[span],
                    surface.Colors?[span], surface.UV?[span]);
                continue;
            }
            var local = new int[length];
            var remap = new Dictionary<int, int>();
            var source = new List<int>();
            for (var i = 0; i < length; i++)
            {
                var original = indices[start + i];
                if (remap.TryAdd(original, source.Count)) source.Add(original);
                local[i] = remap[original];
            }
            yield return new SurfaceData(Copy(surface.Vertices), Copy(surface.Normals), Copy(surface.Colors),
                Copy(surface.UV), Indices: local);

            T[] Copy<T>(T[]? values) => values == null ? null! : source.Select(index => values[index]).ToArray();
        }
    }

    private void UpdateDistantLakhta(Vector3 position)
    {
        var nearby = new Vector2(position.X - lakhtaLocation.X, position.Z - lakhtaLocation.Z).LengthSquared()
            < LakhtaTowerArt.ViewDistance * LakhtaTowerArt.ViewDistance;
        var detailed = active.TryGetValue(Cell(lakhtaLocation), out var block) && block.HasLakhtaTower;
        if (!nearby || detailed)
        {
            distantLakhta?.Hide();
            return;
        }
        if (!lakhtaExamined)
        {
            lakhtaExamined = true;
            SurfaceData? geometry;
            try
            {
                geometry = LakhtaTowerArt.FarSurface(city.TileCache!, lakhtaLocation);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException or
                KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
            {
                GD.PushWarning("Не удалось загрузить дальний силуэт Лахта Центра: " + error.Message);
                return;
            }
            if (geometry != null)
            {
                distantLakhta = new Node3D { Name = "LakhtaDistance" };
                scene.AddSurface(distantLakhta, MapSurface.LakhtaGlazing, geometry);
                AddChild(distantLakhta);
            }
        }
        distantLakhta?.Show();
    }

    private void RefreshTrees()
    {
        if (treeArt == null) return;
        foreach (var block in active.Values)
        {
            if (block.PendingTrees is not { } trees) continue;
            if (block.TreeVersion != treeArt.Version)
            {
                PopulateTrees(block, trees);
                break;
            }
            if (!treeArt.Pending) block.PendingTrees = null;
        }
    }

    private void PopulateTrees(Block block, StreamTree[] trees)
    {
        if (trees.Length == 0) return;
        var visuals = new Node3D { Name = "Trees" };
        var fallback = treeArt?.Populate(visuals, trees, PalaceLook != null) ?? trees;
        decoration.PopulateTrees(visuals, fallback);
        var node = block.Scene!;
        if (block.TreeVisuals is { } previous)
        {
            node.RemoveChild(previous);
            previous.QueueFree();
        }
        node.AddChild(visuals);
        block.TreeVisuals = visuals;
        var detailed = trees.Length - fallback.Length;
        DetailedTrees += detailed - block.DetailedTrees;
        block.DetailedTrees = detailed;
        block.TreeVersion = treeArt?.Version ?? 0;
        block.PendingTrees = fallback.Length > 0 && treeArt?.Pending == true ? trees : null;
    }

    private static bool InRadius(Vector2I key, Vector2I center, int radius) =>
        Math.Abs(key.X - center.X) <= radius && Math.Abs(key.Y - center.Y) <= radius;
}
