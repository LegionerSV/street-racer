using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class VehicleHeadlamps
{
    private static readonly Dictionary<BaseMaterial3D, BaseMaterial3D> NightMaterials = new();
    private readonly List<(MeshInstance3D Mesh, int Index, BaseMaterial3D Day, BaseMaterial3D Night)> optics = [];
    private readonly List<SpotLight3D> beams = [];
    private bool enabled;
    private bool shadows;
    private bool castsBeam = true;

    internal VehicleHeadlamps(Node3D car, bool player, Vector3 fallback)
    {
        var left = new List<Vector3>();
        var right = new List<Vector3>();
        foreach (var mesh in car.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (mesh.Mesh == null) continue;
            var name = mesh.Name.ToString();
            var lens = name.Contains("-headlight-lens-", StringComparison.Ordinal) ||
                name.Contains("-headlight-radial-", StringComparison.Ordinal) ||
                name.StartsWith("Daytime lamp", StringComparison.Ordinal);
            var projector = name.Contains("-headlight-projector-core-", StringComparison.Ordinal);
            var point = car.ToLocal(mesh.ToGlobal(mesh.GetAabb().GetCenter()));
            if (lens || projector) (point.X < 0 ? left : right).Add(point);
            for (var index = 0; index < mesh.Mesh.GetSurfaceCount(); index++)
            {
                if (mesh.GetActiveMaterial(index) is not BaseMaterial3D day) continue;
                var role = day.ResourceName.ToString();
                if (!projector && !(lens && !name.StartsWith("city-sedan-", StringComparison.Ordinal)) &&
                    !role.EndsWith("-front", StringComparison.Ordinal)) continue;
                if (!NightMaterials.TryGetValue(day, out var night))
                {
                    night = (BaseMaterial3D)day.Duplicate();
                    night.EmissionEnabled = true;
                    night.Emission = new Color("#e0ebff");
                    night.EmissionEnergyMultiplier = 1.65f;
                    NightMaterials.Add(day, night);
                }
                optics.Add((mesh, index, day, night));
            }
        }

        var texture = player && RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility"
            ? MakeProjector() : null;
        AddBeam(left, -1);
        AddBeam(right, 1);

        void AddBeam(List<Vector3> lenses, int side)
        {
            var origin = lenses.Count > 0
                ? lenses.MaxBy(point => -point.Z) + Vector3.Forward * .11f
                : fallback with { X = side * fallback.X };
            if (player && fallback.Z < origin.Z) origin.Z = fallback.Z;
            var beam = new SpotLight3D
            {
                Name = side < 0 ? "LeftLowBeam" : "RightLowBeam", Position = origin,
                RotationDegrees = new Vector3(player ? -1.0f : -7.5f, 0, 0),
                SpotRange = player ? 68 : 34, SpotAngle = player ? 26 : 31,
                SpotAngleAttenuation = .85f, SpotAttenuation = 1,
                LightColor = new Color(.90f, .95f, 1), LightEnergy = player ? 3.5f : 2.2f,
                LightProjector = texture, ShadowEnabled = texture != null,
                DistanceFadeEnabled = !player, DistanceFadeBegin = 95, DistanceFadeLength = 35,
                LightSpecular = .45f, Visible = false
            };
            car.AddChild(beam);
            beams.Add(beam);
        }
    }

    internal void SetEnabled(bool value, bool castShadows = false, bool castBeam = true)
    {
        if (enabled == value && shadows == castShadows && castsBeam == castBeam) return;
        shadows = castShadows;
        castsBeam = castBeam;
        if (enabled != value)
        {
            enabled = value;
            foreach (var (mesh, index, day, night) in optics)
                mesh.SetSurfaceOverrideMaterial(index, enabled ? night : day);
        }
        foreach (var beam in beams)
        {
            beam.ShadowEnabled = shadows || beam.LightProjector != null;
            beam.Visible = enabled && castsBeam;
        }
    }

    private static ImageTexture MakeProjector()
    {
        const int size = 256;
        using var image = Image.CreateEmpty(size, size, true, Image.Format.Rgba8);
        for (var row = 0; row < size; row++)
        for (var col = 0; col < size; col++)
        {
            var x = (col + .5f) / size * 2 - 1;
            var y = (row + .5f) / size * 2 - 1;
            var cutoff = -.018f - Mathf.Clamp(x * .27f, 0, .13f);
            var edge = Mathf.SmoothStep(cutoff - .006f, cutoff + .006f, y);
            var hotspot = Mathf.Exp(-4.2f * x * x - 5.2f * (y - .12f) * (y - .12f));
            var brightness = edge * (.24f + .76f * hotspot);
            image.SetPixel(col, row, new Color(brightness, brightness, brightness, 1));
        }
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
