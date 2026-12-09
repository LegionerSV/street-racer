using Godot;

public partial class StreetGame
{
    private CanvasLayer? touchLayer;
    private Node2D? touchControls;
    private static readonly (string Action, string Caption)[] TouchActions =
        [("left", ""), ("right", ""), ("brake", "Тормоз"), ("accelerate", "Газ"), ("handbrake", "Ручник"), ("boost", "Нитро")];

    private void SetTouchVisible(bool visible)
    {
        if (touchLayer == null)
        {
            if (!visible) return;
            touchLayer = new CanvasLayer { Layer = 4 };
            AddChild(touchLayer);
            touchControls = new Node2D { Name = "TouchControls" };
            touchLayer.AddChild(touchControls);
            foreach (var (action, caption) in TouchActions)
                touchControls.AddChild(new TouchDriveButton
                {
                    Name = action, Action = action == "boost" ? "touch_boost" : action, Caption = caption,
                    Shape = new RectangleShape2D(), ShapeCentered = true
                });
            screen.Resized += LayoutTouchControls;
            roster.Resized += LayoutTouchControls;
            roster.VisibilityChanged += LayoutTouchControls;
        }

        if (touchLayer.Visible && !visible) ReleaseDrivingInput();
        touchLayer.Visible = visible;
        touchControls!.Visible = visible;
        if (visible)
        {
            LayoutTouchControls();
            return;
        }

        Pin(mini, 0, 1, 24, -192, 239, -28);
        PlaceDesktopInstruments();
        Pin(pauseButton, 1, 0, -151, 21, -25, 54);
        pauseButton.Text = "Esc · Пауза";
    }

    private void PlaceDesktopInstruments() =>
        Pin(instruments, 1, 1, -24 - StreetInstruments.Width, -22 - StreetInstruments.Height, -24, -22);

    private Rect2 InterfaceSafeRect()
    {
        var safe = GetViewport().GetVisibleRect();
        if (AndroidMenu)
        {
            var display = DisplayServer.GetDisplaySafeArea();
            var transform = GetWindow().GetScreenTransform().AffineInverse();
            var topLeft = transform * (Vector2)display.Position;
            var bottomRight = transform * (Vector2)display.End;
            var intersection = safe.Intersection(new Rect2(topLeft, bottomRight - topLeft));
            if (intersection.HasArea()) safe = intersection;
        }
        return safe;
    }

    private void LayoutTouchControls()
    {
        if (touchLayer?.Visible != true || touchControls == null) return;

        var safe = InterfaceSafeRect();
        var width = Mathf.Clamp(Mathf.Min(safe.Size.X * .101f, safe.Size.Y * .18f), 56, 150);
        var gap = Mathf.Round(width * .17f);
        var left = safe.Position.X + Mathf.Min(safe.Size.X * .032f, 42);
        var right = safe.End.X - Mathf.Min(safe.Size.X * .032f, 42);
        var bottom = safe.End.Y - Mathf.Min(safe.Size.Y * .054f, 42);
        var gasHeight = width * 1.22f;
        var extraHeight = Mathf.Max(48, width * .64f);
        Place("left", left, bottom, width);
        Place("right", left + width + gap, bottom, width);
        Place("brake", right - width * 2 - gap, bottom, width);
        Place("accelerate", right - width, bottom, gasHeight);
        Place("handbrake", right - width * 2 - gap, bottom - gasHeight - gap, extraHeight);
        Place("boost", right - width, bottom - gasHeight - gap, extraHeight);

        var mapWidth = Mathf.Clamp(safe.Size.X * .16f, 105, 215);
        var miniTop = Mathf.Max(safe.Position.Y + 100, street.Position.Y + street.Size.Y + 12);
        Pin(mini, 0, 0, left, miniTop, left + mapWidth, miniTop + mapWidth * .76f);
        pauseButton.Text = "Ⅱ · Пауза";
        var inset = safe.End.X - screen.Size.X;
        var top = safe.Position.Y + 21;
        Pin(pauseButton, 1, 0, inset - 151, top, inset - 25, top + 36);

        var meterTop = (roster.Visible ? roster.Position.Y + roster.Size.Y : weatherLine.Position.Y + weatherLine.Size.Y) + 10;
        meterTop = Mathf.Max(top + 50, meterTop);
        var meterRight = safe.End.X - 24;
        if (meterTop + StreetInstruments.Height > bottom - gasHeight - gap - extraHeight - 8)
        {
            meterRight = right - 2 * width - gap - 10;
            meterTop = bottom - StreetInstruments.Height;
        }
        Pin(instruments, 0, 0, meterRight - StreetInstruments.Width, meterTop,
            meterRight, meterTop + StreetInstruments.Height);

        void Place(string action, float x, float y, float height)
        {
            var button = touchControls.GetNode<TouchDriveButton>(action);
            button.Position = new Vector2(x + width * .5f, y - height * .5f);
            ((RectangleShape2D)button.Shape).Size = new Vector2(width, height);
            button.QueueRedraw();
        }
    }
}

