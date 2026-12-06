using System.Collections.Generic;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class NarvaGateArt
{
    internal const string AreaKey = "way/73174258";
    internal const string LetteringPath = "res://assets/landmarks/narva-gate-lettering.png";
    private static readonly Vector3 Along = new Vector3(.907f, 0, -.421f).Normalized();
    private static readonly Vector3 Front = Along.Cross(Vector3.Up);
    private static readonly Color Green = new("#577b66");
    private static readonly Color Moulding = new("#64816d");

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var boundCenter = area.Bounds.GetCenter();
        var center = new Vector3(boundCenter.X, ground.Y, boundCenter.Y);
        var stone = surfaces[MapSurface.MonumentStone];
        var copper = surfaces[MapSurface.MonumentBronze];
        const float span = 4.12f;
        const float spring = 10.73f;
        const float depth = 3.49f;

        stone.Paint(new Color("#9b8175"));
        for (var side = -1; side <= 1; side += 2)
        {
            Block(stone, 7.57f * side, -.40f, 0, 3.55f, 5.13f, .56f);
            Block(stone, 7.58f * side, .16f, 0, 3.45f, 4.94f, .76f);
            Block(stone, 7.63f * side, .92f, 0, 3.40f, 4.77f, .36f);
            copper.Paint(Green);
            Block(copper, 7.50f * side, 1.28f, 0, 3.38f, 3.06f, 15.19f);
            Quad(copper, At(span * side, 1.27f, depth), At(span * side, spring, depth),
                At(span * side, spring, -depth), At(span * side, 1.27f, -depth), -Along * side);
            foreach (var face in new[] { -1, 1 })
            {
                var outward = Front * face;
                var x = 7.46f * side;
                copper.Paint(new Color("#456954"));
                Block(copper, x, 2.71f, 3.10f * face, 1.30f, .053f, 6.03f);
                copper.Paint(Green);
                Block(copper, x + side * 2.29f, 1.27f, 3.27f * face, .99f, .24f, 15.2f);
                Block(copper, x - side * 2.33f, 1.27f, 3.27f * face, 1.01f, .24f, 15.2f);
                Block(copper, x, 8.74f, 3.27f * face, 1.34f, .24f, 7.74f);
                Block(copper, x, 1.27f, 3.27f * face, 1.35f, .24f, 1.48f);
                Block(stone, x, 1.40f, 3.62f * face, 1.11f, .39f, 1.36f);
                Figure(At(x, 2.76f, 3.48f * face), outward, 1, false);
                Figure(At(x - 1.38f, 19.32f, 3.88f * face), outward, .77f, true);
                Figure(At(x + 1.38f, 19.32f, 3.88f * face), outward, .77f, true);
                Column(At(side * 4.98f, 0, 4.09f * face));
                Column(At(side * 9.98f, 0, 4.09f * face));
                Column(At(side * 10.59f, 0, 1.22f * face));
                copper.Paint(new Color("#456651"));
                for (var relief = 0; relief < 4; relief++)
                {
                    var banner = At(x + (relief - 1.5f) * .55f, 17.12f, 3.78f * face);
                    Face(copper, banner, banner - Along * .31f + Vector3.Up * .91f,
                        banner + Along * .34f + Vector3.Up * .73f, outward);
                }
            }
        }

        for (var i = 0; i < 30; i++)
        {
            var a = i * Mathf.Pi / 30;
            var b = (i + 1) * Mathf.Pi / 30;
            var x0 = -span * Mathf.Cos(a);
            var x1 = -span * Mathf.Cos(b);
            var y0 = spring + span * Mathf.Sin(a);
            var y1 = spring + span * Mathf.Sin(b);
            copper.Paint(new Color("#486b58"));
            Quad(copper, At(x0, y0, -depth), At(x0, y0, depth), At(x1, y1, depth), At(x1, y1, -depth), Vector3.Down);
            foreach (var face in new[] { -1, 1 })
            {
                var outward = Front * face;
                copper.Paint(Green);
                Quad(copper, At(x0, y0, depth * face), At(x0, 16.53f, depth * face),
                    At(x1, 16.53f, depth * face), At(x1, y1, depth * face), outward);
                copper.Paint(i % 2 == 0 ? Moulding : new Color("#5d7e69"));
                var edge = (depth + .12f) * face;
                Quad(copper, At(x0, y0, edge), At(-4.52f * Mathf.Cos(a), spring + 4.51f * Mathf.Sin(a), edge),
                    At(-4.52f * Mathf.Cos(b), spring + 4.51f * Mathf.Sin(b), edge), At(x1, y1, edge), outward);
            }
        }

        copper.Paint(Moulding);
        Block(copper, 0, 16.46f, 0, 10.93f, 4.68f, .30f);
        copper.Paint(Green);
        Block(copper, 0, 16.72f, 0, 10.84f, 4.49f, 1.73f);
        copper.Paint(Moulding);
        Block(copper, 0, 18.44f, 0, 11.21f, 4.89f, .25f);
        Block(copper, 0, 18.69f, 0, 11.47f, 5.00f, .42f);
        copper.Paint(new Color("#52745f"));
        Block(copper, 0, 19.08f, 0, 10.06f, 3.84f, 3.89f);
        copper.Paint(Moulding);
        Block(copper, 0, 22.97f, 0, 10.33f, 4.01f, .37f);
        Block(copper, 0, 23.33f, 0, 5.25f, 3.7f, .17f);
        for (var face = -1; face <= 1; face += 2)
            Lettering(surfaces[MapSurface.NarvaInscription], At(0, 21.06f, 3.88f * face),
                Front * face, 10.15f, 2.32f, face > 0 ? .25f : .75f);

        copper.Paint(new Color("#455f51"));
        Block(copper, 0, 23.49f, -2.05f, 1.52f, 1.18f, .28f);
        for (var i = 0; i < 6; i++)
            ChariotHorseArt.Add(copper, At((i - 2.5f) * 1.80f, 23.42f, .55f - Mathf.Abs(i - 2.5f) * .27f),
                Along, Front, 1.35f, i % 2 == 0);
        for (var side = -1; side <= 1; side += 2)
        {
            var hub = At(side * 1.53f, 24.44f, -2.15f);
            for (var i = 0; i < 20; i++)
                Tube(copper, [(Rim(i), .085f), (Rim(i + 1), .085f)]);
            for (var i = 0; i < 8; i++) Tube(copper, [(hub, .051f), (Rim(i * 2.5f), .057f)]);
            Vector3 Rim(float index)
            {
                var angle = index * Mathf.Tau / 20;
                return hub + (Front * Mathf.Cos(angle) + Vector3.Up * Mathf.Sin(angle)) * .96f;
            }
        }
        Figure(At(0, 25.21f, -2.32f), Front, 1.27f, false);
        for (var side = -1; side <= 1; side += 2)
        {
            var root = At(side * .31f, 28.12f, -2.56f);
            var tip = At(side * 1.83f, 30.98f, -3.05f);
            var elbow = At(side * .91f, 28.81f, -2.88f);
            Face(copper, root, elbow, tip, Front);
            Face(copper, root, elbow, tip, -Front);
        }

        void Figure(Vector3 origin, Vector3 look, float scale, bool winged)
        {
            var across = Vector3.Up.Cross(look);
            copper.Paint(new Color("#4c6c56"));
            Tube(copper, [(P(0, .30f, .09f), .41f * scale), (P(0, 1.56f, .035f), .47f * scale),
                (P(0, 2.42f, .069f), .43f * scale), (P(0, 3.22f, .08f), .482f * scale),
                (P(0, 3.42f, .1f), .23f * scale)]);
            Lathe(copper, P(0, 3.71f, .11f), 18,
                [(-.24f * scale, .16f * scale), (-.09f * scale, .235f * scale), (.17f * scale, .222f * scale),
                    (.34f * scale, .15f * scale), (.42f * scale, .046f * scale)]);
            for (var side = -1; side <= 1; side += 2)
            {
                Tube(copper, [(P(side * .40f, 3.18f, .08f), .20f * scale),
                    (P(side * .67f, 2.69f, .18f), .15f * scale), (P(side * .67f, 2.30f, .39f), .093f * scale)]);
                Tube(copper, [(P(side * .21f, 1.47f, .04f), .23f * scale),
                    (P(side * .27f, .83f, .12f), .158f * scale), (P(side * .28f, .05f, .21f), .135f * scale)]);
                if (winged)
                    Face(copper, P(.14f * side, 2.92f, -.06f), P(.84f * side, 3.68f, -.24f),
                        P(.64f * side, 2.24f, -.05f), look);
            }

            Vector3 P(float x, float y, float d) => origin + (across * x + Vector3.Up * y + look * d) * scale;
        }

        void Column(Vector3 point)
        {
            copper.Paint(Moulding);
            Lathe(copper, point, 48, [(1.26f, .80f), (1.43f, .76f), (1.66f, .68f), (1.89f, .68f),
                (3.4f, .66f), (13.7f, .58f), (14.63f, .56f), (14.81f, .64f), (15.24f, .74f),
                (15.73f, .83f), (16.15f, .89f), (16.46f, .93f)]);
        }

        Vector3 At(float x, float y, float d) => center + Along * x + Vector3.Up * y + Front * d;
        void Block(MeshTriangles mesh, float x, float y, float d, float halfWidth, float halfDepth, float height) =>
            mesh.Box(At(x, y, d), Along * halfWidth, -Front * halfDepth, height);
    }
}
