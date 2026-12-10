using Godot;
using Godot.Collections;

internal sealed class StreamScene
{
    internal StreamMaterials Finishes { get; } = new();
    private readonly System.Collections.Generic.Dictionary<(MapSurface Surface, bool Colored, bool PalaceRiver), Material> materials = new();
    private readonly System.Collections.Generic.Dictionary<(Color Color, bool VertexColors), ShaderMaterial> asphalt = new();
    private Texture2D[]? roadTextures;
    private float wetness;
    private float rain;
    private float windowLight;
    private ShaderMaterial? water;
    private ShaderMaterial? palaceWater;
    private float waterDetail = 1;
    private Color waterSky = new(.41f, .56f, .60f);
    private float waterSkyEnergy = 1;

    internal bool HasPalaceWater => palaceWater != null;

    internal void SetWindowLight(float value)
    {
        if (Mathf.IsEqualApprox(windowLight, value)) return;
        windowLight = value;
        foreach (var (key, material) in materials)
            if (key.Surface == MapSurface.FacadeGlass)
                ((ShaderMaterial)material).SetShaderParameter("night", value);
    }

    internal void SetRiverReflection(Texture2D? texture)
    {
        if (palaceWater == null) return;
        if (texture != null) palaceWater.SetShaderParameter("river_reflection", texture);
        palaceWater.SetShaderParameter("has_river_reflection", texture != null);
    }

    internal void SetWaterQuality(int quality)
    {
        waterDetail = quality switch { 0 => 1, 1 => .82f, 2 => .59f, _ => .37f };
        water?.SetShaderParameter("detail", waterDetail);
        palaceWater?.SetShaderParameter("detail", waterDetail);
    }

    internal void SetWaterLight(Color horizon, float energy)
    {
        if (waterSky.IsEqualApprox(horizon) && Mathf.IsEqualApprox(waterSkyEnergy, energy)) return;
        waterSky = horizon;
        waterSkyEnergy = energy;
        water?.SetShaderParameter("reflected_sky", horizon);
        water?.SetShaderParameter("sky_energy", energy);
        palaceWater?.SetShaderParameter("reflected_sky", horizon);
        palaceWater?.SetShaderParameter("sky_energy", energy);
    }

    private ShaderMaterial Water(bool palaceRiver)
    {
        var existing = palaceRiver ? palaceWater : water;
        if (existing != null) return existing;
        var material = new ShaderMaterial { Shader = GD.Load<Shader>(palaceRiver
            ? "res://PalaceRiver.gdshader" : "res://CityWater.gdshader") };
        material.SetShaderParameter("detail", waterDetail);
        material.SetShaderParameter("reflected_sky", waterSky);
        material.SetShaderParameter("sky_energy", waterSkyEnergy);
        material.SetShaderParameter("rain", rain);
        if (palaceRiver) palaceWater = material;
        else water = material;
        return material;
    }

    internal void SetRoadWetness(float value, float rainAmount)
    {
        if (Mathf.IsEqualApprox(wetness, value) && Mathf.IsEqualApprox(rain, rainAmount)) return;
        wetness = value;
        if (!Mathf.IsEqualApprox(rain, rainAmount))
        {
            water?.SetShaderParameter("rain", rainAmount);
            palaceWater?.SetShaderParameter("rain", rainAmount);
        }
        rain = rainAmount;
        foreach (var material in asphalt.Values) SetAsphaltWeather(material);
    }

    private void SetAsphaltWeather(ShaderMaterial material)
    {
        material.SetShaderParameter("wetness", wetness);
        material.SetShaderParameter("rain", rain);
    }

