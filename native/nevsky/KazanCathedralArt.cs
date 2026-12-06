using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static LandmarkMesh;
using static LandmarkFacade;

internal static class KazanCathedralArt
{
    internal const string AreaKey = "relation/11763697/0";
    private static readonly Vector3 Along = new Vector3(.956f, 0, .294f).Normalized();
    private static readonly Vector3 North = Vector3.Up.Cross(Along);
    private static readonly Color Limestone = new("#b4a58c");
    private static readonly Color Trim = new("#c5b69a");

    internal static bool IsReplacedPart(MapArea _, MapArea area) =>
        area.Id is 827660972 or 1042588710 or 1043505419;

    internal static void Add(MapArea area, Vector3 ground, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var limits = area.Bounds.GetCenter();
        var center = new Vector3(limits.X - 11.21f, ground.Y, limits.Y + 27.23f);
        var stone = surfaces[MapSurface.MonumentStone];
        var wall = surfaces[MapSurface.MonumentPlaster];
        var trim = surfaces[MapSurface.FacadeArchitecture];
        var roof = surfaces[MapSurface.RoofCopper];
        var gold = surfaces[MapSurface.RoofGold];
        var facade = new LandmarkFacade(surfaces, Limestone, Trim);
        var frontEast = At(14.45f, 0, 31.58f);
        var backEast = At(14.89f, 0, 19.55f);
        var frontWest = At(-14.08f, 0, 32.4f);
        var backWest = At(-14.67f, 0, 18.58f);
        var outerEast = At(43.55f, 0, 72.11f);
        var innerEast = At(49.7f, 0, 51.04f);
        var outerWest = At(-43.27f, 0, 72.71f);
        var innerWest = At(-50.82f, 0, 51.19f);
        var northWall = Route(frontEast, frontWest).Select(point => (point - center).Dot(North) > 35
            ? point - North * 7.15f : point);
        var body = northWall.Concat(Route(backWest, backEast)).ToArray();
        Enclosure(body, 22.05f, 2.96f);
        Enclosure(Route(innerEast, outerEast), 16.65f, .52f);
        Enclosure(Route(innerWest, outerWest), 16.65f, .52f);
        Gallery(Route(frontEast, outerEast), Route(backEast, innerEast));
        Gallery(Route(frontWest, outerWest), Route(backWest, innerWest));
        Portico(At(0, 0, 38.0f), Along, North, 8, 29.8f);
        Portico(At(-49.48f, 0, -1.15f), North, -Along, 6, 24.9f);
        wall.Paint(new Color("#625a4c"));
        for (var door = -1; door <= 1; door++)
        {
            var x = 5.84f * door;
            wall.Box(At(x, 1.21f, 32.92f), Along * 1.25f, North * .11f, door == 0 ? 6.35f : 5.41f);
            trim.Paint(Trim);
            trim.Box(At(x, 6.55f + (door == 0 ? .98f : 0), 33.06f), Along * 1.55f, North * .21f, .29f);
        }

        stone.Paint(new Color("#9d8d77"));
        Lathe(stone, center, 56, [(21.72f, 17.12f), (23.22f, 17.10f), (23.42f, 16.57f), (25.38f, 15.92f),
            (25.65f, 15.54f), (27.07f, 14.06f), (27.29f, 13.65f), (28.51f, 11.42f), (29.24f, 10.96f)]);
        wall.Paint(Limestone);
        Lathe(wall, center, 44, [(28.98f, 11.02f), (31.22f, 11.02f), (31.68f, 10.38f), (32.26f, 10.14f)]);
        var drum = Enumerable.Range(0, 20).Select(i => center + Radial(i * Mathf.Tau / 20) * 9.73f).ToArray();
        var wind = Winding(drum, center);
        LandmarkFacade.Storey[] drumStoreys = [new(31.87f, 44.06f, 33.65f, 40.98f, 1.10f)];
        for (var i = 0; i < drum.Length; i++)
        {
            facade.Wall(drum[i], drum[(i + 1) % drum.Length], wind, 3.04f, drumStoreys, false);
            trim.Paint(Trim);
            Lathe(trim, center + Radial(i * Mathf.Tau / 20) * 9.87f, 20,
                [(32.10f, .56f), (32.42f, .53f), (33.04f, .42f), (41.89f, .37f),
                    (42.12f, .47f), (42.74f, .59f), (43.28f, .63f)]);
        }
        wall.Paint(Trim);
        Lathe(wall, center, 56, [(43.70f, 10.08f), (44.24f, 10.29f), (44.55f, 10.44f), (44.86f, 10.19f)]);
        (float Height, float Radius)[] dome = [(44.76f, 9.91f), (46.54f, 9.72f), (48.5f, 9.22f), (50.55f, 8.53f),
            (52.52f, 7.59f), (54.61f, 6.43f), (56.85f, 4.99f), (58.45f, 3.78f), (59.18f, 2.49f), (59.42f, 1.82f)];
        roof.Paint(new Color("#5d6e65"));
        Lathe(roof, center, 80, dome);
        roof.Paint(new Color("#6a7769"));
        for (var rib = 0; rib < 20; rib++)
        {
            var outward = Radial(rib * Mathf.Tau / 20);
            var ribPath = dome.Select(level =>
                (center + outward * level.Radius + Vector3.Up * level.Height, .086f)).ToArray();
            Tube(roof, ribPath);
        }
        trim.Paint(new Color("#b2a288"));
        Lathe(trim, center, 28, [(59.05f, 2.34f), (59.51f, 2.22f), (60.13f, 1.75f), (64.46f, 1.73f), (64.82f, 2.06f)]);
        roof.Paint(new Color("#637063"));
        Lathe(roof, center, 32, [(64.80f, 2.18f), (65.42f, 2.02f), (66.27f, 1.52f), (66.82f, .97f), (67.20f, .56f)]);
        gold.Paint(new Color("#b7995b"));
        Lathe(gold, center, 18, [(66.99f, .39f), (67.47f, .48f), (68.10f, .44f), (68.29f, .22f), (71.56f, .108f)]);
        Tube(gold, [(At(-.92f, 70.34f, 0), .095f), (At(.92f, 70.34f, 0), .095f)]);

        void Enclosure(Vector3[] contour, float eaves, float rise)
        {
            var direction = Winding(contour, center);
            LandmarkFacade.Storey[] floors =
                [new(.47f, eaves * .50f, 2.15f, eaves * .40f, .65f), new(eaves * .50f, eaves, eaves * .56f, eaves * .85f)];
            for (var i = 0; i < contour.Length; i++)
                facade.Wall(contour[i], contour[(i + 1) % contour.Length], direction, 4.4f, floors);
            roof.Paint(new Color("#65685b"));
            var shape = new MapArea(area.Key, area.Id, new() { ["roof:shape"] = "hipped" }, contour, []);
            StreamRoof.Read(shape, ground.Y + eaves + rise, eaves + rise, rise, -1).Add(shape, roof);
        }

        void Gallery(Vector3[] outer, Vector3[] inner)
        {
            for (var row = 0; row < 4; row++)
            for (var bay = 0; bay < 12; bay++)
            {
                var f = (bay + .55f) / 12;
                var a = AlongPath(outer, f);
                var b = AlongPath(inner, f);
                Column(a.Lerp(b, (row + .39f) / 3.78f), 0);
            }

            var border = outer.Concat(inner.Reverse()).ToArray();
            var podium = new MapArea(area.Key, area.Id, new(), border, []);
            stone.Paint(new Color("#9c917d"));
            foreach (var (a, b, c, d) in MapAreas.GroundSlices(podium, podium.Bounds))
            {
                stone.Quad(a + Vector3.Up * .74f, b + Vector3.Up * .74f, c + Vector3.Up * .74f, d + Vector3.Up * .74f, true);
                roof.Paint(new Color("#676b60"));
                roof.Quad(a + Vector3.Up * 16.73f, b + Vector3.Up * 16.73f, c + Vector3.Up * 16.73f, d + Vector3.Up * 16.73f, true);
                wall.Paint(Limestone);
                Quad(wall, a + Vector3.Up * 14.98f, b + Vector3.Up * 14.98f, c + Vector3.Up * 14.98f,
                    d + Vector3.Up * 14.98f, Vector3.Down);
            }

            var direction = Winding(border, center);
            for (var i = 0; i < border.Length; i++)
            {
                var a = border[i];
                var b = border[(i + 1) % border.Length];
                var edge = (b - a).Normalized();
                var outward = Vector3.Up.Cross(edge) * direction;
                stone.Paint(new Color("#9c917d"));
                FaceBand(stone, a, b, -.52f, .74f, 0, outward);
                wall.Paint(Limestone);
                FaceBand(wall, a, b, 14.98f, 16.76f, 0, outward);
                trim.Paint(Trim);
                FaceBand(trim, a, b, 15.01f, 15.20f, .17f, outward);
                FaceBand(trim, a, b, 16.42f, 16.77f, .25f, outward);
                FaceBand(trim, a, b, 17.64f, 17.79f, .15f, outward);
                var count = Mathf.RoundToInt(a.DistanceTo(b) / .86f);
                for (var post = 0; post < count; post++)
                    Lathe(trim, a.Lerp(b, (post + .5f) / count), 8,
                        [(16.71f, .131f), (16.88f, .115f), (17.18f, .077f), (17.42f, .103f), (17.69f, .108f)]);
            }
        }

        void Portico(Vector3 at, Vector3 axis, Vector3 outward, int count, float width)
        {
            Vector3 Q(float x, float y, float d) => at + axis * x + Vector3.Up * y + outward * d;
            stone.Paint(new Color("#9f9380"));
            var boxSide = Vector3.Up.Cross(axis).Dot(outward) < 0 ? -outward : outward;
            for (var step = 0; step < 6; step++)
                stone.Box(Q(0, -.52f + step * .22f, .35f - step * .26f), axis * (width * .53f - step * .14f),
                    boxSide * (4.38f - step * .27f), .22f);
            for (var i = 0; i < count; i++)
                Column(Q(Mathf.Lerp(-width * .46f, width * .46f, i / (count - 1f)), 0, .46f), .22f);
            wall.Paint(Limestone);
            wall.Box(Q(0, 15.12f, -.85f), axis * (width * .51f), boxSide * 3.51f, 2.26f);
            trim.Paint(Trim);
            var a = Q(-width * .525f, 17.32f, 2.69f);
            var b = Q(width * .525f, 17.32f, 2.69f);
            var ridge = Q(0, 21.76f, 2.69f);
            Face(trim, a, b, ridge, outward);
            roof.Paint(new Color("#6d7166"));
            Quad(roof, a, ridge, ridge - outward * 7.21f, a - outward * 7.21f, Vector3.Up);
            Quad(roof, ridge, b, b - outward * 7.21f, ridge - outward * 7.21f, Vector3.Up);
        }

        void Column(Vector3 foot, float extra)
        {
            stone.Paint(new Color("#a89b84"));
            Lathe(stone, foot, 28, [(.70f + extra, .97f), (.89f + extra, .97f), (1.13f + extra, .81f),
                (1.30f + extra, .77f), (1.50f + extra, .70f)]);
            wall.Paint(Limestone);
            Lathe(wall, foot, 36, [(1.46f + extra, .70f), (3.3f + extra, .67f), (8.29f + extra, .622f),
                (12.52f + extra, .549f), (13.38f + extra, .533f), (13.60f + extra, .586f)], (3.3f + extra, 13.38f + extra, .042f));
            trim.Paint(Trim);
            Lathe(trim, foot, 24, [(13.45f + extra, .54f), (13.77f + extra, .65f), (14.31f + extra, .80f),
                (14.80f + extra, .91f), (15.08f + extra, .94f)]);
        }

        Vector3[] Route(Vector3 from, Vector3 to)
        {
            var start = Enumerable.Range(0, area.Outer.Length).MinBy(i => Flat(area.Outer[i] - from).LengthSquared());
            var end = Enumerable.Range(0, area.Outer.Length).MinBy(i => Flat(area.Outer[i] - to).LengthSquared());
            var forward = (end - start + area.Outer.Length) % area.Outer.Length;
            var reverse = area.Outer.Length - forward;
            var direction = forward <= reverse ? 1 : -1;
            return Enumerable.Range(0, Math.Min(forward, reverse) + 1)
                .Select(i => area.Outer[(start + i * direction + area.Outer.Length) % area.Outer.Length] with { Y = ground.Y }).ToArray();
        }

        Vector3 At(float x, float y, float d) => center + Along * x + Vector3.Up * y + North * d;
        Vector3 Radial(float angle) => Along * Mathf.Cos(angle) + North * Mathf.Sin(angle);
    }

    private static Vector2 Flat(Vector3 point) => new(point.X, point.Z);

    private static Vector3 AlongPath(Vector3[] path, float fraction)
    {
        var length = 0f;
        for (var i = 1; i < path.Length; i++) length += path[i - 1].DistanceTo(path[i]);
        var distance = length * fraction;
        for (var i = 1; i < path.Length; i++)
        {
            var edge = path[i - 1].DistanceTo(path[i]);
            if (edge > .01f && distance <= edge) return path[i - 1].Lerp(path[i], distance / edge);
            distance -= edge;
        }
        return path[^1];
    }

    private static void FaceBand(MeshTriangles mesh, Vector3 a, Vector3 b, float bottom, float top, float inset, Vector3 normal)
    {
        var lower = Vector3.Up * bottom + normal * inset;
        var upper = Vector3.Up * top + normal * inset;
        Quad(mesh, a + lower, b + lower, b + upper, a + upper, normal);
    }
}
