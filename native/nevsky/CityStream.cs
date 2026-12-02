using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
        internal bool Generated { get; init; }
    }

    private sealed record BuiltBlock(Vector2I Key, StreamGeometry Geometry, double BuildMs);
    private sealed class Installation(BuiltBlock source, Block block)
    {
        internal BuiltBlock Source { get; } = source;
        internal Block Block { get; } = block;
        internal Queue<MapSurface> Surfaces { get; } = new(source.Geometry.Surfaces.Keys);
        internal List<StaticBody3D> Bodies { get; } = [];
        internal double Milliseconds;
        internal double MaxSliceMs;
    }

    private readonly CityData city;
    private readonly Dictionary<Vector2I, CityChunk> sources;
    private readonly Dictionary<Vector2I, CityBlockDetails> details;
    private readonly Dictionary<Vector2I, Block> active = new();
    private readonly CityDecoration decoration = new();
    private readonly StreamScene scene = new();
    private readonly StreetMapBuilder? builder;
    private readonly CancellationTokenSource cancellation = new();
    private readonly StreamReport? report;
    private Task<BuiltBlock>? preparing;
    private Vector2I preparingKey;
    private Installation? installation;
    private OmniLight3D[] lamps = [];
    private Vector3?[] lampTargets = [];
    private float nextLighting;
    private readonly int size;
    internal int PhysicsDelay { get; set; } = 2;
    internal int Radius { get; set; } = 2;
    internal string? ErrorMessage { get; private set; }
    internal int VisibleCount => active.Values.Count(b => b.Scene != null);
    internal int SolidCount => active.Values.Count(HasSolid);
    internal int ReleasedCount { get; private set; }
    internal int GeneratedCount { get; private set; }
    internal bool IsGeneratedAt(Vector3 p) => active.TryGetValue(Cell(p), out var b) && b.Generated && HasSolid(b);

    internal CityStream(CityData city)
    {
        this.city = city;
        size = city.Size;
        sources = city.Chunks.ToDictionary(c => new Vector2I(c.X, c.Z));
        details = city.Details.Blocks.ToDictionary(c => new Vector2I(c.X, c.Z));
        if (city.TileCache is { } cache)
        {
            builder = new StreetMapBuilder(cache, city);
            report = new StreamReport(cache.Count);
        }
    }

    internal void SetRoadWetness(float wetness) => scene.SetRoadWetness(wetness);

    public override void _ExitTree()
    {
        cancellation.Cancel();
        foreach (var (key, block) in active)
            if (block.Generated) city.RemoveGenerated(key);
        active.Clear();
        installation = null;
        if (preparing != null)
            _ = preparing.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        preparing = null;
        report?.Dispose();
        cancellation.Dispose();
    }

    internal void Frame(bool driving)
    {
        if (driving) report?.Frame();
        else report?.PauseFrames();
    }
    internal void Held() => report?.Hold();

    internal void UpdateLighting(Vector3 player, float seconds, float daylight, bool localLights, Vector3 forward = default,
        float dt = .1f)
    {
        decoration.Night = daylight < .35f;
        if (!localLights || daylight >= 1)
        {
            foreach (var light in lamps) light.Hide();
            Array.Clear(lampTargets);
            nextLighting = 0;
            return;
        }
        if (lamps.Length == 0)
        {
            lamps = new OmniLight3D[4];
            lampTargets = new Vector3?[lamps.Length];
            for (int i = 0; i < lamps.Length; i++)
            {
                var light = new OmniLight3D
                {
                    Name = "StreetLamp" + i, LightColor = new Color(1, .78f, .45f),
                    OmniRange = 20, Visible = false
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
            var selected = SelectLamps(points, player, forward, lamps.Length).ToHashSet();
            for (int i = 0; i < lamps.Length; i++)
                lampTargets[i] = lamps[i].Visible && selected.Remove(lamps[i].Position) ? lamps[i].Position : null;
            using var replacements = selected.GetEnumerator();
            for (int i = 0; i < lamps.Length; i++)
                if (!lampTargets[i].HasValue && replacements.MoveNext()) lampTargets[i] = replacements.Current;
        }
        var energy = 2 * (1 - daylight);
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
        var look = new Vector2(player.X, player.Z) + heading * 50;
        return points.OrderBy(point => new Vector2(point.X, point.Z).DistanceSquaredTo(look) +
            .15f * new Vector2(point.X - player.X, point.Z - player.Z).LengthSquared()).Take(count).ToArray();
    }

    internal Vector2I Cell(Vector3 p) => new(Mathf.FloorToInt(p.X / size), Mathf.FloorToInt(-p.Z / size));
    internal bool InBounds(Vector3 p) => HasSource(Cell(p));
    private bool HasSource(Vector2I key) => sources.ContainsKey(key) || city.HasSourceCell(key);
    internal int StartupCount(Vector3 point)
    {
        var key = Cell(point);
        return Math.Min(4, new[] { key, key + Vector2I.Left, key + Vector2I.Right, key + Vector2I.Up,
            key + Vector2I.Down }.Count(HasSource));
    }
    private static bool HasSolid(Block b) => b.SolidFrame != 0 && Engine.GetPhysicsFrames() >= b.SolidFrame;
    internal bool IsReady(Vector3 p) => active.TryGetValue(Cell(p), out var b) && HasSolid(b);
    internal bool IsVisibleAt(Vector3 p) => active.TryGetValue(Cell(p), out var b) && b.Scene != null;

    internal void UpdateAround(Vector3 position, Vector3 lookAhead)
    {
        if (ErrorMessage != null) return;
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
            if (block.Generated) city.RemoveGenerated(key);
            ReleasedCount++;
        }
        var frame = Engine.GetPhysicsFrames();
        foreach (var b in active.Values)
        {
            if (b.Installed && b.SolidFrame == 0 && frame >= b.VisibleFrame + (ulong)PhysicsDelay)
            {
                var started = Stopwatch.GetTimestamp();
                foreach (var body in b.Bodies) body.CollisionLayer = 1;
                b.SolidFrame = frame + 2;
                if (b.Generated)
                    report?.Record("collision", new { block = b.Path, elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds });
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
                    var block = new Block(path) { Scene = new Node3D { Name = path }, VisibleFrame = frame, Generated = true };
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
                    report?.Record("error", new { x = preparingKey.X, z = preparingKey.Y, message = e.ToString() });
                    return;
                }
            }
        }
        foreach (var key in wanted)
        {
            if (active.ContainsKey(key)) continue;
            if (builder != null && !sources.ContainsKey(key) && city.HasSourceCell(key))
            {
                if (preparing == null)
                {
                    preparingKey = key;
                    var token = cancellation.Token;
                    preparing = Task.Run(() =>
                    {
                        var start = Stopwatch.GetTimestamp();
                        var data = builder.Build(key, token);
                        return new BuiltBlock(key, data, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    }, token);
                }
                continue;
            }
            if (!sources.TryGetValue(key, out var source)) continue;
            var b = new Block(CityData.BasePath + source.File);
            var resource = ResourceLoader.Load<PackedScene>(b.Path, cacheMode: ResourceLoader.CacheMode.Reuse);
            if (resource == null)
            {
                ErrorMessage = "Повреждён квартал " + key;
                return;
            }
            var node = resource.Instantiate<Node3D>();
            b.Bodies = node.FindChildren("*", "StaticBody3D", true, false).OfType<StaticBody3D>().ToArray();
            if (b.Bodies.Length == 0 && source.Solid)
            {
                node.Free();
                ErrorMessage = "У квартала отсутствуют коллизии: " + key;
                return;
            }
            scene.ApplyBakedAsphalt(node);
            if (details.TryGetValue(key, out var props))
            {
                decoration.Populate(node, props);
                b.Props = node.GetChildren().OfType<CityObstacle>().ToArray();
                foreach (var prop in b.Props) prop.CollisionLayer = 0;
            }
            foreach (var body in b.Bodies) body.CollisionLayer = 0;
            b.Scene = node;
            b.VisibleFrame = frame;
            b.Installed = true;
            AddChild(node);
            active[key] = b;
            break;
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
        var data = part.Source.Geometry;
        var node = part.Block.Scene!;
        var start = Stopwatch.GetTimestamp();
        if (part.Surfaces.TryDequeue(out var surface))
        {
            if (scene.AddSurface(node, surface, data.Surfaces[surface]) is { } body) part.Bodies.Add(body);
            RecordSlice();
            return;
        }
        decoration.PopulateTrees(node, data.Trees);
        if (data.Props.Length > 0)
        {
            var lamps = data.Props.Where(p => p.Kind == "pole")
                .Select(p => StreetMapBuilder.ArrayPoint(CityData.Point(p.Point) + Vector3.Up * 6.7f)).ToArray();
            decoration.Populate(node, new CityBlockDetails(part.Source.Key.X, part.Source.Key.Y, [[], [], []], data.Props, lamps));
            part.Block.Props = node.GetChildren().OfType<CityObstacle>().ToArray();
            foreach (var prop in part.Block.Props) prop.CollisionLayer = 0;
        }
        city.AddGenerated(part.Source.Key, data);
        part.Block.Bodies = part.Bodies.ToArray();
        part.Block.VisibleFrame = frame;
        part.Block.Installed = true;
        RecordSlice();
        GeneratedCount++;
        report?.Record("built", new { x = part.Source.Key.X, z = part.Source.Key.Y, buildMs = part.Source.BuildMs,
            installMs = part.Milliseconds, maxInstallSliceMs = part.MaxSliceMs,
            vertices = data.Surfaces.Values.Sum(s => s.Vertices.Length), roads = data.Roads.Length });
        installation = null;

        void RecordSlice()
        {
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            part.Milliseconds += elapsed;
            part.MaxSliceMs = Math.Max(part.MaxSliceMs, elapsed);
        }
    }

    private static bool InRadius(Vector2I key, Vector2I center, int radius) =>
        Math.Abs(key.X - center.X) <= radius && Math.Abs(key.Y - center.Y) <= radius;
}
