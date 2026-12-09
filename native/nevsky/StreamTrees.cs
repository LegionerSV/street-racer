using System;
using Godot;

internal enum StreamTreeSpecies { Unknown, Linden, Maple, Birch, Spruce }
internal enum TreeHabitat { Street, Park, Woodland }

internal static class StreamTrees
{
    internal static StreamTreeSpecies KnownSpecies(string? species, string? genus)
    {
        var known = Parse(species);
        return known != StreamTreeSpecies.Unknown ? known : Parse(genus);

        static StreamTreeSpecies Parse(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return StreamTreeSpecies.Unknown;
            var word = name.Trim().Split(' ', 2)[0].ToLowerInvariant();
            return word switch
            {
                "tilia" => StreamTreeSpecies.Linden,
                "acer" => StreamTreeSpecies.Maple,
                "betula" => StreamTreeSpecies.Birch,
                "picea" => StreamTreeSpecies.Spruce,
                _ => StreamTreeSpecies.Unknown
            };
        }
    }

    internal static TreeHabitat Habitat(MapArea area) =>
        area.Tag("landuse") == "forest" || area.Tag("natural") == "wood" ? TreeHabitat.Woodland :
        area.Tag("leisure") is "park" or "garden" || area.Tag("landuse") == "recreation_ground" ?
            TreeHabitat.Park : TreeHabitat.Street;

    internal static TreeHabitat HabitatAt(Vector3 point, MapArea[] greenAreas, StreamRoadside roadside)
    {
        const float edge = 8;
        var habitat = TreeHabitat.Street;
        foreach (var area in greenAreas)
        {
            if (!area.Contains(point) || !area.Contains(point + Vector3.Right * edge) ||
                !area.Contains(point - Vector3.Right * edge) || !area.Contains(point + Vector3.Back * edge) ||
                !area.Contains(point - Vector3.Back * edge)) continue;
            var candidate = Habitat(area);
            if (candidate > habitat) habitat = candidate;
        }
        return habitat != TreeHabitat.Street && roadside.Occupied(point, edge) ? TreeHabitat.Street : habitat;
    }

    internal static StreamTreeSpecies ChooseSpecies(long id, Vector3 point, TreeHabitat habitat,
        bool palace = false, StreamTreeSpecies known = StreamTreeSpecies.Unknown)
    {
        if (palace) return StreetMapBuilder.Seed(id + 712) < .57 ? StreamTreeSpecies.Maple : StreamTreeSpecies.Linden;
        if (known != StreamTreeSpecies.Unknown) return known;
        var choice = StreetMapBuilder.Seed(id + 712);
        if (habitat != TreeHabitat.Street)
        {
            const int groveSize = 47;
            var x = Mathf.FloorToInt(point.X / groveSize);
            var z = Mathf.FloorToInt(point.Z / groveSize);
            var grove = StreetMapBuilder.Seed(8179L + x * 73856093L + z * 19349663L);
            if (habitat == TreeHabitat.Woodland)
            {
                if (choice < .81) return grove < .56 ? StreamTreeSpecies.Spruce : StreamTreeSpecies.Birch;
            }
            else if (choice < .78)
            {
                if (grove < .2) return StreamTreeSpecies.Spruce;
                if (grove < .46) return StreamTreeSpecies.Birch;
            }
        }
        if (choice >= .94) return StreamTreeSpecies.Birch;
        return StreetMapBuilder.Seed(id + 213) < .59 ? StreamTreeSpecies.Linden : StreamTreeSpecies.Maple;
    }

    internal static Vector3 Scale(StreamTree tree)
    {
        var age = StreetMapBuilder.Seed(tree.Id + 317);
        var extent = age < .18 ? 5 + age / .18 * 3 : age < .88 ? 9 + (age - .18) / .70 * 6 : 18 + (age - .88) / .12 * 7;
        var height = tree.Height is >= 2 and <= 45 ? tree.Height : extent;
        var vertical = height / 11.5;
        var horizontal = Math.Pow(vertical, .65) * (.85 + StreetMapBuilder.Seed(tree.Id + 91) * .30);
        return new Vector3((float)horizontal, (float)vertical, (float)horizontal);
    }

