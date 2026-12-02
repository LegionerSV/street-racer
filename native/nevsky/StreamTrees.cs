using System;
using Godot;

internal static class StreamTrees
{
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
}
