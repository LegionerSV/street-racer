using System;
using System.Collections.Generic;
using Godot;

internal readonly record struct RivalObstacle(float Ahead, float Lane, float Speed);

internal sealed class RivalDriver(StationPath route, int laps, RacerTraits traits, float start)
{
    private const float RideHeight = .88f;
    private float station = start;
    private float stuckFor;
    private float End => route.Length * laps;
    internal RacerTraits Traits => traits;
    internal float Distance { get; private set; } = start;
    internal float Speed { get; private set; }
    internal bool Finished => Distance >= End - .12f;
    internal static float Lead(IReadOnlyList<RivalObstacle> obstacles, float lane)
    {
        var lead = 100f;
        foreach (var obstacle in obstacles)
            if (obstacle.Ahead > 0 && Mathf.Abs(obstacle.Lane - lane) < 2.1f)
                lead = Mathf.Min(lead, obstacle.Ahead);
        return lead;
    }

    internal static float? PassingLane(IReadOnlyList<RivalObstacle> obstacles, float lane, float speed,
        float left, float right, float reach)
    {
        var target = lane;
        var best = float.PositiveInfinity;
        foreach (var blocker in obstacles)
        {
            if (blocker.Ahead < -3 || blocker.Ahead > reach || Mathf.Abs(blocker.Lane - lane) >= 2.1f ||
                blocker.Speed > speed + 1) continue;
            Consider(blocker.Lane - 2.8f);
            Consider(blocker.Lane + 2.8f);
            Consider(left);
            Consider(right);
        }
        return float.IsFinite(best) ? target : null;

        void Consider(float candidate)
        {
            var change = Mathf.Abs(candidate - lane);
            if (candidate < left || candidate > right || change < 1.8f || change >= best) return;
            foreach (var obstacle in obstacles)
            {
                var ahead = obstacle.Ahead;
                var closing = Mathf.Max(0, speed - obstacle.Speed);
                var clearance = Mathf.Max(reach, 9 + closing * 2);
                if (ahead >= -6 && ahead <= clearance && Mathf.Abs(obstacle.Lane - candidate) < 2.6f)
                    return;
                if (ahead > -5 && ahead < 7 && obstacle.Lane > Mathf.Min(lane, candidate) &&
                    obstacle.Lane < Mathf.Max(lane, candidate)) return;
            }
            target = candidate;
            best = change;
        }
    }

    internal static bool CanContinuePass(IReadOnlyList<RivalObstacle> obstacles, float home, float passing, float speed)
    {
        var blockedHome = false;
        var reach = Mathf.Clamp(24 + speed * 1.65f, 35, 75);
        foreach (var obstacle in obstacles)
        {
            if (obstacle.Ahead < -7) continue;
            if (Mathf.Abs(obstacle.Lane - passing) < 2.45f && obstacle.Ahead > 0 &&
                obstacle.Ahead < 14 + Mathf.Max(0, speed - obstacle.Speed) * 2.5f)
                return false;
            if (Mathf.Abs(obstacle.Lane - home) < 2.45f && obstacle.Ahead < reach &&
                (obstacle.Ahead < 12 || obstacle.Speed < speed + .75f))
                blockedHome = true;
        }
        return blockedHome;
    }

    internal void RecoverAt(PlayerCar car, float distance, float lane)
    {
        Distance = distance;
        Speed = 0;
        Place(car, lane);
    }

    internal (Vector3 Point, Vector3 Forward) Sample(float distance)
    {
        distance = Mathf.Clamp(distance, 0, End);
        return route.Sample(laps > 1 && distance < End ? distance % route.Length : Mathf.Min(route.Length, distance));
    }

    internal Vector3 PositionForGap(PlayerCar car, bool physical, float lane)
    {
        if (physical) return car.Position;
        var (point, heading) = Sample(Distance);
        return point + heading.Cross(Vector3.Up) * lane + Vector3.Up * RideHeight;
    }

    internal void Place(PlayerCar car, float lane, float virtualStep = 0)
    {
        station = Distance;
        var (point, heading) = Sample(station);
        var position = point + heading.Cross(Vector3.Up) * lane + Vector3.Up * RideHeight;
        var yaw = Mathf.Atan2(-heading.X, -heading.Z);
        if (virtualStep > 0) { car.MoveOnRoute(position, yaw, Speed, virtualStep); return; }
        car.StartExercise(position, yaw, Speed);
        car.ComputerControls = default(DriverControls);
        stuckFor = 0;
    }

