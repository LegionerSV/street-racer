using System.Collections.Generic;
using System.Linq;
using Godot;

internal partial class TownMap : Control
{
    internal CityData? City { get; set; }
    internal bool Mini { get; set; }
    internal Vector3 PositionOnMap { get; set; }
    internal Vector3 PlayerHeading { get; set; } = Vector3.Forward;
    internal RaceInfo? Route { get; set; }
    internal int NextGate { get; set; }
    internal (Vector3 Point, Color Color)[] Opponents { get; set; } = [];
    internal event System.Action<Vector3>? Picked;
    private Vector2 citySpan = new(4900, 3650);
    private Vector2 cityCenter;
    private CityData? mapCity;
    private CityMapOverview? overview;
    private float zoom = 1;
    private Vector2 pan;
    private bool dragging;
    private HBoxContainer? tools;
    private Vector2 MapMiddle => new(Size.X * .64f, Size.Y * .52f);
    private float ScaleOnMap => Mini ? .46f : Mathf.Max(.0001f,
        Mathf.Min(Size.X * .69f / citySpan.X, Size.Y * .80f / citySpan.Y)) * zoom;
    private Vector2 Origin => Mini ? Size * .5f : MapMiddle - cityCenter * ScaleOnMap + pan;

    public override void _Ready()
    {
        if (Mini) return;
        tools = new HBoxContainer { Visible = false };
        AddChild(tools);
        tools.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        tools.OffsetLeft = -205;
        tools.OffsetTop = 26;
        tools.OffsetRight = -22;
        AddControl("−", () => ChangeZoom(.69f, MapMiddle));
        AddControl("+", () => ChangeZoom(1.45f, MapMiddle));
        AddControl("Весь Петербург", ResetView);

        void AddControl(string title, System.Action run)
        {
            var button = new Button { Text = title, CustomMinimumSize = new Vector2(28, 32) };
            tools.AddChild(button);
            button.Pressed += run;
        }
    }

    internal Vector2 SelectionPoint(Vector3 position)
    {
        UpdateProjection();
        return ScreenPosition(position);
    }

    private void ResetView()
    {
        zoom = 1;
        pan = Vector2.Zero;
        QueueRedraw();
    }

    private void ChangeZoom(float multiplier, Vector2 anchor)
    {
        var world = (anchor - Origin) / ScaleOnMap;
        zoom = Mathf.Clamp(zoom * multiplier, 1, 85);
        pan = anchor - MapMiddle + (cityCenter - world) * ScaleOnMap;
        if (zoom <= 1) pan = Vector2.Zero;
        QueueRedraw();
    }