    internal static (Transform3D[] Trunks, Transform3D[] Branches, Transform3D[] Crowns) Poses(StreamTree[] trees)
    {
        var trunks = new Transform3D[trees.Length];
        var branches = new Transform3D[trees.Length * 3];
        var crowns = new Transform3D[trees.Length * 5];
        for (var i = 0; i < trees.Length; i++)
        {
            var tree = trees[i]; var dimensions = Scale(tree);
            var crownHeight = 7.6f + Seed(1) * 1.5f;
            var trunkWidth = .8f + Seed(2) * .5f;
            trunks[i] = Pose(new Vector3(0, 3.5f, 0), new Vector3(trunkWidth, 1, trunkWidth));
            crowns[i * 5] = Pose(new Vector3(0, crownHeight, 0), new Vector3(.62f + Seed(3) * .12f, .64f + Seed(4) * .16f, .62f));
            for (var j = 0; j < 3; j++)
            {
                var angle = j * Mathf.Tau / 3 + Seed(j * 11) * .75f;
                var radius = 2.8f + Seed(j * 19 + 5) * 1.25f;
                var radial = new Vector3(Mathf.Cos(angle), 0, -Mathf.Sin(angle));
                var branch = (radial * .7f + Vector3.Up).Normalized();
                var tilt = new Basis(Vector3.Up.Cross(branch).Normalized(), Mathf.Acos(branch.Y));
                branches[i * 3 + j] = Pose(radial * (radius * .58f) + Vector3.Up * (4.55f + j * .28f),
                    new Vector3(.95f, 1.3f + j * .12f, .95f), tilt);
                var leaves = new Vector3(.58f + Seed(j * 13 + 6) * .2f, .55f + Seed(j * 13 + 7) * .2f, .62f + Seed(j * 13 + 8) * .2f);
                crowns[i * 5 + j + 1] = Pose(radial * radius + Vector3.Up * (crownHeight - .8f + Seed(j * 7) * 1.6f), leaves);
            }
            var angleLow = Seed(99) * Mathf.Tau;
            crowns[i * 5 + 4] = Pose(new Vector3(Mathf.Cos(angleLow) * 1.5f, crownHeight - 2.2f, -Mathf.Sin(angleLow) * 1.5f),
                new Vector3(.6f, .55f, .75f));

            float Seed(int offset) => (float)StreetMapBuilder.Seed(tree.Id + offset);
            Transform3D Pose(Vector3 position, Vector3 model, Basis? rotation = null)
            {
                var basis = rotation.GetValueOrDefault(Basis.Identity);
                return new Transform3D(new Basis(basis.X * dimensions * model.X, basis.Y * dimensions * model.Y,
                    basis.Z * dimensions * model.Z), tree.Point + position * dimensions);
            }
        }
        return (trunks, branches, crowns);
    }

    internal static void AddTrunk(StreamTree tree, MeshTriangles mesh)
    {
        var scale = Scale(tree);
        var p = tree.Point;
        var x = Vector3.Right * (.275f * scale.X);
        var z = Vector3.Back * (.275f * scale.Z);
        var up = Vector3.Up * (7 * scale.Y);
        var a = p - x - z; var b = p + x - z; var c = p + x + z; var d = p - x + z;
        mesh.Quad(a, b, b + up, a + up);
        mesh.Quad(b, c, c + up, b + up);
        mesh.Quad(c, d, d + up, c + up);
        mesh.Quad(d, a, a + up, d + up);
        mesh.Quad(a + up, b + up, c + up, d + up, true);
    }

    internal static void AddGroundShadow(StreamTree tree, MeshTriangles mesh, Func<Vector3, float> ground)
    {
        var radius = Mathf.Clamp(Scale(tree).X * .9f, .52f, 1.5f);
        var point = tree.Point;
        var center = point + Vector3.Up * .016f;
        var corners = new Vector3[]
        {
            At(-radius, -radius), At(radius, -radius), At(radius, radius), At(-radius, radius)
        };
        for (var i = 0; i < corners.Length; i++)
            mesh.Polygon([center, corners[i], corners[(i + 1) % corners.Length]], true,
                p => new Vector2(p.X - point.X, p.Z - point.Z) / (radius * 2) + Vector2.One * .5f);

        Vector3 At(float x, float z)
        {
            var sample = point + new Vector3(x, 0, z);
            return sample with { Y = ground(sample) + .016f };
        }
    }
}
