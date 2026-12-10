using System;
using Godot;

internal sealed class StreetReflections(Node3D owner, Func<Vector3, float, bool> areaReady)
{
    internal const uint VehicleLayer = 2;
    internal const uint BuildingGlassLayer = 4;
    private const uint ProbeLayer = 8;
    private const uint ReceiverLayers = VehicleLayer | BuildingGlassLayer;
    private const float CaptureRange = 145;
    private const float HalfWidth = 66;
    private const float AdvanceDistance = 84;
    private const float PreloadAfter = 13;
    // The cubemap is rendered first and its roughness levels are filtered on subsequent frames.
    private const int WarmupFrames = 10;
    private static readonly float SunRefreshDot = Mathf.Cos(Mathf.DegToRad(12f));

    private sealed record Capture(ReflectionProbe Probe, Vector3 Anchor, Vector3 Sun, float Clouds, float Wetness, int ReadyFrame);
    private Capture? current, neighbour;
    private int sequence;
    internal int LastCaptureFrame { get; private set; } = -1;
    internal bool SeparateUploads { get; init; }

    internal void Update(Vector3 point, Vector3 velocity, Vector3 sun, float clouds, float wetness,
        int frame, bool allowCapture = true)
    {
        if (current == null)
        {
            if (allowCapture && areaReady(point, CaptureRange))
                current = Prepare(point, sun, clouds, wetness, frame);
            return;
        }

        if (!Expose(current, frame)) return;
        if (neighbour != null && !Expose(neighbour, frame)) return;
        if (neighbour != null && neighbour.Anchor == current.Anchor)
        {
            Release(current);
            current = neighbour;
            neighbour = null;
        }

        var forward = new Vector3(velocity.X, 0, velocity.Z);
        forward = forward.LengthSquared() >= 4 ? forward.Normalized() : Vector3.Zero;
        var ahead = point + forward * 32;
        if (neighbour != null && Distance(ahead, neighbour.Anchor) + 4 < Distance(ahead, current.Anchor))
            (current, neighbour) = (neighbour, current);

        var offset = point - current.Anchor;
        var distance = Distance(point, current.Anchor);
        var outside = distance >= HalfWidth - 4 || Mathf.Abs(offset.Y) >= 11;
        if (!allowCapture && !outside && distance < HalfWidth - 22) return;
        var advancing = offset.Dot(forward) >= PreloadAfter;
        var lightChanged = sun.Dot(current.Sun) < SunRefreshDot || Mathf.Abs(clouds - current.Clouds) >= .20f ||
            Mathf.Abs(wetness - current.Wetness) >= .25f;
        if (!outside && !advancing && !lightChanged) return;
        if (SeparateUploads && !allowCapture) return;
        if (neighbour != null && Distance(point, neighbour.Anchor) < HalfWidth - 4 &&
            Mathf.Abs(point.Y - neighbour.Anchor.Y) < 11 && (forward != Vector3.Zero || !lightChanged)) return;

        var anchor = current.Anchor;
        if (outside)
            anchor = point;
        else if (advancing)
            anchor = current.Anchor + forward * (AdvanceDistance / Mathf.Max(Mathf.Abs(forward.X), Mathf.Abs(forward.Z)));
        if (!areaReady(anchor, CaptureRange)) return;

        Release(neighbour);
        neighbour = Prepare(anchor, sun, clouds, wetness, frame);
    }

    private Capture Prepare(Vector3 anchor, Vector3 sun, float clouds, float wetness, int frame)
    {
        LastCaptureFrame = frame;
        var probe = new ReflectionProbe
        {
            Name = $"CityReflectionProbe{sequence++}",
            Position = owner.ToLocal(anchor + Vector3.Up * 3.4f),
            Layers = ProbeLayer,
            Size = new Vector3(HalfWidth * 2, 64, HalfWidth * 2),
            BlendDistance = 24,
            MaxDistance = CaptureRange,
            BoxProjection = true,
            Intensity = 1.05f,
            AmbientMode = ReflectionProbe.AmbientModeEnum.Disabled,
            UpdateMode = ReflectionProbe.UpdateModeEnum.Once,
            CullMask = 1,
            ReflectionMask = 0
        };
        owner.AddChild(probe);
        RenderingServer.InstanceSetIgnoreCulling(probe.GetInstance(), true);
        return new Capture(probe, anchor, sun, clouds, wetness, frame + WarmupFrames);
    }

    private static bool Expose(Capture capture, int frame)
    {
        if (capture.Probe.ReflectionMask != 0) return true;
        if (frame < capture.ReadyFrame) return false;
        RenderingServer.InstanceSetIgnoreCulling(capture.Probe.GetInstance(), false);
        capture.Probe.ReflectionMask = ReceiverLayers;
        return true;
    }

    private static float Distance(Vector3 a, Vector3 b) =>
        Mathf.Max(Mathf.Abs(a.X - b.X), Mathf.Abs(a.Z - b.Z));

    private void Release(Capture? capture)
    {
        if (capture == null) return;
        owner.RemoveChild(capture.Probe);
        capture.Probe.QueueFree();
    }

    internal void Reset()
    {
        Release(current);
        Release(neighbour);
        current = neighbour = null;
        sequence = 0;
    }
}
