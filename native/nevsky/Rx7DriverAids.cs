using Godot;

internal enum Rx7EspMode { Off, On, Auto }

internal readonly record struct Rx7WheelMotion(float Load, float RoadSpeed, float TreadSpeed, float AcrossSpeed)
{
    internal bool Loaded => Load > 200;
    internal float Overspeed => TreadSpeed - RoadSpeed;
    internal float LateralSlip => Mathf.Atan2(Mathf.Abs(AcrossSpeed), Mathf.Max(2, Mathf.Abs(RoadSpeed)));
    internal float ForwardSpin => Overspeed /
        Mathf.Max(3, Mathf.Max(Mathf.Abs(RoadSpeed), Mathf.Abs(TreadSpeed)));
    internal float Spin => ForwardSpin * Mathf.Sign(RoadSpeed);
}

internal readonly record struct Rx7DriftInput(float Speed, float Beta, float Yaw, float DesiredYaw, float Steering,
    float Throttle, bool Handbrake, bool RearDrive, bool Reliable, float RearSpin, float RearLateral,
    float FrontLateral, bool Collision);

internal readonly record struct Rx7AxleSlip(float Front, float Rear);

internal readonly record struct Rx7Stability(bool Front, bool Right, float Brake, float TorqueScale)
{
    internal static readonly Rx7Stability Idle = new(false, false, 0, 1);
}

internal sealed class Rx7DriverAids
{
    private enum DriftEntry { None, Handbrake, Power }

    private const float LaunchTarget = .75f, LaunchThreshold = 1.10f;
    private const float DryLaunchTarget = 2.4f, DryLaunchThreshold = 1.9f, DryLaunchTime = .34f;
    private const float TargetSpin = .10f, SpinThreshold = .12f;
    private const float EntryAuthority = .20f, PowerProbeAuthority = .76f, ExitGripTime = .50f, RestoreTime = .32f;
    private const float HandbrakeYaw = .20f;
    private DriftEntry entry;
    private float candidateTime, entryDirection, entryYaw, recentThrottle, recentFullThrottle, confirmation;
    private float settledTime, straightTime, missingContactTime;
    private float autoAuthority = 1;
    private float? tractionTrim;
    private float gripRecoveryTime, tractionAttack, launchPulseTime;
    private bool previousHandbrake, previousPowerCue, launchPedalHeld;
    internal bool IntentionalDrift { get; private set; }
    internal bool EntryCandidate => entry != DriftEntry.None;
    internal float EspAuthority(Rx7EspMode mode) => mode switch
    {
        Rx7EspMode.On => 1,
        Rx7EspMode.Auto => autoAuthority,
        _ => 0
    };

    internal void Reset()
    {
        ResetIntent();
        ResetTraction();
        launchPulseTime = 0;
        launchPedalHeld = false;
    }

    private void ResetTraction()
    {
        tractionTrim = null;
        gripRecoveryTime = tractionAttack = 0;
    }

    private void ResetIntent()
    {
        entry = DriftEntry.None;
        candidateTime = entryDirection = entryYaw = recentThrottle = recentFullThrottle = confirmation = 0;
        settledTime = straightTime = missingContactTime = 0;
        previousHandbrake = previousPowerCue = IntentionalDrift = false;
        autoAuthority = 1;
    }

