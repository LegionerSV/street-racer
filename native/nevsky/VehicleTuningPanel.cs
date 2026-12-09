using System;
using System.Globalization;
using Godot;

public partial class VehicleTuningPanel : PanelContainer
{
    private static readonly string[] Labels = ["Ограничение руля на скорости", "Сглаживание руля",
        "Помощь при повороте кузова", "Гашение бокового скольжения", "Связь тяги и бокового сцепления"];
    private static readonly string[] BuiltInNames = ["Парабола 70", "Текущая игра", "До изменений"];
    private static readonly CarHandling[] BuiltIn = [CarHandling.Parabola, StreetGame.PlayerHandling, CarHandling.Original];
    private static readonly (string Name, double Minimum, double Maximum, double Step, string Unit)[] CurveControls =
    [
        ("Начало поправки", 40, 160, 1, " км/ч"),
        ("Снижение угла на 220 км/ч", 0, 16, .1, "°"),
        ("Изгиб параболы", -1, 1, .05, ""),
        ("Влияние покрытия на руль", 0, 100, 1, "%"),
    ];
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private readonly HSlider[] sliders = new HSlider[Labels.Length];
    private readonly Label[] percentages = new Label[Labels.Length];
    private readonly HSlider[] curveSliders = new HSlider[CurveControls.Length];
    private readonly Label[] curveValues = new Label[CurveControls.Length];
    private OptionButton choices = null!;
    private LineEdit presetName = null!;
    private Label status = null!, curveBase = null!, surfaceHint = null!;
    private SteeringCurveGraph graph = null!;
    internal PlayerCar Car { get; set; } = null!;
    internal string PresetsPath { get; init; } = "user://vehicle-tuning.cfg";
    private CarHandlingPresets presets = null!;

    public override void _Ready()
    {
        presets = new CarHandlingPresets(PresetsPath);
        var (error, skipped) = presets.Load();
        SetAnchorsAndOffsetsPreset(LayoutPreset.RightWide);
        OffsetLeft = -344;
        OffsetRight = -14;
        OffsetTop = 14;
        OffsetBottom = -14;
        AddThemeStyleboxOverride("panel", Plate());

        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 6);
        AddChild(rows);
        var heading = new Label { Text = "Настройка машины" };
        heading.AddThemeFontSizeOverride("font_size", 22);
        rows.AddChild(heading);
        curveBase = Note("");
        rows.AddChild(curveBase);

        var tabs = new TabContainer { Name = "TuningTabs", SizeFlagsVertical = SizeFlags.ExpandFill };
        tabs.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        tabs.GetTabBar().FocusMode = FocusModeEnum.None;
        rows.AddChild(tabs);
        var turn = AddTab(tabs, "Кривая руля");
        turn.AddChild(new Label { Text = "Сухой асфальт" });
        graph = new SteeringCurveGraph { Name = "SteeringGraph", Car = Car, CustomMinimumSize = new Vector2(0, 82) };
        turn.AddChild(graph);
        for (int i = 0; i < CurveControls.Length; i++) AddCurveSlider(turn, i);
        surfaceHint = Note("");
        surfaceHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        turn.AddChild(surfaceHint);
        var helpers = AddTab(tabs, "Помощники");
        if (Car.Rx7CombinedTyres) AddRx7Controls(helpers);
        for (int i = 0; i < Labels.Length; i++) AddSlider(helpers, i);

        rows.AddChild(new HSeparator());
        choices = new OptionButton { Name = "Presets", FocusMode = FocusModeEnum.None, AccessibilityName = "Пресет" };
        ShowPresets();
        choices.ItemSelected += LoadPreset;
        rows.AddChild(choices);

