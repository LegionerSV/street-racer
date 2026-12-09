using System;
using System.Collections.Generic;
using Godot;

internal enum MapSurface
{
    Terrain, Road, Junction, Sidewalk, Markings, Buildings, Water, Quay, Rail, Sleepers, Paved, Platform, Structures,
    TreeTrunks, Wagons, Vessels, BrickFacade, StoneFacade, ModernFacade, WoodFacade, BareBrickFacade, BareStoneFacade,
    BareModernFacade, BareWoodFacade, FacadeTrim, BrickRecessedFacade, StoneRecessedFacade, ModernRecessedFacade,
    WoodRecessedFacade, PlasterRecessedFacade, FacadeWindowTrim, FacadeGlass, FacadeArchitecture, BarePlasterFacade,
    Sett, PavingSlab, Curb, Ballast, BridgeStone, BridgeIron, RailEmbankment, BuildingPassage,
    RoofTile, RoofSeam, RoofSlate, RoofFelt, RoofCopper, RoofGold, RoofStone, RoofPlaster,
    MonumentStone, MonumentPlaster, MonumentBronze, PalaceCollision, PalacePaving, PalaceQuay, PalaceSlabs, GateInscription,
    LandmarkGlazing, NarvaInscription, LakhtaGlazing, RoadShoulder,
    BridgeSidewalk, BridgeSidewalkPaved, BridgeSidewalkSett, BridgeSidewalkSlab,
    PlasterFacade, MarbleFacade, BareMarbleFacade, MarbleRecessedFacade, MonumentMarble, RoadSigns, FuelStation,
    TreeGroundShade
}

internal sealed record SurfaceData(Vector3[] Vertices, Vector3[] Normals, Color[]? Colors = null, Vector2[]? UV = null,
    Vector3[]? CollisionVertices = null, int[]? Indices = null);

internal sealed record StreamGeometry(
    Dictionary<MapSurface, SurfaceData> Surfaces, RoadInfo[] Roads, StreetProp[] Props,
    StreamTree[] Trees, float[][][] Buildings, float[][][] Water, float[][][] Parks, StreamTurnRules TurnRules, RailTrack[] Rails,
    float? PalaceFloor = null);

internal readonly record struct StreamTree(long Id, Vector3 Point, float Height,
    StreamTreeSpecies Species = StreamTreeSpecies.Unknown, bool PalaceGarden = false);

internal sealed class MeshTriangles(bool indexQuads = false)
{
    private readonly List<Vector3> vertices = [];
    private readonly List<Vector3> normals = [];
    private readonly List<int>? indices = indexQuads ? [] : null;
    private List<Color>? colors;
    private List<Vector2>? uv;
    private Color tint = Colors.White;
    internal int Count => indices?.Count ?? vertices.Count;

    private void Add(Vector3 a, Vector3 b, Vector3 c, bool top, Vector2 ua, Vector2 ub, Vector2 uc)
    {
        var normal = (c - a).Cross(b - a);
        if (normal.LengthSquared() < .000001f) return;
        if (top && normal.Y < 0)
        {
            (b, c) = (c, b);
            (ub, uc) = (uc, ub);
            normal = -normal;
        }
        normal = normal.Normalized();
        if (indices != null)
        {
            indices.Add(vertices.Count);
            indices.Add(vertices.Count + 1);
            indices.Add(vertices.Count + 2);
        }
        AddVertex(a, normal, ua);
        AddVertex(b, normal, ub);
        AddVertex(c, normal, uc);
    }

    private void AddVertex(Vector3 point, Vector3 normal, Vector2 texture)
    {
        vertices.Add(point);
        normals.Add(normal);
        colors?.Add(tint);
        uv?.Add(texture);
    }

    internal void Add(Vector3 a, Vector3 b, Vector3 c, bool top = false) => Add(a, b, c, top, default, default, default);

