using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class PalaceArt(CityData city, bool withLook)
{
    internal const long BuildingId = 69424;
    private const string PalacePath = "res://assets/landmarks/winter-palace.glb";
    private const float PalaceRange = 250;
    private const float StuccoRange = 82;
    private readonly Vector3 anchor = city.ToLocal(59.9404, 30.3137);
    private readonly CitySceneResource resource = new(PalacePath);
    private PackedScene? palace;
    private readonly Dictionary<Material, ShaderMaterial> facadeMaterials = new();
    private Node3D? visual;
    private float? floor;

    internal bool HasPalace => palace != null;

    internal static bool Replaces(long id) => id is BuildingId or 11490110 or 11490111 or 11495928;

    internal void Update(Node3D cityRoot, Vector3 position)
    {
        palace ??= resource.Take();

        if (new Vector2(position.X - anchor.X, position.Z - anchor.Z).LengthSquared() > 900 * 900)
        {
            visual?.QueueFree();
            visual = null;
        }
        else TryPlace(cityRoot);
    }

    internal bool AwaitingBlock(Vector2I key, int blockSize)
    {
        if (!resource.Pending) return false;
        var block = new Rect2(key.X * blockSize, -(key.Y + 1) * blockSize, blockSize, blockSize);
        return block.Grow(165).HasPoint(new Vector2(anchor.X, anchor.Z));
    }

    internal void Place(Node3D cityRoot, float y)
    {
        floor = y;
        TryPlace(cityRoot);
    }

    private void TryPlace(Node3D cityRoot)
    {
        if (palace == null || floor == null || visual != null) return;
        var model = palace.Instantiate<Node3D>();
        model.Name = "WinterPalace";
        model.Position = anchor with { Y = floor.Value };
        if (model.FindChild("PalaceNear", owned: false) is MeshInstance3D near)
        {
            near.VisibilityRangeEnd = PalaceRange;
            near.Layers |= StreetWeatherEffects.RainOccluderLayer;
            if (withLook) StyleFacade(near);
        }
        if (model.FindChild("PalaceFar", owned: false) is MeshInstance3D far)
        {
            far.VisibilityRangeBegin = PalaceRange;
            far.Layers |= StreetWeatherEffects.RainOccluderLayer;
            if (withLook) StyleFacade(far);
        }
        foreach (var stucco in model.GetChildren().OfType<MeshInstance3D>())
        {
            if (!stucco.Name.ToString().StartsWith("PalaceStucco", System.StringComparison.Ordinal)) continue;
            stucco.VisibilityRangeEnd = StuccoRange;
            stucco.VisibilityRangeEndMargin = 8;
            if (withLook) StyleFacade(stucco);
        }
        cityRoot.AddChild(model);
        visual = model;
    }

    private void StyleFacade(MeshInstance3D instance)
    {
        instance.Layers |= PalaceSite.ReflectionLayer;
        if (instance.Mesh is not { } mesh) return;
        for (var i = 0; i < mesh.GetSurfaceCount(); i++)
        {
            if (mesh.SurfaceGetMaterial(i) is not StandardMaterial3D source) continue;
            var finish = source.ResourceName.ToString() switch
            {
                "Plaster" => 0,
                "Limestone" => 1,
                "Granite" => 2,
                "ShadowStone" => 3,
                "Glazing" => 4,
                _ => -1
            };
            if (finish < 0) continue;
            if (!facadeMaterials.TryGetValue(source, out var material))
            {
                material = new ShaderMaterial { Shader = GD.Load<Shader>("res://PalaceFacade.gdshader") };
                material.SetShaderParameter("finish", finish);
                material.SetShaderParameter("paint", source.AlbedoColor);
                if (finish != 4)
                    foreach (var channel in new[] { "albedo", "normal", "roughness" })
                        material.SetShaderParameter($"plaster_{channel}",
                            GD.Load<Texture2D>($"res://assets/landmarks/palace-surface/plaster-{channel}.jpg"));
                facadeMaterials.Add(source, material);
            }
            instance.SetSurfaceOverrideMaterial(i, material);
        }
    }
}

