using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Godot;

internal partial class TownMap : Control
{
    internal CityData? City { get; set; }
    internal bool Mini { get; set; }
    internal bool Region { get; set; }
    internal bool TouchLayout { get; init; }
    internal Vector3 PositionOnMap { get; set; }
    internal Vector3 PlayerHeading { get; set; } = Vector3.Forward;
    internal RaceInfo? Route { get; set; }
    internal int NextGate { get; set; }
    internal (Vector3 Point, Color Color)[] Opponents { get; set; } = [];
    internal event System.Action<Vector3>? Picked;
    private static readonly Color Land = new("#e6dfce"), Outside = new("#2a3d41"), Water = new("#83b8cd"),
        OverviewLand = new("#d9d4c2"), OverviewWater = new("#397d94"),
        Park = new("#aec793"), Building = new("#9d806c"), Road = new("#fff7e2"), MainRoad = new("#fff8e9"),
        RoadEdge = new("#a79277"), Ink = new("#282722"), Marker = new("#21ad91"), MarkerEdge = new("#172623");
    private static readonly int[] Triangle = [0, 1, 2];
    private sealed record MiniPolygon(Rect2 Bounds)
    {
        internal static MiniPolygon From(float[][] ring)
        {
            if (ring.Length == 0) return new MiniPolygon(new Rect2());
            var bounds = new Rect2(new Vector2(ring[0][0], ring[0][2]), Vector2.Zero);
            foreach (var point in ring) bounds = bounds.Expand(new Vector2(point[0], point[2]));
            return new MiniPolygon(bounds);
        }
    }

    private readonly ConditionalWeakTable<float[][], MiniPolygon> miniPolygons = new();
    private readonly List<Vector2> batchVertices = [];
    private readonly List<int> batchIndices = [];
    private readonly List<Color> batchColors = [];
    private Vector2 citySpan = new(4900, 3650);
    private Vector2 cityCenter;
    private CityData? mapCity;
    private CityMapOverview? overview;
    private CityMapOverview.Area[] details = [];
    private CityMapOverview.Area[]? pendingDetails, partialDetails;
    private (TileId First, TileId Last)? wantedDetails, requestedDetails, readyDetails;
    private Task<CityMapOverview.Area[]>? detailLoad;
    private CancellationTokenSource? detailCancellation;
    private Vector2 lastMiniPosition = Vector2.Inf, lastMiniHeading;
    private int lastMapVersion = -1;
    private RaceInfo[]? lastRaces;
    private RaceInfo? lastRoute;
    private float zoom = 1;
    private Vector2 pan;
    private bool dragging;
    private bool interactive = true;
    private readonly Dictionary<int, Vector2> touches = [];
    private Vector2 touchStart;
    private bool tapPossible;
    private const float TapSlop = 10;
    private HBoxContainer? tools;
    private Vector2 MapMiddle => new(Size.X * .64f, Size.Y * .52f);
    private float ScaleOnMap => Mini ? .46f : Region ? Mathf.Max(.01f, Mathf.Min(Size.X / 1150, Size.Y / 680)) :
        Mathf.Max(.0001f, Mathf.Min(Size.X * .69f / citySpan.X, Size.Y * .80f / citySpan.Y)) * zoom;
    private Vector2 Origin => Mini ? Size * .5f : Region
        ? Size * .5f - new Vector2(PositionOnMap.X, PositionOnMap.Z) * ScaleOnMap
        : MapMiddle - cityCenter * ScaleOnMap + pan;

    public override void _Ready()
    {
        SetProcess(false);
        if (Mini) return;
        VisibilityChanged += () =>
        {
            if (IsVisibleInTree()) return;
            CancelDetails();
            CancelGestures();
        };
        if (Region) return;
        GetWindow().FocusExited += CancelGestures;
        Resized += CancelGestures;
        tools = new HBoxContainer { Visible = false, MouseFilter = MouseFilterEnum.Ignore, GrowHorizontal = GrowDirection.Begin };
        AddChild(tools);
        tools.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        SetToolInsets(0, 0);
        if (!TouchLayout)
        {
            AddControl("−", () => ChangeZoom(.69f, MapMiddle));
            AddControl("+", () => ChangeZoom(1.45f, MapMiddle));
        }
        AddControl("Весь город", ResetView);

        void AddControl(string title, System.Action run)
        {
            var button = new Button { Text = title, CustomMinimumSize = new Vector2(34, TouchLayout ? 46 : 36) };
            tools.AddChild(button);
            button.Pressed += run;
        }
    }

