using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed class StreamRoof(string shape, float peak, float rise, Vector2 center, Vector2 axis, Vector2 radii,
    (float Radius, float Height)[]? profile)
{
    private readonly Vector2 across = new(-axis.Y, axis.X);
    internal bool Raised => rise > 0;
    internal float Eaves => peak - rise;

    internal float At(Vector3 point)
    {
        if (rise == 0) return peak;
        if (profile != null) return Eaves;
        var p = new Vector2(point.X, point.Z) - center;
        var u = p.Dot(axis) / radii.X;
        var v = p.Dot(across) / radii.Y;
        var h = shape switch
        {
            "skillion" => (v + 1) * .5f,
            "pyramidal" or "hipped" or "half-hipped" => 1 - Math.Max(Math.Abs(u) * (shape == "pyramidal" ? 1 : .62f), Math.Abs(v)),
            "dome" or "onion" => Mathf.Sqrt(Math.Max(0, 1 - u * u - v * v)),
            "cone" => 1 - Mathf.Sqrt(u * u + v * v),
            "round" => Mathf.Sqrt(Math.Max(0, 1 - v * v)),
            _ => 1 - Math.Abs(v)
        };
        return peak - rise + rise * Math.Clamp(h, 0, 1);
    }

    internal void Add(MapArea footprint, MeshTriangles mesh, StreamBuildingCuts? cuts = null)
    {
        if (profile != null)
        {
            var ring = footprint.Outer;
            for (var level = 1; level < profile.Length; level++)
            for (var i = 0; i < ring.Length; i++)
            {
                var next = ring[(i + 1) % ring.Length];
                var a = AtLevel(ring[i], level - 1);
                var b = AtLevel(next, level - 1);
                var c = AtLevel(next, level);
                Draw(a, b, c);
                if (profile[level].Radius > 0) Draw(a, c, AtLevel(ring[i], level));
            }
            return;

            Vector3 AtLevel(Vector3 p, int level)
            {
                var (radius, step) = profile[level];
                return new Vector3(center.X + (p.X - center.X) * radius, Eaves + rise * step,
                    center.Y + (p.Z - center.Y) * radius);
            }
        }

        foreach (var (a, b, c, d) in MapAreas.GroundSlices(footprint, footprint.Bounds))
        {
            if (rise == 0 || shape == "skillion")
            {
                Triangle(a, b, c);
                Triangle(a, c, d);
            }
            else if (shape is "gabled" or "gambrel" or "saltbox")
            {
                Cap(-1, a, b, c, d);
                Cap(1, a, b, c, d);
            }
            else
            {
                var middle = (a + b + c + d) / 4;
                if (footprint.Contains(new Vector3(center.X, 0, center.Y)) && InsideQuad(center, a, b, c, d))
                    middle = new Vector3(center.X, 0, center.Y);
                Triangle(a, b, middle);
                Triangle(b, c, middle);
                Triangle(c, d, middle);
                Triangle(d, a, middle);
            }
        }

        Vector3 Top(Vector3 p) => p with { Y = At(p) };
        void Triangle(Vector3 a, Vector3 b, Vector3 c) => Draw(Top(a), Top(b), Top(c));
        void Draw(Vector3 a, Vector3 b, Vector3 c)
        {
            if (cuts != null) cuts.Draw(mesh, [a, b, c], top: true);
            else mesh.Add(a, b, c, true);
        }
        void Cap(int sign, params Vector3[] polygon)
        {
            var section = new List<Vector3>(5);
            var previous = polygon[^1];
            var from = Distance(previous);
            foreach (var p in polygon)
            {
                var to = Distance(p);
                if ((to >= 0) != (from >= 0)) section.Add(previous.Lerp(p, from / (from - to)));
                if (to >= 0) section.Add(p);
                (previous, from) = (p, to);
            }
            for (var i = 2; i < section.Count; i++) Triangle(section[0], section[i - 1], section[i]);
            float Distance(Vector3 p) => sign * (new Vector2(p.X, p.Z) - center).Dot(across);
        }
    }

    private static bool InsideQuad(Vector2 p, Vector3 a, Vector3 b, Vector3 c, Vector3 d) =>
        MapArea.Inside([a, b, c, d], new Vector3(p.X, 0, p.Y));

    internal static StreamRoof Read(MapArea area, float top, float height, float roofHeight, float parsedDirection)
    {
        var shape = area.Tag("roof:shape");
        var orientation = area.Tag("roof:orientation");
        var bounds = area.Bounds;
        var center = bounds.GetCenter();
        var axis = bounds.Size.X >= bounds.Size.Y ? Vector2.Right : Vector2.Down;
        if (orientation == "across") axis = new Vector2(-axis.Y, axis.X);
        if (parsedDirection >= 0)
        {
            var angle = Mathf.DegToRad(parsedDirection);
            axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        var across = new Vector2(-axis.Y, axis.X);
        var offsets = area.Outer.Select(p => new Vector2(p.X, p.Z) - center).ToArray();
        var radii = new Vector2(Math.Max(.1f, offsets.Max(p => Math.Abs(p.Dot(axis)))),
            Math.Max(.1f, offsets.Max(p => Math.Abs(p.Dot(across)))));
        var rise = shape is "" or "flat" ? 0 : Math.Clamp(roofHeight, 0, height * .95f);
        (float Radius, float Height)[]? profile = (rise > 0 && area.Holes.Length == 0 &&
            area.Contains(new Vector3(center.X, 0, center.Y))) ? shape switch
        {
            "cone" => [(1, 0), (0, 1)],
            "dome" => [(1, 0), (.95f, .31f), (.81f, .59f), (.59f, .81f), (.31f, .95f), (0, 1)],
            "onion" => [(1, 0), (1.12f, .23f), (1, .48f), (.65f, .70f), (.25f, .88f), (0, 1)],
            _ => null
        } : null;
        return new StreamRoof(shape, top, rise, center, axis, radii, profile);
    }
}
