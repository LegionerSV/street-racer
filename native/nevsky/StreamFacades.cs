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
    private static readonly string[] WallColourTags =
        ["building:cladding:colour", "building:cladding:color", "facade:colour", "facade:color", "building:colour", "building:color", "colour", "color"];
    private static readonly Color[] PlasterPalette =
    [
        new("#e7debe"), new("#f0e4d0"), new("#c2bfb0"), new("#d8b8ac"), new("#e3be83"),
        new("#adb69e"), new("#b4c0c6"), new("#c3b9c9"), new("#bf9c87"), new("#d9c2a3")
    ];
    private static readonly Color[] BrickPalette = [new("#a4715e"), new("#b79f85"), new("#cfc7b8"), new("#bab2a7"), new("#ae9e82")];
    private static readonly Color[] StonePalette = [new("#b6b3ab"), new("#b39c8e"), new("#bbb1a8"), new("#b0a594")];
    private static readonly Color[] WoodPalette = [new("#706052"), new("#85552e"), new("#b9b779"), new("#725c58")];
    private static readonly Color[] ConcretePalette = [new("#969291"), new("#878e96"), new("#a59aa0"), new("#9c7c6a")];
    private const string Manezhny18 = "way/132212483";
    private const string Nevsky32To34 = "way/66925454";

    internal readonly record struct Profile(float Recess, float ProjectionScale, bool MasonryDetails,
        Color? Trim = null, Color? Sash = null)
    {
        internal const float GroundStoryScale = 1.18f;
        internal const float GroundSill = 1.15f;
    }

    internal static Profile WindowProfile(MapSurface facade, Color wall)
    {
        var (trim, sash) = facade switch
        {
            MapSurface.PlasterFacade => ("#e5dbc6", "#766c5b"),
            MapSurface.BrickFacade => ("#b0a698", "#57554d"),
            MapSurface.StoneFacade => ("#c8c0af", "#565650"),
            MapSurface.MarbleFacade => ("#dcd5c7", "#625c53"),
            _ => ("", "")
        };
        return trim.Length == 0 ? new Profile(.20f, 1, false) : new Profile(.33f, 1.60f, true,
            wall.Lerp(new Color(trim), .82f), wall.Lerp(new Color(sash), .88f));
    }

    internal static Color RefinedColour(MapSurface facade, Color wall, bool fromMap)
    {
        if (fromMap) return wall;
        return facade switch
        {
            MapSurface.PlasterFacade or MapSurface.BarePlasterFacade => wall.Lerp(new Color("#e0c397"), .12f),
            MapSurface.BrickFacade or MapSurface.BareBrickFacade => wall.Lerp(new Color("#b7a792"), .33f),
            MapSurface.StoneFacade or MapSurface.BareStoneFacade => wall.Lerp(new Color("#aaa397"), .30f),
            MapSurface.MarbleFacade or MapSurface.BareMarbleFacade => wall.Lerp(new Color("#b8b2a7"), .30f),
            _ => wall
        };
    }

    internal static bool RoofOnly(MapArea area) => area.Tag("building") == "roof" || area.Tag("building:part") == "roof";

    internal static Color OsmColour(string value, Color fallback) => ParseColour(value) ?? fallback;

    private static Color? ParseColour(string value, bool facade = false)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var invalid = new Color(0, 0, 0, 0);
        foreach (var paint in value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var name = paint.ToLowerInvariant().Replace("grey", "gray", StringComparison.Ordinal);
            if (facade && NamedPaint(name) is { } wall) return wall;
            var parsed = Color.FromString(name, invalid);
            if (parsed.A == 1) return parsed;
        }
        return null;
    }

    private static Color? NamedPaint(string name) => name switch
    {
        "red" or "#ff0000" or "#f00" => new Color("#a56d5c"),
        "firebrick" => new Color("#9a6253"),
        "green" or "lime" or "limegreen" or "springgreen" or "#00ff00" or "#0f0" or "#008000" => new Color("#9ca685"),
        "blue" or "deepskyblue" or "#0000ff" or "#00f" => new Color("#829eb2"),
        "yellow" or "#ffff00" or "#ff0" => new Color("#d9c17b"),
        "orange" or "orangered" => new Color("#c38d66"),
        "aqua" or "cyan" => new Color("#91b0ad"),
        "fuchsia" or "magenta" => new Color("#af879e"),
        _ => null
    };

    internal static Color? TaggedWallColour(MapArea area)
    {
        foreach (var tag in WallColourTags)
            if (ParseColour(area.Tag(tag), facade: true) is { } colour) return colour;
        return null;
    }

    internal static bool HasStoneBase(MapArea area) => area.Key == Manezhny18;

    internal static (string Material, Color Colour) WallFinish(MapArea area, MapArea? parent, float variation) =>
        WallFinish(area, parent, variation, out _);

    internal static (string Material, Color Colour) WallFinish(MapArea area, MapArea? parent, float variation, out bool fromMap)
    {
        var ownMaterial = VisibleMaterial(area, area.Tags.GetValueOrDefault("building:material", area.Tag("material")));
        var parentMaterial = parent == null ? "" : VisibleMaterial(parent,
            parent.Tags.GetValueOrDefault("building:material", parent.Tag("material")));
        var material = HasStoneBase(area) ? "brick" : ownMaterial.Length > 0 ? ownMaterial : parentMaterial;
        var explicitColour = TaggedWallColour(area);
        if (explicitColour == null && parent != null && (ownMaterial.Length == 0 || ownMaterial == parentMaterial))
            explicitColour = TaggedWallColour(parent);
        fromMap = explicitColour.HasValue;
        if (explicitColour is { } colour)
        {
            if ((parent ?? area).Tag("wikidata") == "Q2854543" && colour == new Color("#5ac4e2"))
                colour = new Color("#70a9c1");
            return (material, colour);
        }
        if (HasStoneBase(area)) return (material, new Color("#c7b08e"));
        if (area.Key == Nevsky32To34) return (material, new Color("#ded2a1"));
        if (material == "marble") return (material, new Color("#b4b1a9"));
        if (material is "glass" or "metal" or "steel") return (material, new Color("#9faeaf"));

        var palette = material switch
        {
            "brick" => BrickPalette,
            "stone" or "block" or "masonry" => StonePalette,
            "wood" or "timber" or "logs" => WoodPalette,
            "concrete" => ConcretePalette,
            _ => PlasterPalette
        };
        return (material, palette[Math.Clamp((int)(variation * palette.Length), 0, palette.Length - 1)]);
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
        "plaster" or "stucco" => windows ? MapSurface.PlasterFacade : MapSurface.BarePlasterFacade,
        "marble" => windows ? MapSurface.MarbleFacade : MapSurface.BareMarbleFacade,
        _ when material is "glass" or "metal" or "steel" || kind is "office" or "commercial" or "industrial" =>
            windows ? MapSurface.ModernFacade : MapSurface.BareModernFacade,
        _ => windows ? MapSurface.PlasterFacade : MapSurface.BarePlasterFacade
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
        MapSurface.PlasterFacade or MapSurface.BarePlasterFacade or MapSurface.PlasterRecessedFacade => "plaster",
        MapSurface.MarbleFacade or MapSurface.BareMarbleFacade or MapSurface.MarbleRecessedFacade => "marble",
        _ => null
    };

    internal static MapSurface Recessed(MapSurface windowed, string material) => windowed switch
    {
        MapSurface.BrickFacade => MapSurface.BrickRecessedFacade,
        MapSurface.MarbleFacade => MapSurface.MarbleRecessedFacade,
        MapSurface.ModernFacade => MapSurface.ModernRecessedFacade,
        MapSurface.WoodFacade => MapSurface.WoodRecessedFacade,
        _ when material is "stone" or "block" or "masonry" => MapSurface.StoneRecessedFacade,
        _ => MapSurface.PlasterRecessedFacade
    };

    internal static string VisibleMaterial(MapArea area, string fallback)
    {
        var cladding = area.Tag("building:cladding").Trim().ToLowerInvariant();
        return cladding is "brick" or "wood" or "timber" or "logs" or "stone" or "glass" or "metal" or "steel"
            or "block" or "masonry" or "concrete" or "plaster" or "stucco" or "marble" ? cladding : fallback.Trim().ToLowerInvariant();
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
