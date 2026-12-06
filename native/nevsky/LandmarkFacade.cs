using System;
using System.Collections.Generic;
using Godot;
using static LandmarkMesh;

internal sealed class LandmarkFacade(IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces, Color plaster, Color trimColor,
    MapSurface wallSurface = MapSurface.MonumentPlaster)
{
    internal readonly record struct Storey(float Bottom, float Top, float Sill, float Lintel, float Arch = 0);

    private readonly MeshTriangles wall = surfaces[wallSurface];
    private readonly MeshTriangles trim = surfaces[MapSurface.FacadeArchitecture];
    private readonly MeshTriangles stone = surfaces[MapSurface.MonumentStone];
    private readonly MeshTriangles glass = surfaces[MapSurface.FacadeGlass];
    private readonly MeshTriangles frames = surfaces[MapSurface.FacadeWindowTrim];

    internal void Wall(Vector3 a, Vector3 b, int winding, float spacing, Storey[] storeys, bool dress = true,
        StreamBuildingCuts? cuts = null)
    {
        var length = a.DistanceTo(b);
        if (length < .06f) return;
        var along = (b - a) / length;
        var outward = Vector3.Up.Cross(along) * winding;
        var bays = Math.Max(1, Mathf.RoundToInt(length / spacing));
        var width = length / bays;
        stone.Paint(new Color("#9e9688"));
        var baseHeight = storeys[0].Bottom;
        Panel(stone, 0, length, baseHeight <= 1 ? -.55f : baseHeight - .55f, baseHeight, 0);

        foreach (var (bottom, top, sill, lintel, arch) in storeys)
        {
            wall.Paint(plaster);
            trim.Paint(trimColor);
            if (width < 1.65f)
                Panel(wall, 0, length, bottom, top, 0);
            else
                for (var bay = 0; bay < bays; bay++)
                    Window(bay * width, bottom, top, sill, lintel, arch);
            var eaves = top == storeys[^1].Top;
            var band = eaves ? .43f : .115f;
            var lip = eaves ? .28f : .093f;
            Panel(trim, 0, length, top - band, top, lip);
            Draw(trim, At(0, top, 0), At(0, top, lip), At(length, top, lip), At(length, top, 0), Vector3.Up);
            Draw(trim, At(0, top - band, 0), At(length, top - band, 0), At(length, top - band, lip),
                At(0, top - band, lip), Vector3.Down);
        }

        void Window(float x, float bottom, float top, float sill, float lintel, float arch)
        {
            var left = x + width * .252f;
            var right = x + width * .748f;
            Panel(wall, x, left, bottom, top, 0);
            Panel(wall, right, x + width, bottom, top, 0);
            Panel(wall, left, right, bottom, sill, 0);
            Panel(wall, left, right, lintel + arch, top, 0);
            Panel(wall, left, right, sill, lintel, -.255f);
            glass.Paint(new Color("#46575c"));
            Panel(glass, left, right, sill, lintel, -.153f);
            frames.Paint(new Color("#685c50"));
            var middle = (left + right) * .5f;
            var bar = Mathf.Lerp(sill, lintel, .66f);
            Panel(frames, middle - .032f, middle + .032f, sill, lintel, -.104f);
            Panel(frames, left, right, bar - .028f, bar + .028f, -.104f);
            Panel(trim, left - .18f, left + .057f, sill, lintel, .085f);
            Panel(trim, right - .057f, right + .18f, sill, lintel, .085f);
            Panel(trim, left - .26f, right + .26f, sill - .15f, sill, .14f);
            if (arch > 0) ArchedHead();
            else Panel(trim, left - .19f, right + .19f, lintel, lintel + .19f, .12f);
            if (dress && arch == 0 && lintel + .43f < top)
                Face(trim, At(left - .24f, lintel + .19f, .125f), At(right + .24f, lintel + .19f, .125f),
                    At(middle, lintel + .43f, .125f), outward);

            void ArchedHead()
            {
                var radius = (right - left) * .5f;
                for (var i = 0; i < 10; i++)
                {
                    var a0 = i * Mathf.Pi / 10;
                    var a1 = (i + 1) * Mathf.Pi / 10;
                    var x0 = middle - radius * Mathf.Cos(a0);
                    var x1 = middle - radius * Mathf.Cos(a1);
                    var y0 = lintel + arch * Mathf.Sin(a0);
                    var y1 = lintel + arch * Mathf.Sin(a1);
                    Draw(wall, At(x0, y0, 0), At(x0, lintel + arch, 0), At(x1, lintel + arch, 0), At(x1, y1, 0), outward);
                    Draw(glass, At(x0, lintel, -.153f), At(x0, y0, -.153f), At(x1, y1, -.153f),
                        At(x1, lintel, -.153f), outward);
                    Draw(trim, At(x0, y0, .085f), Border(a0), Border(a1), At(x1, y1, .085f), outward);
                }

                Vector3 Border(float angle) => At(middle - (radius + .18f) * Mathf.Cos(angle),
                    lintel + (arch + .18f) * Mathf.Sin(angle), .085f);
            }
        }

        Vector3 At(float x, float y, float d) => a + along * x + Vector3.Up * y + outward * d;
        void Panel(MeshTriangles mesh, float x0, float x1, float y0, float y1, float d) =>
            Draw(mesh, At(x0, y0, d), At(x0, y1, d), At(x1, y1, d), At(x1, y0, d), outward);
        void Draw(MeshTriangles mesh, Vector3 p, Vector3 q, Vector3 r, Vector3 s, Vector3 normal)
        {
            if (cuts == null)
                Quad(mesh, p, q, r, s, normal);
            else
                cuts.Draw(mesh, (r - p).Cross(q - p).Dot(normal) >= 0 ? [p, q, r, s] : [p, s, r, q]);
        }
    }

    internal static void Quad(MeshTriangles mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
    {
        Face(mesh, a, b, c, outward);
        Face(mesh, a, c, d, outward);
    }
}
