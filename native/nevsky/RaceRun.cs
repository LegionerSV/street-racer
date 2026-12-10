using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal readonly record struct RaceCheckpoint(Vector3 Point, Vector3 Forward, float Left, float Right)
{
    internal Vector3 Across => Forward.Cross(Vector3.Up);
    internal float Width => Right - Left;
    internal Vector3 Center => Point + Across * ((Left + Right) * .5f);
    internal float Depth(Vector3 position) => (position - Point).Dot(Forward);

    internal static RaceCheckpoint Unmapped(Vector3 start, Vector3 point) =>
        new(point, ((point - start) with { Y = 0 }).Normalized(), -9, 9);

    internal static Vector3 ApproachPoint(RaceInfo route, int index)
    {
        var point = CityData.Point(route.Points[index]);
        var final = index == route.Points.Length - 1;
        if (final && route.Kind != "circuit") return point;
        var previous = CityData.Point(route.Points[index - 1]);
        var next = CityData.Point(route.Points[final ? 1 : index + 1]);
        var incoming = new Vector2(point.X - previous.X, point.Z - previous.Z);
        var outgoing = new Vector2(next.X - point.X, next.Z - point.Z);
        var length = incoming.Length();
        return length > .1f && outgoing.LengthSquared() > .01f && Mathf.Abs(incoming.AngleTo(outgoing)) >= .48f
            ? point.Lerp(previous, Mathf.Min(.45f, 7 / length)) : point;
    }

    internal static float FinishStation(RaceInfo route, float length) => length -
        ApproachPoint(route, route.Points.Length - 1).DistanceTo(CityData.Point(route.Points[^1]));

    internal bool Crossed(Vector3 from, Vector3 to)
    {
        var start = Depth(from);
        var end = Depth(to);
        if (start > 0 || end < -.015f || end - start < .001f) return false;
        var at = from.Lerp(to, Mathf.Min(1, -start / (end - start))) - Point;
        var side = at.Dot(Across);
        return side >= Left && side <= Right && Mathf.Abs(at.Y) < 2.5f;
    }

    internal static RaceCheckpoint? At(Vector3 start, Vector3 point, IEnumerable<RoadInfo> roads)
    {
        var forward = ((point - start) with { Y = 0 }).Normalized();
        if (forward == Vector3.Zero) return null;
        var across = forward.Cross(Vector3.Up);
        var sections = new List<(RoadInfo Road, float Side, float Height, float Heading, float Width)>();
        foreach (var road in roads)
        for (var i = 1; i < road.Points.Length; i++)
        {
            var a = CityData.Point(road.Points[i - 1]) - point;
            var b = CityData.Point(road.Points[i]) - point;
            var vector = b - a;
            var heading = (vector with { Y = 0 }).Normalized().Dot(forward);
            if (Mathf.Abs(heading) < .75f) continue;
            var fraction = -a.Dot(forward) / vector.Dot(forward);
            if (fraction < -.001f || fraction > 1.001f) continue;
            fraction = Mathf.Clamp(fraction, 0, 1);
            var cross = a.Lerp(b, fraction);
            var side = cross.Dot(across);
            if (Mathf.Abs(side) <= 24 && Mathf.Abs(cross.Y) <= 2.5f)
            {
                var width = road.PavementWidths is { Length: var count } widths && count == road.Points.Length
                    ? Mathf.Lerp(widths[i - 1], widths[i], fraction) : road.Width;
                sections.Add((road, side, cross.Y, heading, width));
            }
        }
        var closest = sections.Where(section => Mathf.Abs(section.Side) <= section.Width * .5f + 3)
            .OrderBy(section => Mathf.Abs(section.Side) + Mathf.Abs(section.Height) * 2 + (section.Heading < 0 ? 2 : 0))
            .FirstOrDefault();
        if (closest.Road == null) return null;
        var left = closest.Side - closest.Width * .5f;
        var right = closest.Side + closest.Width * .5f;
        foreach (var section in sections)
        {
            var sameWay = section.Road.Way != 0 && section.Road.Way == closest.Road.Way;
            var sameStreet = section.Road.Name == closest.Road.Name && section.Road.Name != "Безымянная улица";
            var a = section.Side - section.Width * .5f;
            var b = section.Side + section.Width * .5f;
            var unnamedPair = section.Road.Name == "Безымянная улица" && section.Road.Name == closest.Road.Name &&
                section.Road.Category == closest.Road.Category && section.Road.Category is "motorway" or "trunk" or "primary" &&
                section.Road.Lanes == section.Road.Offsets.Length && closest.Road.Lanes == closest.Road.Offsets.Length &&
                section.Road.Bridge == closest.Road.Bridge && section.Road.Tunnel == closest.Road.Tunnel &&
                section.Heading * closest.Heading < -.88f && (section.Side - closest.Side) * closest.Heading < 0 &&
                a <= right + 2.5f && b >= left - 2.5f;
            if (section.Heading * closest.Heading >= 0 || Mathf.Abs(section.Height - closest.Height) > 1 ||
                !sameWay && !sameStreet && !unnamedPair)
                continue;
            if (a > right + 5 || b < left - 5) continue;
            left = Mathf.Min(left, a);
            right = Mathf.Max(right, b);
        }
        return new RaceCheckpoint(point + Vector3.Up * closest.Height, forward, left, right);
    }
}

