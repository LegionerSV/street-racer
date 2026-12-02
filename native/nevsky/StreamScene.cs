using Godot;
using Godot.Collections;

internal sealed class StreamScene
{
    private readonly System.Collections.Generic.Dictionary<(MapSurface Surface, bool Colored), Material> materials = new();
    private readonly System.Collections.Generic.Dictionary<(Color Color, bool VertexColors), ShaderMaterial> asphalt = new();
    private float wetness;

    internal void SetRoadWetness(float value)
    {
        if (Mathf.IsEqualApprox(wetness, value)) return;
        wetness = value;
        foreach (var material in asphalt.Values) material.SetShaderParameter("wetness", wetness);
    }

    private ShaderMaterial Asphalt(Color color, bool vertexColors)
    {
        if (asphalt.TryGetValue((color, vertexColors), out var material)) return material;
        material = new ShaderMaterial { Shader = GD.Load<Shader>("res://WetAsphalt.gdshader") };
        material.SetShaderParameter("base_color", color);
        material.SetShaderParameter("vertex_colors", vertexColors);
        material.SetShaderParameter("wetness", wetness);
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
            MapSurface.Sleepers => ("sleepers", new Color("#554b41"), false),
            MapSurface.Wagons => ("parkedWagons", new Color("#674436"), true),
            MapSurface.Vessels => ("ships", new Color("#575d62"), true),
            MapSurface.FacadeTrim => ("facadeTrim", Colors.White, false),
            MapSurface.FacadeWindowTrim => ("facadeWindowTrim", Colors.White, false),
            MapSurface.FacadeGlass => ("facadeGlass", Colors.White, false),
            MapSurface.FacadeArchitecture => ("facadeArchitecture", Colors.White, false),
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
        var visual = new MeshInstance3D
        {
            Name = layer.Item1, Mesh = mesh, MaterialOverride = mat,
            CastShadow = texture != null || surface is MapSurface.Buildings or MapSurface.Structures or MapSurface.Wagons or
                MapSurface.Vessels or MapSurface.FacadeTrim or MapSurface.FacadeWindowTrim or MapSurface.FacadeArchitecture or MapSurface.Quay
                ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
        };
        node.AddChild(visual);
        if (!layer.Item3) return null;
        return AddCollision(visual, "Collision", data,
            texture != null || surface is MapSurface.Buildings or MapSurface.Structures or MapSurface.Platform or MapSurface.Wagons or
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
