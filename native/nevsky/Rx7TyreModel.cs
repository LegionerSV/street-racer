using System;
using Godot;

internal enum Rx7Differential { EqualTorque, Welded, Torsen, Open }

internal static class Rx7TyreModel
{
    internal const float WheelInertia = 2.4f;
    private const float PeakLongitudinalSlip = .12f, PeakLateralSlip = .18f;
    private const float LongitudinalGrip = 1.25f, FrontLateralGrip = 1.25f, RearLateralGrip = 1.4f;
    private const float SlidingGrip = .76f, MinimumReferenceSpeed = 3;
    private const float TorsenBiasRatio = 2;
    private const float OpenCarrierInertia = .9f;
    private const int Substeps = 2, SolverIterations = 12;

    internal readonly record struct Contact(Vector2 RoadSpeed, float Load, float Grip, bool Front, float LateralAssist = 0)
    {
        internal float LongitudinalLimit => Rx7TyreModel.LongitudinalLimit(Load, Grip);
        internal Vector2 Force(float treadSpeed) => Rx7TyreModel.Force(treadSpeed, RoadSpeed, Load, Grip, Front, LateralAssist);
    }

    internal static float LongitudinalLimit(float load, float grip) => LongitudinalGrip * load * grip;

    internal static Vector2 Force(float treadSpeed, Vector2 roadSpeed, float load, float grip, bool front, float lateralAssist = 0)
    {
        var peak = new Vector2(LongitudinalGrip, front ? FrontLateralGrip : RearLateralGrip) * (load * grip);
        if (peak.X <= 0) return Vector2.Zero;
        var slip = SlipDemand(treadSpeed, roadSpeed);
        slip.Y += lateralAssist / (2 * peak.Y);
        var amount = slip.Length();
        if (amount <= .000001f) return Vector2.Zero;
        var excess = Math.Max(0, amount - 1);
        var force = amount <= 1 ? amount * (2 - amount) : 1 - (1 - SlidingGrip) * excess * excess / (1 + excess * excess);
        return peak * slip * (force / amount);
    }

    internal static (float Smoke, float Skid) DrySlipEffects(float treadSpeed, Vector2 roadSpeed, Vector2 force)
    {
        var sliding = Mathf.SmoothStep(1, 2.2f, SlipDemand(treadSpeed, roadSpeed).Length());
        var dissipation = force.Dot(new Vector2(treadSpeed - roadSpeed.X, -roadSpeed.Y));
        return (sliding * Mathf.SmoothStep(3000, 18000, dissipation),
            sliding * Mathf.SmoothStep(2000, 11000, dissipation));
    }

    private static Vector2 SlipDemand(float treadSpeed, Vector2 roadSpeed)
    {
        var reference = Math.Max(MinimumReferenceSpeed, Math.Abs(roadSpeed.X));
        return new Vector2(
            (treadSpeed - roadSpeed.X) / (Math.Max(reference, Math.Abs(treadSpeed)) * PeakLongitudinalSlip),
            -roadSpeed.Y / (reference * PeakLateralSlip));
    }

    internal static (float AngularSpeed, Vector2 Force) Step(float angularSpeed, float radius, float driveTorque,
        float brakeTorque, Vector2 roadSpeed, float load, float grip, bool front, bool locked, float dt, float lateralAssist = 0)
    {
        if (locked) return (0, Force(0, roadSpeed, load, grip, front, lateralAssist));
        if (load <= 0 || grip <= 0)
            return (Mathf.MoveToward(angularSpeed + driveTorque * dt / WheelInertia, 0, brakeTorque * dt / WheelInertia), Vector2.Zero);

        var step = dt / (WheelInertia * Substeps);
        var contact = new Contact(roadSpeed, load, grip, front, lateralAssist);
        var impulse = Vector2.Zero;
        for (var i = 0; i < Substeps; i++)
        {
            var result = Advance(angularSpeed, radius, driveTorque, brakeTorque, step, contact);
            angularSpeed = result.Speed;
            impulse += result.Left;
        }
        return (angularSpeed, impulse / Substeps);
    }

    internal static (float LeftSpeed, float RightSpeed, Vector2 LeftForce, Vector2 RightForce) StepAxle(
        Rx7Differential mode, Vector2 angularSpeed, float radius, float driveTorque, float brakeTorque,
        Contact left, Contact right, bool locked, float dt) =>
        StepAxle(mode, angularSpeed, radius, driveTorque, Vector2.One * (brakeTorque * .5f), left, right, locked, dt);

    internal static float CarrierSpeed(float left, float right) => (left + right) * .5f;

