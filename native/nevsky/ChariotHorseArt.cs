using Godot;
using static LandmarkMesh;

internal static class ChariotHorseArt
{
    internal static void Add(MeshTriangles mesh, Vector3 origin, Vector3 along, Vector3 front, float scale, bool liftLeft)
    {
        Limb([(0, 1.54f, -1.41f, .48f), (0, 1.66f, -.69f, .66f), (0, 1.64f, .11f, .64f), (0, 1.85f, .80f, .52f)]);
        Limb([(0, 1.75f, .52f, .47f), (0, 2.24f, .87f, .41f), (0, 2.76f, 1.20f, .30f),
            (0, 3.02f, 1.53f, .29f), (0, 2.86f, 1.92f, .194f)]);
        Limb([(0, 1.86f, -1.31f, .16f), (0, 1.49f, -1.88f, .121f), (.14f, .75f, -1.95f, .067f)]);
        for (var side = -1; side <= 1; side += 2)
        {
            var flank = side * .29f;
            var lifted = side == (liftLeft ? 1 : -1);
            Limb([(flank, 1.48f, .73f, .208f), (flank, .98f, lifted ? 1.23f : .88f, .139f),
                (flank, lifted ? .83f : .17f, lifted ? 1.67f : 1.02f, .097f)]);
            Limb([(flank, 1.46f, -1.19f, .239f), (flank, .83f, -.96f, .162f), (flank, .18f, -1.33f, .103f)]);
            Limb([(side * .14f, 2.99f, 1.37f, .093f), (side * .16f, 3.29f, 1.31f, .043f)]);
        }

        void Limb((float X, float Y, float Z, float Radius)[] points)
        {
            var profile = new (Vector3 Center, float Radius)[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                var (x, y, z, radius) = points[i];
                profile[i] = (origin + (along * x + Vector3.Up * y + front * z) * scale, radius * scale);
            }
            Tube(mesh, profile);
        }
    }
}
