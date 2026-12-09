using System;
using Godot;

internal enum Rx7DriveAxle { Rear, Front }

internal readonly record struct PowertrainFrame(float Rpm, float Load, int Gear, bool Shifting);
internal readonly record struct Rx7ShiftInput(bool Enabled, bool AllowEarly, bool HoldGear, float RoadAcceleration,
    bool GripRecovered = false, float AxleGripTorque = float.PositiveInfinity,
    bool LooseSurface = false, float RoadResistanceTorque = 0, bool TractionControl = false);

internal sealed class Rx7Powertrain(Rx7DriveAxle axle)
{
    internal const float IdleRpm = 850, Redline = 8000;
    private const float FinalDrive = 4.100f, ReverseRatio = 3.288f, Efficiency = .90f;
    private const float ShiftDuration = .24f, TorqueCutDuration = .15f;
    private const float LooseShiftRpm = 2900, LooseDownshiftRpm = 2650;
    private static readonly float[] Ratios = [3.483f, 2.015f, 1.391f, 1, .806f];

    // Mazda EKB010 9111, pp. 39–40: digitized full-load 13B-REW curve. Endpoints outside 1000–7500 rpm are extrapolated.
    private static readonly (float Rpm, float NewtonMetres)[] Curve =
    [
        (IdleRpm, 128), (1000, 141), (1500, 190), (2000, 244), (2500, 272),
        (3000, 284), (3500, 288), (4000, 290), (4500, 291), (5000, 294.2f),
        (5500, 293), (6000, 289), (6500, 275.5f), (7000, 254), (7500, 226), (Redline, 198),
    ];

    private int gear = 1;
    private float rpm = IdleRpm, shiftRemaining, load, axleTorque, spinTime, limiterShare, shiftGuard, recoveryTime;
    private bool earlyShiftLatched;
    internal Rx7DriveAxle Axle { get; } = axle;
    internal PowertrainFrame Frame => new(rpm, load, gear, shiftRemaining > 0);
    internal float DrivenRpm { get; private set; }
    internal int EarlyShifts { get; private set; }
    internal bool TractionLimited { get; private set; }

    internal bool Drives(bool front) => front == (Axle == Rx7DriveAxle.Front);
    internal float WheelTorque(bool front) => Drives(front) ? axleTorque * .5f : 0;

    internal static float TorqueAt(float engineRpm)
    {
        for (var i = 1; i < Curve.Length; i++)
        {
            var upper = Curve[i];
            if (engineRpm > upper.Rpm) continue;
            var lower = Curve[i - 1];
            return Mathf.Lerp(lower.NewtonMetres, upper.NewtonMetres,
                Mathf.Clamp((engineRpm - lower.Rpm) / (upper.Rpm - lower.Rpm), 0, 1));
        }
        return Curve[^1].NewtonMetres;
    }

    internal void Reset(float rollingAngularSpeed)
    {
        gear = 1;
        while (gear < Ratios.Length && CoupledRpm(rollingAngularSpeed, gear) >= 7550) gear++;
        rpm = Mathf.Clamp(CoupledRpm(rollingAngularSpeed, gear), IdleRpm, Redline);
        shiftRemaining = load = axleTorque = spinTime = limiterShare = shiftGuard = recoveryTime = 0;
        earlyShiftLatched = false;
        TractionLimited = false;
        DrivenRpm = CoupledRpm(rollingAngularSpeed, gear);
        EarlyShifts = 0;
    }

    internal void Step(float drivenAngularSpeed, float rollingAngularSpeed, float throttle, int contacts,
        bool reverse, bool handbrake, float dt, Rx7ShiftInput assist = default, float tractionScale = 1,
        float tractionTorque = float.PositiveInfinity)
    {
        throttle = Mathf.Clamp(throttle, 0, 1);
        shiftRemaining = Mathf.Max(0, shiftRemaining - dt);
        var engaged = contacts > 0 && !handbrake;
        if (!assist.Enabled || reverse || gear < 0)
        {
            shiftGuard = spinTime = limiterShare = recoveryTime = 0;
            earlyShiftLatched = false;
        }
        shiftGuard = Mathf.Max(0, shiftGuard - dt);
        if (engaged && shiftRemaining == 0)
        {
            var next = SelectGear(rollingAngularSpeed, throttle, reverse);
            if (assist.Enabled && !reverse && gear > 0)
                next = AssistedGear(next, rollingAngularSpeed, drivenAngularSpeed, throttle, assist, dt);
            if (next != gear)
            {
                if (next > 0 && gear > 0) shiftRemaining = ShiftDuration;
                gear = next;
            }
        }
        else spinTime = limiterShare = 0;

        var coupled = CoupledRpm(drivenAngularSpeed, gear);
        DrivenRpm = coupled;
        var launch = Mathf.Lerp(IdleRpm, 2900, throttle);
        var target = engaged ? Mathf.Max(coupled, launch) : Mathf.Lerp(IdleRpm, 6800, throttle);
        rpm = Mathf.MoveToward(rpm, Mathf.Clamp(target, IdleRpm, Redline), 15500 * dt);
        var clutch = shiftRemaining > 0 ? 1 - Mathf.Clamp(shiftRemaining / (ShiftDuration - TorqueCutDuration), 0, 1) : 1;
        var limiter = Mathf.Clamp((Redline - Mathf.Max(coupled, rpm)) / 250, 0, 1);
        load = throttle * (engaged ? clutch * limiter * tractionScale : 1);
        var directionMatches = reverse == (gear < 0);
        var requested = engaged && directionMatches ? TorqueAt(rpm) * load * OverallRatio(gear) * Efficiency : 0;
        var delivered = gear > 0 ? Math.Min(requested, tractionTorque) : requested;
        TractionLimited = delivered < requested;
        if (TractionLimited) load *= delivered / requested;
        axleTorque = delivered * Math.Sign(gear);
    }

