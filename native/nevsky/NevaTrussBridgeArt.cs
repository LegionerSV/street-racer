using System;
using System.Collections.Generic;
using Godot;

internal enum BridgeLamp { None, Palace, Trinity, Blagoveshchensky }

internal static partial class NevaBridgeArt
{
    private static readonly Site Palace = new(59.9402750, 30.3094407, 59.9421089, 30.3067344,
        [362796524, 362796525], [38.63f, 47.12f, 56.6f, 47.12f, 38.63f]);
    private static readonly Site Blagoveshchensky = new(59.9334346, 30.2908935, 59.9361252, 30.2883154,
        [117802271, 117802278], [35.2f, 41.3f, 47.1f, 51.2f, 47.1f, 41.3f, 37.6f, 24.8f]);
    private static readonly Site Trinity = new(59.9464677, 30.3294119, 59.9510448, 30.3255376,
        [142545019, 142545020, 309915522], [11.4f, 43.2f, 53.3f, 76.4f, 96.4f, 76.4f, 53.3f, 22, 20, 18]);
    private static readonly Color PalaceIron = new("#555c50");
    private static readonly Color PalaceLeaf = new("#485960");

    internal static BridgeLamp LampModel(long way)
    {
        if (Array.IndexOf(Trinity.Ways, way) >= 0) return BridgeLamp.Trinity;
        if (Array.IndexOf(Blagoveshchensky.Ways, way) >= 0) return BridgeLamp.Blagoveshchensky;
        return Array.IndexOf(Palace.Ways, way) >= 0 ? BridgeLamp.Palace : BridgeLamp.None;
    }

    internal static void BuildLamp(BridgeLamp model, MeshTriangles metal, MeshTriangles glass)
    {
        var point = Vector3.Zero;
        var colour = new Color("#3d4d47");
        metal.Paint(colour);
        LandmarkMesh.Lathe(metal, point, 12, [(0, .23f), (.19f, .22f), (.29f, .14f), (.85f, .141f),
            (.96f, .095f), (4.72f, .081f), (5.46f, .066f), (5.70f, .128f), (5.91f, .071f), (6.34f, .07f)]);
        Lantern(point, 6.37f, .20f);
        if (model != BridgeLamp.Blagoveshchensky)
        {
            var along = model == BridgeLamp.Trinity ? new Vector3(.38f, 0, .925f) : new Vector3(.59f, 0, .807f);
            foreach (var side in new[] { -1, 1 })
            {
                var axis = along * side;
                LandmarkMesh.Tube(metal, [(point + Vector3.Up * 5.29f, .055f),
                    (point + axis * .47f + Vector3.Up * 5.44f, .049f),
                    (point + axis * .81f + Vector3.Up * 5.65f, .042f),
                    (point + axis * .83f + Vector3.Up * 6.04f, .045f)]);
                Lantern(point + axis * .83f, 6.04f, .17f);
            }
        }
        void Lantern(Vector3 basePoint, float y, float width)
        {
            glass.Paint(new Color("#b2ad8a"));
            LandmarkMesh.Lathe(glass, basePoint, 6, [(y, width * .74f), (y + .48f, width)]);
            metal.Paint(colour);
            LandmarkMesh.Lathe(metal, basePoint, 6, [(y - .07f, width * .85f), (y + .02f, width * .76f)]);
            LandmarkMesh.Lathe(metal, basePoint, 6, [(y + .45f, width * 1.12f), (y + .50f, width * 1.10f),
                (y + .61f, width * .57f), (y + .76f, .038f)]);
        }
    }

