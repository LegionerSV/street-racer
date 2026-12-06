using System.Collections.Generic;
using Godot;

internal enum CityFinish
{
    Granite, Concrete, Gravel, Terrain, Sett, Slabs, Tile, Seam, Slate, Felt,
    Bronze, SolidStone, Plaster, Iron, Timber, Copper, Gold, Plain, FacadePlaster, FacadeBrick, FacadeStone, FacadeMarble
}

internal sealed class StreamMaterials
{
    private readonly Dictionary<(CityFinish Finish, Color Color, bool Colored, bool Shore, string? WindowAtlas), ShaderMaterial> materials = new();
    private Shader? surfaceShader;
    private readonly Dictionary<CityFinish, (Texture2D Color, Texture2D Data)> scans = new();
    private float detail = 1;

    internal void SetQuality(int quality)
    {
        detail = quality switch { 0 => 1, 1 => .82f, 2 => .59f, _ => .37f };
        foreach (var material in materials.Values) material.SetShaderParameter("detail", detail);
    }

    internal ShaderMaterial Surface(CityFinish finish, Color color, bool colored = false, bool shore = false, string? windowAtlas = null)
    {
        var key = (finish, color, colored, shore, windowAtlas);
        if (materials.TryGetValue(key, out var material)) return material;
        surfaceShader ??= GD.Load<Shader>("res://CitySurface.gdshader");
        material = new ShaderMaterial { Shader = surfaceShader };
        material.SetShaderParameter("finish", (int)finish);
        material.SetShaderParameter("base_color", color);
        material.SetShaderParameter("vertex_colors", colored);
        material.SetShaderParameter("waterline", shore);
        material.SetShaderParameter("detail", detail);
        if (windowAtlas != null)
        {
            material.SetShaderParameter("painted_windows", true);
            material.SetShaderParameter("window_atlas", GD.Load<Texture2D>($"res://assets/facades/{windowAtlas}.png"));
        }
        var name = finish switch
        {
            CityFinish.Terrain => "street-grass",
            CityFinish.FacadePlaster => "facade-plaster",
            CityFinish.FacadeBrick => "facade-brick",
            CityFinish.FacadeStone => "facade-stone",
            CityFinish.FacadeMarble => "facade-marble",
            _ => null
        };
        if (name != null)
        {
            if (!scans.TryGetValue(finish, out var scan))
            {
                scan = (GD.Load<Texture2D>($"res://assets/surfaces/{name}.jpg"),
                    GD.Load<Texture2D>($"res://assets/surfaces/{name}-data.png"));
                scans.Add(finish, scan);
            }
            material.SetShaderParameter("scan_color", scan.Color);
            material.SetShaderParameter("scan_data", scan.Data);
        }
        materials.Add(key, material);
        return material;
    }

    internal static CityFinish? Finish(MapSurface surface) => surface switch
    {
        MapSurface.Quay or MapSurface.Curb or MapSurface.BridgeStone => CityFinish.Granite,
        MapSurface.Terrain => CityFinish.Terrain,
        MapSurface.Buildings => CityFinish.Plain,
        MapSurface.Sett or MapSurface.BridgeSidewalkSett => CityFinish.Sett,
        MapSurface.Sidewalk or MapSurface.PavingSlab or MapSurface.Platform or
            MapSurface.BridgeSidewalk or MapSurface.BridgeSidewalkSlab => CityFinish.Slabs,
        MapSurface.Paved or MapSurface.Structures or MapSurface.BridgeSidewalkPaved => CityFinish.Concrete,
        MapSurface.Ballast or MapSurface.RoadShoulder => CityFinish.Gravel,
        MapSurface.PlasterFacade or MapSurface.BarePlasterFacade or MapSurface.PlasterRecessedFacade or
            MapSurface.MonumentPlaster => CityFinish.FacadePlaster,
        MapSurface.BrickFacade or MapSurface.BareBrickFacade or MapSurface.BrickRecessedFacade => CityFinish.FacadeBrick,
        MapSurface.StoneFacade or MapSurface.BareStoneFacade or MapSurface.StoneRecessedFacade => CityFinish.FacadeStone,
        MapSurface.MarbleFacade or MapSurface.BareMarbleFacade or MapSurface.MarbleRecessedFacade or
            MapSurface.MonumentMarble => CityFinish.FacadeMarble,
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
        MapSurface.RoofPlaster => CityFinish.Plaster,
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
