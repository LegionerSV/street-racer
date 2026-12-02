using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;

internal enum StreamFacadeMode { Flat, Recessed, Architecture }

internal static class StreamFacades
{
    private static readonly Regex SolidPart = new(
        @"^(abacus|architrav|baraban|base|column|cornice|cross|dome|pedestal|pediment|plinth|portico|pylon|roof|rotunda|spire|steps?|stilobate|stylobate|wall)",
        RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Bearing =
        ["apartments", "commercial", "dormitory", "hotel", "house", "hospital", "office", "residential", "retail", "school"];

    internal static bool RoofOnly(MapArea area) => area.Tag("building") == "roof" || area.Tag("building:part") == "roof";

    internal static Color OsmColour(string value, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var invalid = new Color(0, 0, 0, 0);
        foreach (var paint in value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parsed = Color.FromString(paint, invalid);
            if (parsed != invalid) return parsed;
        }
        return fallback;
    }

    internal static Color RoofColour(MapArea area, Color wall)
    {
        var material = area.Tag("roof:material") switch
        {
            "gold" or "gilded" => new Color("#bf9b49"),
            "copper" => new Color("#638b82"),
            "zinc" or "metal" or "steel" or "tin" => new Color("#81898a"),
            "slate" => new Color("#676a72"),
            "roof_tiles" or "tiles" or "terracotta" => new Color("#975c48"),
            "tar_paper" or "bitumen" or "asphalt" => new Color("#41474a"),
            _ => wall.Darkened(.23f)
        };
        return OsmColour(area.Tag("roof:colour"), material);
    }

    internal static bool IsMonument(MapArea area, MapArea? parent = null)
    {
        var building = area.Tag("building");
        if (building is "monument" or "memorial" or "column" or "obelisk") return true;
        if (building is not ("" or "yes" or "tower" or "triumphal_arch")) return false;
        var historic = area.Tag("historic");
        var kind = area.Tag("man_made");
        return historic == "monument" || historic == "memorial" &&
            area.Tag("memorial") is "statue" or "bust" or "sculpture" or "stele" or "obelisk" or "stone" or "cross" ||
            kind == "obelisk" || kind == "beacon" && area.Tag("building:parts") == "vertical" ||
            parent != null && IsMonument(parent);
    }

    internal static bool HasWindows(MapArea area, MapArea? parent = null)
    {
        var values = new[] { area.Tag("window"), area.Tag("windows"), area.Tag("building:windows") }
            .Select(v => v.Trim().ToLowerInvariant()).Where(v => v.Length != 0).ToArray();
        if (values.Any(v => v is "no" or "false" or "0" or "none")) return false;
        var kind = area.Tag("building");
        var part = area.Tag("building:part");
        if (kind is "bridge" or "bunker" or "carport" or "roof" or "shelter" or "storage_tank" or "triumphal_arch" or "ventilation_kiosk" or "wall" ||
            area.Tag("historic") is "citywalls" or "city_wall" || area.Tag("barrier") is "city_wall" or "wall" ||
            SolidPart.IsMatch(part)) return false;
        if (IsMonument(area, parent))
            return values.Any(v => v is "yes" or "true" ||
                int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0);
        if ((kind == "service" || area.Tag("man_made") is "tower" or "water_tower" or "lighthouse") && values.Length == 0)
            return false;
        return part != "yes" || values.Length > 0 || Bearing.Contains(kind.Length == 0 ? parent?.Tag("building") ?? "" : kind);
    }

    internal static MapSurface Surface(string material, string kind, bool windows) => material switch
    {
        "brick" => windows ? MapSurface.BrickFacade : MapSurface.BareBrickFacade,
        "wood" or "timber" or "logs" => windows ? MapSurface.WoodFacade : MapSurface.BareWoodFacade,
        "stone" or "block" or "masonry" => windows ? MapSurface.StoneFacade : MapSurface.BareStoneFacade,
        "plaster" or "stucco" => windows ? MapSurface.StoneFacade : MapSurface.BarePlasterFacade,
        _ when material is "glass" or "metal" or "steel" || kind is "office" or "commercial" or "industrial" =>
            windows ? MapSurface.ModernFacade : MapSurface.BareModernFacade,
        _ => windows ? MapSurface.StoneFacade : MapSurface.BareStoneFacade
    };

    internal static string? Texture(MapSurface surface) => surface switch
    {
        MapSurface.BrickFacade => "brick",
        MapSurface.StoneFacade => "stone",
        MapSurface.ModernFacade => "modern",
        MapSurface.WoodFacade => "wood",
        MapSurface.BareBrickFacade or MapSurface.BrickRecessedFacade => "bare-brick",
        MapSurface.BareStoneFacade or MapSurface.StoneRecessedFacade => "bare-stone",
        MapSurface.BareModernFacade or MapSurface.ModernRecessedFacade => "bare-modern",
        MapSurface.BareWoodFacade or MapSurface.WoodRecessedFacade => "bare-wood",
        MapSurface.BarePlasterFacade or MapSurface.PlasterRecessedFacade => "plaster",
        _ => null
    };

    internal static MapSurface Recessed(MapSurface windowed, string material) => windowed switch
    {
        MapSurface.BrickFacade => MapSurface.BrickRecessedFacade,
        MapSurface.ModernFacade => MapSurface.ModernRecessedFacade,
        MapSurface.WoodFacade => MapSurface.WoodRecessedFacade,
        _ when material is "stone" or "block" or "masonry" => MapSurface.StoneRecessedFacade,
        _ => MapSurface.PlasterRecessedFacade
    };

    internal static string VisibleMaterial(MapArea area, string fallback)
    {
        var cladding = area.Tag("building:cladding");
        return cladding is "brick" or "wood" or "timber" or "logs" or "stone" or "glass" or "metal" or "steel"
            or "block" or "masonry" or "concrete" or "plaster" or "stucco" ? cladding : fallback;
    }

    internal static bool HasClassicalDetails(MapArea area, MapArea? parent)
    {
        var value = area.Tags.GetValueOrDefault("building:architecture", parent?.Tag("building:architecture") ?? "");
        var primary = value.Split(';', 2)[0].Trim().ToLowerInvariant();
        return primary is "stalinist_neoclassicism" or "stalinist neoclassicism" or "classicism" or "neoclassicism" or "empire";
    }

    internal static void AddWall(MeshTriangles mesh, Vector3 a, Vector3 b, float bottom, float topA, float topB,
        float distanceA, float distanceB, float floor, float floorHeight, StreamBuildingCuts? cuts = null)
    {
        if (topA <= bottom + .001f && topB <= bottom + .001f) return;
        List<Vector3> polygon = [a with { Y = bottom }, b with { Y = bottom }, b with { Y = topB }, a with { Y = topA }];
        if (cuts != null) cuts.Draw(mesh, polygon, uv: Uv);
        else mesh.Polygon(polygon, false, Uv);

        Vector2 Uv(Vector3 point)
        {
            var edge = new Vector2(b.X - a.X, b.Z - a.Z);
            var t = new Vector2(point.X - a.X, point.Z - a.Z).Dot(edge) / edge.LengthSquared();
            return new Vector2(Mathf.Lerp(distanceA, distanceB, t) / 7.2f, (point.Y - floor) / (2 * floorHeight));
        }
    }

    internal static void AddTrim(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 outside, float low, float high, Color tone,
        StreamBuildingCuts cuts)
    {
        if (high - low < .01f) return;
        var start = a with { Y = high };
        var end = b with { Y = high };
        var lowerA = (a with { Y = low }) + outside;
        var lowerB = (b with { Y = low }) + outside;
        var upperA = start + outside;
        var upperB = end + outside;
        mesh.Paint(tone);
        cuts.Draw(mesh, [lowerA, lowerB, upperB, upperA]);
        cuts.Draw(mesh, [start, upperA, upperB, end], true);
    }
}