    private static void AddTrinity(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var deck = FindDeck(Trinity, city, block, roadside);
        if (deck == null) return;
        var stations = deck.Stations(Trinity.Spans);
        var stone = surfaces[MapSurface.BridgeStone];
        var steel = surfaces[MapSurface.BridgeIron];
        var bronze = surfaces[MapSurface.MonumentBronze];
        var gold = surfaces[MapSurface.RoofGold];
        for (var s = 0; s < stations.Length - 1; s++)
        {
            var span = s;
            Sections(deck, block, stations[s], stations[s + 1], span >= 7 ? 1.55f : 4.18f, (a, b, u, v) =>
            {
                var aDepth = Depth(a, u, span);
                var bDepth = Depth(b, v, span);
                if (span < 7)
                {
                    if (span < 2)
                    {
                        steel.Paint(new Color("#57636a"));
                        Girder(block, deck, steel, a, b, aDepth, bDepth, .92f, .24f);
                    }
                    else Truss(block, deck, steel, a, b, aDepth, bDepth, new Color("#4e6059"), .38f, .69f);
                    return;
                }
                stone.Paint(new Color("#a19482"));
                Girder(block, deck, stone, a, b, aDepth, bDepth, .996f, .15f);
                foreach (var side in new[] { -1, 1 })
                {
                    stone.Paint(new Color("#bead93"));
                    Fascia(block, deck, stone, a, b, side, -.12f, -.45f, .028f);
                    stone.Paint(new Color("#8b8072"));
                    var aBase = Edge(deck, a, side, -aDepth, a.HalfWidth * .004f + .11f);
                    var bBase = Edge(deck, b, side, -bDepth, b.HalfWidth * .004f + .11f);
                    Panel(block, stone, aBase, bBase, bBase + Vector3.Up * .29f, aBase + Vector3.Up * .29f,
                        deck.Across * side);
                }
            });
        }

        for (var p = 1; p < stations.Length - 1; p++)
        {
            if (!deck.Near(block, stations[p], stations[p]) || !deck.TrySection(stations[p], out var section)) continue;
            var water = waterAt(section.Center);
            var level = water ?? atGround(section.Center).Y;
            var top = section.Center.Y - Depth(section, 0, p) + .22f;
            var width = p is 1 or 2 ? .98f : .91f;
            var length = PierLength(roadside, Trinity, deck, section, width, p is 1 or 2 ? 3.18f : 3.58f,
                level - (water.HasValue ? 2.65f : .65f), top);
            if (length > 0) MasonryPier(block, deck, stone, section, level, top, length, width, water.HasValue);
        }

        if (deck.TrySection(stations[0] + 4.7f, out var entrance))
        foreach (var sign in new[] { -1, 1 })
        {
            var point = Edge(deck, entrance, sign, -.1f, -1.02f);
            if (!block.HasPoint(Flat(point))) continue;
            stone.Paint(new Color("#a77d72"));
            stone.Box(point, deck.Along * 1.02f, deck.Across * .87f, .52f);
            stone.Box(point + Vector3.Up * .51f, deck.Along * .83f, deck.Across * .73f, .84f);
            stone.Box(point + Vector3.Up * 1.34f, deck.Along * .68f, deck.Across * .59f, .22f);
            stone.Paint(new Color("#9f6b60"));
            LandmarkMesh.Oval(stone, Vector3.Up, deck.Along, 4,
                [(point + Vector3.Up * 1.55f, .69f, .57f), (point + Vector3.Up * 6.82f, .29f, .27f),
                 (point + Vector3.Up * 7.24f, .098f, .089f)]);
            bronze.Paint(new Color("#495e53"));
            var finial = point + Vector3.Up * 7.19f;
            LandmarkMesh.Oval(bronze, Vector3.Up, deck.Along, 10,
                [(finial, .14f, .13f), (finial + Vector3.Up * .29f, .23f, .17f),
                 (finial + Vector3.Up * .47f, .13f, .12f)]);
            foreach (var side in new[] { -1, 1 })
                LandmarkMesh.Tube(bronze, [(finial + Vector3.Up * .19f, .087f),
                    (finial + deck.Across * side * .56f + Vector3.Up * .45f, .057f),
                    (finial + deck.Across * side * .67f + Vector3.Up * .58f, .014f)]);
            gold.Paint(new Color("#b39d61"));
            LandmarkMesh.Lathe(gold, finial, 8, [(.50f, .117f), (.62f, .104f), (.69f, .043f)]);
        }

        float Depth(Section section, float t, int span)
        {
            if (waterAt(section.Center) is not { } water) return .55f;
            var end = Mathf.Abs(t * 2 - 1);
            var profile = span >= 7 ? .72f + 5.12f * end * end : span >= 2 ? 1.27f + 5.2f * end * end : 1.85f;
            return Math.Min(profile, Math.Max(.55f, section.Center.Y - water - .75f));
        }
    }