    public override void _ExitTree()
    {
        if (!Mini && !Region) GetWindow().FocusExited -= CancelGestures;
        detailCancellation?.Cancel();
        detailCancellation?.Dispose();
        detailCancellation = null;
        detailLoad = null;
    }

    internal void SetToolInsets(float right, float top)
    {
        if (tools == null) return;
        var margin = TouchLayout ? 16 : 24;
        tools.OffsetLeft = tools.OffsetRight = right - margin;
        tools.OffsetTop = tools.OffsetBottom = top + margin;
    }

    internal void SetInteraction(bool enabled)
    {
        interactive = enabled;
        MouseFilter = enabled ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        if (tools != null) tools.Visible = enabled && City?.TileCache != null;
        if (!enabled) CancelGestures();
    }

    private void CancelGestures()
    {
        dragging = tapPossible = false;
        touches.Clear();
    }

    public override void _Process(double delta)
    {
        if (detailLoad == null) return;
        var partial = Interlocked.Exchange(ref pendingDetails, null);
        if (partial != null && detailCancellation?.IsCancellationRequested != true)
        {
            partialDetails = partial;
            QueueRedraw();
        }
        if (!detailLoad.IsCompleted) return;
        if (detailCancellation?.IsCancellationRequested != true && detailLoad.IsCompletedSuccessfully)
        {
            details = detailLoad.Result;
            readyDetails = requestedDetails;
            partialDetails = null;
        }
        else if (detailLoad.Exception is { } error && detailCancellation?.IsCancellationRequested != true)
        {
            GD.PushWarning("Не удалось прочитать контуры карты. " + error.GetBaseException().Message);
        }
        detailLoad = null;
        detailCancellation?.Dispose();
        detailCancellation = null;
        SetProcess(false);
        LoadDetails();
        QueueRedraw();
    }

    private void LoadDetails()
    {
        if (City?.TileCache is not { } cache || wantedDetails is not { } tiles || detailLoad != null ||
            requestedDetails == tiles) return;
        requestedDetails = tiles;
        partialDetails = null;
        Interlocked.Exchange(ref pendingDetails, null);
        detailCancellation = new CancellationTokenSource();
        var token = detailCancellation.Token;
        detailLoad = Task.Run(() => CityMapOverview.ReadDetails(cache, tiles.First, tiles.Last, token,
            partial => Interlocked.Exchange(ref pendingDetails, partial)), token);
        SetProcess(true);
    }

    private void CancelDetails()
    {
        wantedDetails = null;
        requestedDetails = readyDetails;
        partialDetails = null;
        if (detailLoad == null) return;
        detailCancellation?.Cancel();
    }

    internal Vector2 SelectionPoint(Vector3 position)
    {
        UpdateProjection();
        return ScreenPosition(position);
    }

    internal void RefreshMini()
    {
        var position = new Vector2(PositionOnMap.X, PositionOnMap.Z);
        var heading = new Vector2(PlayerHeading.X, PlayerHeading.Z);
        if (Route == null && lastRoute == null && lastRaces == City?.StreamedRaces &&
            lastMapVersion == City?.NetworkVersion && position.DistanceSquaredTo(lastMiniPosition) < .5f &&
            heading.DistanceSquaredTo(lastMiniHeading) < .0025f) return;
        lastMiniPosition = position;
        lastMiniHeading = heading;
        lastMapVersion = City?.NetworkVersion ?? -1;
        lastRaces = City?.StreamedRaces;
        lastRoute = Route;
        QueueRedraw();
    }

    private void ResetView()
    {
        zoom = 1;
        pan = Vector2.Zero;
        QueueRedraw();
    }