    internal void StepVirtual(float lead, float wetness, float dt)
    {
        var target = TargetSpeed(Distance, lead, wetness);
        Speed = Mathf.MoveToward(Speed, target, (target < Speed ? 8 : 6) * dt);
        Distance = Mathf.Min(End, Distance + Speed * dt);
    }

    internal void Step(PlayerCar car, float lane, float lead, float dt)
    {
        var position = car.Position;
        var speed = new Vector2(car.LinearVelocity.X, car.LinearVelocity.Z).Length();
        var (near, error) = Project(position, speed);
        if (error < 12)
        {
            station = near;
            Distance = Mathf.Max(Distance, station);
        }
        Speed = speed;
        var target = TargetSpeed(station, lead, car.Wetness);
        stuckFor = target > 3 && (Speed < 1.1f || error > 11) ? stuckFor + dt : 0;
        if (!position.IsFinite() || position.Y < Sample(station).Point.Y - 5 || stuckFor > 5)
        {
            Speed = 0;
            Place(car, lane);
            return;
        }
        var forward = -car.Basis.Z with { Y = 0 };
        forward = forward.Normalized();
        var right = forward.Cross(Vector3.Up);
        var headingSpeed = car.LinearVelocity.Dot(forward);
        var look = 4.5f + Mathf.Min(speed, target + 3) * .45f;
        var (aim, direction) = Sample(station + look);
        var relative = (aim + direction.Cross(Vector3.Up) * lane - position) with { Y = 0 };
        var fromRear = relative + forward * 1.35f;
        var angle = Mathf.Atan(5.5f * fromRear.Dot(right) / Mathf.Max(1, fromRear.LengthSquared()));
        if (fromRear.Dot(forward) < 0) angle = Mathf.Sign(relative.Dot(right)) * .61f;
        var steeringLimit = car.SteeringFor(1, headingSpeed, car.Grip, false).Angle;
        var steering = Mathf.Clamp(angle / Mathf.Max(.01f, steeringLimit), -1, 1);
        var speedError = target - Mathf.Max(0, headingSpeed);
        car.ComputerControls = new DriverControls(steering, Mathf.Clamp(speedError * .29f, 0, 1),
            Mathf.Clamp((-speedError - .3f) * .24f, 0, 1));
    }

    private (float Station, float Error) Project(Vector3 position, float speed)
    {
        var startAt = Mathf.Max(0, station - 8);
        var endAt = Mathf.Min(End, station + 8 + speed * .24f);
        var best = station;
        var bestError = float.PositiveInfinity;
        var a = Sample(startAt).Point;
        for (var from = startAt; from < endAt;)
        {
            var to = Mathf.Min(from + 2, endAt);
            var b = Sample(to).Point;
            var span = b - a;
            var fraction = Mathf.Clamp((position - a).Dot(span) / Mathf.Max(.0001f, span.LengthSquared()), 0, 1);
            var error = position.DistanceSquaredTo(a + span * fraction);
            if (error < bestError)
            {
                bestError = error;
                best = Mathf.Lerp(from, to, fraction);
            }
            from = to;
            a = b;
        }
        return (best, Mathf.Sqrt(bestError));
    }

    private float TargetSpeed(float distance, float lead, float wetness)
    {
        var target = 44 * (.84f + traits.Accuracy * .2f);
        var grip = CityWeather.AsphaltGrip(wetness);
        var look = 22 + traits.Reaction * 24;
        for (float ahead = 0; ahead <= look; ahead += 6)
        {
            var before = Sample(distance + ahead - 4).Forward;
            var after = Sample(distance + ahead + 4).Forward;
            var curve = Mathf.Abs(before.SignedAngleTo(after, Vector3.Up)) / 8;
            var cornerSpeedSquared = (4.8f + traits.Accuracy * 2) * grip / Mathf.Max(.001f, curve);
            target = Mathf.Min(target, Mathf.Sqrt(cornerSpeedSquared + 2 * 6.5f * grip * ahead));
        }
        return Mathf.Min(target, Mathf.Max(0, (lead - 4) / (1.1f - traits.Aggression * .45f)));
    }
}
