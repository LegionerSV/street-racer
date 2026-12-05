using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class CarHandlingPresets(string path)
{
    internal readonly record struct Preset(string Name, CarHandling Handling);
    private readonly List<Preset> items = [];
    private static readonly string[] Fields = ["speed_steering", "smoothing", "yaw_assist", "side_assist", "combined_grip"];
    private static readonly string[] CurveFields = ["curve_start_kmh", "curve_drop_degrees", "curve_bend", "surface_steering"];
    internal IReadOnlyList<Preset> Items => items;

    internal (Error Error, int Skipped) Load()
    {
        items.Clear();
        if (!FileAccess.FileExists(path)) return (Error.Ok, 0);
        using var config = new ConfigFile();
        var error = config.Load(path);
        if (error != Error.Ok) return (error, 0);
        int skipped = 0;
        foreach (var section in config.GetSections())
        {
            var nameValue = config.GetValue(section, "name", "");
            var name = nameValue.VariantType == Variant.Type.String ? nameValue.AsString().Trim() : "";
            var values = Fields.Select(field => config.GetValue(section, field, -1.0f)).Select(value =>
                value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsSingle() : float.NaN).ToArray();
            SteeringCurve? curve = null;
            if (CurveFields.Any(field => config.HasSectionKey(section, field)))
            {
                var tuning = CurveFields.Select(field => config.GetValue(section, field, "")).Select(value =>
                    value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsSingle() : float.NaN).ToArray();
                curve = new SteeringCurve(tuning[0], tuning[1], tuning[2], tuning[3]);
            }
            if (name.Length is 0 or > 36 || Contains(name) || values.Any(value => !float.IsFinite(value) || value is < 0 or > 1) ||
                curve is { IsValid: false })
                skipped++;
            else items.Add(new Preset(name, CarHandling.FromValues(values) with { Curve = curve }));
        }
        return (Error.Ok, skipped);
    }

    internal bool Contains(string name) => items.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));

    internal Error Save(string name, CarHandling handling)
    {
        if (name.Length is 0 or > 36 || handling.Curve is { IsValid: false }) return Error.InvalidParameter;
        try
        {
            using var guard = new System.IO.FileStream(ProjectSettings.GlobalizePath(path + ".lock"),
                System.IO.FileMode.OpenOrCreate, System.IO.FileAccess.Write, System.IO.FileShare.None);
            return SaveLocked(name, handling);
        }
        catch (UnauthorizedAccessException) { return Error.FileNoPermission; }
        catch (System.IO.IOException) { return Error.FileCantOpen; }
    }

    private Error SaveLocked(string name, CarHandling handling)
    {
        var current = new CarHandlingPresets(path);
        var (loadError, skipped) = current.Load();
        if (loadError != Error.Ok) return loadError;
        if (skipped > 0) return Error.FileCorrupt;
        if (current.Contains(name)) return Error.AlreadyExists;
        current.items.Add(new Preset(name, handling));
        using var config = new ConfigFile();
        for (int i = 0; i < current.items.Count; i++)
        {
            var preset = current.items[i];
            string section = $"preset_{i}";
            config.SetValue(section, "name", preset.Name);
            var values = preset.Handling.Values();
            for (int j = 0; j < Fields.Length; j++) config.SetValue(section, Fields[j], values[j]);
            if (preset.Handling.Curve is { } curve)
            {
                config.SetValue(section, CurveFields[0], curve.StartKmh);
                config.SetValue(section, CurveFields[1], curve.DropDegrees);
                config.SetValue(section, CurveFields[2], curve.Bend);
                config.SetValue(section, CurveFields[3], curve.SurfaceInfluence);
            }
        }
        string temporary = path + ".tmp";
        var error = config.Save(temporary);
        if (error == Error.Ok) error = DirAccess.RenameAbsolute(temporary, path);
        if (error == Error.Ok)
        {
            items.Clear();
            items.AddRange(current.items);
        }
        else if (FileAccess.FileExists(temporary)) DirAccess.RemoveAbsolute(temporary);
        return error;
    }
}