    private void ChangeZoom(float multiplier, Vector2 anchor, Vector2? nextAnchor = null)
    {
        var world = (anchor - Origin) / ScaleOnMap;
        zoom = Mathf.Clamp(zoom * multiplier, 1, 85);
        pan = (nextAnchor ?? anchor) - MapMiddle + (cityCenter - world) * ScaleOnMap;
        if (zoom <= 1 && nextAnchor == null) pan = Vector2.Zero;
        QueueRedraw();
    }

    private void UpdateProjection()
    {
        if (City == null || mapCity == City) return;
        CancelDetails();
        details = [];
        requestedDetails = readyDetails = null;
        mapCity = City;
        var min = new Vector2(City.Chunks.Min(c => c.X), -City.Chunks.Max(c => c.Z) - 1) * City.Size;
        var max = new Vector2(City.Chunks.Max(c => c.X) + 1, -City.Chunks.Min(c => c.Z)) * City.Size;
        var bounds = City.TileCache?.Bounds ?? new Rect2(min, max - min);
        citySpan = bounds.Size + Vector2.One * 300;
        cityCenter = bounds.GetCenter();
        if (tools != null) tools.Visible = interactive && City.TileCache != null;
        overview = !Mini && City.TileCache is { } cache && DisplayServer.GetName() != "headless"
            ? CityMapOverview.Read(cache) : null;
        ResetView();
    }
    private Vector2 ScreenPosition(Vector3 p)
    {
        if (Mini) p -= PositionOnMap;
        return Origin + new Vector2(p.X, p.Z) * ScaleOnMap;
    }

    public override void _Draw()
    {
        UpdateProjection();
        if (DisplayServer.GetName() == "headless") return;
        DrawRect(new Rect2(Vector2.Zero, Size), Mini || overview == null ? Land : Outside);
        if (City == null) return;
        if (!Mini && overview != null)
        {
            DrawOverview(overview);
            if (Region) DrawActiveRoute(new Rect2(Vector2.Zero, Size));
            DrawMarker(ScreenPosition(PositionOnMap), City.HasCoverage(PositionOnMap) ? Marker : Colors.LightSalmon);
            DrawAttribution();
            return;
        }
        var area = new Rect2(Vector2.Zero, Size);
        if (Mini)
        {
            FillPolygons(City.NearbyGeneratedWater(PositionOnMap)
                .DistinctBy(ring => (ring.Length, ring[0][0], ring[0][2], ring[1][0], ring[1][2])), Water);
            FillPolygons(City.NearbyGeneratedParks(PositionOnMap), Park);
            FillPolygons(City.NearbyFootprints(PositionOnMap), Building);
        }
        else FillPolygons(City.Water, Water);
        var minor = new List<Vector2>();
        var major = new List<Vector2>();
        foreach (var road in Mini ? City.Near(PositionOnMap, 1) : City.Roads)
        {
            var lines = road.Width >= 10 ? major : minor;
            for (int i = 1; i < road.Points.Length; i++)
            {
                var a = ScreenPosition(CityData.Point(road.Points[i - 1]));
                var b = ScreenPosition(CityData.Point(road.Points[i]));
                if (new Rect2(a, Vector2.Zero).Expand(b).Grow(2).Intersects(area)) { lines.Add(a); lines.Add(b); }
            }
        }
        if (Mini)
        {
            DrawMiniRoads(minor, 1.4f, Road);
            DrawMiniRoads(major, 2.8f, MainRoad);
        }
        else
        {
            DrawRoads(minor, 1.4f, Road);
            DrawRoads(major, 2.8f, MainRoad);
        }
        foreach (var route in City.AvailableRaces)
        {
            var start = ScreenPosition(City.RaceMarker(route));
            if (area.HasPoint(start))
            {
                DrawCircle(start, 4.7f, MarkerEdge, antialiased: true);
                DrawCircle(start, 3.4f, new Color(.55f, .94f, .59f), antialiased: true);
            }
        }
        if (Mini || Region) DrawActiveRoute(area);
        DrawMarker(ScreenPosition(PositionOnMap), Marker);
        if (Mini)
        {
            DrawRect(new Rect2(5, Size.Y - 29, 100, 25), Land with { A = .92f });
            DrawLine(new Vector2(8, Size.Y - 10), new Vector2(8 + 200 * ScaleOnMap, Size.Y - 10), Ink, 1);
            DrawString(ThemeDB.FallbackFont, new Vector2(8, Size.Y - 14), "200 м", fontSize: 13, modulate: Ink);
        }
        else DrawAttribution();

        void FillPolygons(IEnumerable<float[][]> polygons, Color color)
        {
            Vector2[] view = [area.Position, new(area.End.X, area.Position.Y), area.End, new(area.Position.X, area.End.Y)];
            var worldView = new Rect2(new Vector2(PositionOnMap.X, PositionOnMap.Z) - area.Size / (2 * ScaleOnMap),
                area.Size / ScaleOnMap).Grow(1);
            foreach (var polygon in polygons)
            {
                if (Mini && !miniPolygons.GetValue(polygon, MiniPolygon.From).Bounds.Intersects(worldView)) continue;
                var points = polygon.Select(p => ScreenPosition(CityData.Point(p))).Distinct().ToArray();
                if (points.Length < 3) continue;
                var bounds = points.Aggregate(new Rect2(points[0], Vector2.Zero), (r, p) => r.Expand(p));
                if (!bounds.Intersects(area)) continue;
                var visible = points.All(area.HasPoint) ? new[] { points } : Geometry2D.IntersectPolygons(points, view).ToArray();
                foreach (var shape in visible)
                {
                    var triangles = Geometry2D.TriangulatePolygon(shape);
                    if (triangles.Length == 0) continue;
                    if (!Mini)
                    {
                        DrawColoredPolygon(shape, color);
                        continue;
                    }
                    var offset = batchVertices.Count;
                    batchVertices.AddRange(shape);
                    foreach (var index in triangles) batchIndices.Add(offset + index);
                }
            }
            if (Mini) DrawMiniBatch([color]);
        }
    }

