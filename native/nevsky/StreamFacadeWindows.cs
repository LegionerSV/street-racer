using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class StreamFacadeWindows
{
    private const float Depth = .20f;
    private const float MinWindowHeight = .85f;
    private const float MaxSpanLength = 160f;
    private const float SpanTolerance = .06f;
    private static readonly Color Glass = new("#566b78");
    internal readonly record struct BaseCourse(MeshTriangles Mesh, Color Colour);
    internal readonly record struct WallSpan(int Start, int Edges);
    private enum FrameLayout { Single, Double, Transom, Triple }
    private readonly record struct WindowPattern(float Pitch, float WidthRatio, float MaxWidth, FrameLayout Frame);
    private readonly record struct Aperture(float Left, float Right, float Low, float High, bool Door, bool Shop);

    internal static IEnumerable<WallSpan> WallSpans(Vector3[] ring, bool combine)
    {
        var start = 0;
        if (combine)
            for (var i = 0; i < ring.Length; i++)
                if (!Straight(i)) { start = i; break; }

        for (var used = 0; used < ring.Length;)
        {
            var first = (start + used) % ring.Length;
            var count = 1;
            while (combine && used + count < ring.Length && Straight(first + count) && Fits(first, count + 1)) count++;
            yield return new WallSpan(first, count);
            used += count;
        }

        Vector2 At(int index)
        {
            var point = ring[(index + ring.Length) % ring.Length];
            return new Vector2(point.X, point.Z);
        }

        bool Straight(int index)
        {
            var before = At(index) - At(index - 1);
            var after = At(index + 1) - At(index);
            return before.LengthSquared() >= .0001f && after.LengthSquared() >= .0001f &&
                before.Normalized().Dot(after.Normalized()) >= .9994f;
        }

        bool Fits(int first, int count)
        {
            var origin = At(first);
            var line = At(first + count) - origin;
            var length = line.Length();
            if (length < .01f || length > MaxSpanLength) return false;
            var along = line / length;
            for (var i = 1; i < count; i++)
                if (Math.Abs(along.Cross(At(first + i) - origin)) > SpanTolerance) return false;
            return true;
        }
    }

    internal static bool IsRetail(MapArea area)
    {
        var use = area.Tag("building:use");
        var kind = use.Length == 0 ? area.Tag("building") : use;
        return kind is "retail" or "supermarket" or "kiosk" ||
            kind == "commercial" && area.Tag("shop") is not ("" or "no");
    }

    internal static bool TryAdd(MapArea area, Vector3 a, Vector3 b, float floor, float eaves, float floorHeight,
        Color wall, bool classical, MeshTriangles masonry, MeshTriangles trim, MeshTriangles glass, MeshTriangles architecture,
        StreamBuildingCuts? cuts = null, Func<Vector3, float>? groundHeight = null, BaseCourse? baseCourse = null,
        StreamFacades.Profile? profile = null, bool streetFacing = false)
    {
        var along = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        var length = along.Length();
        var height = eaves - floor;
        if (length < 2.45f || length > MaxSpanLength || height < 2.45f || height > 64 || floorHeight < 2.45f)
            return false;
        along /= length;
        var outside = new Vector3(-along.Z, 0, along.X);
        var kind = area.Tag("building:use");
        if (kind.Length == 0) kind = area.Tag("building");
        var stories = Math.Max(1, Mathf.RoundToInt(height / floorHeight));
        var storyHeight = height / stories;
        if (storyHeight < 2.45f || stories > 20) return false;
        var masonryDetails = classical || profile is { MasonryDetails: true };
        var residential = new WindowPattern(3.55f, masonryDetails ? .41f : .45f, 1.77f, FrameLayout.Double);
        var pattern = profile.HasValue ? kind switch
        {
            "office" or "school" or "university" or "hospital" => new WindowPattern(3.75f, .58f, 2.35f, FrameLayout.Triple),
            "industrial" or "warehouse" or "service" => new WindowPattern(4.05f, .53f, 2.1f, FrameLayout.Single),
            _ when classical => residential with { Frame = FrameLayout.Transom },
            _ => residential
        } : residential with { Frame = FrameLayout.Transom };
        var bays = Math.Max(1, Mathf.RoundToInt(length / pattern.Pitch));
        var bayWidth = length / bays;
        var recess = profile?.Recess ?? Depth;
        var projectionScale = profile?.ProjectionScale ?? 1f;
        var groundSill = profile.HasValue ? StreamFacades.Profile.GroundSill : .98f;
        var raisedGround = profile.HasValue && groundHeight != null && stories > 1;
        var firstHeight = raisedGround
            ? Math.Min(storyHeight * StreamFacades.Profile.GroundStoryScale, height - 2.45f * (stories - 1))
            : storyHeight;
        var upperHeight = raisedGround ? (height - firstHeight) / (stories - 1) : storyHeight;
        var width = Math.Clamp(bayWidth * pattern.WidthRatio, .92f, pattern.MaxWidth);
        var storefront = !profile.HasValue && kind is ("retail" or "commercial");
        var baseTop = floor + firstHeight;
        var grades = groundHeight == null ? null : new float[bays];
        if (grades != null)
            for (var bay = 0; bay < bays; bay++)
                grades[bay] = groundHeight!(Point(bayWidth * (bay + .5f), floor, .25f));
        var cutEdge = cuts?.TouchesFacade(a, b, floor, eaves) == true;
        var doors = profile.HasValue && groundHeight != null && area.Entrances.Length > 0 ? MappedDoors() : [];
        var wholeStorefront = profile.HasValue && groundHeight != null && streetFacing && IsRetail(area);
        var splitGround = doors.Count > 0 || wholeStorefront;
        var firstWindowStory = splitGround ? 1 : 0;
        var openings = cutEdge ? new bool[bays, stories] : null;
        var keepMasonry = !cutEdge || splitGround;
        for (var bay = 0; bay < bays; bay++)
        {
            var center = bayWidth * (bay + .5f);
            var left = center - width * .5f;
            var right = center + width * .5f;
            if (!FitsRecess(left, right)) return false;
            if (openings == null) continue;
            for (var story = firstWindowStory; story < stories; story++)
            {
                var (low, high) = Opening(bay, story);
                var fits = high - low >= MinWindowHeight;
                var enabled = fits &&
                    ClearOpening(left, right, low, high);
                openings[bay, story] = enabled;
                keepMasonry |= enabled || !fits;
            }
        }
        if (!keepMasonry) return false;

        masonry.Paint(wall);
        if (baseCourse is { } course) course.Mesh.Paint(course.Colour);
        var limestone = profile?.Trim ?? wall.Lerp(new Color("#d1c5af"), .52f).Lightened(.06f);
        var sash = profile?.Sash ?? wall.Lerp(new Color("#77736d"), .67f);
        var reveal = wall.Darkened(.09f);
        if (splitGround) DrawGroundFloor();
        if (!splitGround || stories > 1)
        {
            var startY = splitGround ? baseTop : floor;
            var last = 0f;
            for (var bay = 0; bay < bays; bay++)
            {
                var center = bayWidth * (bay + .5f);
                var left = center - width * .5f;
                var right = center + width * .5f;
                Wall(last, left, startY, eaves);
                var bottom = startY;
                for (var story = firstWindowStory; story < stories; story++)
                {
                    if (openings != null && !openings[bay, story]) continue;
                    var (low, high) = Opening(bay, story);
                    if (high - low < MinWindowHeight) continue;
                    Wall(left, right, bottom, low);
                    bottom = high;
                    DrawOpening(new Aperture(left, right, low, high, false, false), bay, story);
                }
                Wall(left, right, bottom, eaves);
                last = right;
            }
            Wall(last, length, startY, eaves);
        }
        if (masonryDetails && stories > 1)
        {
            architecture.Paint(limestone.Darkened(.1f));
            var band = floor + firstHeight;
            Band(band - .092f, band + .065f, .136f);
            Band(eaves - .43f, eaves - .245f, .189f);
            architecture.Paint(wall.Lerp(new Color("#827c71"), .48f));
            Band(floor + .12f, floor + .31f * firstHeight, .127f);
        }
        return true;

        Vector3 Point(float x, float y, float offset = 0) => (a + along * x + outside * offset) with { Y = y };

        bool ClearOpening(float left, float right, float low, float high) => !cutEdge ||
            !cuts!.TouchesFacade(Point(left - .26f, low), Point(right + .26f, low), low - .102f, high + .27f);

        List<Aperture> MappedDoors()
        {
            var mapped = new List<Aperture>();
            foreach (var entrance in area.Entrances)
            {
                var delta = entrance.Position - a;
                if (Math.Abs(delta.Dot(outside)) > SpanTolerance + .015f) continue;
                var center = delta.Dot(along);
                var half = entrance.Shop ? .72f : .58f;
                var left = center - half;
                var right = center + half;
                if (left < .22f || right > length - .22f || !FitsRecess(left, right)) continue;
                var low = Math.Max(floor, groundHeight!(Point(center, floor, .25f)) + .035f);
                var high = Math.Min(baseTop - .19f, low + (entrance.Shop ? 2.45f : 2.23f));
                if (high - low >= 1.8f && ClearOpening(left, right, low, high))
                    mapped.Add(new Aperture(left, right, low, high, true, entrance.Shop));
            }
            mapped.Sort((first, second) => first.Left.CompareTo(second.Left));
            for (var i = 1; i < mapped.Count;)
            {
                if (mapped[i].Left < mapped[i - 1].Right + .12f) mapped.RemoveAt(i);
                else i++;
            }
            return mapped;
        }

        bool FitsRecess(float left, float right) =>
            area.Contains(Point(left, floor, -recess - .025f)) && area.Contains(Point(right, floor, -recess - .025f));

        void DrawGroundFloor()
        {
            var groundOpenings = new List<Aperture>(doors);
            for (var bay = 0; bay < bays; bay++)
            {
                var center = bayWidth * (bay + .5f);
                var shop = wholeStorefront || doors.Any(door => door.Shop &&
                    Math.Abs(center - (door.Left + door.Right) * .5f) <= bayWidth * 1.15f);
                var half = (shop ? Math.Min(bayWidth * .72f, 3.05f) : width) * .5f;
                var left = center - half;
                var right = center + half;
                if (doors.Any(door => left < door.Right + .18f && right > door.Left - .18f) || !FitsRecess(left, right))
                    continue;
                var (low, high) = Opening(bay, 0);
                if (shop)
                {
                    low = Math.Max(floor + .30f, grades![bay] + .40f);
                    high = Math.Min(baseTop - .24f, Math.Max(high, floor + firstHeight * .85f));
                }
                if (high - low >= MinWindowHeight && ClearOpening(left, right, low, high))
                    groundOpenings.Add(new Aperture(left, right, low, high, false, shop));
            }
            groundOpenings.Sort((first, second) => first.Left.CompareTo(second.Left));
            var last = 0f;
            for (var index = 0; index < groundOpenings.Count; index++)
            {
                var item = groundOpenings[index];
                Wall(last, item.Left, floor, baseTop);
                Wall(item.Left, item.Right, floor, item.Low);
                Wall(item.Left, item.Right, item.High, baseTop);
                DrawOpening(item, index, 0);
                last = item.Right;
            }
            Wall(last, length, floor, baseTop);
        }

        void DrawOpening(Aperture item, int bay, int story)
        {
            var (left, right, low, high, door, shop) = item;
            trim.Paint(story == 0 && baseCourse is { } lower ? lower.Colour.Darkened(.09f) : reveal);
            trim.Quad(Point(left, low), Point(left, high), Point(left, high, -recess), Point(left, low, -recess));
            trim.Quad(Point(right, high), Point(right, low), Point(right, low, -recess), Point(right, high, -recess));
            trim.Quad(Point(left, low), Point(left, low, -recess), Point(right, low, -recess), Point(right, low), true);
            trim.Quad(Point(left, high, -recess), Point(left, high), Point(right, high), Point(right, high, -recess));
            var frameDepth = -recess + .013f;
            var tone = ((bay * 13 + story * 7 + (int)(area.Id % 19)) & 7) * .026f;
            if (door && !shop)
            {
                trim.Paint(sash.Lerp(new Color("#705746"), .46f).Darkened(.08f));
                Face(trim, left, right, low, high, -recess);
            }
            else
            {
                var room = StreetMapBuilder.Seed((area.Id ^ (area.Id >> 32)) * 397 +
                    Mathf.RoundToInt(a.X * 17 + a.Z * 31) + bay * 71 + story * 173);
                var lit = room < (shop ? .36 : kind is "office" or "industrial" ? .13 : .26);
                glass.Paint(Glass.Darkened(tone) with { A = lit ? .1f + (float)room : 1 });
                glass.Polygon([Point(left, low, -recess), Point(left, high, -recess),
                    Point(right, high, -recess), Point(right, low, -recess)], false,
                    point => new Vector2(((point - a).Dot(along) - left) / (right - left), (point.Y - low) / (high - low)));
            }
            trim.Paint(sash);
            const float frame = .063f;
            Face(trim, left, left + frame, low, high, frameDepth);
            Face(trim, right - frame, right, low, high, frameDepth);
            Face(trim, left + frame, right - frame, low, low + frame, frameDepth);
            Face(trim, left + frame, right - frame, high - frame, high, frameDepth);
            AddFrame(door ? FrameLayout.Single : shop ? FrameLayout.Triple : pattern.Frame, left, right, low, high, frameDepth, frame);

            if (door)
            {
                var handle = right - .18f;
                var handleY = low + .95f;
                trim.Paint(new Color("#9c9078"));
                Face(trim, handle - .10f, handle + .02f, handleY - .025f, handleY + .025f, frameDepth + .016f);
                trim.Paint(limestone.Darkened(.12f));
                Projection(trim, left - .04f, right + .04f, low - .045f, low, .10f);
                return;
            }
            trim.Paint(limestone);
            Projection(trim, left - .095f, right + .095f, low - .102f, low - .025f, .162f);
            if (!masonryDetails || shop) return;
            architecture.Paint(limestone);
            Projection(architecture, left - .13f, left, low - .02f, high + .02f, .075f);
            Projection(architecture, right, right + .13f, low - .02f, high + .02f, .075f);
            Projection(architecture, left - .15f, right + .15f, high + .023f, high + .142f, .089f);
            if (classical && story == 1)
                Projection(architecture, left - .26f, right + .26f, high + .142f, high + .27f, .225f);
        }

        void AddFrame(FrameLayout frame, float left, float right, float low, float high, float depth, float rim)
        {
            if (frame == FrameLayout.Single) return;
            if (frame == FrameLayout.Triple)
            {
                Mullion(1f / 3);
                Mullion(2f / 3);
                return;
            }
            Mullion(.5f);
            if (frame == FrameLayout.Transom)
            {
                var center = (left + right) * .5f;
                var crossbar = Mathf.Lerp(low, high, .68f);
                Face(trim, left + rim, center - .026f, crossbar - .025f, crossbar + .025f, depth);
                Face(trim, center + .026f, right - rim, crossbar - .025f, crossbar + .025f, depth);
            }

            void Mullion(float fraction)
            {
                var x = Mathf.Lerp(left, right, fraction);
                Face(trim, x - .026f, x + .026f, low + rim, high - rim, depth);
            }
        }

        (float Low, float High) Opening(int bay, int story)
        {
            var baseY = raisedGround && story > 0 ? baseTop + (story - 1) * upperHeight : floor + story * storyHeight;
            var levelHeight = story == 0 ? firstHeight : upperHeight;
            var low = baseY + levelHeight * (story != 0 ? .255f : masonryDetails ? .38f : .29f);
            var high = baseY + levelHeight * (masonryDetails ? .80f : .78f);
            if (story == 0 && grades != null)
            {
                low = Math.Max(low, grades[bay] + (storefront ? .46f : groundSill));
                high = Math.Max(high, Math.Min(low + 1.02f, baseTop - (masonryDetails ? .19f : .12f)));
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
            depth *= projectionScale;
            Face(mesh, left, right, low, high, depth);
            mesh.Quad(Point(left, high, depth), Point(left, high), Point(right, high), Point(right, high, depth), true);
            mesh.Quad(Point(left, low), Point(left, low, depth), Point(right, low, depth), Point(right, low));
            mesh.Quad(Point(left, low), Point(left, high), Point(left, high, depth), Point(left, low, depth));
            mesh.Quad(Point(right, low, depth), Point(right, high, depth), Point(right, high), Point(right, low));
        }
    }
}
