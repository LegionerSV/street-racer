using System;
using Godot;

internal static class StreamFacadeWindows
{
    private const float Depth = .20f;
    private const float MinWindowHeight = .85f;
    private static readonly Color Glass = new("#566b78");
    internal readonly record struct BaseCourse(MeshTriangles Mesh, Color Colour);

    internal static bool TryAdd(MapArea area, Vector3 a, Vector3 b, float floor, float eaves, float floorHeight,
        Color wall, bool classical, MeshTriangles masonry, MeshTriangles trim, MeshTriangles glass, MeshTriangles architecture,
        StreamBuildingCuts? cuts = null, Func<Vector3, float>? groundHeight = null, BaseCourse? baseCourse = null)
    {
        var along = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        var length = along.Length();
        var height = eaves - floor;
        if (length < 2.45f || length > 160 || height < 2.45f || height > 64 || floorHeight < 2.45f)
            return false;
        along /= length;
        var outside = new Vector3(-along.Z, 0, along.X);
        var bays = Math.Max(1, Mathf.RoundToInt(length / 3.55f));
        var stories = Math.Max(1, Mathf.RoundToInt(height / floorHeight));
        var bayWidth = length / bays;
        var storyHeight = height / stories;
        if (storyHeight < 2.45f || stories > 20) return false;
        var width = Math.Clamp(bayWidth * (classical ? .41f : .45f), .92f, 1.77f);
        var kind = area.Tag("building:use");
        if (kind.Length == 0) kind = area.Tag("building");
        var storefront = kind is "retail" or "commercial";
        var baseTop = floor + storyHeight;
        var grades = groundHeight == null ? null : new float[bays];
        if (grades != null)
            for (var bay = 0; bay < bays; bay++)
                grades[bay] = groundHeight!(Point(bayWidth * (bay + .5f), floor, .25f));
        var cutEdge = cuts?.TouchesFacade(a, b, floor, eaves) == true;
        var openings = cutEdge ? new bool[bays, stories] : null;
        var keepMasonry = !cutEdge;
        for (var bay = 0; bay < bays; bay++)
        {
            var center = bayWidth * (bay + .5f);
            var left = center - width * .5f;
            var right = center + width * .5f;
            if (!area.Contains(Point(left, floor, -Depth - .025f)) || !area.Contains(Point(right, floor, -Depth - .025f)))
                return false;
            if (openings == null) continue;
            for (var story = 0; story < stories; story++)
            {
                var (low, high) = Opening(bay, story);
                var fits = high - low >= MinWindowHeight;
                var enabled = fits &&
                    !cuts!.TouchesFacade(Point(left - .26f, low), Point(right + .26f, low), low - .102f, high + .27f);
                openings[bay, story] = enabled;
                keepMasonry |= enabled || !fits;
            }
        }
        if (!keepMasonry) return false;

        masonry.Paint(wall);
        if (baseCourse is { } course) course.Mesh.Paint(course.Colour);
        var limestone = wall.Lerp(new Color("#d1c5af"), .52f).Lightened(.06f);
        var sash = wall.Lerp(new Color("#77736d"), .67f);
        var reveal = wall.Darkened(.09f);
        var last = 0f;
        for (var bay = 0; bay < bays; bay++)
        {
            var center = bayWidth * (bay + .5f);
            var left = center - width * .5f;
            var right = center + width * .5f;
            Wall(last, left, floor, eaves);
            var bottom = floor;
            for (var story = 0; story < stories; story++)
            {
                if (openings != null && !openings[bay, story]) continue;
                var (low, high) = Opening(bay, story);
                if (high - low < MinWindowHeight) continue;
                Wall(left, right, bottom, low);
                bottom = high;

                trim.Paint(story == 0 && baseCourse is { } lower ? lower.Colour.Darkened(.09f) : reveal);
                trim.Quad(Point(left, low), Point(left, high), Point(left, high, -Depth), Point(left, low, -Depth));
                trim.Quad(Point(right, high), Point(right, low), Point(right, low, -Depth), Point(right, high, -Depth));
                trim.Quad(Point(left, low), Point(left, low, -Depth), Point(right, low, -Depth), Point(right, low), true);
                trim.Quad(Point(left, high, -Depth), Point(left, high), Point(right, high), Point(right, high, -Depth));

                var tone = ((bay * 13 + story * 7 + (int)(area.Id % 19)) & 7) * .026f;
                glass.Paint(Glass.Darkened(tone));
                Face(glass, left, right, low, high, -Depth);
                trim.Paint(sash);
                const float frame = .063f;
                const float frameDepth = -Depth + .013f;
                Face(trim, left, left + frame, low, high, frameDepth);
                Face(trim, right - frame, right, low, high, frameDepth);
                Face(trim, left + frame, right - frame, low, low + frame, frameDepth);
                Face(trim, left + frame, right - frame, high - frame, high, frameDepth);
                var crossbar = Mathf.Lerp(low, high, .68f);
                Face(trim, center - .026f, center + .026f, low + frame, high - frame, frameDepth);
                Face(trim, left + frame, center - .026f, crossbar - .025f, crossbar + .025f, frameDepth);
                Face(trim, center + .026f, right - frame, crossbar - .025f, crossbar + .025f, frameDepth);

                trim.Paint(limestone);
                Projection(trim, left - .095f, right + .095f, low - .102f, low - .025f, .162f);
                if (!classical) continue;
                architecture.Paint(limestone);
                Projection(architecture, left - .13f, left, low - .02f, high + .02f, .075f);
                Projection(architecture, right, right + .13f, low - .02f, high + .02f, .075f);
                Projection(architecture, left - .15f, right + .15f, high + .023f, high + .142f, .089f);
                if (story == 1)
                    Projection(architecture, left - .26f, right + .26f, high + .142f, high + .27f, .225f);
            }
            Wall(left, right, bottom, eaves);
            last = right;
        }
        Wall(last, length, floor, eaves);
        if (classical && stories > 1)
        {
            architecture.Paint(limestone.Darkened(.1f));
            var band = floor + storyHeight;
            Band(band - .092f, band + .065f, .136f);
            Band(eaves - .43f, eaves - .245f, .189f);
            architecture.Paint(wall.Lerp(new Color("#827c71"), .48f));
            Band(floor + .12f, floor + .31f * storyHeight, .127f);
        }
        return true;

        Vector3 Point(float x, float y, float offset = 0) => (a + along * x + outside * offset) with { Y = y };

        (float Low, float High) Opening(int bay, int story)
        {
            var baseY = floor + story * storyHeight;
            var low = baseY + storyHeight * (story != 0 ? .255f : classical ? .38f : .29f);
            var high = baseY + storyHeight * (classical ? .80f : .78f);
            if (story == 0 && grades != null)
            {
                low = Math.Max(low, grades[bay] + (storefront ? .46f : .98f));
                high = Math.Max(high, Math.Min(low + 1.02f, baseTop - (classical ? .19f : .12f)));
            }
            return (low, high);
        }

        void Wall(float left, float right, float low, float high)
        {
            if (baseCourse is { } course && low < baseTop)
            {
                DrawWall(course.Mesh, left, right, low, Math.Min(high, baseTop));
                low = baseTop;
            }
            if (high > low) DrawWall(masonry, left, right, low, high);
        }

        void DrawWall(MeshTriangles mesh, float left, float right, float low, float high)
        {
            var a0 = Point(left, low);
            var a1 = Point(left, high);
            var b1 = Point(right, high);
            var b0 = Point(right, low);
            Vector2 Uv(Vector3 point) => new((point - a).Dot(along) / 7.2f, (point.Y - floor) / (2 * floorHeight));
            if (cutEdge) cuts!.Draw(mesh, [a0, a1, b1, b0], uv: Uv);
            else mesh.Polygon([a0, a1, b1, b0], false, Uv);
        }

        void Face(MeshTriangles mesh, float left, float right, float low, float high, float depth) =>
            mesh.Quad(Point(left, low, depth), Point(left, high, depth), Point(right, high, depth), Point(right, low, depth));

        void Band(float low, float high, float depth)
        {
            if (!cutEdge || !cuts!.TouchesFacade(a, b, low, high))
                Projection(architecture, .025f, length - .025f, low, high, depth);
        }

        void Projection(MeshTriangles mesh, float left, float right, float low, float high, float depth)
        {
            Face(mesh, left, right, low, high, depth);
            mesh.Quad(Point(left, high, depth), Point(left, high), Point(right, high), Point(right, high, depth), true);
            mesh.Quad(Point(left, low), Point(left, low, depth), Point(right, low, depth), Point(right, low));
            mesh.Quad(Point(left, low), Point(left, high), Point(left, high, depth), Point(left, low, depth));
            mesh.Quad(Point(right, low, depth), Point(right, high, depth), Point(right, high), Point(right, low));
        }
    }
}
