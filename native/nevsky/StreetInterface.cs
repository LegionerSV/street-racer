using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;

public partial class StreetGame
{
    private readonly ConfigFile profile = new();
    private readonly Color accent = new(.57f, .92f, .74f);
    private CanvasLayer ui = null!;
    private Control screen = null!;
    private TownMap map = null!;
    private TownMap mini = null!;
    private TownMap regionMap = null!;
    private PanelContainer regionPanel = null!;
    private Label regionStreet = null!;
    private VBoxContainer menu = null!;
    private PanelContainer menuPanel = null!;
    private ColorRect tint = null!;
    private Label meter = null!;
    private Label street = null!;
    private Label timing = null!;
    private Label raceCountdown = null!;
    private Label maneuver = null!;
    private Label checkpointNotice = null!;
    private Label weatherLine = null!;
    private PanelContainer roster = null!;
    private Label rosterTitle = null!;
    private readonly (Label Rank, ColorRect Swatch, Label Name, Label Traits)[] rosterRows = new (Label, ColorRect, Label, Label)[3];
    private Label invitation = null!;
    private Label loadingProgress = null!;
    private Label roadWait = null!;
    private ProgressBar nitro = null!;
    private Button pauseButton = null!;
    private ScrollContainer menuScroll = null!;
    private Label startPointLabel = null!;
    private Button startButton = null!;
    private Vector3? selectedPoint;
    private enum SettingsPage { None, General, Sound }
    private bool menuOnMap;
    private SettingsPage settingsPage;
    private static bool AndroidMenu => OS.HasFeature("android");
    private int quality, density = 1, weather, touch;
    private DriveAudioMix audioMix = new(.45f);
    private int hour = 17;
    private bool navigator = true;
    private bool absEnabled = true, espEnabled = true;
    private float saveAt;
    private float mapAt;
    private string ProfilePath
    {
        get
        {
            if (!TestRun) return wetSunsetRequested ? "user://wet-sunset.cfg" : "user://street-racer.cfg";
            const string prefix = "--test-profile=";
            var id = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith(prefix))?[prefix.Length..];
            return id != null && id.Length <= 32 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
                ? "user://port-check-" + id + ".cfg" : "user://port-check.cfg";
        }
    }
    private int QualityRadius => quality == 3 ? 1 : 2;

    private void BuildInterface()
    {
        ui = new CanvasLayer { Name = "Interface", Layer = 2 };
        AddChild(ui);
        screen = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        ui.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        map = new TownMap { Name = "TownMap", MouseFilter = Control.MouseFilterEnum.Stop, TouchLayout = AndroidMenu };
        screen.AddChild(map);
        map.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        map.Picked += PickStart;
        mini = new TownMap { Mini = true, ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        screen.AddChild(mini);
        Pin(mini, 0, 1, 24, -192, 239, -28);
        street = HudLabel(0, 0, 24, 22, 370, 70, 18);
        timing = HudLabel(.5f, 0, -230, 22, 230, 90, 19);
        raceCountdown = RaceText("RaceCountdown", .5f, .43f, -300, -70, 300, 70, 104);
        maneuver = RaceText("RaceManeuver", .5f, 0, -220, 105, 220, 166, 35);
        checkpointNotice = RaceText("RaceCheckpointNotice", .5f, 0, -250, 105, 250, 156, 23);
        invitation = HudLabel(.5f, 1, -270, -124, 270, -70, 18);
        roadWait = HudLabel(.5f, .5f, -240, -19, 240, 26, 20);
        roadWait.Text = "Подготовка дороги…";
        meter = HudLabel(1, 1, -194, -110, -24, -42, 20);
        nitro = new ProgressBar { ShowPercentage = false, MaxValue = 1, MouseFilter = Control.MouseFilterEnum.Ignore };
        nitro.AddThemeStyleboxOverride("background", Plate(new Color(.10f, .17f, .21f)));
        nitro.AddThemeStyleboxOverride("fill", Plate(accent));
        screen.AddChild(nitro);
        Pin(nitro, 1, 1, -194, -31, -24, -22);
        pauseButton = ButtonFor("Esc · Пауза", OpenPause);
        screen.AddChild(pauseButton);
        Pin(pauseButton, 1, 0, -151, 21, -25, 54);
        weatherLine = HudLabel(1, 0, -361, 61, -25, 87, 15);
        BuildRaceRoster();
        tint = new ColorRect { Color = new Color(.024f, .047f, .057f, .52f) };
        screen.AddChild(tint);
        tint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        BuildRegionMap();
        menuPanel = new PanelContainer { Name = "Menu" };
        var panelStyle = Plate(new Color("#112428fa"), 17);
        panelStyle.BorderColor = new Color("#365358");
        panelStyle.SetBorderWidthAll(1);
        panelStyle.SetCornerRadiusAll(11);
        menuPanel.AddThemeStyleboxOverride("panel", panelStyle);
        screen.AddChild(menuPanel);
        menuScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        menuPanel.AddChild(menuScroll);
        menu = new VBoxContainer();
        menu.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        menu.AddThemeConstantOverride("separation", 8);
        menuScroll.AddChild(menu);
        screen.Resized += LayoutMenu;
        menu.MinimumSizeChanged += LayoutMenu;
    }

    private Label RaceText(string name, float x, float y, float l, float t, float r, float b, int font)
    {
        var label = new Label { Name = name, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeColorOverride("font_color", new Color("#b1ffe2"));
        label.AddThemeColorOverride("font_outline_color", new Color("#142823d9"));
        label.AddThemeConstantOverride("outline_size", font >= 100 ? 10 : 6);
        label.AddThemeFontSizeOverride("font_size", font);
        screen.AddChild(label);
        Pin(label, x, y, l, t, r, b);
        return label;
    }

    private void BuildRegionMap()
    {
        regionPanel = new PanelContainer { Name = "RegionMap", Visible = false };
        regionPanel.AddThemeStyleboxOverride("panel", Plate(new Color("#102028fa"), 12));
        screen.AddChild(regionPanel);
        regionPanel.AnchorLeft = .17f;
        regionPanel.AnchorRight = .83f;
        regionPanel.AnchorTop = .10f;
        regionPanel.AnchorBottom = .90f;
        var contents = new VBoxContainer();
        regionPanel.AddChild(contents);
        var header = new HBoxContainer();
        contents.AddChild(header);
        var title = LabelFor("Карта", 22);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(ButtonFor("M · Закрыть", CloseRegionMap));
        regionMap = new TownMap { Region = true, ClipContents = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        regionMap.SetInteraction(false);
        contents.AddChild(regionMap);
        regionStreet = LabelFor("");
        contents.AddChild(regionStreet);
    }

    private void BuildRaceRoster()
    {
        roster = new PanelContainer { Name = "RaceRoster", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        roster.AddThemeStyleboxOverride("panel", Plate(new Color(.05f, .10f, .13f, .91f), 12));
        screen.AddChild(roster);
        Pin(roster, 1, 0, -361, 94, -25, 94);
        var rows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        rows.AddThemeConstantOverride("separation", 6);
        roster.AddChild(rows);
        rosterTitle = LabelFor("Соперники", 16);
        rows.AddChild(rosterTitle);
        for (int i = 0; i < rosterRows.Length; i++)
        {
            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 7);
            rows.AddChild(row);
            var rank = LabelFor("", 15);
            rank.CustomMinimumSize = new Vector2(16, 0);
            var color = new ColorRect
            {
                MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(9, 9),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
            };
            var info = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            info.AddThemeConstantOverride("separation", 1);
            var name = LabelFor("", 15);
            var traits = LabelFor("", 12);
            traits.AddThemeColorOverride("font_color", new Color(.66f, .80f, .78f));
            row.AddChild(rank);
            row.AddChild(color);
            row.AddChild(info);
            info.AddChild(name);
            info.AddChild(traits);
            rosterRows[i] = (rank, color, name, traits);
        }
    }

    private void ShowRaceRoster(string heading)
    {
        rosterTitle.Text = heading;
        var rank = 1;
        var order = racers.OrderByDescending(racer => racer.Distance).ToArray();
        for (int i = 0; i < order.Length; i++)
        {
            if (rank == racePosition) rank++;
            var row = rosterRows[i];
            row.Rank.Text = (rank++).ToString();
            row.Swatch.Color = order[i].Color;
            row.Name.Text = $"Соперник {order[i].Number}";
            row.Traits.Text = order[i].Traits.Description;
        }
        roster.Show();
    }

    private static void Pin(Control item, float x, float y, float l, float t, float r, float b)
    {
        item.AnchorLeft = item.AnchorRight = x;
        item.AnchorTop = item.AnchorBottom = y;
        (item.OffsetLeft, item.OffsetTop, item.OffsetRight, item.OffsetBottom) = (l, t, r, b);
    }

    private static StyleBoxFlat Plate(Color color, int padding = 4) => new()
    {
        BgColor = color, CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5,
        CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5, ContentMarginLeft = padding,
        ContentMarginRight = padding, ContentMarginTop = padding, ContentMarginBottom = padding
    };

    private Label HudLabel(float x, float y, float l, float t, float r, float b, int size)
    {
        var label = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        label.AddThemeStyleboxOverride("normal", Plate(new Color(.05f, .10f, .13f, .91f), 5));
        label.AddThemeFontSizeOverride("font_size", size);
        screen.AddChild(label);
        Pin(label, x, y, l, t, r, b);
        return label;
    }

    private Button ButtonFor(string text, Action action, bool primary = false)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(0, 34) };
        if (primary)
        {
            var dark = new Color(.04f, .13f, .11f);
            button.AddThemeColorOverride("font_color", dark);
            button.AddThemeColorOverride("font_hover_color", dark);
            button.AddThemeColorOverride("font_focus_color", dark);
            button.AddThemeColorOverride("font_pressed_color", dark);
            button.AddThemeStyleboxOverride("normal", Plate(accent, 7));
            button.AddThemeStyleboxOverride("hover", Plate(accent.Lightened(.13f), 7));
            button.AddThemeStyleboxOverride("pressed", Plate(accent.Darkened(.12f), 7));
        }
        button.Pressed += action;
        return button;
    }

    private Button MenuButton(string text, Action action, bool primary = false)
    {
        var button = ButtonFor(text, action, AndroidMenu && primary);
        button.CustomMinimumSize = new Vector2(0, AndroidMenu ? 46 : 39);
        if (!AndroidMenu || !primary)
        {
            button.AddThemeStyleboxOverride("normal", MenuButtonPlate(new Color("#1a3033")));
            button.AddThemeStyleboxOverride("hover", MenuButtonPlate(new Color("#234449")));
            button.AddThemeStyleboxOverride("pressed", MenuButtonPlate(new Color("#193236")));
        }
        StyleMenuFocus(button);
        menu.AddChild(button);
        return button;

        static StyleBoxFlat MenuButtonPlate(Color fill)
        {
            var style = Plate(fill, 9);
            style.SetCornerRadiusAll(7);
            style.SetBorderWidthAll(1);
            style.BorderColor = new Color("#365358");
            return style;
        }
    }

    private void StyleMenuFocus(BaseButton button)
    {
        if (AndroidMenu) return;
        var style = Plate(accent, 8);
        style.SetCornerRadiusAll(7);
        button.AddThemeStyleboxOverride("focus", style);
        button.AddThemeColorOverride("font_focus_color", new Color("#11251f"));
    }

    private IEnumerable<Control> MenuRows(Control parent)
    {
        foreach (var child in parent.GetChildren().OfType<Control>())
        {
            if (!child.Visible || child is BaseButton { Disabled: true }) continue;
            if (child.FocusMode == Control.FocusModeEnum.All) yield return child;
            else
                foreach (var item in MenuRows(child)) yield return item;
        }
    }

    private void FocusFirstMenuRow()
    {
        if (!AndroidMenu && menuPanel.IsVisibleInTree())
            MenuRows(menu).FirstOrDefault()?.GrabFocus();
    }

    private bool MoveMenuFocus(InputEventKey key)
    {
        var direction = key.Keycode == Key.Down ? 1 : key.Keycode == Key.Up ? -1 : 0;
        if (AndroidMenu || !key.Pressed || direction == 0 || !menuPanel.IsVisibleInTree()) return false;
        var current = GetViewport().GuiGetFocusOwner();
        if (current is OptionButton option && option.GetPopup().Visible) return false;
        var rows = MenuRows(menu).ToArray();
        if (rows.Length == 0) return false;
        var index = Array.IndexOf(rows, current);
        var target = rows[index < 0 ? direction > 0 ? 0 : rows.Length - 1 : (index + direction + rows.Length) % rows.Length];
        target.GrabFocus();
        menuScroll.EnsureControlVisible(target);
        return true;
    }

    private Label LabelFor(string text, int font = 16)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", font);
        return label;
    }

    private void Menu(string title, bool left = false)
    {
        foreach (var child in menu.GetChildren()) { menu.RemoveChild(child); child.QueueFree(); }
        menuOnMap = left;
        menuPanel.Show();
        tint.Visible = !left;
        map.SetInteraction(left);
        menuScroll.ScrollVertical = 0;
        menu.AddChild(LabelFor(title, left ? 27 : 26));
        LayoutMenu();
        Callable.From(FocusFirstMenuRow).CallDeferred();
    }

    private void LayoutMenu()
    {
        if (!menuPanel.Visible || screen.Size.X < 1) return;
        var safe = InterfaceSafeRect();
        map.SetToolInsets(safe.End.X - screen.Size.X, safe.Position.Y);
        var margin = AndroidMenu ? 16 : 24;
        var available = safe.Grow(-margin);
        if (!available.HasArea()) return;
        var width = Mathf.Min(available.Size.X, menuOnMap ? 326 : 446);
        if (menuOnMap) width = Mathf.Min(width, Mathf.Max(170, available.Size.X * .43f));
        var height = Mathf.Min(available.Size.Y, menu.GetCombinedMinimumSize().Y + 36);
        var origin = menuOnMap ? available.Position : available.GetCenter() - new Vector2(width, height) * .5f;
        Pin(menuPanel, 0, 0, origin.X, origin.Y, origin.X + width, origin.Y + height);
    }

    private void DrivingUi(bool show)
    {
        mini.Visible = street.Visible = meter.Visible = nitro.Visible = pauseButton.Visible = weatherLine.Visible = show;
        roster.Hide();
        timing.Hide();
        raceCountdown.Hide();
        maneuver.Hide();
        checkpointNotice.Hide();
        invitation.Hide();
        roadWait.Hide();
    }

    private void ShowDistricts()
    {
        if (city == null) return;
        stage = Stage.Select;
        map.Show();
        DrivingUi(false);
        SetTouchVisible(false);
        Menu("Street Racer", true);
        startPointLabel = LabelFor("");
        menu.AddChild(startPointLabel);
        startButton = MenuButton("Выехать", BeginSelection, true);
        UpdateStartPoint();
        if (profile.GetValue("ride", "valid", false).AsBool())
            MenuButton("Продолжить поездку", ResumeSaved);
        var records = profile.HasSection("records") ? profile.GetSectionKeys("records")
            .Where(id => Best(id) > 0 && double.IsFinite(Best(id))).ToArray() : [];
        if (records.Length > 0)
        {
            menu.AddChild(LabelFor($"Рекордов: {records.Length}", 15));
            var last = profile.GetValue("ride", "last_record", "").AsString();
            if (!records.Contains(last)) last = records[0];
            var title = city.Routes.FirstOrDefault(route => route.Id == last)?.Title ??
                (last.StartsWith("circuit-", StringComparison.Ordinal) ? "Ночной круг" : "Через район");
            menu.AddChild(LabelFor($"{title} · {FormatTime(Best(last))}", 14));
        }
        if (!AndroidMenu) MenuButton("Выйти", () => RequestQuit());
        menu.AddChild(LabelFor(AndroidMenu ? "Касание — выбрать старт\nОдин палец — сдвиг, два — масштаб"
            : "Щелчок — выбрать старт\nПравая кнопка — сдвиг, колёсико — масштаб", 14));
    }

    private void PickStart(Vector3 point)
    {
        if (stage != Stage.Select) return;
        selectedPoint = point;
        UpdateStartPoint();
    }

    private void UpdateStartPoint()
    {
        var district = city!.Districts[selected];
        map.PositionOnMap = selectedPoint ?? CityData.Point(district.Start);
        startButton.Disabled = !city.HasCoverage(map.PositionOnMap);
        startPointLabel.Text = startButton.Disabled ? "Точка вне сохранённой карты" : selectedPoint.HasValue ? "Точка на карте" : district.Name;
        map.QueueRedraw();
    }

    private void BeginSelection()
    {
        if (stage != Stage.Select || city == null || startButton.Disabled) return;
        if (selectedPoint is { } point) BeginAt([point.X, point.Y, point.Z, 0], findRoad: true);
        else BeginDistrict(selected);
    }

    private void ShowLoading()
    {
        map.Show();
        DrivingUi(false);
        Menu("Подготовка района");
        loadingProgress = LabelFor("Загрузка ближайших кварталов…");
        menu.AddChild(loadingProgress);
        MenuButton("Отменить", ReturnToDistricts);
    }

    private void ShowError(string message)
    {
        stage = Stage.Failed;
        HoldTraffic();
        MuteAudio(true);
        GD.PushWarning(message);
        SetTouchVisible(false);
        DrivingUi(false);
        Menu("Не удалось открыть район");
        menu.AddChild(LabelFor(message));
        MenuButton("Повторить", () =>
        {
            if (city == null) ReadCity();
            else if (districtStart != null) BeginAt(districtStart, roadStartPending, alignRoadStart);
            else ShowDistricts();
        }, true);
        if (city != null) MenuButton("К карте", ReturnToDistricts);
        else if (!AndroidMenu) MenuButton("Выйти", () => RequestQuit());
    }

    private void ShowDriving()
    {
        mapAt = 0;
        map.Hide();
        menuPanel.Hide();
        tint.Hide();
        mini.City = city;
        DrivingUi(true);
        SetTouchVisible(touch == 1 || (touch == 0 && DisplayServer.IsTouchscreenAvailable()));
    }

    private void OpenPause()
    {
        if (stage != Stage.Driving || car == null) return;
        HoldPlayerForMenu();
        ReleaseDrivingInput();
        stage = Stage.Pause;
        SetTouchVisible(false);
        MuteAudio(true);
        SaveProfile();
        ShowPauseMenu();
    }

    private void OpenRegionMap()
    {
        if (stage != Stage.Driving || car == null) return;
        HoldPlayerForMenu();
        ReleaseDrivingInput();
        stage = Stage.RegionMap;
        SetTouchVisible(false);
        MuteAudio(true);
        mini.Hide();
        invitation.Hide();
        roadWait.Hide();
        tint.Show();
        regionMap.City = city;
        regionMap.PositionOnMap = car.Position;
        regionMap.PlayerHeading = -car.GlobalBasis.Z;
        regionMap.Route = race?.Route;
        regionMap.NextGate = race?.Next ?? 0;
        regionMap.Opponents = mini.Opponents;
        regionStreet.Text = string.IsNullOrWhiteSpace(road?.Name) ? "Санкт-Петербург" : road.Name;
        regionPanel.Show();
        regionMap.QueueRedraw();
    }

    private void CloseRegionMap()
    {
        if (stage != Stage.RegionMap || !focus) return;
        regionPanel.Hide();
        regionMap.Route = null;
        regionMap.Opponents = [];
        Resume();
    }

    private void HoldPlayerForMenu()
    {
        pauseMotion = !streamHolding && !RaceHoldsCar ? (car!.LinearVelocity, car.AngularVelocity) : null;
        car!.Freeze = true;
        HoldTraffic();
    }

    private void ShowPauseMenu()
    {
        settingsPage = SettingsPage.None;
        Menu("Пауза");
        MenuButton("Продолжить", Resume, true);
        MenuButton("Настройки", ShowSettings);
        MenuButton(AndroidMenu ? "Восстановить машину" : "Восстановить машину (R)", RecoverFromMenu);
        if (race != null) MenuButton("Покинуть заезд", () => { EndRace(); Resume(); });
        MenuButton("К карте", () => { SaveProfile(); ReturnToDistricts(); });
        if (!AndroidMenu) menu.AddChild(LabelFor("↑ ↓ · Выбор   Enter · Открыть", 14));
    }

    private void RecoverFromMenu()
    {
        if (!focus || car == null) return;
        Recover();
        DiscontinueRacePosition();
        Resume();
    }

    private void ShowSettings()
    {
        settingsPage = SettingsPage.General;
        Menu("Настройки");
        Setting("Качество", ["Высокое", "Среднее", "Низкое", "Для телефона"], quality, v =>
        {
            quality = v;
            if (stream != null) stream.Radius = QualityRadius;
            ApplyQuality();
        });
        Setting("Трафик", ["Свободно", "Город", "Час пик"], density, v => density = v);
        Setting("Погода", ["Меняется", "Ясно", "Облачно", "Дождь"], weather, v => weather = v);
        Setting("Навигатор", ["Включён", "Выключен"], navigator ? 0 : 1, v => navigator = v == 0);
        Setting("Сенсорные кнопки", ["Автоматически", "Включены", "Выключены"], touch, v => touch = v);
        var clock = new SpinBox { MinValue = 0, MaxValue = 23, Value = hour, Suffix = ":00" };
        clock.ValueChanged += h => hour = (int)h;
        SettingRow("Начало суток", clock);
        Setting("АБС", ["Включена", "Выключена"], absEnabled ? 0 : 1, v =>
        {
            absEnabled = v == 0;
            if (car != null) car.Rx7Abs = absEnabled;
        });
        Setting("ЕСП", ["Авто", "Выключена"], espEnabled ? 0 : 1, v =>
        {
            espEnabled = v == 0;
            if (car != null) car.Rx7Esp = espEnabled ? Rx7EspMode.Auto : Rx7EspMode.Off;
        });
        MenuButton("Звук", ShowSoundSettings);
        if (!AndroidMenu)
            menu.AddChild(LabelFor("WASD / стрелки · движение   Пробел · ручник\nГаз + Shift · нитро   R · восстановить машину   E · начать заезд", 14));
        MenuButton("Назад к паузе", ShowPauseMenu, true);
    }

    private void ShowSoundSettings()
    {
        settingsPage = SettingsPage.Sound;
        Menu("Звук");
        SoundSlider("Общая громкость", "MasterVolume", audioMix.Master, value => audioMix = audioMix with { Master = value });
        SoundSlider("Двигатель", "EngineVolume", audioMix.Engine, value => audioMix = audioMix with { Engine = value });
        SoundSlider("Эффекты", "EffectsVolume", audioMix.Effects, value => audioMix = audioMix with { Effects = value });
        MenuButton("Назад к настройкам", CloseSoundSettings, true);
    }

    private void CloseSoundSettings()
    {
        SaveProfile();
        ShowSettings();
    }

    private void SoundSlider(string title, string name, float level, Action<float> change)
    {
        var slider = new HSlider { Name = name, MinValue = 0, MaxValue = 1, Step = .01, Value = level,
            CustomMinimumSize = new Vector2(108, AndroidMenu ? 43 : 30) };
        var percent = LabelFor($"{level:P0}", 14);
        percent.CustomMinimumSize = new Vector2(43, 0);
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        percent.VerticalAlignment = VerticalAlignment.Center;
        slider.ValueChanged += value =>
        {
            percent.Text = $"{value:P0}";
            change((float)value);
        };
        var row = new HBoxContainer();
        row.AddChild(slider);
        row.AddChild(percent);
        SettingRow(title, row);
    }

    private void Setting(string title, string[] items, int selectedIndex, Action<int> change)
    {
        var choice = new OptionButton { AccessibilityName = title };
        StyleMenuFocus(choice);
        foreach (var name in items) choice.AddItem(name);
        choice.Select(selectedIndex);
        choice.ItemSelected += index => change((int)index);
        SettingRow(title, choice);
    }

    private void SettingRow(string title, Control setting)
    {
        var row = new HBoxContainer();
        menu.AddChild(row);
        var label = LabelFor(title);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(label);
        row.AddChild(setting);
    }

    private void Resume()
    {
        if (car == null || !focus) return;
        ReleaseDrivingInput();
        stage = Stage.Driving;
        car.Freeze = streamHolding || RaceHoldsCar;
        if (!car.Freeze && pauseMotion is { } motion)
        {
            car.LinearVelocity = motion.Linear;
            car.AngularVelocity = motion.Angular;
        }
        pauseMotion = null;
        settingsPage = SettingsPage.None;
        ShowDriving();
        MuteAudio(false);
        SaveProfile();
    }

    private void UpdateDrivingHud()
    {
        if (car == null) return;
        var speed = new Vector2(car.LinearVelocity.X, car.LinearVelocity.Z).Length();
        street.Text = (string.IsNullOrWhiteSpace(road?.Name) ? "Санкт-Петербург" : road.Name) +
            $" · {odometer / 1000:F2} км" + (road == null ? "" : "\n" + LaneCaption(road));
        meter.Text = $"{speed * 3.6f:0} км/ч\n{(car.LinearVelocity.Dot(-car.GlobalBasis.Z) < -.4f ? "R" : (Mathf.Clamp((int)(speed / 10) + 1, 1, 6)).ToString())}  ·  {(car.Boosting ? "Ускорение" : "Нитро")}";
        nitro.Value = car.Nitro;
        if (Math.Abs(car.DriftAngle) > .32f) meter.Text += " · Занос";
        mini.PositionOnMap = car.Position;
        mini.PlayerHeading = -car.GlobalBasis.Z;
        if (seconds >= mapAt)
        {
            mapAt = seconds + .065f;
            mini.RefreshMini();
        }
        UpdateRaceHud();
        if (seconds - saveAt > 10) { saveAt = seconds; SaveProfile(); }
    }

    internal static string LaneCaption(RoadInfo road)
    {
        var n = road.Lanes;
        var noun = n % 100 is >= 11 and <= 14 ? "полос" :
            n % 10 == 1 ? "полоса" : n % 10 is >= 2 and <= 4 ? "полосы" : "полос";
        var direction = road.Shared ? " · общий проезд" : $" · {road.Offsets.Length} в вашем направлении";
        return $"{(road.Estimated ? "≈ " : "")}{n} {noun}{direction}";
    }

    private void LoadProfile()
    {
        profile.Load(ProfilePath);
        selected = Mathf.Clamp(profile.GetValue("ride", "district", 0).AsInt32(), 0, city!.Districts.Length - 1);
        quality = Mathf.Clamp(profile.GetValue("settings", "quality", 0).AsInt32(), 0, 3);
        density = Mathf.Clamp(profile.GetValue("settings", "traffic", 1).AsInt32(), 0, 2);
        weather = Mathf.Clamp(profile.GetValue("settings", "weather", 0).AsInt32(), 0, 3);
        touch = Mathf.Clamp(profile.GetValue("settings", "touch", 0).AsInt32(), 0, 2);
        navigator = profile.GetValue("settings", "navigator", true).AsBool();
        hour = Mathf.Clamp(profile.GetValue("settings", "hour", 17).AsInt32(), 0, 23);
        (absEnabled, espEnabled) = ReadDrivingAids(profile);
        audioMix = ReadAudioMix(profile);
    }

    internal static (bool Abs, bool EspAuto) ReadDrivingAids(ConfigFile configuration)
    {
        return (Enabled("abs"), Enabled("esp"));

        bool Enabled(string key)
        {
            var value = configuration.GetValue("settings", key, true);
            return value.VariantType != Variant.Type.Bool || value.AsBool();
        }
    }

    internal static DriveAudioMix ReadAudioMix(ConfigFile configuration)
    {
        return new DriveAudioMix(Level("volume", .45f), Level("engine_volume", 1), Level("effects_volume", 1));

        float Level(string key, float fallback)
        {
            var value = configuration.GetValue("settings", key, fallback);
            if (value.VariantType is not (Variant.Type.Float or Variant.Type.Int)) return fallback;
            var level = value.AsSingle();
            return float.IsFinite(level) ? Mathf.Clamp(level, 0, 1) : fallback;
        }
    }

    private void SaveProfile()
    {
        profile.SetValue("ride", "district", selected);
        if (lastPose is { Length: 4 } && car != null)
        {
            profile.SetValue("ride", "pose", lastPose);
            profile.SetValue("ride", "valid", true);
            profile.SetValue("ride", "filtered_elevation", city?.TileCache?.Terrain != null);
            profile.SetValue("ride", "generated_city", true);
        }
        profile.SetValue("settings", "quality", quality);
        profile.SetValue("settings", "traffic", density);
        profile.SetValue("settings", "weather", weather);
        profile.SetValue("settings", "touch", touch);
        profile.SetValue("settings", "navigator", navigator);
        profile.SetValue("settings", "hour", hour);
        profile.SetValue("settings", "abs", absEnabled);
        profile.SetValue("settings", "esp", espEnabled);
        profile.SetValue("settings", "volume", audioMix.Master);
        profile.SetValue("settings", "engine_volume", audioMix.Engine);
        profile.SetValue("settings", "effects_volume", audioMix.Effects);
        var temp = ProfilePath + ".tmp";
        if (profile.Save(temp) != Error.Ok) return;
        try { File.Move(ProjectSettings.GlobalizePath(temp), ProjectSettings.GlobalizePath(ProfilePath), true); }
        catch (IOException e) { GD.PushWarning("Не удалось сохранить поездку: " + e.Message); }
        catch (UnauthorizedAccessException e) { GD.PushWarning("Не удалось сохранить поездку: " + e.Message); }
    }

    private void ResumeSaved()
    {
        var pose = profile.GetValue("ride", "pose", Array.Empty<float>()).AsFloat32Array();
        if (pose.Length == 4 && pose.All(float.IsFinite))
        {
            var updateHeight = !profile.GetValue("ride", "generated_city", false).AsBool() ||
                city?.TileCache?.Terrain != null && !profile.GetValue("ride", "filtered_elevation", false).AsBool();
            BeginAt(pose, findRoad: updateHeight, alignSpawn: updateHeight);
        }
        else BeginDistrict(selected);
    }

    private double Best(string id) => profile.GetValue("records", id, 0.0).AsDouble();
    private static string FormatTime(double seconds) => $"{(int)(seconds / 60)}:{seconds % 60:00.00}".Replace(',', '.');
}
