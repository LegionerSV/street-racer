using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Godot;

internal readonly record struct TileId(int X, int Y)
{
    internal const int Count = 32768;
    private const double Radians = Math.PI / 180;

    internal static TileId At(double lat, double lon) => new(
        (int)Math.Floor((lon + 180) / 360 * Count),
        (int)Math.Floor((1 - Math.Asinh(Math.Tan(lat * Radians)) / Math.PI) * Count / 2));

    internal CityCenter Center => AtGrid(X + .5, Y + .5);
    internal static CityCenter AtGrid(double x, double y) => new(
        Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / Count))) / Radians, x * 360 / Count - 180);
}

internal sealed record MapPoint(long Id, Vector3 Position, string? Natural, string? Highway, string? Height = null,
    string? SignalDirection = null, bool RailStation = false, StreamTreeSpecies TreeSpecies = StreamTreeSpecies.Unknown,
    string? Entrance = null, string? Crossing = null, string? CrossingMarkings = null, string? FuelBrand = null,
    bool BusStop = false, bool TramStop = false);

internal sealed record MapWay(long Id, long[] Nodes, Dictionary<string, string> Tags)
{
    internal string Tag(string key) => Tags.GetValueOrDefault(key, "");
}

internal sealed record MapMember(string Type, long Ref, string Role);
internal sealed record MapRelation(long Id, MapMember[] Members, Dictionary<string, string> Tags);
internal sealed record MapSidewalk(long Id, Vector3[] Points, Dictionary<string, string> Tags)
{
    internal string Tag(string key) => Tags.GetValueOrDefault(key, "");
}

internal sealed class MapTile
{
    internal required Dictionary<long, MapPoint> Points { get; init; }
    internal required MapWay[] Ways { get; init; }
    internal required MapRelation[] Relations { get; init; }
    internal MapSidewalk[] Sidewalks { get; init; } = [];
    internal required float[] Heights { get; init; }
    internal required int Width { get; init; }
    internal required float ExtentX { get; init; }
    internal required float ExtentZ { get; init; }
    internal required Vector3 Center { get; init; }

    internal float Elevation(float x, float z)
    {
        var gx = Math.Clamp(((x - Center.X) / ExtentX + .5f) * (Width - 1), 0, Width - 1);
        var gz = Math.Clamp(((Center.Z - z) / ExtentZ + .5f) * (Width - 1), 0, Width - 1);
        int ix = Math.Min((int)gx, Width - 2), iz = Math.Min((int)gz, Width - 2);
        var index = iz * Width + ix;
        return Mathf.Lerp(Mathf.Lerp(Heights[index], Heights[index + 1], gx - ix),
            Mathf.Lerp(Heights[index + Width], Heights[index + Width + 1], gx - ix), gz - iz);
    }
}

internal sealed class MapTileCache : IDisposable
{
    internal const string FileName = "SaintPetersburg.srtmap";
    // The Android exporter stores .pck assets without ZIP compression.
    private const string PackedMapPath = "res://assets/maps/" + FileName + ".pck";
    private const string Suffix = ".tile.json.br";
    private const double MetersPerDegree = 111320;
    private readonly ZipArchive file;
    private readonly Dictionary<TileId, ZipArchiveEntry> index = new();
    private readonly Dictionary<TileId, (MapTile Tile, long Used)> parsed = new();
    private readonly CityCenter origin;
    private readonly double metersPerLongitude;
    private long sequence;
    private const int RetainTiles = 12;
    internal int Count => index.Count;
    internal Rect2 Bounds { get; }
    internal StreamElevation? Terrain { get; }
    internal CityHydrography Hydrography { get; }
    private float? datum;

