using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed class CityMapOverview
{
    internal sealed record Feature(int Kind, Vector2[] Points, Rect2 Bounds);
    private sealed record Data(int[][] Outlines, int[][] Lines);
    private readonly List<Feature> broad = [];
    private readonly Dictionary<Vector2I, List<Feature>> nearby = new();
    private const int CellSize = 2000;
    internal Vector2[][] Outlines { get; }

    private CityMapOverview(Data data)
    {
        Outlines = data.Outlines.Where(a => a.Length >= 6).Select(a => Decode(a, 0)).ToArray();
        foreach (var raw in data.Lines)
        {
            if (raw.Length < 5) continue;
            var points = Decode(raw, 1);
            var bounds = new Rect2(points[0], Vector2.Zero);
            foreach (var p in points) bounds = bounds.Expand(p);
            var feature = new Feature(raw[0], points, bounds.Grow(1));
            if (feature.Kind != 1) broad.Add(feature);
            var min = Key(bounds.Position);
            var max = Key(bounds.End);
            for (int x = min.X; x <= max.X; x++)
            for (int y = min.Y; y <= max.Y; y++)
            {
                var cell = new Vector2I(x, y);
                if (!nearby.TryGetValue(cell, out var bin)) nearby[cell] = bin = [];
                bin.Add(feature);
            }
        }
    }

    internal static CityMapOverview? Read()
    {
        using var file = FileAccess.Open(CityData.BasePath + "overview.json", FileAccess.ModeFlags.Read);
        if (file == null) return null;
        try
        {
            var data = JsonSerializer.Deserialize<Data>(file.GetAsText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return data is { Outlines: not null, Lines: not null } ? new CityMapOverview(data) : null;
        }
        catch (JsonException e)
        {
            GD.PushWarning("Не удалось прочитать обзорную карту. " + e.Message);
            return null;
        }
    }

    internal IEnumerable<Feature> Visible(Rect2 area, bool minor)
    {
        if (!minor)
        {
            foreach (var item in broad)
                if (item.Bounds.Intersects(area)) yield return item;
            yield break;
        }
        var min = Key(area.Position);
        var max = Key(area.End);
        var seen = new HashSet<Feature>();
        for (int x = min.X; x <= max.X; x++)
        for (int y = min.Y; y <= max.Y; y++)
            if (nearby.TryGetValue(new Vector2I(x, y), out var bin))
                foreach (var item in bin)
                    if (item.Bounds.Intersects(area) && seen.Add(item)) yield return item;
    }

    private static Vector2[] Decode(int[] xy, int offset)
    {
        var vertices = new Vector2[(xy.Length - offset) / 2];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vector2(xy[offset + i * 2], xy[offset + i * 2 + 1]);
        return vertices;
    }

    private static Vector2I Key(Vector2 p) => new(Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Y / CellSize));
}