internal partial class TouchDriveButton : TouchScreenButton
{
    internal string Caption { get; set; } = "";
    private static readonly Color Ink = new("#f0f7f3"), DarkInk = new("#0c2621");
    private static readonly StyleBoxFlat Idle = Plate(new Color("#13252be6"), new Color("#e0ece58c"));
    private static readonly StyleBoxFlat Gas = Plate(new Color("#184a3de8"), new Color("#9cebc9c9"));
    private static readonly StyleBoxFlat Active = Plate(new Color("#91e8c1"), new Color("#c0f9de"));

    public override void _Ready()
    {
        Pressed += QueueRedraw;
        Released += QueueRedraw;
    }

    public override void _Draw()
    {
        if (Shape is not RectangleShape2D shape) return;
        var plate = IsPressed() ? Active : Action == "accelerate" ? Gas : Idle;
        DrawStyleBox(plate, new Rect2(-shape.Size * .5f, shape.Size));

        var size = shape.Size;
        var center = Caption.Length == 0 ? Vector2.Zero : Vector2.Up * (size.Y * .16f);
        var icon = Mathf.Min(size.X * .39f, size.Y * .43f);
        var ink = IsPressed() ? DarkInk : Ink;
        var weight = Mathf.Max(2, icon * .085f);
        Vector2 At(float x, float y) => center + new Vector2(x, y) * icon;
        void Stroke(params Vector2[] vertices) => DrawPolyline(vertices, ink, weight, antialiased: true);

        switch (Action)
        {
            case "left":
                Stroke(At(.14f, -.34f), At(-.21f, 0), At(.14f, .34f));
                break;
            case "right":
                Stroke(At(-.14f, -.34f), At(.21f, 0), At(-.14f, .34f));
                break;
            case "accelerate":
                Stroke(At(-.32f, .05f), At(0, -.26f), At(.32f, .05f));
                Stroke(At(-.24f, .25f), At(0, .03f), At(.24f, .25f));
                break;
            case "brake":
                DrawRect(new Rect2(At(-.38f, -.26f), new Vector2(.76f, .52f) * icon), ink, false, weight, true);
                for (int i = -1; i <= 1; i++) Stroke(At(i * .15f, -.11f), At(i * .15f, .11f));
                break;
            case "handbrake":
                DrawArc(center, .34f * icon, 0, Mathf.Tau, 24, ink, weight, true);
                Stroke(At(0, -.17f), At(0, .05f));
                DrawCircle(At(0, .16f), weight * .5f, ink, antialiased: true);
                break;
            case "touch_boost":
                Stroke(At(.073f, -.41f), At(-.27f, .06f), At(-.02f, .06f), At(-.073f, .41f),
                    At(.27f, -.09f), At(.03f, -.09f), At(.073f, -.41f));
                break;
        }

        if (Caption.Length == 0) return;
        var font = ThemeDB.FallbackFont;
        var fontSize = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(size.X * .21f, size.Y * .26f)), 13, 21);
        var textWidth = font.GetStringSize(Caption, fontSize: fontSize).X;
        DrawString(font, new Vector2(-textWidth * .5f, size.Y * .30f), Caption, fontSize: fontSize, modulate: ink);
    }

    private static StyleBoxFlat Plate(Color fill, Color border) => new()
    {
        BgColor = fill, BorderColor = border,
        BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
        CornerRadiusTopLeft = 13, CornerRadiusTopRight = 13, CornerRadiusBottomLeft = 13, CornerRadiusBottomRight = 13,
        AntiAliasing = true
    };
}