    private void UpdateProjection()
    {
        if (City == null || mapCity == City) return;
        mapCity = City;
        var min = new Vector2(City.Chunks.Min(c => c.X), -City.Chunks.Max(c => c.Z) - 1) * City.Size;
        var max = new Vector2(City.Chunks.Max(c => c.X) + 1, -City.Chunks.Min(c => c.Z)) * City.Size;
        var bounds = City.TileCache?.Bounds ?? new Rect2(min, max - min);
        citySpan = bounds.Size + Vector2.One * 300;
        cityCenter = bounds.GetCenter();
        if (tools != null) tools.Visible = City.TileCache != null;
        overview = !Mini && City.TileCache != null && DisplayServer.GetName() != "headless" ? CityMapOverview.Read() : null;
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
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(.10f, .19f, .21f, .97f));
        if (City == null) return;
        if (!Mini && overview != null)
        {
            DrawOverview(overview);
            DrawCircle(ScreenPosition(PositionOnMap), 5, City.HasCoverage(PositionOnMap) ? Colors.Aquamarine : Colors.LightSalmon);
            DrawString(ThemeDB.FallbackFont, new Vector2(Size.X - 255, Size.Y - 15), "© OpenStreetMap contributors", fontSize: 15);
            return;
        }
        var area = new Rect2(Vector2.Zero, Size);
        var parks = City.Details.Parks ?? [];
        FillPolygons(Mini ? parks.Concat(City.NearbyGeneratedParks(PositionOnMap)) : parks, new Color(.15f, .29f, .22f));
        if (Mini) FillPolygons(City.NearbyFootprints(PositionOnMap), new Color(.22f, .32f, .34f));
        foreach (var water in Mini ? City.Water.Concat(City.NearbyGeneratedWater(PositionOnMap)) : City.Water)
        {
            for (int i = 1; i < water.Length; i++)
            {
                var a = ScreenPosition(CityData.Point(water[i - 1]));
                var b = ScreenPosition(CityData.Point(water[i]));
                if (area.HasPoint(a) && area.HasPoint(b)) DrawLine(a, b, new Color(.16f, .46f, .58f), 2, true);
            }
        }
        var minor = new List<Vector2>();
        var major = new List<Vector2>();
        foreach (var road in Mini ? City.Near(PositionOnMap, 1) : City.Roads)
        {
            var lines = road.Width >= 10 ? major : minor;
            for (int i = 1; i < road.Points.Length; i++)
            {
                var a = ScreenPosition(CityData.Point(road.Points[i - 1]));
                var b = ScreenPosition(CityData.Point(road.Points[i]));
                if (area.HasPoint(a) && area.HasPoint(b)) { lines.Add(a); lines.Add(b); }
            }
        }
        if (minor.Count > 0) DrawMultiline(minor.ToArray(), new Color(.36f, .47f, .49f), 1);
        if (major.Count > 0) DrawMultiline(major.ToArray(), new Color(.60f, .68f, .69f), 2);
        foreach (var route in City.AvailableRaces)
        {
            var start = ScreenPosition(City.RaceMarker(route));
            if (area.HasPoint(start)) DrawCircle(start, 4, new Color(.55f, .94f, .59f));
        }
        if (Route != null && Mini)
        {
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
        var player = ScreenPosition(PositionOnMap);
        DrawCircle(player, 5, Colors.Aquamarine);
        if (Mini)
        {
            DrawLine(player, player + new Vector2(PlayerHeading.X, PlayerHeading.Z) * 11, Colors.White, 2, true);
            DrawLine(new Vector2(8, Size.Y - 10), new Vector2(8 + 200 * ScaleOnMap, Size.Y - 10), Colors.White, 1);
            DrawString(ThemeDB.FallbackFont, new Vector2(8, Size.Y - 14), "200 м", fontSize: 13);
        }
        else DrawString(ThemeDB.FallbackFont, new Vector2(Size.X - 255, Size.Y - 15), "© OpenStreetMap contributors", fontSize: 15);

        void FillPolygons(IEnumerable<float[][]> polygons, Color color)
        {
            Vector2[] view = [area.Position, new(area.End.X, area.Position.Y), area.End, new(area.Position.X, area.End.Y)];
            foreach (var polygon in polygons)
            {
                var points = polygon.Select(p => ScreenPosition(CityData.Point(p))).Distinct().ToArray();
                if (points.Length < 3) continue;
                var bounds = points.Aggregate(new Rect2(points[0], Vector2.Zero), (r, p) => r.Expand(p));
                if (!bounds.Intersects(area)) continue;
                var visible = points.All(area.HasPoint) ? new[] { points } : Geometry2D.IntersectPolygons(points, view).ToArray();
                foreach (var shape in visible)
                    if (Geometry2D.TriangulatePolygon(shape).Length > 0) DrawColoredPolygon(shape, color);
            }
        }
    }

    public override void _GuiInput(InputEvent input)
    {
        if (Mini || City == null) return;
        UpdateProjection();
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
            var p = (click.Position - Origin) / ScaleOnMap;
            Picked?.Invoke(new Vector3(p.X, 0, p.Y));
            AcceptEvent();
        }
    }

    private void DrawOverview(CityMapOverview data)
    {
        var scale = ScaleOnMap;
        var origin = Origin;
        Vector2 Screen(Vector2 point) => origin + point * scale;
        var view = new Rect2(-origin / scale, Size / scale);
        foreach (var outline in data.Outlines)
        {
            var visible = outline.Select(Screen).ToArray();
            var polygon = visible.Length > 3 && visible[0] == visible[^1] ? visible[..^1] : visible;
            if (Geometry2D.TriangulatePolygon(polygon).Length > 0) DrawColoredPolygon(polygon, new Color("#233e3d"));
            DrawPolyline(visible, new Color("#658b83"), 1.6f, true);
        }
        var paths = new List<Vector2>[] { [], [], [] };
        foreach (var item in data.Visible(view, scale > .105f))
        {
            var line = paths[item.Kind];
            for (int i = 1; i < item.Points.Length; i++)
            {
                if (item.Points[i - 1].DistanceSquaredTo(item.Points[i]) * scale * scale < .025f) continue;
                line.Add(Screen(item.Points[i - 1]));
                line.Add(Screen(item.Points[i]));
            }
        }
        var palette = new[] { new Color("#426a82"), new Color("#607978"), new Color("#a4a99a") };
        for (int i = 0; i < paths.Length; i++)
            if (paths[i].Count > 0) DrawMultiline(paths[i].ToArray(), palette[i], i == 2 ? 1.65f : 1);
    }
}