        var saveRow = new HBoxContainer();
        var save = new Button { Name = "SavePreset", Text = "Сохранить пресет", FocusMode = FocusModeEnum.None,
            Disabled = error != Error.Ok || skipped > 0 };
        presetName = new LineEdit { Name = "PresetName", PlaceholderText = "Имя пресета", MaxLength = 36,
            AccessibilityName = "Имя пресета", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        presetName.FocusEntered += () =>
        {
            VehicleTuningLab.ReleaseInputs();
            Car.DrivingInputEnabled = false;
        };
        presetName.FocusExited += () =>
        {
            VehicleTuningLab.ReleaseInputs();
            Car.DrivingInputEnabled = true;
        };
        presetName.TextSubmitted += _ => { if (!save.Disabled) SavePreset(); };
        save.Pressed += SavePreset;
        saveRow.AddChild(presetName);
        saveRow.AddChild(save);
        rows.AddChild(saveRow);
        status = new Label { Name = "PresetStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        status.AddThemeFontSizeOverride("font_size", 14);
        status.AddThemeColorOverride("font_color", new Color("#b5ccc8"));
        rows.AddChild(status);
        status.Text = error != Error.Ok ? "Не удалось прочитать файл пресетов." : skipped > 0 ?
            $"Пропущено повреждённых пресетов: {skipped}. Сохранение отключено." : presets.Items.Count == 0 ?
            "Сохранённых пресетов пока нет." : "Выберите сохранённый пресет или настройте свой.";
        SetValues(Car.Handling);
    }

    private static VBoxContainer AddTab(TabContainer tabs, string title)
    {
        var scroll = new ScrollContainer { Name = title, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        tabs.AddChild(scroll);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(rows);
        return rows;
    }

    private void AddRx7Controls(VBoxContainer helpers)
    {
        var row = new HBoxContainer();
        var abs = new CheckButton { Name = "ABS", Text = "АБС", ButtonPressed = Car.Rx7Abs, FocusMode = FocusModeEnum.None };
        abs.Toggled += active => Car.Rx7Abs = active;
        row.AddChild(abs);
        row.AddChild(new Label { Text = "ЕСП" });
        var esp = new OptionButton { Name = "ESP", AccessibilityName = "ЕСП", FocusMode = FocusModeEnum.None,
            SizeFlagsHorizontal = SizeFlags.ExpandFill };
        esp.AddItem("Выкл.", (int)Rx7EspMode.Off);
        esp.AddItem("Вкл.", (int)Rx7EspMode.On);
        esp.AddItem("Авто", (int)Rx7EspMode.Auto);
        esp.Select(esp.GetItemIndex((int)Car.Rx7Esp));
        esp.ItemSelected += index => Car.Rx7Esp = (Rx7EspMode)esp.GetItemId((int)index);
        row.AddChild(esp);
        helpers.AddChild(row);

        helpers.AddChild(new Label { Text = "Задний дифференциал" });
        var differential = new OptionButton { Name = "RearDifferential", AccessibilityName = "Задний дифференциал",
            FocusMode = FocusModeEnum.None, Disabled = Car.Rx7?.Axle != Rx7DriveAxle.Rear };
        differential.AddItem("Открытый", (int)Rx7Differential.Open);
        differential.AddItem("Заварка", (int)Rx7Differential.Welded);
        differential.AddItem("Торсен", (int)Rx7Differential.Torsen);
        if (differential.Disabled) differential.TooltipText = "Доступен на заднем приводе.";
        differential.Select(differential.GetItemIndex((int)Car.RearDifferential));
        differential.ItemSelected += index => Car.RearDifferential = (Rx7Differential)differential.GetItemId((int)index);
        helpers.AddChild(differential);
        helpers.AddChild(new HSeparator());
    }

    private static Label Note(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", 13);
        label.AddThemeColorOverride("font_color", new Color("#b5ccc8"));
        return label;
    }

    private void AddCurveSlider(VBoxContainer rows, int index)
    {
        var (label, minimum, maximum, step, unit) = CurveControls[index];
        var group = SliderGroup(label, out curveValues[index]);
        var slider = new HSlider { Name = $"Curve{index}", AccessibilityName = label, MinValue = minimum,
            MaxValue = maximum, Step = step, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 17) };
        slider.ValueChanged += amount =>
        {
            curveValues[index].Text = Format(amount, unit);
            Car.Handling = Car.Handling with { Curve = new SteeringCurve(
                (float)curveSliders[0].Value, (float)curveSliders[1].Value, (float)curveSliders[2].Value,
                (float)curveSliders[3].Value / 100) };
            UpdateCurve();
            status.Text = "Есть несохранённые изменения.";
        };
        curveSliders[index] = slider;
        group.AddChild(slider);
        rows.AddChild(group);
    }

    private void AddSlider(VBoxContainer rows, int index)
    {
        var group = SliderGroup(Labels[index], out percentages[index]);
        var slider = new HSlider { Name = $"Handling{index}", AccessibilityName = Labels[index],
            MinValue = 0, MaxValue = 100, Step = 1, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 20) };
        slider.ValueChanged += amount =>
        {
            percentages[index].Text = $"{amount:0}%";
            var values = Car.Handling.Values();
            values[index] = (float)amount / 100;
            Car.Handling = CarHandling.FromValues(values) with { Curve = Car.Handling.Curve };
            UpdateCurve();
            status.Text = "Есть несохранённые изменения.";
        };
        sliders[index] = slider;
        group.AddChild(slider);
        rows.AddChild(group);
    }

