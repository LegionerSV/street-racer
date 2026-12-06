using System.Collections.Generic;
using Godot;

internal static class VehicleMaterials
{
    private static readonly Dictionary<(Color, bool), StandardMaterial3D> Paints = new();
    private static readonly Dictionary<BaseMaterial3D, BaseMaterial3D> Finishes = new();

    internal static void Apply(Node3D model, Color? color = null, bool aged = false)
    {
        foreach (var node in model.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D mesh || mesh.Mesh == null) continue;
            mesh.Layers = (mesh.Layers & ~1u) | StreetReflections.VehicleLayer;
            for (var index = 0; index < mesh.Mesh.GetSurfaceCount(); index++)
            {
                if (mesh.GetActiveMaterial(index) is not BaseMaterial3D source) continue;
                var name = source.ResourceName.ToString();
                var role = name[(name.LastIndexOf('-') + 1)..];
                var material = role == "paint" ? Paint(color ?? source.AlbedoColor, aged) : Finish(source, role);
                if (material != source) mesh.SetSurfaceOverrideMaterial(index, material);
            }
        }
    }

    internal static void Repaint(Node3D model, Color color, bool aged)
    {
        var paint = Paint(color, aged);
        foreach (var node in model.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D { Mesh: { } geometry } mesh) continue;
            for (var surface = 0; surface < geometry.GetSurfaceCount(); surface++)
                if (mesh.GetActiveMaterial(surface)?.ResourceName == "vehicle-paint")
                    mesh.SetSurfaceOverrideMaterial(surface, paint);
        }
    }

    private static StandardMaterial3D Paint(Color color, bool aged)
    {
        if (Paints.TryGetValue((color, aged), out var paint)) return paint;
        Paints[(color, aged)] = paint = new StandardMaterial3D
        {
            ResourceName = "vehicle-paint",
            AlbedoColor = aged ? color.Lerp(new Color(.32f, .30f, .27f), .16f) : color,
            Metallic = aged ? .08f : .25f,
            Roughness = aged ? .64f : .31f,
            ClearcoatEnabled = true,
            Clearcoat = aged ? .22f : .86f,
            ClearcoatRoughness = aged ? .48f : .17f
        };
        return paint;
    }

    private static BaseMaterial3D Finish(BaseMaterial3D source, string role)
    {
        if (Finishes.TryGetValue(source, out var material)) return material;
        (float Roughness, float EmissionEnergy, Color Emission) finish = role switch
        {
            "glass" => (.07f, 0, default),
            "lens" => (.18f, 0, default),
            "rubber" => (.89f, 0, default),
            "rear" => (.23f, .42f, new Color("#de1610")),
            "front" => (.19f, .65f, new Color("#e7f1ff")),
            "brake" => (.19f, 2.1f, new Color("#ff170b")),
            "indicator" => (.24f, 1.35f, new Color("#ff9b22")),
            _ => default
        };
        if (finish.Roughness == 0) return source;

        material = (BaseMaterial3D)source.Duplicate();
        material.Roughness = finish.Roughness;
        if (role == "glass")
        {
            material.AlbedoColor *= new Color(.72f, .80f, .85f, 1);
            material.Metallic = 0;
            material.MetallicSpecular = .73f;
            material.ClearcoatEnabled = false;
        }
        if (finish.EmissionEnergy > 0)
        {
            material.EmissionEnabled = true;
            material.Emission = finish.Emission;
            material.EmissionEnergyMultiplier = finish.EmissionEnergy;
        }
        Finishes.Add(source, material);
        return material;
    }
}
