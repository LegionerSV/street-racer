using Godot;
using Godot.Collections;

internal sealed class StreamScene
{
    internal StreamMaterials Finishes { get; } = new();
    private readonly System.Collections.Generic.Dictionary<(MapSurface Surface, bool Colored), Material> materials = new();
    private readonly System.Collections.Generic.Dictionary<(Color Color, bool VertexColors), ShaderMaterial> asphalt = new();
    private float wetness;
    private float rain;
    private ShaderMaterial? water;
    private float waterDetail = 1;
    private Color waterSky = new(.41f, .56f, .60f);
    private float waterSkyEnergy = 1;

    internal void SetWaterQuality(int quality)
    {
        waterDetail = quality switch { 0 => 1, 1 => .82f, 2 => .59f, _ => .37f };
        water?.SetShaderParameter("detail", waterDetail);
    }

    internal void SetWaterLight(Color horizon, float energy)
    {
        waterSky = horizon;
        waterSkyEnergy = energy;
        water?.SetShaderParameter("reflected_sky", horizon);
        water?.SetShaderParameter("sky_energy", energy);
    }

    private ShaderMaterial Water()
    {
        if (water != null) return water;
        water = new ShaderMaterial { Shader = GD.Load<Shader>("res://CityWater.gdshader") };
        water.SetShaderParameter("detail", waterDetail);
        water.SetShaderParameter("reflected_sky", waterSky);
        water.SetShaderParameter("sky_energy", waterSkyEnergy);
        return water;
    }

    internal void SetRoadWetness(float value, float rainAmount)
    {
        if (Mathf.IsEqualApprox(wetness, value) && Mathf.IsEqualApprox(rain, rainAmount)) return;
        wetness = value;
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
        SetAsphaltWeather(material);
        asphalt.Add((color, vertexColors), material);
        return material;
    }

    internal StaticBody3D? AddSurface(Node3D node, MapSurface surface, SurfaceData data)
    {
        if (surface == MapSurface.TreeTrunks) return AddCollision(node, "TreeCollision", data, true);
        var texture = StreamFacades.Texture(surface);
        var layer = surface switch
        {
            MapSurface.Terrain => ("terrain", new Color("#768374"), true),
            MapSurface.Road => ("road", new Color("#777d80"), true),
            MapSurface.Junction => ("junction", new Color("#777d80"), true),
            MapSurface.Sidewalk => ("sidewalk", new Color("#999994"), true),
            MapSurface.Markings => ("markings", new Color("#dbdbcc"), false),
            MapSurface.Buildings => ("buildings", new Color("#ada99b"), true),
            MapSurface.Water => ("water", new Color("#36697a"), false),
            MapSurface.Quay => ("quay", new Color("#757069"), true),
            MapSurface.Paved => ("paved", new Color("#858178"), true),
            MapSurface.Platform => ("platforms", new Color("#77736c"), true),
            MapSurface.Structures => ("structures", new Color("#a29b8b"), true),
            MapSurface.BridgeStone => ("structures-stone", new Color("#989185"), true),
            MapSurface.BridgeIron => ("structures-iron", new Color("#56615e"), true),
            MapSurface.Sleepers => ("sleepers", new Color("#554b41"), false),
            MapSurface.Ballast => ("ballast", new Color("#756c60"), false),
            MapSurface.Curb => ("curbs", new Color("#a99e91"), false),
            MapSurface.Sett => ("paved-sett", new Color("#918478"), true),
            MapSurface.PavingSlab => ("paved-slab", new Color("#a7a29a"), true),
            MapSurface.MonumentBronze or MapSurface.MonumentPlaster or MapSurface.MonumentStone =>
                ("monument-" + surface, new Color("#a59789"), true),
            MapSurface.Wagons => ("parkedWagons", new Color("#674436"), true),
            MapSurface.Vessels => ("ships", new Color("#575d62"), true),
            MapSurface.FacadeTrim => ("facadeTrim", Colors.White, false),
            MapSurface.FacadeWindowTrim => ("facadeWindowTrim", Colors.White, false),
            MapSurface.FacadeGlass => ("facadeGlass", Colors.White, false),
            MapSurface.FacadeArchitecture => ("facadeArchitecture", Colors.White, false),
            _ when StreamMaterials.IsRoof(surface) => ("buildings-" + surface, new Color("#ada99b"), true),
            _ when texture != null => ("facade-" + texture, Colors.White, true),
            _ => ("rail", new Color("#51565a"), false)
        };
        var props = new Array();
        props.Resize((int)Mesh.ArrayType.Max);
        props[(int)Mesh.ArrayType.Vertex] = data.Vertices;
        props[(int)Mesh.ArrayType.Normal] = data.Normals;
        if (data.Colors != null) props[(int)Mesh.ArrayType.Color] = data.Colors;
        if (data.UV != null) props[(int)Mesh.ArrayType.TexUV] = data.UV;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, props);
        var surfaceKey = (surface, data.Colors != null);
        if (!materials.TryGetValue(surfaceKey, out var mat))
        {
            var color = data.Colors == null ? layer.Item2 : Colors.White;
            if (surface is MapSurface.Road or MapSurface.Junction) mat = Asphalt(color, data.Colors != null);
            else if (surface == MapSurface.Water) mat = Water();
            else if (StreamMaterials.Finish(surface) is { } finish)
                mat = Finishes.Surface(finish, color, data.Colors != null, surface == MapSurface.Quay);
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
                if (surface == MapSurface.FacadeGlass)
                {
                    baseMaterial.Roughness = .2f;
                    baseMaterial.Metallic = .25f;
                }
                mat = baseMaterial;
            }
            materials[surfaceKey] = mat;
        }
        var detailedStructure = StreamMaterials.IsRoof(surface) || surface is MapSurface.BridgeStone or MapSurface.BridgeIron or
            MapSurface.MonumentStone or MapSurface.MonumentPlaster or MapSurface.MonumentBronze;
        var visual = new MeshInstance3D
        {
            Name = layer.Item1, Mesh = mesh, MaterialOverride = mat,
            Layers = layer.Item3 ? 1u | StreetWeatherEffects.RainOccluderLayer : 1u,
            CastShadow = texture != null || detailedStructure || surface is MapSurface.Buildings or MapSurface.Structures or MapSurface.Wagons or
                MapSurface.Vessels or MapSurface.FacadeTrim or MapSurface.FacadeWindowTrim or MapSurface.FacadeArchitecture or MapSurface.Quay
                ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
        };
        node.AddChild(visual);
        if (!layer.Item3) return null;
        return AddCollision(visual, "Collision", data,
            texture != null || detailedStructure || surface is MapSurface.Buildings or MapSurface.Structures or MapSurface.Platform or MapSurface.Wagons or
                MapSurface.Vessels or MapSurface.Quay);
    }

    private static StaticBody3D AddCollision(Node3D root, string name, SurfaceData data, bool doubleSided)
    {
        using var shape = new ConcavePolygonShape3D { BackfaceCollision = doubleSided };
        shape.SetFaces(data.CollisionVertices ?? data.Vertices);
        var body = new StaticBody3D { Name = name, CollisionLayer = 0 };
        body.AddChild(new CollisionShape3D { Shape = shape });
        root.AddChild(body);
        return body;
    }

    private static StandardMaterial3D Material(Color color) =>
        new() { AlbedoColor = color, Roughness = .88f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
}
