using System;
using Godot;

internal static class TransitModels
{
    internal const float TramLength = 16.7f;
    internal const float TramWidth = 2.5f;
    internal const float TramHeight = 3.56f;
    internal const float TramBogieHalfBase = 3.75f;
    private static PackedScene? tramScene;

    internal static Node3D Tram()
    {
        tramScene ??= GD.Load<PackedScene>("res://assets/traffic/lvyonok-71-911em.glb") ??
            throw new InvalidOperationException("Отсутствует модель трамвая 71-911ЕМ.");
        var model = tramScene.Instantiate<Node3D>();
        VehicleMaterials.Apply(model);
        AddDestination(model, "ТРАМВАЙ");
        return model;
    }

    internal static void AddDestination(Node3D model, string text)
    {
        if (model.FindChild("DestinationFront", true, false) is not Node3D frame) return;
        frame.AddChild(new Label3D
        {
            Text = text, FontSize = 48, OutlineSize = 0, PixelSize = .004f,
            Modulate = new Color("#ffd179"), Rotation = new Vector3(0, Mathf.Pi, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }
}