internal readonly record struct RaceGateSite(float Station, Vector3 Point, Vector3 Forward)
{
    internal static RaceGateSite[] Along(RaceInfo route, TravelPath path, RaceTurn[] turns, IEnumerable<RoadInfo> roads)
    {
        var finish = RaceCheckpoint.FinishStation(route, path.Length);
        var junctions = roads.Where(road => road.Points.Length >= 2 && (road.Next.Length > 1 || road.Signal >= 0))
            .Select(road => path.Project(CityData.Point(road.Points[^1]), 0, path.Length))
            .Where(station => turns.All(turn => Math.Abs(turn.Station - station) >= 13));
        var ends = junctions.Concat(turns.Select(turn => turn.Station)).Where(station => station < finish)
            .Append(0).Append(finish)
            .Distinct().Order().ToArray();
        var gates = new List<RaceGateSite>();
        for (var i = 1; i < ends.Length; i++)
        {
            var start = ends[i - 1];
            var length = ends[i] - start;
            if (length < 31) continue;
            var sections = Math.Max(1, Mathf.CeilToInt(length / 155));
            for (var section = 0; section < sections; section++)
            {
                var middle = start + length * (section + .5f) / sections;
                if (middle < 24 || finish - middle < 18) continue;
                var before = path.Sample(middle - 9).Forward;
                var after = path.Sample(middle + 9).Forward;
                if (before.Dot(after) >= .99f) gates.Add(Site(middle));
            }
        }
        gates.Add(Site(finish));
        return gates.ToArray();

        RaceGateSite Site(float station)
        {
            var (point, forward) = path.Sample(station);
            return new RaceGateSite(station, point, forward);
        }
    }

    internal RaceCheckpoint Resolve(IEnumerable<RoadInfo> roads) =>
        RaceCheckpoint.At(Point - Forward, Point, roads) ?? RaceCheckpoint.Unmapped(Point - Forward, Point);
}

internal sealed class RaceRun(RaceInfo route, RaceGateSite[]? sites = null)
{
    internal const float StartCountdown = 5;
    internal RaceInfo Route { get; } = route;
    internal float Countdown { get; private set; } = StartCountdown;
    internal double Seconds { get; private set; }
    internal int Next { get; private set; } = 1;
    internal int Lap { get; private set; } = 1;
    internal int GateCount => sites?.Length ?? Route.Points.Length - 1;
    internal int Passed => (Lap - 1) * GateCount + Next - 1;
    internal bool Finished { get; private set; }
    internal bool Missed { get; private set; }
    internal bool OnReturnApproach { get; private set; }
    internal void ResumeBeforeGate()
    {
        Missed = false;
        OnReturnApproach = false;
    }

    internal float Progress(TravelPath path, Vector3 position)
    {
        if (Finished) return path.Length;
        var wrapping = Lap > 1 && Next == 1;
        if (sites == null || wrapping)
        {
            var nearby = path.ProgressNear(position, Next, wrapping);
            if (sites == null || nearby < 0) return nearby;
        }
        var lower = Next > 1 ? sites[Next - 2].Station : 0;
        return path.Project(position, lower, sites[Next - 1].Station);
    }

