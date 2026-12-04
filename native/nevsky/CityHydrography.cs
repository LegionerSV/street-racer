using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record CityHydrography(MapArea[] Sea, MapArea[] Rivers)
{
    private sealed record Source(double[][][][]? Sea, double[][][][]? Rivers);

    internal static CityHydrography Read(Func<double, double, Vector3> project)
    {
        using var file = FileAccess.Open("res://assets/water/petersburg-hydrography.json", FileAccess.ModeFlags.Read);
        if (file == null) return new CityHydrography([], []);
        try
        {
            var data = JsonSerializer.Deserialize<Source>(file.GetAsText(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new CityHydrography(Decode(data?.Sea, "sea"), Decode(data?.Rivers, "river"));
        }
        catch (JsonException error)
        {
            GD.PushWarning("Не удалось прочитать карту водоёмов. " + error.Message);
            return new CityHydrography([], []);
        }

        MapArea[] Decode(double[][][][]? polygons, string kind)
        {
            if (polygons == null) return [];
            var tags = new Dictionary<string, string> { ["natural"] = "water", ["water"] = kind };
            return polygons.Where(polygon => polygon is { Length: > 0 } && polygon.All(ValidRing))
                .Select((polygon, index) => new MapArea($"hydrography/{kind}/{index}", -1 - index, tags,
                    Ring(polygon[0]), polygon.Skip(1).Select(Ring).ToArray())).ToArray();
        }

        static bool ValidRing(double[][] ring) => ring is { Length: >= 3 } &&
            ring.All(p => p is [>= -180 and <= 180, >= -90 and <= 90]);
        Vector3[] Ring(double[][] ring) => ring.Select(p => project(p[1], p[0])).ToArray();
    }
}