    private static void AddPalace(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var deck = FindDeck(Palace, city, block, roadside);
        if (deck == null) return;
        var stations = deck.Stations(Palace.Spans);
        var steel = surfaces[MapSurface.BridgeIron];
        var stone = surfaces[MapSurface.BridgeStone];
        for (var span = 0; span < stations.Length - 1; span++)
        {
            var from = stations[span];
            var to = stations[span + 1];
            if (span == 2)
            {
                var seam = (from + to) * .5f;
                Leaf(from, seam - .035f, false);
                Leaf(seam + .035f, to, true);
                continue;
            }
            Sections(deck, block, from, to, 4.12f, (a, b, u, v) =>
            {
                var depthA = Depth(a, u, false);
                var depthB = Depth(b, v, false);
                Truss(block, deck, steel, a, b, depthA, depthB, PalaceIron, .37f);
            });
        }

        for (var p = 1; p < stations.Length - 1; p++)
        {
            if (!deck.Near(block, stations[p], stations[p]) || !deck.TrySection(stations[p], out var section)) continue;
            var water = waterAt(section.Center);
            var level = water ?? atGround(section.Center).Y;
            var hinge = p is 2 or 3;
            var top = section.Center.Y - Depth(section, 0, hinge) + .17f;
            var width = hinge ? 1.06f : .89f;
            var length = PierLength(roadside, Palace, deck, section, width, hinge ? 5.18f : 2.82f,
                level - (water.HasValue ? 2.65f : .65f), top);
            if (length <= 0) continue;
            MasonryPier(block, deck, stone, section, level, top, length, width, water.HasValue);
            if (!hinge) continue;
            foreach (var sign in new[] { -1, 1 })
            {
                var basePoint = Edge(deck, section, sign, top - section.Center.Y - .32f, -1.02f);
                if (!block.HasPoint(Flat(basePoint))) continue;
                stone.Paint(new Color("#a49b88"));
                stone.Box(basePoint, deck.Along * (length * .85f), deck.Across * .70f, .54f);
                steel.Paint(new Color("#58635c"));
                steel.Box(basePoint + Vector3.Up * .58f, deck.Along * 1.38f, deck.Across * .52f, .51f);
            }
        }

        void Leaf(float from, float to, bool reverse)
        {
            Sections(deck, block, from, to, 3.2f, (a, b, u, v) =>
            {
                var depthA = Depth(a, reverse ? 1 - u : u, true);
                var depthB = Depth(b, reverse ? 1 - v : v, true);
                Truss(block, deck, steel, a, b, depthA, depthB, PalaceLeaf, .43f);
            });
        }

        float Depth(Section section, float t, bool leaf)
        {
            if (waterAt(section.Center) is not { } water) return .55f;
            var profile = leaf ? Mathf.Lerp(4.65f, .92f, t) : 1.65f + 2.98f * Mathf.Pow(Mathf.Abs(2 * t - 1), 2);
            return Math.Min(profile, Math.Max(.55f, section.Center.Y - water - .81f));
        }
    }