    internal void Paint(Color color)
    {
        if (colors == null)
        {
            colors = new List<Color>(vertices.Count);
            for (var i = 0; i < vertices.Count; i++) colors.Add(tint);
        }
        tint = color;
    }

    internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool top = false)
    {
        if (indices != null)
        {
            var first = (c - a).Cross(b - a);
            var second = (d - a).Cross(c - a);
            if (first.LengthSquared() >= .000001f && second.LengthSquared() >= .000001f)
            {
                var reverse = top && first.Y < 0;
                var normal = (reverse ? -first : first).Normalized();
                if (normal == (reverse ? -second : second).Normalized())
                {
                    var start = vertices.Count;
                    AddVertex(a, normal, default);
                    AddVertex(b, normal, default);
                    AddVertex(c, normal, default);
                    AddVertex(d, normal, default);
                    indices.Add(start);
                    indices.Add(start + (reverse ? 2 : 1));
                    indices.Add(start + (reverse ? 1 : 2));
                    indices.Add(start);
                    indices.Add(start + (reverse ? 3 : 2));
                    indices.Add(start + (reverse ? 2 : 3));
                    return;
                }
            }
        }
        Add(a, b, c, top);
        Add(a, c, d, top);
    }

    internal void Polygon(IReadOnlyList<Vector3> polygon, bool top, Func<Vector3, Vector2>? texture = null)
    {
        if (polygon.Count < 3) return;
        var a = polygon[0];
        if (texture == null)
        {
            for (var i = 2; i < polygon.Count; i++) Add(a, polygon[i - 1], polygon[i], top);
            return;
        }
        uv ??= new List<Vector2>(new Vector2[vertices.Count]);
        var origin = texture(a);
        for (var i = 2; i < polygon.Count; i++)
            Add(a, polygon[i - 1], polygon[i], top, origin, texture(polygon[i - 1]), texture(polygon[i]));
    }

    internal void Box(Vector3 center, Vector3 halfLength, Vector3 halfWidth, float height)
    {
        var a = center - halfLength - halfWidth;
        var b = center - halfLength + halfWidth;
        var c = center + halfLength + halfWidth;
        var d = center + halfLength - halfWidth;
        var up = Vector3.Up * height;
        Quad(a, b, b + up, a + up);
        Quad(b, c, c + up, b + up);
        Quad(c, d, d + up, c + up);
        Quad(d, a, a + up, d + up);
        Quad(a + up, b + up, c + up, d + up, true);
    }

    internal void ClipQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Rect2 bounds) => ClipPolygon([a, b, c, d], bounds);

    internal void ClipPolygon(List<Vector3> polygon, Rect2 bounds, bool top = true,
        Func<Vector3, Vector3>? surface = null, Func<Vector3, Vector2>? texture = null)
    {
        Clip(bounds.Position.X, true, true);
        Clip(bounds.End.X, true, false);
        Clip(bounds.Position.Y, false, true);
        Clip(bounds.End.Y, false, false);
        if (surface != null)
            for (var i = 0; i < polygon.Count; i++) polygon[i] = surface(polygon[i]);
        Polygon(polygon, top, texture);

        void Clip(float limit, bool x, bool minimum)
        {
            if (polygon.Count == 0) return;
            var result = new List<Vector3>(polygon.Count + 2);
            var previous = polygon[^1];
            var lastDistance = Distance(previous);
            foreach (var point in polygon)
            {
                var distance = Distance(point);
                if ((distance >= 0) != (lastDistance >= 0))
                    result.Add(previous.Lerp(point, lastDistance / (lastDistance - distance)));
                if (distance >= 0) result.Add(point);
                previous = point;
                lastDistance = distance;
            }
            polygon = result;

            float Distance(Vector3 p) => ((x ? p.X : p.Z) - limit) * (minimum ? 1 : -1);
        }
    }

    internal SurfaceData Finish() => new(vertices.ToArray(), normals.ToArray(), colors?.ToArray(), uv?.ToArray(),
        Indices: indices?.ToArray());
}