    private ShaderMaterial Asphalt(Color color, bool vertexColors)
    {
        if (asphalt.TryGetValue((color, vertexColors), out var material)) return material;
        material = new ShaderMaterial { Shader = GD.Load<Shader>("res://WetAsphalt.gdshader") };
        material.SetShaderParameter("base_color", color);
        material.SetShaderParameter("vertex_colors", vertexColors);
        roadTextures ??= [GD.Load<Texture2D>("res://assets/surfaces/asphalt-main.jpg"),
            GD.Load<Texture2D>("res://assets/surfaces/asphalt-main-data.png"),
            GD.Load<Texture2D>("res://assets/surfaces/asphalt-local-data.png")];
        material.SetShaderParameter("main_color", roadTextures[0]);
        material.SetShaderParameter("main_data", roadTextures[1]);
        material.SetShaderParameter("local_data", roadTextures[2]);
        SetAsphaltWeather(material);
        asphalt.Add((color, vertexColors), material);
        return material;
    }

    internal static ArrayMesh UploadSurface(SurfaceData data, ArrayMesh? mesh = null)
    {
        using var props = new Array();
        props.Resize((int)Mesh.ArrayType.Max);
        Set(Mesh.ArrayType.Vertex, data.Vertices);
        Set(Mesh.ArrayType.Normal, data.Normals);
        if (data.Colors != null) Set(Mesh.ArrayType.Color, data.Colors);
        if (data.UV != null) Set(Mesh.ArrayType.TexUV, data.UV);
        if (data.Indices != null) Set(Mesh.ArrayType.Index, data.Indices);
        mesh ??= new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, props);
        return mesh;

