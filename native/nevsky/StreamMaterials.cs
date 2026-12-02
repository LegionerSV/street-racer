using System.Collections.Generic;
using Godot;

internal enum CityFinish
{
    Granite, Concrete, Gravel, Terrain, Sett, Slabs, Tile, Seam, Slate, Felt,
    Bronze, SolidStone, Plaster, Iron, Timber, Copper, Gold, Plain
}

internal sealed class StreamMaterials
{
    private readonly Dictionary<(CityFinish Finish, Color Color, bool Colored, bool Shore), ShaderMaterial> materials = new();
    private Shader? surfaceShader;
    private float detail = 1;

    internal void SetQuality(int quality)
    {
        detail = quality switch { 0 => 1, 1 => .82f, 2 => .59f, _ => .37f };
        foreach (var material in materials.Values) material.SetShaderParameter("detail", detail);
    }

    internal ShaderMaterial Surface(CityFinish finish, Color color, bool colored = false, bool shore = false)
    {
        var key = (finish, color, colored, shore);
        if (materials.TryGetValue(key, out var material)) return material;
        surfaceShader ??= GD.Load<Shader>("res://CitySurface.gdshader");
        material = new ShaderMaterial { Shader = surfaceShader };
        material.SetShaderParameter("finish", (int)finish);
        material.SetShaderParameter("base_color", color);
        material.SetShaderParameter("vertex_colors", colored);
        material.SetShaderParameter("waterline", shore);
        material.SetShaderParameter("detail", detail);
        materials.Add(key, material);
        return material;
    }

    internal static CityFinish? Finish(MapSurface surface) => surface switch
    {
        MapSurface.Quay or MapSurface.Curb or MapSurface.BridgeStone => CityFinish.Granite,
        MapSurface.Terrain => CityFinish.Terrain,
        MapSurface.Buildings => CityFinish.Plain,
        MapSurface.Sett => CityFinish.Sett,
        MapSurface.Sidewalk or MapSurface.PavingSlab or MapSurface.Platform => CityFinish.Slabs,
        MapSurface.Paved or MapSurface.Structures => CityFinish.Concrete,
        MapSurface.Ballast => CityFinish.Gravel,
        MapSurface.Rail or MapSurface.BridgeIron or MapSurface.Wagons or MapSurface.Vessels => CityFinish.Iron,
        MapSurface.Sleepers => CityFinish.Timber,
        MapSurface.RoofTile => CityFinish.Tile,
        MapSurface.RoofSeam => CityFinish.Seam,
        MapSurface.RoofSlate => CityFinish.Slate,
        MapSurface.RoofFelt => CityFinish.Felt,
        MapSurface.RoofCopper => CityFinish.Copper,
        MapSurface.RoofGold => CityFinish.Gold,
        MapSurface.MonumentBronze => CityFinish.Bronze,
        MapSurface.RoofStone or MapSurface.MonumentStone => CityFinish.SolidStone,
        MapSurface.RoofPlaster or MapSurface.MonumentPlaster => CityFinish.Plaster,
        _ => null
    };

    internal static MapSurface Roof(MapArea area) => area.Tag("roof:material").Trim().ToLowerInvariant() switch
    {
        "roof_tiles" or "tiles" or "terracotta" => MapSurface.RoofTile,
        "zinc" or "metal" or "steel" or "tin" => MapSurface.RoofSeam,
        "copper" => MapSurface.RoofCopper,
        "gold" or "gilded" => MapSurface.RoofGold,
        "slate" => MapSurface.RoofSlate,
        "tar_paper" or "bitumen" or "asphalt" => MapSurface.RoofFelt,
        "stone" or "granite" => MapSurface.RoofStone,
        "plaster" or "stucco" => MapSurface.RoofPlaster,
        _ => MapSurface.Buildings
    };

    internal static MapSurface Paving(string surface) => surface.Trim().ToLowerInvariant() switch
    {
        "sett" or "cobblestone" or "unhewn_cobblestone" => MapSurface.Sett,
        "paving_stones" or "concrete:plates" => MapSurface.PavingSlab,
        _ => MapSurface.Paved
    };

    internal static MapSurface Monument(string material) => material switch
    {
        "metal" or "bronze" or "copper" => MapSurface.MonumentBronze,
        "plaster" or "stucco" => MapSurface.MonumentPlaster,
        _ => MapSurface.MonumentStone
    };

    internal static bool IsRoof(MapSurface surface) => surface is MapSurface.RoofTile or MapSurface.RoofSeam or
        MapSurface.RoofSlate or MapSurface.RoofFelt or MapSurface.RoofCopper or MapSurface.RoofGold or
        MapSurface.RoofStone or MapSurface.RoofPlaster;
}