    private static void AddBlagoveshchensky(CityData city, Rect2 block, StreamRoadside roadside, Func<Vector3, Vector3> atGround,
        Func<Vector3, float?> waterAt, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        var deck = FindDeck(Blagoveshchensky, city, block, roadside);
        if (deck == null) return;
        var stations = deck.Stations(Blagoveshchensky.Spans);
        var steel = surfaces[MapSurface.BridgeIron];
        var stone = surfaces[MapSurface.BridgeStone];
        var glass = surfaces[MapSurface.FacadeGlass];
        for (var i = 0; i < stations.Length - 1; i++)
        {
            var movable = i == 3;
            Sections(deck, block, stations[i], stations[i + 1], 3.38f, (a, b, u, v) =>
                Truss(block, deck, steel, a, b, Depth(a, u, movable), Depth(b, v, movable),
                    new Color(movable ? "#647476" : "#7f8a7f"), .28f, .51f));
        }

        for (var p = 1; p < stations.Length - 1; p++)
        {
            if (!deck.Near(block, stations[p], stations[p]) || !deck.TrySection(stations[p], out var section)) continue;
            var water = waterAt(section.Center);
            var level = water ?? atGround(section.Center).Y;
            var hinge = p is 3 or 4;
            var top = section.Center.Y - Depth(section, 0, hinge) + .21f;
            var width = hinge ? 1.13f : 1.03f;
            var length = PierLength(roadside, Blagoveshchensky, deck, section, width, hinge ? 4.12f : 2.84f,
                level - (water.HasValue ? 2.65f : .65f), top);
            if (length <= 0) continue;
            MasonryPier(block, deck, stone, section, level, top, length, width, water.HasValue);
            if (hinge) Pavilion(section, p == 3 ? 1 : -1);
        }

        float Depth(Section section, float t, bool movable)
        {
            if (waterAt(section.Center) is not { } water) return .55f;
            var distance = Mathf.Abs(t * 2 - 1);
            var profile = movable ? .94f + 2.08f * distance : 1.20f + 2.65f * distance * distance;
            return Math.Min(profile, Math.Max(.55f, section.Center.Y - water - .87f));
        }

        void Pavilion(Section section, int side)
        {
            var point = Edge(deck, section, side, -.12f, -1.87f);
            if (!block.HasPoint(Flat(point))) return;
            stone.Paint(new Color("#b2a895"));
            stone.Box(point - Vector3.Up * .39f, deck.Along * 2.73f, deck.Across * 1.95f, .61f);
            stone.Box(point + Vector3.Up * .22f, deck.Along * 2.38f, deck.Across * 1.46f, .79f);
            var foot = point + Vector3.Up * 1.01f;
            glass.Paint(new Color("#53686b"));
            glass.Box(foot, deck.Along * 2.27f, deck.Across * 1.39f, 1.46f);
            stone.Paint(new Color("#c1b6a1"));
            for (var x = -2; x <= 2; x++)
            for (var z = -1; z <= 1; z += 2)
                stone.Box(foot + deck.Along * (x * 1.12f) + deck.Across * (z * 1.43f),
                    deck.Along * .064f, deck.Across * .078f, 1.46f);
            stone.Box(foot + Vector3.Up * 1.46f, deck.Along * 2.45f, deck.Across * 1.54f, .21f);
            steel.Paint(new Color("#626f68"));
            var roof = foot + Vector3.Up * 1.67f;
            LandmarkMesh.Oval(steel, Vector3.Up, deck.Along, 8,
                [(roof, 2.48f, 1.57f), (roof + Vector3.Up * .47f, 1.89f, 1.06f),
                 (roof + Vector3.Up * .64f, 1.01f, .38f)]);
        }
    }

    private static void Truss(Rect2 block, Deck deck, MeshTriangles mesh, Section a, Section b,
        float depthA, float depthB, Color color, float chord, float inset = .83f)
    {
        mesh.Paint(color.Lightened(.11f));
        foreach (var sign in new[] { -1, 1 })
        {
            Fascia(block, deck, mesh, a, b, sign, -.10f, -.46f, .024f);
            var outward = deck.Across * sign;
            var aTop = Edge(deck, a, sign, -.48f, inset);
            var bTop = Edge(deck, b, sign, -.48f, inset);
            var aBottom = Edge(deck, a, sign, -depthA, inset);
            var bBottom = Edge(deck, b, sign, -depthB, inset);
            mesh.Paint(color);
            Panel(block, mesh, aTop, bTop, bTop - Vector3.Up * .15f, aTop - Vector3.Up * .15f, outward);
            Panel(block, mesh, aBottom, bBottom, bBottom + Vector3.Up * chord, aBottom + Vector3.Up * chord, outward);
            mesh.Paint(color.Darkened(.12f));
            Brace(aTop, bBottom);
            Brace(aBottom, bTop);
            Brace(aBottom, aTop);

            void Brace(Vector3 from, Vector3 to)
            {
                if (from.DistanceSquaredTo(to) < .02f) return;
                var normal = (to - from).Cross(outward).Normalized() * .11f;
                Panel(block, mesh, from + normal, to + normal, to - normal, from - normal, outward);
            }
        }
    }
}
