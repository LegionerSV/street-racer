using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class StreamShips
{
    internal static bool IsShip(IReadOnlyDictionary<string, string> tags) =>
        tags.GetValueOrDefault("building") is "ship" or "houseboat" ||
        tags.GetValueOrDefault("historic") == "ship" ||
        !string.IsNullOrEmpty(tags.GetValueOrDefault("ship:type"));

    internal static bool IsAurora(MapArea area) => area.Tag("wikidata") == "Q168713";

    internal static bool CoveredByAurora(MapArea part, MapArea hull) =>
        part.Tag("building:part") is not ("" or "no") && hull.Bounds.Grow(.5f).Encloses(part.Bounds) &&
        MapArea.Inside(hull.Outer, new Vector3(part.Bounds.GetCenter().X, 0, part.Bounds.GetCenter().Y));

    internal static bool Add(MapArea area, Vector3 center, float water, MeshTriangles mesh)
    {
        if (area.Outer.Length < 3 || area.Outer.Any(p => !p.IsFinite())) return false;
        var relative = area.Outer.Select(p => p - center).ToArray();
        var covariance = relative.Aggregate(Vector3.Zero, (sum, p) =>
            sum + new Vector3(p.X * p.X, p.X * p.Z, p.Z * p.Z));
        var angle = MathF.Atan2(2 * covariance.Y, covariance.X - covariance.Z) / 2;
        var forward = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var right = new Vector3(-forward.Z, 0, forward.X);
        var along = relative.Select(p => p.Dot(forward)).ToArray();
        var across = relative.Select(p => p.Dot(right)).ToArray();
        var length = along.Max() - along.Min();
        var width = across.Max() - across.Min();
        float signedArea = 0;
        for (var i = 0; i < relative.Length; i++)
            signedArea += relative[i].Cross(relative[(i + 1) % relative.Length]).Y;
        if (length < 3 || width < 1 || Math.Abs(signedArea) < 6) return false;

        var restaurant = area.Tag("amenity") == "restaurant" || area.Tag("building") == "houseboat";
        var deck = water + Math.Clamp(width * .22f, 1.5f, 4);
        var lower = relative.Select(p => (center + p * .79f) with { Y = water - .7f }).ToArray();
        var upper = area.Outer.Select(p => p with { Y = deck }).ToArray();
        var aurora = IsAurora(area);
        mesh.Paint(aurora ? new Color("#657276") : restaurant ? new Color(.31f, .20f, .16f) : new Color(.19f, .22f, .25f));
        for (var i = 0; i < lower.Length; i++)
        {
            var j = (i + 1) % lower.Length;
            if (signedArea < 0) mesh.Quad(lower[i], lower[j], upper[j], upper[i]);
            else mesh.Quad(lower[j], lower[i], upper[i], upper[j]);
        }
        mesh.Paint(restaurant ? new Color(.57f, .47f, .36f) : new Color(.62f, .59f, .51f));
        foreach (var (a, b, c, d) in MapAreas.GroundSlices(area, area.Bounds))
            mesh.Quad(a with { Y = deck }, b with { Y = deck }, c with { Y = deck }, d with { Y = deck }, true);

        center.Y = deck;
        if (aurora)
        {
            center += forward * ((along.Max() + along.Min()) / 2) + right * ((across.Max() + across.Min()) / 2);
            if (forward.Z < 0) forward = -forward;
            BuildAurora(mesh, center, forward, right, length, width);
            return true;
        }
        mesh.Paint(restaurant ? new Color(.65f, .55f, .42f) : new Color(.72f, .73f, .70f));
        mesh.Box(center, forward * (length * (restaurant ? .265f : .17f)), right * (width * .275f),
            restaurant ? 3.8f : Math.Clamp(width * .34f, 2.5f, 5));
        if (length < 25) return true;

        mesh.Paint(new Color(.66f, .67f, .64f));
        foreach (var offset in new[] { -.27f, .25f })
            mesh.Box(center + forward * (length * offset), forward * .16f, right * .16f, Math.Min(17, length * .16f));
        if (!restaurant)
        {
            mesh.Paint(new Color(.27f, .29f, .29f));
            foreach (var offset in new[] { -.14f, .13f })
                mesh.Box(center + forward * (length * offset), forward * (Math.Min(4, length * .04f) / 2),
                    right * (Math.Min(4, width * .27f) / 2), 3);
        }
        return true;
    }

    private static void BuildAurora(MeshTriangles mesh, Vector3 center, Vector3 bow, Vector3 beam, float length, float width)
    {
        mesh.Paint(new Color("#9da4a0"));
        mesh.Box(center - bow * (length * .015f), bow * (length * .226f), beam * (width * .34f), 2.45f);
        mesh.Box(center + bow * (length * .221f), bow * (length * .13f), beam * (width * .29f), 1.65f);
        var bridge = center + bow * (length * .19f) + Vector3.Up * 2.45f;
        mesh.Box(bridge, bow * 2.45f, beam * (width * .33f), 3.2f);
        mesh.Paint(new Color("#414a4d"));
        mesh.Box(bridge + Vector3.Up * 4.65f, bow * 2.52f, beam * (width * .34f), .19f);
        mesh.Box(bridge + Vector3.Up * 3.81f, bow * 2.46f, beam * (width * .33f), .58f);

        foreach (var station in new[] { -.156f, -.041f, .072f })
        {
            var basePoint = center + bow * (length * station) + Vector3.Up * 2.45f;
            var top = basePoint + Vector3.Up * 14.7f - bow * .70f;
            mesh.Paint(new Color("#b2ad96"));
            LandmarkMesh.Tube(mesh, [(basePoint, 1.39f), (top - Vector3.Up * 1.55f, 1.32f)]);
            mesh.Paint(new Color("#333b3d"));
            LandmarkMesh.Tube(mesh, [(top - Vector3.Up * 1.56f, 1.33f), (top, 1.43f)]);
        }
        foreach (var station in new[] { -.286f, .255f })
        {
            var step = center + bow * (length * station);
            var tip = step + Vector3.Up * (station > 0 ? 31 : 28) - bow * 1.2f;
            mesh.Paint(new Color("#858b85"));
            LandmarkMesh.Tube(mesh, [(step, .34f), (tip, .07f)]);
            var yard = step.Lerp(tip, .66f);
            LandmarkMesh.Tube(mesh, [(yard - beam * 4.25f, .09f), (yard + beam * 4.25f, .09f)]);
        }
        mesh.Paint(new Color("#717b7f"));
        foreach (var station in new[] { -.37f, .37f })
        {
            var mount = center + bow * (length * station) + Vector3.Up * (station > 0 ? 1.6f : 0);
            var aim = station > 0 ? bow : -bow;
            LandmarkMesh.Tube(mesh, [(mount, 1.3f), (mount + Vector3.Up * 1.35f, 1.1f)]);
            var barrel = mount + Vector3.Up * 1.03f;
            LandmarkMesh.Tube(mesh, [(barrel, .21f), (barrel + aim * 4.4f, .10f)]);
        }
    }
}