    private static VBoxContainer SliderGroup(string text, out Label value)
    {
        var group = new VBoxContainer();
        group.AddThemeConstantOverride("separation", 0);
        var caption = new HBoxContainer();
        var label = new Label { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        label.AddThemeFontSizeOverride("font_size", 14);
        caption.AddChild(label);
        value = new Label { HorizontalAlignment = HorizontalAlignment.Right };
        value.AddThemeFontSizeOverride("font_size", 14);
        value.AddThemeColorOverride("font_color", new Color("#a6efce"));
        caption.AddChild(value);
        group.AddChild(caption);
        return group;
    }

    private static string Format(double value, string unit) => value.ToString("0.##", Russian).Replace('-', '−') + unit;

    private void UpdateCurve()
    {
        var speedSteering = Car.Handling.SpeedSteering;
        curveBase.Text = Mathf.IsEqualApprox(speedSteering, CarHandling.Var1.SpeedSteering)
            ? "База «вар1» · 55%" : $"Ограничение на скорости · {speedSteering * 100:0}%";
        surfaceHint.Text = curveSliders[3].Value == 0 ? "Угол руля общий. Погода и грунт меняют зацеп шин." :
            "На дожде и грунте помощник уменьшает доступный угол.";
        graph.QueueRedraw();
    }

    private void SetValues(CarHandling handling)
    {
        Car.Handling = handling;
        var values = handling.Values();
        for (int i = 0; i < sliders.Length; i++)
        {
            var value = values[i] * 100;
            sliders[i].SetValueNoSignal(value);
            percentages[i].Text = $"{value:0}%";
        }
        var curve = handling.Curve ?? SteeringCurve.Legacy;
        float[] tuning = [curve.StartKmh, curve.DropDegrees, curve.Bend, curve.SurfaceInfluence * 100];
        for (int i = 0; i < tuning.Length; i++)
        {
            curveSliders[i].SetValueNoSignal(tuning[i]);
            curveValues[i].Text = Format(tuning[i], CurveControls[i].Unit);
        }
        UpdateCurve();
    }

    private void LoadPreset(long selected)
    {
        var index = (int)selected;
        SetValues(index < BuiltIn.Length ? BuiltIn[index] : presets.Items[index - BuiltIn.Length].Handling);
        status.Text = $"Загружен пресет «{choices.GetItemText(index)}».";
    }

    private void ShowPresets()
    {
        choices.Clear();
        foreach (var name in BuiltInNames) choices.AddItem(name);
        foreach (var preset in presets.Items)
            choices.AddItem(IsBuiltIn(preset.Name) ? $"{preset.Name} · свой" : preset.Name);
    }

    private static bool IsBuiltIn(string name) =>
        Array.Exists(BuiltInNames, builtIn => string.Equals(builtIn, name, StringComparison.OrdinalIgnoreCase));

    private void SavePreset()
    {
        var name = presetName.Text.Trim();
        if (name.Length == 0)
        {
            status.Text = "Введите имя пресета.";
            presetName.GrabFocus();
            return;
        }
        if (presets.Contains(name) || IsBuiltIn(name))
        {
            status.Text = "Это имя уже занято. Введите другое.";
            return;
        }
        var error = presets.Save(name, Car.Handling);
        if (error != Error.Ok)
        {
            status.Text = error == Error.AlreadyExists ? "Это имя уже занято. Введите другое." : "Не удалось сохранить пресет.";
            return;
        }
        ShowPresets();
        for (int i = 0; i < presets.Items.Count; i++)
            if (string.Equals(presets.Items[i].Name, name, StringComparison.OrdinalIgnoreCase))
                choices.Select(i + BuiltIn.Length);
        presetName.Clear();
        presetName.ReleaseFocus();
        status.Text = $"Сохранён пресет «{name}».";
    }

    internal static StyleBoxFlat Plate() => new()
    {
        BgColor = new Color("#14282df7"), BorderColor = new Color("#365358"),
        BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
        ContentMarginLeft = 14, ContentMarginTop = 12, ContentMarginRight = 14, ContentMarginBottom = 12,
    };
}

internal sealed partial class SteeringCurveGraph : Control
{
    private static readonly Color Grid = new("#365358"), Caption = new("#b5ccc8"),
        Reference = new("#78959b"), Current = new("#a6efce");
    internal PlayerCar Car { get; init; } = null!;

    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        var left = 26f;
        var right = Size.X - 25;
        var bottom = Size.Y - 19;
        Vector2 Point(float speed, float angle) => new(Mathf.Lerp(left, right, (speed - 40) / 180), bottom - angle * (bottom - 4) / 35);
        for (int angle = 0; angle <= 30; angle += 10)
        {
            var start = Point(40, angle);
            DrawLine(start, Point(220, angle), Grid);
            DrawString(font, new Vector2(0, start.Y + 4), $"{angle}°", fontSize: 10, modulate: Caption);
        }
        for (int speed = 40; speed <= 220; speed += 60)
        {
            var x = Point(speed, 0).X;
            DrawString(font, new Vector2(x - 24, Size.Y - 4), speed == 220 ? "220 км/ч" : $"{speed}",
                HorizontalAlignment.Center, 48, 10, Caption);
        }

        Vector2 Sample(float kmh, CarHandling? basis = null)
        {
            var angle = Car.SteeringFor(1, kmh / 3.6f, 1, false, basis).Angle;
            return Point(kmh, Mathf.RadToDeg(angle));
        }
        for (int speed = 40; speed < 220; speed += 4)
        {
            DrawLine(Sample(speed, CarHandling.Var1), Sample(speed + 2, CarHandling.Var1), Reference, 1.5f, true);
            DrawLine(Sample(speed), Sample(speed + 4), Current, 1.7f, true);
        }
    }
}
