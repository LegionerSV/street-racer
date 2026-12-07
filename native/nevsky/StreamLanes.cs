using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

internal enum CenterMarking { Dashed, Solid, DoubleSolid }

internal sealed record StreamLanes(int Total, int Forward, int Backward, int BothWays, int OneWay, float Width, bool Estimated, bool Shared)
{
    private static readonly Regex WidthNumber = new(@"^[+-]?\d+(?:[.,]\d+)?", RegexOptions.CultureInvariant);
    internal float PavedWidth { get; init; } = Width;
    internal bool CanVaryPavedWidth { get; init; }
    internal bool SingleOneWay => Total == 1 && (OneWay == 1 && Forward == 1 && Backward == 0 ||
        OneWay == -1 && Backward == 1 && Forward == 0);

    internal bool Travels(bool reverse) => reverse ? OneWay != 1 && Backward > 0 : OneWay != -1 && Forward > 0;

    internal float[] Offsets(bool reverse)
    {
        if (Shared) return [0];
        var own = reverse ? Backward : Forward;
        var other = reverse ? Forward : Backward;
        return Enumerable.Range(0, own).Select(i => -Width / 2 + (other + BothWays + i + .5f) * (Width / Total)).ToArray();
    }

    internal IEnumerable<(float Offset, bool Divider)> Separators()
    {
        if (Shared) yield break;
        for (var i = 1; i < Total; i++)
            yield return (Boundary(i), Divider(i));
    }

    internal float Boundary(int index) => -Width / 2 + index * Width / Total;
    internal bool Divider(int index) => Backward > 0 && (index == Backward || index == Backward + BothWays);

    internal bool OpposingBoundary(int index) =>
        !Shared && OneWay == 0 && BothWays == 0 && Forward > 0 && Backward > 0 && index == Backward;

    internal static CenterMarking Centerline(int count, float laneWidth, bool noOvertaking) =>
        count >= 4 || laneWidth > 3.75f ? CenterMarking.DoubleSolid :
        noOvertaking ? CenterMarking.Solid : CenterMarking.Dashed;

    internal static StreamLanes Read(MapWay way)
    {
        var oneWay = way.Tag("oneway").ToLowerInvariant() switch
        {
            "-1" => -1,
            "no" or "0" or "false" => 0,
            "yes" or "1" or "true" => 1,
            _ => way.Tag("junction") == "roundabout" || way.Tag("highway") == "motorway" ? 1 : 0
        };
        int? Count(string name)
        {
            var value = way.Tag(name).Trim();
            return value.Length > 0 && value.All(char.IsAsciiDigit) && int.TryParse(value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var count) ? Math.Clamp(count, 0, 12) : null;
        }
        int? DirectionalCount(string tag, int direction)
        {
            var turns = way.Tag("turn:" + tag);
            if (turns.Length == 0 && oneWay == direction) turns = way.Tag("turn:lanes");
            return Count(tag) ?? (turns.Length == 0 ? null : turns.Split('|').Length);
        }
        var tagged = Count("lanes");
        var both = Count("lanes:both_ways") ?? 0;
        var forward = DirectionalCount("lanes:forward", 1);
        var back = DirectionalCount("lanes:backward", -1);
        var estimated = tagged == null && forward == null && back == null;
        var tunnel = way.Tag("tunnel");
        var total = tagged is > 0 ? tagged.Value : forward.HasValue || back.HasValue
            ? (forward ?? (oneWay == 0 ? 1 : 0)) + (back ?? (oneWay == 0 ? 1 : 0)) + both
            : oneWay == 0 && tunnel != "building_passage" ? 2 : 1;
        if (oneWay == 1)
        {
            forward ??= Math.Max(0, total - (back ?? 0));
            back ??= Math.Max(0, total - forward.Value);
            total = Math.Max(total, forward.Value + back.Value);
        }
        else if (oneWay == -1)
        {
            back ??= Math.Max(0, total - (forward ?? 0));
            forward ??= Math.Max(0, total - back.Value);
            total = Math.Max(total, forward.Value + back.Value);
        }
        else if (total <= 1)
        {
            if (forward == null && back == null) forward = back = 1;
            else { forward ??= Math.Max(0, 1 - (back ?? 0)); back ??= Math.Max(0, 1 - forward.Value); }
            total = 1;
        }
        else
        {
            var available = Math.Max(2, total - both);
            forward ??= back.HasValue ? Math.Max(0, available - back.Value) : (available + 1) / 2;
            back ??= Math.Max(0, available - forward.Value);
            total = forward.Value + back.Value + both;
        }
        total = Math.Max(1, total);
        var widthTag = way.Tag("width");
        var width = ReadWidth(widthTag) ?? total * 3.4f;
        width = Math.Clamp(width, 3, 40);
        var shared = oneWay == 0 && forward > 0 && back > 0 && (total == 1 || estimated && width < 5.3f);
        var lanes = new StreamLanes(total, forward.Value, back.Value, oneWay == 0 ? both : 0, oneWay, width, estimated, shared);
        var legacyPassingRoom = way.Tag("junction") is not ("roundabout" or "circular") && (tunnel == "yes" ||
            tunnel is "" or "no" && way.Tag("highway") is "motorway_link" or "trunk_link" or "primary_link");
        var physicalWidth = ReadWidth(way.Tag("maxwidth:physical"));
        var unspecifiedWidth = string.IsNullOrWhiteSpace(widthTag);
        var passingRoom = unspecifiedWidth && lanes.SingleOneWay && both == 0 && (!estimated || legacyPassingRoom);
        return lanes with
        {
            PavedWidth = passingRoom ? Math.Min(6.8f, physicalWidth ?? 6.8f) : width,
            CanVaryPavedWidth = unspecifiedWidth && physicalWidth == null && both == 0
        };
    }

    private static float? ReadWidth(string tag)
    {
        var number = WidthNumber.Match(tag.Trim()).Value.Replace(',', '.');
        return float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && float.IsFinite(parsed) && parsed > 0
            ? parsed * (tag.Contains("ft", StringComparison.OrdinalIgnoreCase) || tag.Contains('\'') ? .3048f : 1) : null;
    }
}