    private int AssistedGear(int next, float roadSpeed, float axleSpeed, float throttle, Rx7ShiftInput assist, float dt)
    {
        var roadRpm = CoupledRpm(roadSpeed, gear);
        if (earlyShiftLatched)
        {
            recoveryTime = throttle < .12f || assist.GripRecovered ? recoveryTime + dt : 0;
            if (recoveryTime >= .50f) earlyShiftLatched = false;
        }
        if (assist.HoldGear)
        {
            spinTime = limiterShare = 0;
            if (next < gear || next > gear && roadRpm < 7750) return gear;
            return next;
        }
        if (next < gear)
        {
            if (shiftGuard > 0 && roadRpm > 1600 && throttle > .18f) return gear;
            if (assist.LooseSurface && throttle >= .5f && roadRpm >= LooseDownshiftRpm &&
                HasTractionReserve(DriveTorque(gear, roadRpm, throttle), assist)) return gear;
        }

        var tractionLimitedShift = assist.TractionControl && roadRpm >= UpshiftRpm(throttle) * .92f;
        var canShortShift = next == gear && gear < Ratios.Length && (assist.AllowEarly || tractionLimitedShift) &&
            shiftGuard <= 0 && !earlyShiftLatched &&
            throttle >= .5f && assist.RoadAcceleration < 4f;
        if (!canShortShift)
        {
            spinTime = limiterShare = 0;
            return next;
        }
        spinTime += dt;
        var limiting = CoupledRpm(axleSpeed, gear) >= (tractionLimitedShift ? 7550 : 7750);
        limiterShare = Mathf.Lerp(limiterShare, limiting ? 1 : 0, 1 - Mathf.Exp(-dt * 5));
        var minimumNextRpm = assist.LooseSurface ? LooseShiftRpm : Mathf.Max(3000, Mathf.Lerp(1850, 3450, throttle) + 225);
        var nextRoadRpm = CoupledRpm(roadSpeed, gear + 1);
        var nextTorque = DriveTorque(gear + 1, nextRoadRpm, throttle);
        if (spinTime < .22f || limiterShare < .24f || nextRoadRpm < minimumNextRpm ||
            CoupledRpm(axleSpeed, gear + 1) >= 7600 || nextTorque > assist.AxleGripTorque * 1.15f && !tractionLimitedShift ||
            assist.LooseSurface && !HasTractionReserve(nextTorque, assist)) return gear;
        spinTime = limiterShare = 0;
        shiftGuard = ShiftDuration + .72f;
        recoveryTime = 0;
        earlyShiftLatched = true;
        EarlyShifts++;
        return gear + 1;
    }

    private static bool HasTractionReserve(float driveTorque, Rx7ShiftInput assist) =>
        Math.Min(driveTorque, assist.AxleGripTorque) > assist.RoadResistanceTorque * 1.15f;

    private static float DriveTorque(int gear, float rpm, float throttle) =>
        TorqueAt(rpm) * OverallRatio(gear) * Efficiency * throttle;

    private static float UpshiftRpm(float throttle) => Mathf.Lerp(4100, 7550, throttle);

    private int SelectGear(float rollingAngularSpeed, float throttle, bool reverse)
    {
        if (reverse) return -1;
        if (gear < 0) return 1;
        var roadRpm = CoupledRpm(rollingAngularSpeed, gear);
        var upshift = UpshiftRpm(throttle);
        var downshift = Mathf.Lerp(1850, 3450, throttle);
        if (gear < Ratios.Length && throttle > .05f && roadRpm >= upshift) return gear + 1;
        if (gear > 1 && roadRpm < downshift && CoupledRpm(rollingAngularSpeed, gear - 1) < upshift - 500) return gear - 1;
        return gear;
    }

    private static float CoupledRpm(float angularSpeed, int selectedGear) =>
        Mathf.Abs(angularSpeed) * OverallRatio(selectedGear) * 60 / Mathf.Tau;

    private static float OverallRatio(int selectedGear) => FinalDrive * (selectedGear < 0 ? ReverseRatio : Ratios[selectedGear - 1]);
}
