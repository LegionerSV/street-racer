using Godot;

internal enum TrafficManeuverPhase { Following, MovingOut, Passing, Returning }

internal sealed class TrafficManeuver
{
    private float blockedSince = float.NaN;
    private float retryAt;
    private float passedAt;
    internal TrafficManeuverPhase Phase { get; private set; }
    internal int? Lane { get; private set; }

    internal bool CanStart(float clock, float speedDifference, bool blocked)
    {
        if (!blocked || speedDifference < 1.5f || clock < retryAt)
        {
            blockedSince = float.NaN;
            return false;
        }
        if (float.IsNaN(blockedSince)) blockedSince = clock;
        return clock - blockedSince >= .55f;
    }

    internal void Start(int lane, float distance)
    {
        Lane = lane;
        passedAt = distance + 42;
        Phase = TrafficManeuverPhase.MovingOut;
    }

    internal void Observe(float clock, float actual, float target, float distance)
    {
        if (Mathf.Abs(actual - target) > .3f) return;
        if (Phase == TrafficManeuverPhase.MovingOut)
        {
            Phase = TrafficManeuverPhase.Passing;
            passedAt = Mathf.Max(passedAt, distance + 12);
        }
        else if (Phase == TrafficManeuverPhase.Returning)
            Cancel(clock);
    }

    internal bool CanReturn(float distance, bool clear) =>
        Phase == TrafficManeuverPhase.Passing && distance >= passedAt && clear;

    internal void Return()
    {
        Lane = null;
        Phase = TrafficManeuverPhase.Returning;
    }

    internal void Cancel(float clock)
    {
        Lane = null;
        Phase = TrafficManeuverPhase.Following;
        retryAt = clock + 1.9f;
        blockedSince = float.NaN;
    }
}