    internal void StepIntent(Rx7DriftInput car, float dt)
    {
        if (!car.RearDrive || car.Speed < 2 || car.Collision)
        {
            ResetIntent();
            return;
        }

        var handbrakePressed = car.Handbrake && !previousHandbrake;
        previousHandbrake = car.Handbrake;
        recentThrottle = car.Throttle > .10f ? .22f : Mathf.Max(0, recentThrottle - dt);
        recentFullThrottle = car.Throttle >= .72f ? .22f : Mathf.Max(0, recentFullThrottle - dt);
        var powerCue = !car.Handbrake && recentFullThrottle > 0 && Mathf.Abs(car.Steering) >= .64f;
        var powerRequested = powerCue && !previousPowerCue;
        previousPowerCue = powerCue;

        if (IntentionalDrift)
        {
            var aligned = car.Reliable && !car.Handbrake && Mathf.Abs(car.Beta) < .09f && car.RearLateral < .12f &&
                Mathf.Abs(car.Yaw - car.DesiredYaw) < .32f;
            settledTime = aligned && car.RearSpin < .13f ? settledTime + dt : 0;
            straightTime = aligned && Mathf.Abs(car.Steering) < .24f && Mathf.Abs(car.Yaw) < .22f ? straightTime + dt : 0;
            missingContactTime = car.Reliable ? 0 : missingContactTime + dt;
            if (settledTime >= ExitGripTime || straightTime >= .90f || missingContactTime >= .85f) IntentionalDrift = false;
            return;
        }

        if (car.Reliable && handbrakePressed && car.Speed >= 2.8f && Mathf.Abs(car.Steering) >= .22f)
            StartEntry(DriftEntry.Handbrake, car.Steering, 1.05f);
        else if (!EntryCandidate && powerRequested && car.Reliable && car.Speed >= 4.7f && Mathf.Abs(car.Beta) < .13f)
            StartEntry(DriftEntry.Power, car.Steering, .95f);

        if (EntryCandidate && (entry != DriftEntry.Handbrake || !car.Handbrake))
        {
            candidateTime -= dt;
            if (candidateTime <= 0) entry = DriftEntry.None;
        }

        var targetAuthority = 1f;
        if (EntryCandidate && car.Reliable)
        {
            var yaw = car.Yaw * entryDirection;
            var sideways = car.Beta * entryDirection;
            if (entry == DriftEntry.Handbrake && car.Handbrake) entryYaw = Mathf.Max(entryYaw, yaw);
            var intended = entry == DriftEntry.Power || entryYaw >= HandbrakeYaw;
            var rearSliding = car.RearLateral > .17f && car.RearLateral > car.FrontLateral + .035f;
            if (entry == DriftEntry.Power)
            {
                var rearBreakaway = yaw > .18f && sideways > .035f && car.RearLateral > .10f &&
                    car.RearLateral > car.FrontLateral && car.RearSpin > .075f;
                targetAuthority = rearBreakaway ? EntryAuthority : PowerProbeAuthority;
            }
            else if (intended) targetAuthority = EntryAuthority;
            var matches = intended && !car.Handbrake && yaw > .18f && sideways > .105f &&
                recentThrottle > 0 && rearSliding && car.RearSpin > .075f;
            confirmation = matches ? confirmation + dt : Mathf.Max(0, confirmation - dt);
            if (confirmation >= .08f)
            {
                IntentionalDrift = true;
                entry = DriftEntry.None;
                settledTime = straightTime = missingContactTime = autoAuthority = 0;
                return;
            }
        }
        else confirmation = 0;

        autoAuthority = Mathf.Min(targetAuthority, autoAuthority + dt / RestoreTime);
    }

    private void StartEntry(DriftEntry kind, float steering, float window)
    {
        entry = kind;
        candidateTime = window;
        entryDirection = -Mathf.Sign(steering);
        entryYaw = confirmation = 0;
    }

    internal static float AbsPressure(float pressure, float brakingSlip, bool controlling, float dt)
    {
        if (!controlling) return 1;
        if (brakingSlip > .17f) return Mathf.MoveToward(pressure, .05f, dt * 13);
        return brakingSlip < .10f ? Mathf.MoveToward(pressure, 1, dt * 5) : pressure;
    }

