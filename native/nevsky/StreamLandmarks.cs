using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class StreamLandmarks
{
    internal static IEnumerable<MapArea> Refine(IEnumerable<MapArea> source, Vector3? smolnyPortico = null)
    {
        foreach (var area in source)
        {
            if (area.Id is 30121247 or 30121249 && area.Tag("building") == "roof")
            {
                foreach (var piece in SmolnyPavilion(area)) yield return piece;
                continue;
            }
            if (area.Id == 2133719 && area.Tag("building") == "government" && smolnyPortico is { } portico)
            {
                yield return area with { Tags = new(area.Tags) { ["height"] = "15.8", ["building:levels"] = "3",
                    ["building:colour"] = "#c9b580", ["roof:colour"] = "#687775" } };
                yield return SmolnyInstituteArt.Footprint(portico);
                continue;
            }
            if (area.Tag("wikidata") != "Q1636756")
            {
                yield return area;
                continue;
            }

            yield return area with
            {
                Tags = new(area.Tags) { ["height"] = "12.8", ["building:colour"] = "#af777b",
                    ["roof:colour"] = "#767e79", ["windows"] = "no" }
            };
            var center = area.Bounds.GetCenter();
            const string pink = "#af777b";
            const string stone = "#e8dbce";
            yield return Tower("center", center, 3.9f, "16.6", "12.6", pink, "flat", "0", "#79847b");
            yield return Tower("spire", center, 1.58f, "24.2", "16.5", stone, "cone", "5.9", "#69746d");
            var n = 0;
            foreach (var direction in new[] { Vector2.Up, Vector2.Left, Vector2.Right, Vector2.Down })
            {
                var anchor = center + direction * (Math.Min(area.Bounds.Size.X, area.Bounds.Size.Y) * .31f);
                if (!area.Contains(new Vector3(anchor.X, 0, anchor.Y))) continue;
                yield return Tower("corner-" + n, anchor, 1.15f, "19.8", "11.5", stone, "cone", "5.6", "#6a756c");
                n++;
            }

            for (var i = 0; i < area.Outer.Length; i += 3)
            {
                var point = area.Outer[i];
                var anchor = new Vector2(point.X, point.Z);
                var outward = (anchor - center).Normalized();
                yield return Tower("pilaster-" + i, anchor + outward * .12f, .24f, "12.7", "0", stone, "flat", "0", stone);
            }

            MapArea Tower(string id, Vector2 anchor, float radius, string height, string minHeight,
                string colour, string roof, string rise, string roofColour)
            {
                var contour = Enumerable.Range(0, 12).Select(index =>
                    anchor + Vector2.FromAngle(index * Mathf.Tau / 12) * radius).Select(p => new Vector3(p.X, 0, p.Y)).ToArray();
                return new MapArea(area.Key + "/" + id, area.Id, new()
                {
                    ["building:part"] = "yes", ["building"] = "church", ["windows"] = "no",
                    ["height"] = height, ["min_height"] = minHeight, ["building:colour"] = colour,
                    ["roof:shape"] = roof, ["roof:height"] = rise, ["roof:colour"] = roofColour
                }, contour, []);
            }
        }
    }

    private static IEnumerable<MapArea> SmolnyPavilion(MapArea area)
    {
        const string plaster = "#e7e1d3";
        var flat = area.Bounds.GetCenter();
        var center = new Vector3(flat.X, 0, flat.Y);
        var axis = area.Outer.Select((p, i) => area.Outer[(i + 1) % area.Outer.Length] - p)
            .MaxBy(side => side.LengthSquared()).Normalized();
        if (axis.X < 0) axis = -axis;
        var inward = axis.Cross(Vector3.Up) * (area.Id == 30121247 ? -1 : 1);
        var halfWidth = area.Outer.Max(p => Math.Abs((p - center).Dot(axis)));
        var halfDepth = area.Outer.Max(p => Math.Abs((p - center).Dot(inward)));
        yield return area with { Tags = new(area.Tags) { ["building"] = "service", ["height"] = "5.4",
            ["min_height"] = "4.48", ["building:colour"] = plaster, ["roof:colour"] = "#6f7773" } };
        yield return SmolnyPiece(area, "rear-wall", Rectangle(center - inward * (halfDepth - .46f), axis, halfWidth - .2f, .36f),
            "4.52", "0", plaster);
        yield return SmolnyPiece(area, "plinth", Rectangle(center, axis, halfWidth - .06f, halfDepth - .06f), ".24", "0", "#a9a197");
        for (var i = 0; i < 5; i++)
        {
            var anchor = center + inward * (halfDepth - .75f) + axis * Mathf.Lerp(-halfWidth + 1, halfWidth - 1, i / 4f);
            yield return SmolnyPiece(area, $"column-{i}", Disc(anchor, .43f), "4.52", ".20", plaster);
            yield return SmolnyPiece(area, $"capital-{i}", Rectangle(anchor, axis, .55f, .55f), "4.51", "4.24", plaster);
        }
    }

    private static MapArea SmolnyPiece(MapArea area, string part, Vector3[] ring, string height, string floor, string colour)
    {
        return new MapArea(area.Key + "/" + part, area.Id, new()
        {
            ["building"] = "service", ["height"] = height, ["min_height"] = floor, ["building:colour"] = colour
        }, ring, []);
    }

    private static Vector3[] Rectangle(Vector3 center, Vector3 axis, float halfWidth, float halfDepth)
    {
        var u = axis * halfWidth;
        var v = axis.Cross(Vector3.Up) * halfDepth;
        return [center - u - v, center + u - v, center + u + v, center - u + v];
    }

    private static Vector3[] Disc(Vector3 center, float radius) => Enumerable.Range(0, 12)
        .Select(i => Vector2.FromAngle(i * Mathf.Tau / 12) * radius).Select(p => center + new Vector3(p.X, 0, p.Y)).ToArray();
}