    private void DrawActiveRoute(Rect2 area)
    {
        if (Route == null) return;
        for (int i = 1; i < Route.Points.Length; i++)
        {
            var a = ScreenPosition(CityData.Point(Route.Points[i - 1]));
            var b = ScreenPosition(CityData.Point(Route.Points[i]));
            if (area.HasPoint(a) && area.HasPoint(b)) DrawLine(a, b, new Color(1, .78f, .31f), 3, true);
        }
        var gate = ScreenPosition(CityData.Point(Route.Points[Mathf.Clamp(NextGate, 0, Route.Points.Length - 1)]));
        if (area.HasPoint(gate)) DrawCircle(gate, 5, new Color(1, .9f, .5f));
        foreach (var opponent in Opponents)
        {
            var point = ScreenPosition(opponent.Point);
            if (area.HasPoint(point)) DrawCircle(point, 3.5f, opponent.Color);
        }
    }

    private void DrawMarker(Vector2 center, Color color)
    {
        var heading = Mini || Region ? new Vector2(PlayerHeading.X, PlayerHeading.Z).Normalized() : Vector2.Up;
        if (heading == Vector2.Zero) heading = Vector2.Up;
        var normal = heading.Orthogonal();
        DrawCircle(center, Mini ? 11 : 10, MarkerEdge, antialiased: true);
        DrawColoredPolygon([center + heading * 15, center - heading * 9 + normal * 8,
            center - heading * 5, center - heading * 9 - normal * 8], MarkerEdge);
        DrawColoredPolygon([center + heading * 12, center - heading * 6 + normal * 5,
            center - heading * 3, center - heading * 6 - normal * 5], color);
    }

    private void DrawAttribution()
    {
        const string attribution = "© OpenStreetMap contributors";
        var font = ThemeDB.FallbackFont;
        var width = font.GetStringSize(attribution, fontSize: 15).X;
        DrawRect(new Rect2(Size.X - width - 18, Size.Y - 34, width + 10, 25), Land);
        DrawString(font, new Vector2(Size.X - width - 13, Size.Y - 15), attribution, fontSize: 15, modulate: Ink);
    }

