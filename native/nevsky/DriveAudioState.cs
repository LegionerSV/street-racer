using System;
using Godot;

internal readonly record struct DriveAudioInput(float Speed, float Throttle, bool Grounded, float Slip,
    float Wetness, bool OffRoad, bool Boost, float Impact, float RearBrakeForce = 0, PowertrainFrame? Powertrain = null);

internal readonly record struct RoadAudio(float Roll, float Wet, float Gravel, float Slip, float Wind, float Speed);
internal readonly record struct DriveAudioMix(float Master, float Engine = 1, float Effects = 1);

internal sealed class DriveAudioState
{
    private static readonly float[] ShiftSpeed = [19, 30, 43, 58, 76];
    private static readonly float[] RpmPerMetre = [349, 224, 155, 115, 89, 72];
    private float shiftTime;
    private bool downshift;

    internal int Gear { get; private set; } = 1;
    internal float Rpm { get; private set; } = 920;
    internal float Load { get; private set; }
    internal float Shift => shiftTime;
    internal PowertrainFrame Frame => new(Rpm, Load, Gear, shiftTime > 0);

    internal void Step(DriveAudioInput input, float dt)
    {
        if (input.Powertrain is { } powertrain)
        {
            (Rpm, Load, Gear) = (powertrain.Rpm, powertrain.Load, powertrain.Gear);
            shiftTime = powertrain.Shifting ? dt : 0;
            return;
        }
        if (Gear < 1) Reset();
        var speed = Math.Abs(input.Speed);
        var throttle = Mathf.Clamp(input.Throttle, 0, 1);
        var next = Gear;
        if (input.Speed < 0 || speed < 2) next = 1;
        else if (input.Grounded && shiftTime <= 0)
        {
            if (Gear < 6 && speed >= ShiftSpeed[Gear - 1] * Mathf.Lerp(.83f, 1, throttle)) next++;
            if (Gear > 1 && speed < ShiftSpeed[Gear - 2] * (throttle > .7f ? .79f : .69f)) next--;
        }
        shiftTime = Math.Max(0, shiftTime - dt);
        if (next != Gear)
        {
            downshift = next < Gear;
            Gear = next;
            shiftTime = downshift ? .13f : .19f;
        }

        var coupled = 920 + speed * RpmPerMetre[Gear - 1] * (input.Speed < 0 ? .8f : 1);
        var launch = Mathf.Lerp(920, 2900, throttle);
        var target = input.Grounded ? Math.Max(launch, coupled) : Mathf.Lerp(920, 6650, throttle);
        if (shiftTime > 0) target += downshift ? 500 : -570;
        var shiftLoad = shiftTime > .045f && !downshift ? .16f : 1;
        Rpm = Follow(Rpm, Mathf.Clamp(target, 850, 7810), dt, shiftTime > 0 ? .066f : .095f);
        Load = Follow(Load, throttle * shiftLoad, dt, throttle > Load ? .1f : .07f);
    }

    internal void Reset()
    {
        Gear = 1;
        Rpm = 920;
        Load = shiftTime = 0;
        downshift = false;
    }

    internal static RoadAudio Road(DriveAudioInput input)
    {
        var speed = Math.Abs(input.Speed);
        var wind = Ease((speed - 8) / 55);
        if (!input.Grounded) return new RoadAudio(0, 0, 0, 0, wind, speed);
        var roll = Ease((speed - .65f) / 42);
        var lateral = Ease((Math.Abs(input.Slip) - .105f) / .55f);
        var locked = .78f * Ease((input.RearBrakeForce - 300) / 2700);
        var skid = Math.Max(lateral, locked) * Ease((speed - 1.8f) / 13.2f);
        return new RoadAudio(roll, input.Wetness * roll, input.OffRoad ? roll : 0, skid, wind, speed);
    }

    internal static float FastRoadGain(float speed) => 1 + .30f * Ease((Math.Abs(speed) - 18) / 54);

    internal static float Ease(float value)
    {
        value = Math.Clamp(value, 0, 1);
        return value * value * (3 - 2 * value);
    }

    internal static float Follow(float from, float to, float dt, float seconds) =>
        from + (to - from) * (1 - MathF.Exp(-dt / seconds));
}

internal readonly record struct SideClearance(float? Ahead, float? Beside, float? Behind);

internal sealed class SidePassAudio
{
    internal const float Reach = 4.65f;
    internal const float MinimumSpeed = 11;
    private float level;

    internal float Step(float speed, SideClearance clearance, float dt)
    {
        var speedWeight = DriveAudioState.Ease((speed - MinimumSpeed) / 22);
        var ahead = Proximity(clearance.Ahead);
        var beside = Proximity(clearance.Beside);
        var behind = Proximity(clearance.Behind);
        var continuous = Math.Min(beside, Math.Min(ahead, behind));
        var transient = .14f * (ahead - continuous) + .92f * (beside - continuous) + .31f * (behind - continuous);
        var target = speedWeight * Math.Min(1, transient + .12f * continuous);
        level = DriveAudioState.Follow(level, target, dt, target > level ? .018f : .087f);
        return level;
    }

    private static float Proximity(float? distance) => DriveAudioState.Ease((Reach - (distance ?? Reach)) / 3.45f);

    internal void Reset() => level = 0;
}