    internal float TractionTorque(Rx7EspMode mode, bool driving, float speed, float spin, float overspeed,
        float gripTorque, float dt, bool dryLaunchRequested = false)
    {
        var authority = EspAuthority(mode);
        var launchRequested = mode == Rx7EspMode.Auto && dryLaunchRequested && driving && authority == 1;
        if (!launchRequested) launchPulseTime = 0;
        else if (!launchPedalHeld && speed <= .7f) launchPulseTime = DryLaunchTime;
        launchPedalHeld = launchRequested;
        var launchPulse = Mathf.SmoothStep(0, .12f, launchPulseTime) * (1 - Mathf.SmoothStep(3, 5, speed));
        launchPulseTime = Mathf.Max(0, launchPulseTime - dt);
        if (!driving || authority <= 0 || gripTorque <= 0)
        {
            ResetTraction();
            return float.PositiveInfinity;
        }

        var launch = 1 - Mathf.SmoothStep(2, 7, speed);
        var slip = Mathf.Lerp(spin, overspeed / 3, launch);
        var launchThreshold = Mathf.Lerp(LaunchThreshold, DryLaunchThreshold, launchPulse);
        var threshold = Mathf.Lerp(SpinThreshold, launchThreshold / 3, launch);
        if (!tractionTrim.HasValue && slip <= threshold) return float.PositiveInfinity;

        var launchTarget = Mathf.Lerp(LaunchTarget, DryLaunchTarget, launchPulse);
        var error = Mathf.Lerp(TargetSpin, launchTarget / 3, launch) - slip;
        var trim = Mathf.Clamp((tractionTrim ?? .93f) + error * dt * 3, .25f, .99f);
        gripRecoveryTime = trim >= .985f && slip < Mathf.Lerp(.06f, .20f, launch) ? gripRecoveryTime + dt : 0;
        if (gripRecoveryTime >= .16f)
        {
            ResetTraction();
            return float.PositiveInfinity;
        }
        tractionTrim = trim;
        var fastAttack = Mathf.Lerp(.80f, 1.43f, launchPulse);
        var attackRate = Mathf.Lerp(16, 60, Mathf.SmoothStep(launchThreshold / 3, fastAttack, slip));
        tractionAttack = Mathf.MoveToward(tractionAttack, 1, dt * attackRate);
        var limit = Mathf.Clamp(trim + error * 1.35f, .03f, .995f);
        var launchLimit = Mathf.Lerp(1.7f, limit, tractionAttack);
        return gripTorque * Mathf.Lerp(2.5f, Mathf.Lerp(limit, launchLimit, launch), authority);
    }

    internal static Rx7Stability Stability(float speed, float desiredYaw, float yaw, float beta, float grip,
        Rx7AxleSlip? lateralSlip = null)
    {
        if (speed < 6) return Rx7Stability.Idle;
        if (lateralSlip is { } slip)
        {
            var turnYaw = yaw * Mathf.Sign(desiredYaw);
            var yawDeficit = Mathf.Abs(desiredYaw) - turnYaw;
            var frontSaturation = Mathf.SmoothStep(.145f, .25f, slip.Front);
            var frontDominance = Mathf.SmoothStep(.035f, .09f, slip.Front - slip.Rear);
            var understeer = Mathf.Min(Mathf.SmoothStep(.10f, .40f, yawDeficit), Mathf.Min(frontSaturation, frontDominance));
            if (understeer > 0 && turnYaw >= -.12f && Mathf.Abs(desiredYaw) >= .16f)
                return new Rx7Stability(false, desiredYaw < 0, understeer * 640, 1 - understeer * .85f);
        }

        var possibleYaw = 9.81f * grip / speed;
        var error = Mathf.Clamp(desiredYaw, -possibleYaw, possibleYaw) - yaw;
        var sideways = Mathf.Abs(beta);
        var oversteer = yaw * error < 0 && (sideways > .13f || Mathf.Abs(yaw) > possibleYaw + .32f);
        var deadband = oversteer ? .25f : .38f;
        var severity = Mathf.Clamp((Mathf.Abs(error) - deadband) / .95f, 0, 1);
        if (severity <= 0 || !oversteer && (Mathf.Abs(desiredYaw) < .38f || sideways > .18f))
            return Rx7Stability.Idle;
        return new Rx7Stability(oversteer, error < 0, severity * (oversteer ? 850 : 640),
            1 - severity * (oversteer ? .62f : .27f));
    }
}