        void Set(Mesh.ArrayType type, Variant value)
        {
            using (value) props[(int)type] = value;
        }
    }

    internal StaticBody3D? AddSurface(Node3D node, MapSurface surface, SurfaceData data, bool palaceRiver = false)
    {
        if (surface == MapSurface.TreeTrunks) return AddCollision(node, "TreeCollision", data, true);
        if (surface == MapSurface.PalaceCollision) return AddCollision(node, "WinterPalaceCollision", data, true);
        var texture = StreamFacades.Texture(surface);
        var layer = surface switch
        {
            MapSurface.Terrain => ("terrain", new Color("#768374"), true),
            MapSurface.TreeGroundShade => ("TreeGroundShade", Colors.White, false),
            MapSurface.Road => ("road", new Color("#777d80"), true),
            MapSurface.Junction => ("junction", new Color("#777d80"), true),
            MapSurface.Sidewalk => ("sidewalk", new Color("#999994"), true),
            MapSurface.BridgeSidewalk => ("bridge-sidewalk", new Color("#999994"), true),
            MapSurface.BridgeSidewalkPaved => ("bridge-sidewalk-paved", new Color("#858178"), true),
            MapSurface.BridgeSidewalkSett => ("bridge-sidewalk-sett", new Color("#918478"), true),
            MapSurface.BridgeSidewalkSlab => ("bridge-sidewalk-slab", new Color("#a7a29a"), true),
            MapSurface.Markings => ("markings", new Color("#dbdbcc"), false),
            MapSurface.RoadSigns => ("road-signs", Colors.White, false),
            MapSurface.FuelStation => ("fuel-station", Colors.White, true),
            MapSurface.Buildings => ("buildings", new Color("#ada99b"), true),
            MapSurface.Water => ("water", new Color("#36697a"), false),
            MapSurface.Quay => ("quay", new Color("#757069"), true),
            MapSurface.PalacePaving => ("palace-paving", Colors.White, true),
            MapSurface.PalaceQuay => ("palace-quay", Colors.White, true),
            MapSurface.PalaceSlabs => ("palace-slabs", Colors.White, true),
            MapSurface.Paved => ("paved", new Color("#858178"), true),
            MapSurface.Platform => ("platforms", new Color("#77736c"), true),
            MapSurface.Structures => ("structures", new Color("#a29b8b"), true),
            MapSurface.BridgeStone => ("structures-stone", new Color("#989185"), true),
            MapSurface.BridgeIron => ("structures-iron", new Color("#56615e"), true),
            MapSurface.Sleepers => ("sleepers", new Color("#554b41"), false),
            MapSurface.Ballast => ("ballast", new Color("#756c60"), false),
            MapSurface.RailEmbankment => ("rail-embankment", new Color("#696653"), true),
            MapSurface.BuildingPassage => ("building-passage", new Color("#ada99b"), true),
            MapSurface.Curb => ("curbs", new Color("#a99e91"), false),
            MapSurface.RoadShoulder => ("shoulder", new Color("#80796d"), false),
            MapSurface.Sett => ("paved-sett", new Color("#918478"), true),
            MapSurface.PavingSlab => ("paved-slab", new Color("#a7a29a"), true),
            MapSurface.MonumentBronze or MapSurface.MonumentPlaster or MapSurface.MonumentStone or MapSurface.MonumentMarble =>
                ("monument-" + surface, new Color("#a59789"), true),
            MapSurface.GateInscription => ("gate-inscription", new Color("#c9a464"), false),
            MapSurface.NarvaInscription => ("narva-inscription", new Color("#c5a666"), false),
            MapSurface.Wagons => ("parkedWagons", new Color("#674436"), true),
            MapSurface.Vessels => ("ships", new Color("#575d62"), true),
            MapSurface.FacadeTrim => ("facadeTrim", Colors.White, false),
            MapSurface.FacadeWindowTrim => ("facadeWindowTrim", Colors.White, false),
            MapSurface.FacadeGlass => ("facadeGlass", Colors.White, false),
            MapSurface.LakhtaGlazing => ("lakhta-glass", Colors.White, false),
            MapSurface.LandmarkGlazing => ("landmark-glazing", new Color(.41f, .54f, .55f, .64f), false),
            MapSurface.FacadeArchitecture => ("facadeArchitecture", Colors.White, false),
            _ when StreamMaterials.IsRoof(surface) => ("buildings-" + surface, new Color("#ada99b"), true),
            _ when texture != null => ("facade-" + texture, Colors.White, true),
            _ => ("rail", new Color("#51565a"), false)
        };
        var mesh = UploadSurface(data);
        var glazing = surface is MapSurface.FacadeGlass or MapSurface.LandmarkGlazing or MapSurface.LakhtaGlazing;
        var surfaceKey = (surface, data.Colors != null, palaceRiver);
        if (!materials.TryGetValue(surfaceKey, out var mat))
        {
            var color = data.Colors == null ? layer.Item2 : Colors.White;
            if (surface == MapSurface.TreeGroundShade) mat = GroundShade();
            else if (surface == MapSurface.FacadeGlass)
            {
                var windows = new ShaderMaterial { Shader = GD.Load<Shader>("res://StreetWindow.gdshader") };
                windows.SetShaderParameter("night", windowLight);
                mat = windows;
            }
            else if (surface is MapSurface.Road or MapSurface.Junction) mat = Asphalt(color, data.Colors != null);
            else if (surface == MapSurface.Water) mat = Water(palaceRiver);
            else if (surface is MapSurface.PalacePaving or MapSurface.PalaceQuay or MapSurface.PalaceSlabs)
                mat = PalaceSurface(surface);
            else if (StreamMaterials.Finish(surface) is { } finish)
                mat = Finishes.Surface(finish, color, data.Colors != null, surface == MapSurface.Quay, surface switch
                {
                    MapSurface.BrickFacade => "brick",
                    MapSurface.StoneFacade or MapSurface.PlasterFacade or MapSurface.MarbleFacade => "stone",
                    _ => null
                });
            else
            {
                var baseMaterial = Material(color);
                baseMaterial.VertexColorUseAsAlbedo = data.Colors != null;
                baseMaterial.VertexColorIsSrgb = data.Colors != null;
                if (texture != null)
                {
                    baseMaterial.AlbedoTexture = GD.Load<Texture2D>(texture == "plaster"
                        ? "res://assets/facades/plaster.tres" : $"res://assets/facades/{texture}.png");
                    baseMaterial.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
                }
                if (data.CollisionVertices != null)
                    baseMaterial.Roughness = texture switch { "bare-brick" => .94f, "bare-modern" => .66f, _ => .86f };
                if (glazing)
                {
                    baseMaterial.Roughness = .2f;
                    baseMaterial.Metallic = .25f;
                }
                if (surface == MapSurface.LandmarkGlazing)
                    baseMaterial.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                if (surface is MapSurface.GateInscription or MapSurface.NarvaInscription)
                {
                    var path = surface == MapSurface.GateInscription ? MoscowGateArt.LetteringPath : NarvaGateArt.LetteringPath;
                    if (GD.Load<Texture2D>(path) is not { } lettering) return null;
                    baseMaterial.AlbedoTexture = lettering;
                    baseMaterial.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
                    baseMaterial.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                    baseMaterial.AlphaScissorThreshold = .25f;
                    baseMaterial.Metallic = .48f;
                    baseMaterial.Roughness = .46f;
                }
                mat = baseMaterial;
            }
            materials[surfaceKey] = mat;
        }
        var detailedStructure = StreamMaterials.IsRoof(surface) || surface is MapSurface.BridgeStone or MapSurface.BridgeIron or
            MapSurface.RailEmbankment or MapSurface.BuildingPassage or MapSurface.FuelStation or MapSurface.MonumentStone or MapSurface.MonumentPlaster or
            MapSurface.MonumentPlaster or MapSurface.MonumentBronze or MapSurface.MonumentMarble;
        var visual = new MeshInstance3D
        {
            Name = palaceRiver ? "palace-river" : layer.Item1, Mesh = mesh, MaterialOverride = mat,
            Layers = (layer.Item3 ? 1u | StreetWeatherEffects.RainOccluderLayer : 1u) |
                (glazing ? StreetReflections.BuildingGlassLayer : 0) |
                (surface == MapSurface.PalaceQuay ? PalaceSite.ReflectionLayer : 0),
            CastShadow = texture != null || detailedStructure || surface is MapSurface.Buildings or MapSurface.Structures or MapSurface.Wagons or
                MapSurface.Vessels or MapSurface.FacadeTrim or MapSurface.FacadeWindowTrim or MapSurface.FacadeArchitecture or MapSurface.LakhtaGlazing or
                MapSurface.Quay or MapSurface.PalaceQuay
                ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
        };
        node.AddChild(visual);
        if (!layer.Item3) return null;
        return AddCollision(visual, "Collision", data,
            texture != null || detailedStructure || surface is MapSurface.Buildings or MapSurface.Structures or MapSurface.Platform or MapSurface.Wagons or
                MapSurface.Vessels or MapSurface.Quay or MapSurface.PalaceQuay,
            road: surface is MapSurface.Road or MapSurface.Junction);
    }

    private static StandardMaterial3D GroundShade() => new()
    {
        AlbedoTexture = new GradientTexture2D
        {
            Width = 32, Height = 32, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f),
            Gradient = new Gradient
            {
                Offsets = [0, .35f, 1],
                Colors = [new Color(0, 0, 0, .36f), new Color(0, 0, 0, .22f), new Color(0, 0, 0, 0)]
            }
        },
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha
    };

    private static ShaderMaterial PalaceSurface(MapSurface surface)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://PalaceSurface.gdshader") };
        material.SetShaderParameter("finish", surface == MapSurface.PalacePaving ? 0 : surface == MapSurface.PalaceQuay ? 1 : 2);
        if (surface == MapSurface.PalacePaving)
            foreach (var channel in new[] { "albedo", "normal", "roughness" })
                material.SetShaderParameter($"paving_{channel}",
                    GD.Load<Texture2D>($"res://assets/landmarks/palace-surface/paving-{channel}.jpg"));
        return material;
    }

    private static StaticBody3D AddCollision(Node3D root, string name, SurfaceData data, bool doubleSided, bool road = false)
    {
        using var shape = new ConcavePolygonShape3D { BackfaceCollision = doubleSided };
        shape.SetFaces(data.CollisionVertices ?? data.Vertices);
        StaticBody3D body = road && data.UV != null ? new RoadSurfaceCollider { Mesh = new RoadSurfaceMesh(data) } : new StaticBody3D();
        body.Name = name;
        body.CollisionLayer = 0;
        body.AddChild(new CollisionShape3D { Shape = shape });
        root.AddChild(body);
        return body;
    }

    private static StandardMaterial3D Material(Color color) =>
        new() { AlbedoColor = color, Roughness = .88f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
}
