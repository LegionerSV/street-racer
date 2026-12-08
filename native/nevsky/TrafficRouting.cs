using System;
using System.Linq;
using Godot;
using static StreetMapBuilder.LaneTurn;

internal readonly record struct TrafficExit(RoadInfo Road, StreetMapBuilder.LaneTurn Turn, int Lanes)
{
    internal bool AllowsLane(int lane) => (Lanes & (1 << lane)) != 0;

    internal int DepartureLane(int approach)
    {
        var right = Turn == Right;
        var fromSide = right ? Lanes >> (approach + 1) : Lanes & ((1 << approach) - 1);
        var rank = Math.Min(Road.Offsets.Length - 1, System.Numerics.BitOperations.PopCount((uint)fromSide));
        return right ? Road.Offsets.Length - 1 - rank : rank;
    }
}

internal static class TrafficRouting
{
    internal static bool IsAccess(RoadInfo road) => road.Category is "service" or "living_street" or "track";
    internal static bool BusStreet(RoadInfo road) => !IsAccess(road) && !road.Shared &&
        road.Category is not ("motorway" or "motorway_link" or "trunk_link") && road.Offsets.Length > 0;
    internal static int AllLanes(RoadInfo road) => (1 << road.Offsets.Length) - 1;
    internal static float TurnBuffer(RoadInfo road) => Mathf.Min(12, road.Width * .75f + 2);

    internal static TrafficExit Describe(RoadInfo road, RoadInfo next, bool junction)
    {
        var all = AllLanes(road);
        var from = road.TrafficPath;
        var into = next.TrafficPath;
        var outgoing = into.Sample(0).Forward;
        var incoming = from.Sample(from.Length).Forward;
        var angle = -incoming.SignedAngleTo(outgoing, Vector3.Up);
        var side = angle > 0 ? Right : Left;
        var markedDivergence = road.Way != next.Way && (next.Category?.EndsWith("_link", StringComparison.Ordinal) == true ||
            IsAccess(next)) && road.TurnLanes?.Any(lane => (lane & side) != 0) == true;
        var turn = road.Way == next.Way && !junction || next.ContinuesTaper(road) ||
            Mathf.Abs(angle) <= (markedDivergence ? .17f : .48f) ? Through : side;
        if (turn == Through && !junction && (road.Way == next.Way || next.ContinuesTaper(road)))
            return new(next, turn, all);

        var lanes = 0;
        var unknown = all;
        if (road.TurnLanes is { } markings && markings.Length == road.Offsets.Length)
            for (var i = 0; i < markings.Length; i++)
            {
                if ((markings[i] & turn) != 0) lanes |= 1 << i;
                if (markings[i] != None) unknown &= ~(1 << i);
            }
        if (turn == Through) lanes |= unknown;
        if (lanes == 0 && turn != Through && unknown != 0)
        {
            var edge = turn == Right ? road.Offsets.Length - 1 : 0;
            if ((unknown & (1 << edge)) != 0) lanes = 1 << edge;
        }
        return new(next, turn, lanes);
    }

    internal static TrafficExit? Choose(RoadInfo road, TrafficExit[] exits, int id, bool bus, bool missingStreet)
    {
        if (bus) exits = exits.Where(exit => BusStreet(exit.Road)).ToArray();
        if (exits.Length == 0) return null;
        var streets = exits.Where(exit => !IsAccess(exit.Road)).ToArray();
        var access = exits.Where(exit => IsAccess(exit.Road)).ToArray();
        if (streets.Length == 0 && missingStreet) return null;
        var seed = unchecked(id * 193 + (int)(road.To ^ (road.To >> 32)) * 991 + (int)road.Way);
        var options = streets.Length == 0 || access.Length > 0 && NativeFleet.Seed(seed + 95) < .003
            ? access : streets;
        if (road.Category == "motorway" && options.Any(exit => exit.Road.Category == "motorway"))
            options = options.Where(exit => exit.Road.Category == "motorway").ToArray();
        Array.Sort(options, (a, b) => StringComparer.Ordinal.Compare(a.Road.Id, b.Road.Id));
        double Weight(TrafficExit exit)
        {
            if (exit.Road.Way == road.Way || road.Name != "Безымянная улица" && exit.Road.Name == road.Name) return 7;
            return exit.Turn == Through ? 4 : 1;
        }
        var ticket = NativeFleet.Seed(seed) * options.Sum(Weight);
        foreach (var exit in options)
            if ((ticket -= Weight(exit)) < 0) return exit;
        return options[^1];
    }

    internal static int NearestLane(RoadInfo road, int lanes, float offset)
    {
        var nearest = -1;
        for (var lane = 0; lane < road.Offsets.Length; lane++)
            if ((lanes & (1 << lane)) != 0 && (nearest < 0 ||
                Mathf.Abs(offset - road.Offsets[lane]) < Mathf.Abs(offset - road.Offsets[nearest])))
                nearest = lane;
        return nearest;
    }
}