    internal void Step(Vector3 from, Vector3 to, float dt, RaceCheckpoint? checkpoint = null,
        (Vector3 From, Vector3 To)? afterHandoff = null)
    {
        if (Finished) return;
        if (Countdown > 0) { Countdown = Mathf.Max(0, Countdown - dt); return; }
        Seconds += dt;
        var section = checkpoint ?? (sites is { } plan ? plan[Next - 1].Resolve([]) :
            RaceCheckpoint.Unmapped(CityData.Point(Route.Points[Next - 1]), RaceCheckpoint.ApproachPoint(Route, Next)));
        if (!Crossed(section, from, to) &&
            (afterHandoff is not { } movement || !Crossed(section, movement.From, movement.To)))
            return;
        Missed = false;
        OnReturnApproach = false;
        Next++;
        if (Next <= GateCount) return;
        if (Lap >= Route.Laps) Finished = true;
        else { Lap++; Next = 1; }
    }

    private bool Crossed(RaceCheckpoint section, Vector3 from, Vector3 to)
    {
        if (section.Crossed(from, to)) return true;
        if (section.Depth(from) <= 0 && section.Depth(to) > 0)
        {
            Missed = true;
            OnReturnApproach = false;
        }
        else if (Missed && section.Depth(to) <= -4)
        {
            var side = (to - section.Point).Dot(section.Across);
            OnReturnApproach |= side > section.Left + .7f && side < section.Right - .7f;
        }
        return false;
    }

    internal static (float Station, float Lane)[] Grid(RaceCheckpoint? front, RaceCheckpoint? back)
    {
        const float spacing = 7;
        if (front is { } first && back is { } second)
        {
            var left = Mathf.Max(first.Left, second.Left);
            var right = Mathf.Min(first.Right, second.Right);
            if (right - left >= 5.2f)
            {
                var middle = (left + right) * .5f;
                return [(spacing, middle + 1.4f), (spacing, middle - 1.4f), (0, middle - 1.4f), (0, middle + 1.4f)];
            }
        }
        var lane = back is { } section ? (section.Left + section.Right) * .5f : 0;
        return [(spacing * 3, lane), (spacing * 2, lane), (spacing, lane), (0, lane)];
    }

    internal (string Arrow, float Meters) ReturnTo(RaceCheckpoint gate, Vector3 position, Vector3 heading)
    {
        var lane = gate.Width >= 2.8f ? Mathf.Clamp(0, gate.Left + 1.4f, gate.Right - 1.4f) :
            (gate.Left + gate.Right) * .5f;
        var target = gate.Point + gate.Across * lane - (OnReturnApproach ? Vector3.Zero : gate.Forward * 6);
        var delta = (target - position) with { Y = 0 };
        if (delta.LengthSquared() < 1) delta = (gate.Center - position) with { Y = 0 };
        var angle = heading.SignedAngleTo(delta.Normalized(), Vector3.Up);
        var arrow = Mathf.Abs(angle) >= 2.45f ? "↶" : Mathf.Abs(angle) < .35f ? "↑" : angle < 0 ? "↱" : "↰";
        return (arrow, delta.Length());
    }
}

internal readonly record struct RaceTurn(float Station, float Angle)
{
    internal static RaceTurn[] Along(TravelPath path, RaceInfo route)
    {
        var turns = new List<RaceTurn>();
        if (route.Laps > 1)
            Add(0, path.Sample(path.Length - 14).Forward, path.Sample(14).Forward);
        for (var i = 1; i < route.Points.Length - 1; i++)
        {
            var station = path.DistanceAt(i);
            var pivot = CityData.Point(route.Points[i]);
            Add(station, pivot - path.Sample(station - 14).Point, path.Sample(station + 14).Point - pivot);
        }
        return turns.ToArray();

        void Add(float station, Vector3 before, Vector3 after)
        {
            var first = new Vector2(before.X, before.Z);
            var second = new Vector2(after.X, after.Z);
            if (first.LengthSquared() < .001f || second.LengthSquared() < .001f) return;
            var angle = first.AngleTo(second);
            if (Mathf.Abs(angle) < .48f) return;
            if (turns.Count > 0 && station - turns[^1].Station < 28 && Math.Sign(angle) == Math.Sign(turns[^1].Angle))
            {
                if (Mathf.Abs(angle) > Mathf.Abs(turns[^1].Angle)) turns[^1] = new RaceTurn(station, angle);
            }
            else turns.Add(new RaceTurn(station, angle));
        }
    }

    internal static (string Arrow, float Meters) Ahead(RaceTurn[] turns, float station, float length, bool anotherLap)
    {
        foreach (var turn in turns)
            if (turn.Station >= station + 1) return Describe(turn.Angle, turn.Station - station);
        if (anotherLap && turns.Length > 0) return Describe(turns[0].Angle, length - station + turns[0].Station);
        return ("↑", Mathf.Max(0, length - station));

        static (string, float) Describe(float angle, float distance) => distance > 350
            ? ("↑", distance) : (angle > 0 ? "↱" : "↰", distance);
    }
}

