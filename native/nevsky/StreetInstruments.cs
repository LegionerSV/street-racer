using System;
using Godot;

internal readonly record struct StreetInstrumentFrame(float Rpm, int Speed, int Gear, float Nitro,
    bool Boosting, bool Drifting, bool Abs, bool Esp);

internal sealed partial class StreetInstruments : Control
{
    internal const float Width = 176, Height = 139;
    private const float StartAngle = 188, Sweep = 164, MaxRpm = 8000, LampHold = .18f;
    private static readonly StreetInstrumentFrame Idle = new(920, 0, 1, 1, false, false, false, false);
    private static readonly Vector2 Pivot = new(88, 81);
    private static readonly Color Face = new("#0e1a21f5"), Rim = new("#4a646c"), Ink = new("#e7f1f3"),
        Tick = new("#8da7b2"), Secondary = new("#a4b7bf"), Mint = new("#92edbd"), Redline = new("#fd766d"),
        LampInk = new("#8398a4"), LampLitInk = new("#ffba68"), NitroTrack = new("#334d57");
    private static readonly StyleBoxFlat LampDark = Plate(new Color("#162733"), new Color("#38535f"));
    private static readonly StyleBoxFlat LampLit = Plate(new Color("#472e15"), LampLitInk);
    private static readonly StyleBoxFlat Strip = Plate(Face, Colors.Transparent);
    private static readonly Vector2[] Housing = BuildHousing();
    private float absTime, espTime;
    private bool waitingForAidSample;
    internal StreetInstrumentFrame Frame { get; private set; } = Idle;

    internal void Step(PlayerCar car, DriveAudioState engine, float dt)
    {
        var velocity = car.LinearVelocity with { Y = 0 };
        var reversing = car.LinearVelocity.Dot(-car.GlobalBasis.Z) < -.4f;
        var assist = !car.Freeze && !waitingForAidSample && car.Rx7CombinedTyres;
        waitingForAidSample = car.Freeze;
        var espAvailable = assist && car.Rx7Esp != Rx7EspMode.Off &&
            (car.Rx7Esp != Rx7EspMode.Auto || !car.Rx7DriftIntent);
        absTime = Pulse(absTime, assist && car.Rx7Abs, car.Rx7AbsReleasing, dt);
        espTime = Pulse(espTime, espAvailable, car.Rx7EspCorrecting || car.Rx7TractionLimited, dt);
        Present(new StreetInstrumentFrame(engine.Rpm, Mathf.RoundToInt(velocity.Length() * 3.6f),
            reversing ? -1 : engine.Gear, car.Nitro, car.Boosting, Math.Abs(car.DriftAngle) > .32f,
            absTime > 0, espTime > 0));
    }

    private static float Pulse(float time, bool available, bool active, float dt) =>
        !available ? 0 : active ? LampHold : Mathf.Max(0, time - dt);

    internal void Suspend(DriveAudioState? engine = null)
    {
        waitingForAidSample = true;
        absTime = espTime = 0;
        var gear = Frame.Gear < 0 ? Frame.Gear : engine?.Gear ?? Frame.Gear;
        Present(Frame with { Rpm = engine?.Rpm ?? Frame.Rpm, Gear = gear, Abs = false, Esp = false });
    }

    internal void Reset()
    {
        waitingForAidSample = false;
        absTime = espTime = 0;
        Present(Idle);
    }

    private void Present(StreetInstrumentFrame frame)
    {
        if (Frame == frame) return;
        Frame = frame;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var scale = Mathf.Min(Size.X / Width, Size.Y / Height);
        if (scale <= 0) return;
        DrawSetTransform(Vector2.Zero, 0, Vector2.One * scale);
        DrawColoredPolygon(Housing, Face);
        DrawPolyline(Housing, Rim, 1, true);
        DrawLine(Housing[^1], Housing[0], Rim, 1, true);
        var font = ThemeDB.FallbackFont;
        for (var i = 0; i <= 32; i++)
        {
            var angle = StartAngle + Sweep * i / 32;
            var axis = Vector2.Right.Rotated(Mathf.DegToRad(angle));
            var major = i % 4 == 0;
            var color = i >= 27 ? Redline : major ? Ink : Tick;
            DrawLine(Pivot + axis * (major ? 63 : 67), Pivot + axis * 70, color, major ? 1.5f : 1, true);
            if (i % 8 == 0) Centered(font, (i / 4).ToString(), Pivot + axis * 54 + new Vector2(0, 4), 11, Ink);
        }

        var fraction = Mathf.Clamp(Frame.Rpm / MaxRpm, 0, 1);
        var needle = Vector2.Right.Rotated(Mathf.DegToRad(StartAngle + Sweep * fraction));
        DrawLine(Pivot, Pivot + needle * 61, Mint, 2, true);
        DrawCircle(Pivot, 3, Mint, antialiased: true);
        Centered(font, "×1000 об/мин", new Vector2(88, 52), 10, Secondary);
        if (Frame.Drifting) Centered(font, "Занос", new Vector2(88, 68), 10, Mint);
        Centered(font, Frame.Speed.ToString(), new Vector2(88, 105), 30, Ink);
        var gear = Frame.Gear < 0 ? "R" : Frame.Gear.ToString();
        Centered(font, $"км/ч · {gear}", new Vector2(88, 116), 10, Secondary);
        DrawLamp(font, 34, "АБС", Frame.Abs);
        DrawLamp(font, 142, "ЕСП", Frame.Esp);

        DrawStyleBox(Strip, new Rect2(11, 123, 154, 14));
        DrawString(font, new Vector2(18, 133), Frame.Boosting ? "Ускорение" : "Нитро", fontSize: 10, modulate: Secondary);
        DrawRect(new Rect2(78, 129, 80, 3), NitroTrack);
        if (Frame.Nitro > 0) DrawRect(new Rect2(78, 129, 80 * Frame.Nitro, 3), Mint);
    }

    private void DrawLamp(Font font, float x, string text, bool active)
    {
        DrawStyleBox(active ? LampLit : LampDark, new Rect2(x - 15, 96, 30, 15));
        Centered(font, text, new Vector2(x, 107), 10, active ? LampLitInk : LampInk);
    }

    private void Centered(Font font, string text, Vector2 baseline, int size, Color color)
    {
        var width = font.GetStringSize(text, fontSize: size).X;
        DrawString(font, baseline - new Vector2(width * .5f, 0), text, fontSize: size, modulate: color);
    }

    private static Vector2[] BuildHousing()
    {
        const int steps = 32;
        var outline = new Vector2[steps + 5];
        for (var i = 0; i <= steps; i++)
            outline[i] = new Vector2(88, 86) + Vector2.Right.Rotated(Mathf.Pi * (1f + (float)i / steps)) * 81;
        outline[steps + 1] = new Vector2(169, 110);
        outline[steps + 2] = new Vector2(164, 119);
        outline[steps + 3] = new Vector2(12, 119);
        outline[steps + 4] = new Vector2(7, 110);
        return outline;
    }

    private static StyleBoxFlat Plate(Color fill, Color border)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = border };
        box.SetCornerRadiusAll(4);
        box.SetBorderWidthAll(border.A > 0 ? 1 : 0);
        return box;
    }
}