    private void DrawRoads(List<Vector2> lines, float width, Color color)
    {
        if (lines.Count == 0) return;
        var points = lines.ToArray();
        DrawMultiline(points, RoadEdge, width + 1, true);
        DrawMultiline(points, color, width, true);
    }

    private void DrawMiniRoads(List<Vector2> lines, float width, Color color)
    {
        DrawPass(width + 1, RoadEdge);
        DrawPass(width, color);

        void DrawPass(float weight, Color tint)
        {
            // Match Godot's antialiased multiline, including the feather at each segment's ends.
            const float feather = 1.25f;
            var core = weight <= 2 * feather ? weight * .5f
                : Mathf.Remap(weight, 2 * feather, 4 * feather, weight * .5f, weight - feather * .5f);
            var edge = feather * Mathf.Min(1, core);
            var transparent = tint with { A = 0 };
            for (var i = 0; i < lines.Count; i += 2)
            {
                var from = lines[i];
                var to = lines[i + 1];
                if (from == to) continue;
                var tangent = (from - to).Normalized();
                var normal = tangent.Orthogonal();
                var half = normal * (core * .5f);
                var side = normal * edge;
                var cap = tangent * edge;
                var start = batchVertices.Count;
                AddRow(from, cap, transparent);
                AddRow(from, Vector2.Zero, tint);
                AddRow(to, Vector2.Zero, tint);
                AddRow(to, -cap, transparent);

                // The four rows form a 4×4 grid around the opaque centre.
                Quad(5, 6, 10, 9);
                Quad(5, 4, 8, 9);
                Quad(6, 7, 11, 10);
                Quad(5, 1, 2, 6);
                Quad(9, 13, 14, 10);
                Quad(5, 1, 0, 4);
                Quad(6, 2, 3, 7);
                Quad(9, 13, 12, 8);
                Quad(10, 14, 15, 11);

                void AddRow(Vector2 center, Vector2 shift, Color middle)
                {
                    var left = center + half;
                    var right = center - half;
                    batchVertices.Add(left + side + shift);
                    batchVertices.Add(left + shift);
                    batchVertices.Add(right + shift);
                    batchVertices.Add(right - side + shift);
                    batchColors.Add(transparent);
                    batchColors.Add(middle);
                    batchColors.Add(middle);
                    batchColors.Add(transparent);
                }

                void Quad(int a, int b, int c, int d)
                {
                    batchIndices.Add(start + a);
                    batchIndices.Add(start + b);
                    batchIndices.Add(start + c);
                    batchIndices.Add(start + a);
                    batchIndices.Add(start + c);
                    batchIndices.Add(start + d);
                }
            }
            DrawMiniBatch(CollectionsMarshal.AsSpan(batchColors));
        }
    }