internal sealed class TravelPath
{
    private readonly Vector3[] points;
    private readonly float[] lengths;
    internal float Length => lengths[^1];
    internal TravelPath(float[][] data)
    {
        points = System.Array.ConvertAll(data, CityData.Point);
        lengths = new float[points.Length];
        for (int i = 1; i < points.Length; i++)
            lengths[i] = lengths[i - 1] + points[i].DistanceTo(points[i - 1]);
    }

    internal float DistanceAt(int index) => lengths[Mathf.Clamp(index, 0, lengths.Length - 1)];
    internal float Project(Vector3 position, float from, float to)
    {
        var start = Section(from).Index;
        var end = Section(to).Index;
        var station = from;
        var best = float.PositiveInfinity;
        for (var i = start; i <= end; i++)
        {
            var span = points[i] - points[i - 1];
            var projected = (position - points[i - 1]).Dot(span) / Mathf.Max(.001f, span.LengthSquared());
            var low = Math.Max(from, lengths[i - 1]);
            var high = Math.Min(to, lengths[i]);
            if (low > high) continue;
            var candidate = Mathf.Clamp(Mathf.Lerp(lengths[i - 1], lengths[i], projected), low, high);
            var ratio = (candidate - lengths[i - 1]) / Mathf.Max(.001f, lengths[i] - lengths[i - 1]);
            var error = position.DistanceSquaredTo(points[i - 1].Lerp(points[i], ratio));
            if (error >= best) continue;
            best = error;
            station = candidate;
        }
        return station;
    }

    internal float ProgressNear(Vector3 position, int next, bool wrapping = false)
    {
        var first = Mathf.Clamp(next - 2, 0, points.Length - 2);
        var last = Mathf.Clamp(next, 1, points.Length - 1);
        var station = lengths[first];
        var best = float.PositiveInfinity;
        for (var i = first + 1; i <= last; i++)
            Consider(i, 0);
        if (wrapping) Consider(points.Length - 1, -Length, 9);
        return station;

        void Consider(int i, float offset, float reach = float.PositiveInfinity)
        {
            var start = points[i - 1];
            var span = points[i] - start;
            var fraction = Mathf.Clamp((position - start).Dot(span) / Mathf.Max(.001f, span.LengthSquared()), 0, 1);
            var distance = position.DistanceSquaredTo(start + span * fraction);
            var candidate = Mathf.Lerp(lengths[i - 1], lengths[i], fraction) + offset;
            if (distance >= best || candidate < -reach) return;
            best = distance;
            station = candidate;
        }
    }

    internal (Vector3 Point, Vector3 Forward) Sample(float distance)
    {
        var (index, fraction) = Section(distance);
        var a = points[index - 1];
        var b = points[index];
        var diff = b - a;
        var direction = new Vector3(diff.X, 0, diff.Z).Normalized();
        return (a.Lerp(b, fraction), direction);
    }

    internal float Interpolate(float[] samples, float distance)
    {
        var (index, fraction) = Section(distance);
        return Mathf.Lerp(samples[index - 1], samples[index], fraction);
    }

    private (int Index, float Fraction) Section(float distance)
    {
        distance = Mathf.Clamp(distance, 0, Length);
        var index = System.Array.BinarySearch(lengths, distance);
        if (index < 0) index = ~index;
        index = Mathf.Clamp(index, 1, points.Length - 1);
        return (index, Mathf.Clamp((distance - lengths[index - 1]) / Mathf.Max(.001f, lengths[index] - lengths[index - 1]), 0, 1));
    }
}