    internal static (float LeftSpeed, float RightSpeed, Vector2 LeftForce, Vector2 RightForce) StepAxle(
        Rx7Differential mode, Vector2 angularSpeed, float radius, float driveTorque, Vector2 brakeTorque,
        Contact left, Contact right, bool locked, float dt)
    {
        if (locked) return (0, 0, left.Force(0), right.Force(0));

        var wheelStep = dt / (WheelInertia * Substeps);
        var halfDrive = driveTorque * .5f;
        var biasLimit = mode == Rx7Differential.Torsen ? Math.Abs(halfDrive) * (TorsenBiasRatio - 1) / (TorsenBiasRatio + 1) : 0;
        var leftForce = Vector2.Zero;
        var rightForce = Vector2.Zero;
        for (var i = 0; i < Substeps; i++)
        {
            var bias = 0f;
            if (mode == Rx7Differential.Welded || biasLimit > 0)
            {
                var common = Advance(CarrierSpeed(angularSpeed.X, angularSpeed.Y), radius, driveTorque, brakeTorque.X + brakeTorque.Y,
                    wheelStep * .5f, left, right);
                var leftTorque = (common.Speed - angularSpeed.X) / wheelStep + common.Left.X * radius;
                var rightTorque = (common.Speed - angularSpeed.Y) / wheelStep + common.Right.X * radius;
                var requiredBias = (leftTorque - rightTorque + Mathf.Sign(common.Speed) * (brakeTorque.X - brakeTorque.Y)) * .5f;
                // Torsen resists differentiation up to the torque split allowed by its bias ratio.
                if (mode == Rx7Differential.Welded || Math.Abs(requiredBias) <= biasLimit)
                {
                    angularSpeed = new Vector2(common.Speed, common.Speed);
                    leftForce += common.Left;
                    rightForce += common.Right;
                    continue;
                }
                bias = Mathf.Clamp(requiredBias, -biasLimit, biasLimit);
            }

            var shaftTorque = halfDrive;
            if (mode == Rx7Differential.Open)
            {
                var carrier = CarrierSpeed(angularSpeed.X, angularSpeed.Y);
                for (var iteration = 0; iteration < 4; iteration++)
                {
                    var l = Advance(angularSpeed.X, radius, shaftTorque, brakeTorque.X, wheelStep, left);
                    var r = Advance(angularSpeed.Y, radius, shaftTorque, brakeTorque.Y, wheelStep, right);
                    var carrierAcceleration = (CarrierSpeed(l.Speed, r.Speed) - carrier) / (dt / Substeps);
                    shaftTorque = (driveTorque - OpenCarrierInertia * carrierAcceleration) * .5f;
                }
            }
            var leftStep = Advance(angularSpeed.X, radius, shaftTorque + bias, brakeTorque.X, wheelStep, left);
            var rightStep = Advance(angularSpeed.Y, radius, shaftTorque - bias, brakeTorque.Y, wheelStep, right);
            angularSpeed = new Vector2(leftStep.Speed, rightStep.Speed);
            leftForce += leftStep.Left;
            rightForce += rightStep.Left;
        }
        return (angularSpeed.X, angularSpeed.Y, leftForce / Substeps, rightForce / Substeps);
    }

    private static (float Speed, Vector2 Left, Vector2 Right) Advance(float angularSpeed, float radius, float driveTorque,
        float brakeTorque, float step, Contact left, Contact right = default)
    {
        var brakeStep = brakeTorque * step;
        var bound = step * radius * (left.LongitudinalLimit + right.LongitudinalLimit);
        var leftAtRest = left.Force(0);
        var rightAtRest = right.Force(0);
        var free = angularSpeed + driveTorque * step;
        var fromRest = free - (leftAtRest.X + rightAtRest.X) * radius * step;
        if (Math.Abs(fromRest) <= brakeStep) return (0, leftAtRest, rightAtRest);

        var freeBraked = free - Math.Sign(fromRest) * brakeStep;
        var lower = freeBraked - bound;
        var upper = freeBraked + bound;
        if (fromRest > 0) lower = Math.Max(0, lower);
        else upper = Math.Min(0, upper);

        // The same contact force balances the wheel impulse and acts on the body.
        for (var iteration = 0; iteration < SolverIterations; iteration++)
        {
            var middle = (lower + upper) * .5f;
            var tread = middle * radius;
            var longitudinal = left.Force(tread).X + right.Force(tread).X;
            if (middle + longitudinal * radius * step > freeBraked) upper = middle;
            else lower = middle;
        }
        var speed = (lower + upper) * .5f;
        return (speed, left.Force(speed * radius), right.Force(speed * radius));
    }
}