    internal static MapTileCache OpenForGame(CityCenter center)
    {
        const string prefix = "--map-cache=";
        var option = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal));
        var path = option == null
            ? OS.HasFeature("android") ? PackedMapPath : Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, FileName)
            : option[prefix.Length..];
        if (path.StartsWith("res://", StringComparison.Ordinal))
        {
            if (!Godot.FileAccess.FileExists(path))
                throw new FileNotFoundException($"В сборке отсутствует карта Петербурга ({FileName}).");
            try { return new MapTileCache(new PackedMapStream(path), center); }
            catch (InvalidDataException error)
            {
                throw new InvalidDataException($"В сборке повреждена карта Петербурга ({FileName}).", error);
            }
        }
        if (option == null && !File.Exists(path) && OS.HasFeature("editor"))
            path = ProjectSettings.GlobalizePath($"res://../../work/{FileName}");
        if (!File.Exists(path))
            throw new FileNotFoundException($"Не найден кэш карты {FileName}. Распакуйте его рядом с игрой или укажите через --map-cache.");
        try { return new MapTileCache(path, center); }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException($"Не удалось прочитать кэш карты {FileName}. Распакуйте файл из архива игры заново.", error);
        }
    }

    internal float Datum
    {
        get
        {
            if (datum.HasValue) return datum.Value;
            var reference = Source(Vector3.Zero);
            datum = Terrain?.At(0, 0) ?? (Contains(reference) ? Read(reference).Elevation(0, 0) : 0);
            return datum.Value;
        }
    }

    internal MapTileCache(string path, CityCenter center) : this(File.OpenRead(path), center) { }

    private MapTileCache(Stream storage, CityCenter center)
    {
        origin = center;
        metersPerLongitude = MetersPerDegree * Math.Cos(center.Lat * Math.PI / 180);
        try { file = new ZipArchive(storage, ZipArchiveMode.Read); }
        catch { storage.Dispose(); throw; }
        try
        {
            using var version = new StreamReader((file.GetEntry("version") ??
                throw new InvalidDataException("У кэша карты отсутствует версия.")).Open());
            if (version.ReadToEnd() != "street-racer-source-1")
                throw new InvalidDataException("Версия кэша карты не поддерживается.");
            foreach (var entry in file.Entries)
            {
                var pathParts = entry.FullName.Split('/');
                if (pathParts.Length != 3 || pathParts[0] != "15" ||
                    !pathParts[2].EndsWith(Suffix, StringComparison.Ordinal)) continue;
                if (int.TryParse(pathParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int x) &&
                    int.TryParse(pathParts[2][..^Suffix.Length], NumberStyles.None, CultureInfo.InvariantCulture, out int y) &&
                    x < TileId.Count && y < TileId.Count)
                    index.Add(new TileId(x, y), entry);
            }
            if (index.Count == 0) throw new InvalidDataException("Кэш карты пуст.");
            var nw = TileId.AtGrid(index.Keys.Min(p => p.X), index.Keys.Min(p => p.Y));
            var se = TileId.AtGrid(index.Keys.Max(p => p.X) + 1, index.Keys.Max(p => p.Y) + 1);
            var a = Local(nw.Lat, nw.Lon);
            var b = Local(se.Lat, se.Lon);
            Bounds = new Rect2(a.X, a.Z, b.X - a.X, b.Z - a.Z);
            Terrain = StreamElevation.Read();
            Hydrography = CityHydrography.Read(Local);
        }
        catch { file.Dispose(); throw; }
    }

    private sealed class PackedMapStream(string path) : Stream
    {
        private readonly Godot.FileAccess source = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)
            ?? throw new IOException($"Не удалось открыть встроенную карту Петербурга ({Godot.FileAccess.GetOpenError()}).");

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => (long)source.GetLength();
        public override long Position
        {
            get => (long)source.GetPosition();
            set
            {
                if (value < 0 || value > Length) throw new IOException("Смещение выходит за пределы встроенной карты.");
                source.Seek((ulong)value);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            var count = Math.Min(Math.Min(buffer.Length, 262144), Length - Position);
            if (count == 0) return 0;
            var bytes = source.GetBuffer(count);
            if (bytes.LongLength != count) throw new IOException("Не удалось прочитать встроенную карту.");
            bytes.AsSpan().CopyTo(buffer);
            return bytes.Length;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = checked(offset + (origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => Position,
                SeekOrigin.End => Length,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            }));
            return Position;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) source.Dispose();
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    internal Vector3 Local(double lat, double lon) =>
        new((float)((lon - origin.Lon) * metersPerLongitude), 0, (float)((origin.Lat - lat) * MetersPerDegree));

    internal TileId Source(Vector3 p) => TileId.At(origin.Lat - p.Z / MetersPerDegree, origin.Lon + p.X / metersPerLongitude);
    internal bool Contains(TileId id) => index.ContainsKey(id);

    internal MapTile Read(TileId id)
    {
        lock (file)
        {
            if (parsed.TryGetValue(id, out var found))
            {
                parsed[id] = (found.Tile, ++sequence);
                return found.Tile;
            }
            if (!index.TryGetValue(id, out var entry))
                throw new InvalidDataException($"Тайл {id.X}/{id.Y} отсутствует в кэше.");
            using var source = entry.Open();
            using var brotli = new BrotliStream(source, CompressionMode.Decompress);
            using var json = JsonDocument.Parse(brotli);
            var root = json.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 1 || root.GetProperty("z").GetInt32() != 15 ||
                root.GetProperty("x").GetInt32() != id.X || root.GetProperty("y").GetInt32() != id.Y)
                throw new InvalidDataException($"В кэше повреждён тайл {id.X}/{id.Y}.");
            var elevation = root.GetProperty("elevation");
            var width = elevation.GetProperty("width").GetInt32();
            var values = elevation.GetProperty("values");
            var plane = values.GetProperty("data").GetBytesFromBase64();
            if (width is < 2 or > 1024 || values.GetProperty("encoding").GetString() != "float32-le" ||
                plane.Length != width * width * sizeof(float))
                throw new InvalidDataException($"Высоты тайла {id.X}/{id.Y} повреждены.");
            var heights = new float[width * width];
            if (!BitConverter.IsLittleEndian)
                for (int i = 0; i < plane.Length; i += sizeof(float)) Array.Reverse(plane, i, sizeof(float));
            Buffer.BlockCopy(plane, 0, heights, 0, plane.Length);
            var points = new Dictionary<long, MapPoint>();
            var ways = new List<MapWay>();
            var elements = root.GetProperty("elements");
            var relations = new List<MapRelation>();
            var memberWays = new HashSet<long>();
            foreach (var element in elements.EnumerateArray())
            {
                if (element.GetProperty("type").GetString() != "relation" ||
                    !element.TryGetProperty("tags", out var tags) ||
                    Text(tags, "type") is not ("multipolygon" or "restriction" or "route") ||
                    !element.TryGetProperty("members", out var members)) continue;
                var relation = new MapRelation(element.GetProperty("id").GetInt64(), members.EnumerateArray().Select(member =>
                    new MapMember(Text(member, "type") ?? "", member.GetProperty("ref").GetInt64(), Text(member, "role") ?? "")).ToArray(),
                    Tags(tags));
                relations.Add(relation);
                foreach (var member in relation.Members)
                    if (member.Type == "way") memberWays.Add(member.Ref);
            }
            foreach (var element in elements.EnumerateArray())
            {
                var type = element.GetProperty("type").GetString();
                var elementId = element.GetProperty("id").GetInt64();
                var tags = element.TryGetProperty("tags", out var properties) ? properties : default;
                if (type == "node")
                {
                    var natural = Text(tags, "natural");
                    points[elementId] = new MapPoint(elementId,
                        Local(element.GetProperty("lat").GetDouble(), element.GetProperty("lon").GetDouble()),
                        natural, Text(tags, "highway"), Text(tags, "height"), Text(tags, "traffic_signals:direction"),
                        Text(tags, "railway") == "station" && Text(tags, "subway") != "yes" &&
                        Text(tags, "station") is not ("subway" or "light_rail" or "tram" or "monorail"),
                        natural == "tree" ? StreamTrees.KnownSpecies(Text(tags, "species"), Text(tags, "genus")) : StreamTreeSpecies.Unknown,
                        GroundEntrance(tags), Text(tags, "crossing"), Text(tags, "crossing:markings"),
                        Text(tags, "amenity") == "fuel" ? Text(tags, "brand") ?? Text(tags, "name") ?? Text(tags, "operator") ?? "" : null,
                        Text(tags, "public_transport") == "stop_position" && Text(tags, "bus") == "yes" || Text(tags, "highway") == "bus_stop",
                        Text(tags, "public_transport") == "stop_position" && Text(tags, "tram") == "yes" || Text(tags, "railway") == "tram_stop");
                }
                if (type == "way" && element.TryGetProperty("nodes", out var nodes))
                {
                    if (!memberWays.Contains(elementId) && Text(tags, "amenity") != "fuel" &&
                        !SceneTags.Any(key => Text(tags, key) != null)) continue;
                    ways.Add(new MapWay(elementId, nodes.EnumerateArray().Select(node => node.GetInt64()).ToArray(),
                        Tags(tags)));
                }
            }
            var center = id.Center;
            var size = elevation.GetProperty("size").GetSingle();
            var extentX = Number(elevation, "sizeX", size);
            var extentZ = Number(elevation, "sizeZ", size);
            if (!(extentX > 0 && extentZ > 0)) throw new InvalidDataException("Размер сетки высот повреждён.");
            var tile = new MapTile
            {
                Points = points, Ways = ways.ToArray(), Relations = relations.ToArray(), Sidewalks = ReadSidewalks(id),
                Heights = heights, Width = width,
                ExtentX = extentX, ExtentZ = extentZ,
                Center = Local(center.Lat, center.Lon) + new Vector3(Number(elevation, "offsetX", 0), 0, -Number(elevation, "offsetZ", 0))
            };
            if (parsed.Count >= RetainTiles) parsed.Remove(parsed.MinBy(r => r.Value.Used).Key);
            parsed[id] = (tile, ++sequence);
            return tile;
        }
    }

    private MapSidewalk[] ReadSidewalks(TileId id)
    {
        var entry = file.GetEntry($"sidewalks/15/{id.X}/{id.Y}.json");
        if (entry == null) return [];
        using var source = entry.Open();
        using var json = JsonDocument.Parse(source);
        return json.RootElement.EnumerateArray().Select(way => new MapSidewalk(
            way.GetProperty("id").GetInt64(), way.GetProperty("points").EnumerateArray()
                .Select(point => Local(point[0].GetDouble(), point[1].GetDouble())).ToArray(),
            Tags(way.GetProperty("tags")))).ToArray();
    }

    public void Dispose()
    {
        lock (file)
        {
            parsed.Clear();
            file.Dispose();
        }
    }

    private static string? GroundEntrance(JsonElement tags)
    {
        var entrance = Text(tags, "entrance");
        if (entrance == null && Text(tags, "building") == "entrance") entrance = "yes";
        if (entrance is not ("yes" or "main" or "staircase" or "home" or "shop" or "restaurant" or "service" or "exit" or "emergency")
            || Text(tags, "location") == "underground") return null;
        var level = Text(tags, "level");
        return level == null || level.Split(';', StringSplitOptions.TrimEntries)
            .Any(part => float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value == 0)
            ? entrance : null;
    }

    private static string? Text(JsonElement dict, string key) =>
        dict.ValueKind == JsonValueKind.Object && dict.TryGetProperty(key, out var value) ? value.GetString() : null;

    private static readonly string[] SceneTags = ["highway", "building", "building:part", "waterway", "natural", "landuse",
        "leisure", "railway", "barrier", "historic", "man_made", "place", "area:highway", "public_transport"];

    private static Dictionary<string, string> Tags(JsonElement tags) => tags.ValueKind == JsonValueKind.Object
        ? tags.EnumerateObject().ToDictionary(tag => tag.Name, tag => tag.Value.GetString() ?? "") : new();

    private static float Number(JsonElement dict, string key, float fallback) =>
        dict.TryGetProperty(key, out var value) ? value.GetSingle() : fallback;
}