    private void DrawMiniBatch(System.ReadOnlySpan<Color> colors)
    {
        if (batchIndices.Count != 0)
            RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), CollectionsMarshal.AsSpan(batchIndices),
                CollectionsMarshal.AsSpan(batchVertices), colors, [], [], [], default, -1);
        batchIndices.Clear();
        batchVertices.Clear();
        batchColors.Clear();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (Mini || !interactive || City == null) return;
        UpdateProjection();
        if (input is InputEventScreenTouch touch)
        {
            TrackTouch(touch);
            AcceptEvent();
            return;
        }
        if (input is InputEventScreenDrag drag)
        {
            MoveTouch(drag);
            AcceptEvent();
            return;
        }
        if (input.Device == InputEvent.DeviceIdEmulation) { AcceptEvent(); return; }
        if (input is InputEventMouseMotion motion && dragging)
        {
            dragging = (motion.ButtonMask & MouseButtonMask.Right) != 0;
            if (dragging)
            {
                pan += motion.Relative;
                QueueRedraw();
            }
            AcceptEvent();
        }
        if (input is not InputEventMouseButton click) return;
        if (City.TileCache != null && click.ButtonIndex == MouseButton.Right)
        {
            dragging = click.Pressed;
            AcceptEvent();
        }
        else if (City.TileCache != null && click.Pressed &&
            click.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            ChangeZoom(click.ButtonIndex == MouseButton.WheelUp ? 1.42f : .705f, click.Position);
            AcceptEvent();
        }
        else if (click is { ButtonIndex: MouseButton.Left, Pressed: true })
        {
            PickAt(click.Position);
            AcceptEvent();
        }
    }

    private void TrackTouch(InputEventScreenTouch touch)
    {
        if (touch.Pressed && !touch.Canceled)
        {
            tapPossible = touches.Count == 0;
            touchStart = touch.Position;
            touches[touch.Index] = touch.Position;
            return;
        }
        if (!touches.Remove(touch.Index)) return;
        if (!touch.Canceled && tapPossible && touches.Count == 0 &&
            touch.Position.DistanceSquaredTo(touchStart) <= TapSlop * TapSlop)
            PickAt(touch.Position);
        tapPossible = false;
    }

    private void MoveTouch(InputEventScreenDrag drag)
    {
        if (!touches.TryGetValue(drag.Index, out var previous)) return;
        var current = drag.Position;
        touches[drag.Index] = current;
        if (touches.Count == 1)
        {
            if (tapPossible && current.DistanceSquaredTo(touchStart) <= TapSlop * TapSlop) return;
            pan += current - (tapPossible ? touchStart : previous);
            tapPossible = false;
            QueueRedraw();
            return;
        }

        using var pair = touches.GetEnumerator();
        pair.MoveNext();
        var first = pair.Current;
        pair.MoveNext();
        var second = pair.Current;
        if (drag.Index != first.Key && drag.Index != second.Key) return;
        var partner = drag.Index == first.Key ? second.Value : first.Value;
        var before = previous.DistanceTo(partner);
        var after = current.DistanceTo(partner);
        var ratio = before >= 4 && after >= 4 ? after / before : 1;
        ChangeZoom(ratio, (previous + partner) * .5f, (current + partner) * .5f);
    }

    private void PickAt(Vector2 position)
    {
        var p = (position - Origin) / ScaleOnMap;
        Picked?.Invoke(new Vector3(p.X, 0, p.Y));
    }

    private void DrawOverview(CityMapOverview data)
    {
        var scale = ScaleOnMap;
        var origin = Origin;
        Vector2 Screen(Vector2 point) => origin + point * scale;
        Vector2 Project(Vector3 point) => Screen(new Vector2(point.X, point.Z));
        var view = new Rect2(-origin / scale, Size / scale);
        foreach (var outline in data.Outlines)
        {
            var visible = outline.Select(Screen).ToArray();
            if (Geometry2D.TriangulatePolygon(visible).Length > 0) DrawColoredPolygon(visible, OverviewLand);
        }
        var detailed = scale >= Mathf.Max(.42f, Size.X / 3200);
        if (detailed && City?.TileCache is { } cache)
        {
            wantedDetails = (cache.Source(new Vector3(view.Position.X, 0, view.Position.Y)),
                cache.Source(new Vector3(view.End.X, 0, view.End.Y)));
            LoadDetails();
        }
        else if (wantedDetails != null) CancelDetails();

        DrawSetTransform(origin, 0, Vector2.One * scale);
        foreach (var water in data.Water)
            if (water.Bounds.Intersects(view)) DrawFill(water, OverviewWater);
        DrawSetTransform(Vector2.Zero);
        var paths = new List<Vector2>[] { [], [], [] };
        foreach (var item in data.Visible(view, scale > .105f))
        {
            if (item.Kind == 0 && item.Points.Length > 3 && item.Points[0] == item.Points[^1])
            {
                var water = item.Points[..^1].Select(Screen).ToArray();
                if (Geometry2D.TriangulatePolygon(water).Length > 0) DrawColoredPolygon(water, OverviewWater);
            }
            var line = paths[item.Kind];
            for (int i = 1; i < item.Points.Length; i++)
            {
                if (item.Points[i - 1].DistanceSquaredTo(item.Points[i]) * scale * scale < .025f) continue;
                line.Add(Screen(item.Points[i - 1]));
                line.Add(Screen(item.Points[i]));
            }
        }
        var contours = partialDetails is { Length: > 0 } partial
            ? partial.Concat(details).DistinctBy(area => area.Shape.Key).OrderBy(area => area.Kind)
            : (IEnumerable<CityMapOverview.Area>)details;
        if (detailed)
            foreach (var area in contours)
            {
                var shape = area.Shape;
                if (!shape.Bounds.Intersects(view)) continue;
                var color = area.Kind == 0 ? OverviewWater : area.Kind == 1 ? Park : Building;
                if (shape.Holes.Length > 0)
                {
                    foreach (var (a, b, c, d) in MapAreas.GroundSlices(shape, view))
                    {
                        var start = Project(a);
                        var opposite = Project(c);
                        DrawTriangle(start, Project(b), opposite, color);
                        DrawTriangle(start, opposite, Project(d), color);
                    }
                }
                else
                {
                    var polygon = shape.Outer.Select(Project).ToArray();
                    if (Geometry2D.TriangulatePolygon(polygon).Length > 0) DrawColoredPolygon(polygon, color);
                }
            }
        if (paths[0].Count > 0) DrawMultiline(paths[0].ToArray(), OverviewWater, 1.65f, true);
        DrawRoads(paths[1], detailed ? 1.5f : 1, Road);
        DrawRoads(paths[2], detailed ? 3.1f : 1.65f, MainRoad);

        if (data.Fog is { } fog)
        {
            DrawSetTransform(origin, 0, Vector2.One * scale);
            foreach (var fringe in data.FogFringe(view, scale))
                DrawFill(fringe, Outside with { A = .13f });
            DrawFill(fog, Outside);
            DrawSetTransform(Vector2.Zero);
        }
        if (data.Water.Length > 0 && City != null)
        {
            DrawWaterName("Финский залив", City.ToLocal(59.954, 30.085));
            DrawWaterName("Нева", City.ToLocal(59.9426, 30.3098));
        }
        if (detailed && wantedDetails is { } wanted)
        {
            string? message = detailLoad != null
                ? contours.Any(area => area.Shape.Bounds.Intersects(view)) ? "Часть кварталов ещё загружается…" : "Загружаем контуры кварталов…"
                : readyDetails != wanted ? "Контуры недоступны · улицы и вода видны"
                : details.Length == 0 ? "Нет контуров в этой области" : null;
            if (message != null)
            {
                var font = ThemeDB.FallbackFont;
                var width = font.GetStringSize(message, fontSize: 14).X;
                DrawRect(new Rect2(24, Size.Y - 59, width + 18, 30), Outside);
                DrawString(font, new Vector2(33, Size.Y - 39), message, fontSize: 14, modulate: Colors.White);
            }
        }

        void DrawWaterName(string name, Vector3 position)
        {
            var point = Project(position);
            var font = ThemeDB.FallbackFont;
            var width = font.GetStringSize(name, fontSize: 15).X;
            if (!new Rect2(Vector2.Zero, Size).Grow(-12).HasPoint(point)) return;
            var baseline = point - Vector2.Right * (width * .5f);
            if (new Rect2(baseline + Vector2.Up * 15, new Vector2(width, 20)).Grow(12)
                .HasPoint(ScreenPosition(PositionOnMap))) baseline.Y -= 20;
            DrawString(font, baseline + Vector2.One, name, fontSize: 15, modulate: new Color("#305968"));
            DrawString(font, baseline, name, fontSize: 15, modulate: new Color("#e1f4f4"));
        }
    }

    private void DrawFill(CityMapOverview.Fill fill, Color color)
    {
        if (fill.Indices.Length == 0) return;
        RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), fill.Indices, fill.Vertices, [color]);
    }

    private void DrawTriangle(Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        if (Mathf.Abs((b - a).Cross(c - a)) > .002f)
            RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), Triangle, [a, b, c], [color, color, color]);
    }
}
