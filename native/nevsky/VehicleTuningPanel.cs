using System;
using Godot;

public partial class VehicleTuningPanel : PanelContainer
{
    private static readonly string[] Labels = ["Ограничение руля на скорости", "Сглаживание руля",
        "Помощь при повороте кузова", "Гашение бокового скольжения", "Связь тяги и бокового сцепления"];
    private readonly HSlider[] sliders = new HSlider[Labels.Length];
    private readonly Label[] percentages = new Label[Labels.Length];
    private OptionButton choices = null!;
    private LineEdit presetName = null!;
    private Label status = null!;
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

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        AddChild(scroll);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(rows);

        var heading = new Label { Text = "Настройка машины" };
        heading.AddThemeFontSizeOverride("font_size", 22);
        rows.AddChild(heading);
        for (int i = 0; i < Labels.Length; i++) AddSlider(rows, i);
        rows.AddChild(new HSeparator());
        rows.AddChild(new Label { Text = "Пресет" });
        choices = new OptionButton { Name = "Presets", FocusMode = FocusModeEnum.None, AccessibilityName = "Пресет" };
        ShowPresets();
        choices.ItemSelected += LoadPreset;
        rows.AddChild(choices);

        var saveRow = new HBoxContainer();
        var save = new Button { Name = "SavePreset", Text = "Сохранить", FocusMode = FocusModeEnum.None,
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

    private void AddSlider(VBoxContainer rows, int index)
    {
        var group = new VBoxContainer();
        var caption = new HBoxContainer();
        var label = new Label { Text = Labels[index], SizeFlagsHorizontal = SizeFlags.ExpandFill };
        label.AddThemeFontSizeOverride("font_size", 15);
        caption.AddChild(label);
        percentages[index] = new Label { HorizontalAlignment = HorizontalAlignment.Right, CustomMinimumSize = new Vector2(48, 0) };
        percentages[index].AddThemeColorOverride("font_color", new Color("#a6efce"));
        caption.AddChild(percentages[index]);
        group.AddChild(caption);
        var slider = new HSlider { Name = $"Handling{index}", AccessibilityName = Labels[index],
            MinValue = 0, MaxValue = 100, Step = 1, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 20) };
        slider.ValueChanged += amount =>
        {
            percentages[index].Text = $"{amount:0}%";
            var values = Car.Handling.Values();
            values[index] = (float)amount / 100;
            Car.Handling = CarHandling.FromValues(values);
            status.Text = "Есть несохранённые изменения.";
        };
        sliders[index] = slider;
        group.AddChild(slider);
        rows.AddChild(group);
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
    }

    private void LoadPreset(long selected)
    {
        var index = (int)selected;
        SetValues(index == 0 ? CarHandling.Road : index == 1 ? CarHandling.Original : presets.Items[index - 2].Handling);
        status.Text = $"Загружен пресет «{choices.GetItemText(index)}».";
    }

    private void ShowPresets()
    {
        choices.Clear();
        choices.AddItem("Текущая игра");
        choices.AddItem("До изменений");
        foreach (var preset in presets.Items) choices.AddItem(preset.Name);
    }

    private void SavePreset()
    {
        var name = presetName.Text.Trim();
        if (name.Length == 0)
        {
            status.Text = "Введите имя пресета.";
            presetName.GrabFocus();
            return;
        }
        if (presets.Contains(name) || string.Equals(choices.GetItemText(0), name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(choices.GetItemText(1), name, StringComparison.OrdinalIgnoreCase))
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
        choices.Select(choices.ItemCount - 1);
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
