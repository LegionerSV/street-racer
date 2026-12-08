using System;
using System.Collections.Generic;
using Godot;

public partial class StreetGame
{
    private readonly Dictionary<string, Stack<TrafficVehicle>> parkedTraffic = new();
    private Camera3D trafficCamera = null!;
    private Vector3 previousTrafficCamera;
    private Vector3 trafficCameraPosition;
    private float trafficCameraTurnUntil;
    private float trafficFrameCosine;
    private bool trafficApproachTurn;
    private int trafficBodySlots;
    private int TrafficDrawRange => quality == 3 ? 280 : 420;

    private void StartTrafficView()
    {
        trafficCamera = View.GetNode<Camera3D>("Chase");
        previousTrafficCamera = -trafficCamera.GlobalBasis.Z;
        trafficCameraPosition = trafficCamera.GlobalPosition;
        trafficCameraTurnUntil = 0;
        trafficFrameCosine = .63f;
        trafficApproachTurn = true;
        trafficBodySlots = 16;
    }

    private void UpdateTrafficView(Vector3 observer, float dt)
    {
        var heading = -trafficCamera.GlobalBasis.Z;
        if (previousTrafficCamera.Dot(heading) < Mathf.Cos(1.25f * dt))
            trafficCameraTurnUntil = seconds + .45f;
        previousTrafficCamera = heading;
        trafficCameraPosition = trafficCamera.GlobalPosition;
        var viewport = trafficCamera.GetViewport().GetVisibleRect().Size;
        var tangent = Mathf.Tan(Mathf.DegToRad(trafficCamera.Fov * .5f));
        if (trafficCamera.KeepAspect == Camera3D.KeepAspectEnum.Height) tangent *= viewport.X / Mathf.Max(1, viewport.Y);
        trafficFrameCosine = Mathf.Cos(Mathf.Atan(tangent) + .13f);
        trafficApproachTurn = seconds < trafficCameraTurnUntil || road is { } current &&
            current.Next.Length > 2 && CityData.Point(current.Points[^1]).DistanceSquaredTo(observer) < 70 * 70;
        trafficBodySlots = quality == 3 ? 2 : 4;
    }

    private bool WantsTrafficBody(Vector3 point, Vector3 observer, Vector3 heading, float speed, bool existing)
    {
        var relative = point - observer;
        var distanceSq = relative.LengthSquared();
        if (distanceSq < 85 * 85) return true;
        var distance = Mathf.Sqrt(distanceSq);
        var range = TrafficDrawRange;
        var cameraOffset = point - trafficCameraPosition;
        var facing = cameraOffset.Dot(previousTrafficCamera);
        if (distance <= range && facing > distance * (trafficFrameCosine - (existing ? .10f : .04f))) return true;
        return distance <= range + 26 &&
            TrafficFlow.PreviewBody(relative, previousTrafficCamera, heading, speed, trafficApproachTurn, quality == 3);
    }

    private bool ActivateTrafficBody(Driver driver)
    {
        if (trafficBodySlots <= 0 || !stream!.IsVisibleAt(driver.Point)) return false;
        trafficBodySlots--;
        var model = driver.Appearance.Spec.Id;
        if (parkedTraffic.TryGetValue(model, out var parked) && parked.TryPop(out var reused))
        {
            reused.Reuse(driver.Appearance);
            driver.Vehicle = reused;
        }
        else
        {
            driver.Vehicle = NativeFleet.Instance.Create(driver.Appearance);
            driver.Vehicle.Visible = false;
            driver.Vehicle.DeferVisuals = true;
            AddChild(driver.Vehicle);
            driver.Vehicle.Park();
        }
        return true;
    }

    private bool MayShowTrafficBody(Driver driver, Vector3 observer)
    {
        var distanceSq = driver.Point.DistanceSquaredTo(observer);
        if (distanceSq > TrafficDrawRange * TrafficDrawRange) return false;
        if (distanceSq > 74 * 74 && (driver.Point - trafficCameraPosition).Dot(previousTrafficCamera) <
            (trafficFrameCosine - .16f) * Mathf.Sqrt(distanceSq)) return false;
        return stream!.IsReady(driver.Point) && ClearTrafficPosition(Footprint(driver, atGuide: true), driver);
    }

    private void ReleaseTrafficBody(Driver driver)
    {
        var vehicle = driver.Vehicle;
        if (vehicle == null) return;
        driver.Vehicle = null;
        vehicle.Park();
        var model = driver.Appearance.Spec.Id;
        if (!parkedTraffic.TryGetValue(model, out var parked)) parkedTraffic[model] = parked = new();
        if (parked.Count >= 2) vehicle.QueueFree();
        else parked.Push(vehicle);
    }

    private bool ClearTramPosition(TrafficFootprint candidate) => ClearTrafficPosition(candidate, null, includeTram: false);

    private bool ClearTrafficPosition(TrafficFootprint candidate, Driver? skip = null, bool includeTram = true)
    {
        var player = car!;
        var playerHeading = (-player.Basis.Z with { Y = 0 }).Normalized();
        if (TrafficFlow.Overlaps(candidate, new TrafficFootprint(player.Position, playerHeading, 4.3f, 1.88f))) return false;
        if (includeTram && trams?.Motion is { } tram && TrafficFlow.Overlaps(candidate,
            new TrafficFootprint(tram.Point, tram.Forward, TransitModels.TramLength, TransitModels.TramWidth))) return false;
        foreach (var driver in traffic)
        {
            if (driver == skip) continue;
            var reach = Mathf.Max(14, (candidate.Length + driver.Appearance.Spec.Length) * .5f + 2.5f);
            if (candidate.Point.DistanceSquaredTo(driver.Point) > reach * reach &&
                candidate.Point.DistanceSquaredTo(driver.Observed.Point) > reach * reach) continue;
            var other = Footprint(driver);
            if (TrafficFlow.Overlaps(candidate, other)) return false;
            if (driver.Vehicle is { Visible: true, VisualOnly: false } &&
                TrafficFlow.Overlaps(candidate, Footprint(driver, atGuide: true))) return false;
        }
        return true;
    }

    private static TrafficFootprint Footprint(Driver driver, bool atGuide = false)
    {
        var physical = !atGuide && driver.Vehicle is { Visible: true, VisualOnly: false };
        var point = physical ? driver.Vehicle!.Position : driver.Point;
        var direction = physical && driver.Vehicle!.ReactingToImpact ? Vector3.Zero : driver.Forward;
        return new TrafficFootprint(point, direction, driver.Appearance.Spec.Length, driver.Appearance.Spec.Width);
    }
}
