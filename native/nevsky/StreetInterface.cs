using System;
using System.Globalization;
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
    private VBoxContainer menu = null!;
    private PanelContainer menuPanel = null!;
    private ColorRect tint = null!;
    private Label meter = null!;
    private Label street = null!;
    private Label timing = null!;
    private Label weatherLine = null!;
    private PanelContainer roster = null!;
    private Label rosterTitle = null!;
    private readonly (Label Rank, ColorRect Swatch, Label Name, Label Traits)[] rosterRows = new (Label, ColorRect, Label, Label)[3];
    private Label invitation = null!;
    private Label loadingProgress = null!;
    private Label roadWait = null!;
    private ProgressBar nitro = null!;
    private Button pauseButton = null!;
    private OptionButton districtChoice = null!;
    private LineEdit coordinates = null!;
    private int quality, density = 1, weather, touch;
    private float volume = .45f;
    private int hour = 17;
    private bool navigator = true;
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
        map = new TownMap { MouseFilter = Control.MouseFilterEnum.Stop };
        screen.AddChild(map);
        map.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        map.Picked += p => coordinates.Text = CoordinateText(p);
        mini = new TownMap { Mini = true, ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        screen.AddChild(mini);
        Pin(mini, 0, 1, 24, -192, 239, -28);
        street = HudLabel(0, 0, 24, 22, 370, 70, 18);
        timing = HudLabel(.5f, 0, -230, 22, 230, 90, 19);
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
        menuPanel = new PanelContainer { Name = "Menu" };
        menuPanel.AddThemeStyleboxOverride("panel", Plate(new Color(.067f, .13f, .16f, .98f), 18));
        screen.AddChild(menuPanel);
        menu = new VBoxContainer();
        menu.AddThemeConstantOverride("separation", 9);
        menuPanel.AddChild(menu);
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

    private Label LabelFor(string text, int font = 16)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", font);
        return label;
    }

    private void Menu(string title, bool left = false, int height = 0)
    {
        foreach (var child in menu.GetChildren()) { menu.RemoveChild(child); child.QueueFree(); }
        menuPanel.ResetSize();
        menuPanel.Show();
        tint.Visible = !left;
        if (left) Pin(menuPanel, 0, 0, 24, 38, 347, 38);
        else Pin(menuPanel, .5f, .5f, -225, -height / 2f, 225, -height / 2f);
        menu.AddChild(LabelFor(title, 27));
    }

    private void DrivingUi(bool show)
    {
        mini.Visible = street.Visible = meter.Visible = nitro.Visible = pauseButton.Visible = weatherLine.Visible = show;
        roster.Hide();
        timing.Hide();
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
        menu.AddChild(LabelFor("Выбери район"));
        districtChoice = new OptionButton();
        foreach (var district in city.Districts) districtChoice.AddItem(district.Name);
        districtChoice.Select(selected);
        menu.AddChild(districtChoice);
        coordinates = new LineEdit { PlaceholderText = "Широта, долгота" };
        menu.AddChild(coordinates);
        districtChoice.ItemSelected += index => SelectDistrict((int)index);
        SelectDistrict(selected);
        coordinates.TextSubmitted += _ => BeginSelection();
        menu.AddChild(ButtonFor("Выехать на улицы", BeginSelection, true));
        if (profile.GetValue("ride", "valid", false).AsBool())
            menu.AddChild(ButtonFor("Продолжить поездку", ResumeSaved));
        var records = profile.HasSection("records") ? profile.GetSectionKeys("records")
            .Where(id => Best(id) > 0 && double.IsFinite(Best(id))).ToArray() : [];
        menu.AddChild(LabelFor(records.Length == 0 ? "Карта доступна без сети" : $"Карта без сети · Рекордов: {records.Length}", 15));
        if (records.Length > 0)
        {
            var last = profile.GetValue("ride", "last_record", "").AsString();
            if (!records.Contains(last)) last = records[0];
            var title = city.Routes.FirstOrDefault(route => route.Id == last)?.Title ??
                (last.StartsWith("circuit-", StringComparison.Ordinal) ? "Ночной круг" : "Через район");
            menu.AddChild(LabelFor($"{title} · {FormatTime(Best(last))}", 14));
        }
        menu.AddChild(ButtonFor("Источники данных", ShowLicenses));
        menu.AddChild(ButtonFor("Выйти", () => RequestQuit()));
        map.QueueRedraw();
    }

    private void SelectDistrict(int index)
    {
        selected = index;
        var district = city!.Districts[index];
        coordinates.Text = FormattableString.Invariant($"{district.Lat:F5}, {district.Lon:F5}");
        map.PositionOnMap = CityData.Point(district.Start);
        map.QueueRedraw();
    }

    private string CoordinateText(Vector3 p)
    {
        var center = city!.Center;
        var lat = center.Lat - p.Z / 111320;
        var lon = center.Lon + p.X / (111320 * Math.Cos(center.Lat * Math.PI / 180));
        map.PositionOnMap = p;
        map.QueueRedraw();
        return FormattableString.Invariant($"{lat:F5}, {lon:F5}");
    }

    private void BeginSelection()
    {
        if (city == null) return;
        var values = coordinates.Text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 2 || !double.TryParse(values[0], CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(values[1], CultureInfo.InvariantCulture, out var lon) ||
            !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 83.9 || Math.Abs(lon) > 179.9)
        {
            ShowError("Введите широту и долготу, например: 59.9345, 30.3355.");
            return;
        }
        var point = city.ToLocal(lat, lon);
        if (!city.HasCoverage(point))
        {
            ShowError("Эта точка вне сохранённого района Петербурга.");
            return;
        }
        var chosen = city.Districts[selected];
        var distance = city.ToLocal(chosen.Lat, chosen.Lon).DistanceTo(point);
        if (city.TileCache != null && city.HasSourceCell(new Vector2I(
                Mathf.FloorToInt(point.X / city.Size), Mathf.FloorToInt(-point.Z / city.Size))))
        {
            BeginAt(distance < 2 ? chosen.Start : [point.X, point.Y, point.Z, 0], findRoad: true, alignSpawn: distance < 2);
            return;
        }
        BeginAt(distance < 2 ? chosen.Start : city.RoadPose(point, 0, out _, forSpawn: true));
    }

    private void ShowLoading()
    {
        map.Show();
        DrivingUi(false);
        Menu("Подготовка района", height: 180);
        loadingProgress = LabelFor("Загрузка ближайших кварталов…");
        menu.AddChild(loadingProgress);
        menu.AddChild(ButtonFor("Отменить", ReturnToDistricts));
    }

    private void ShowError(string message)
    {
        stage = Stage.Failed;
        HoldTraffic();
        MuteAudio(true);
        GD.PushWarning(message);
        SetTouchVisible(false);
        DrivingUi(false);
        Menu("Не удалось открыть район", height: 200);
        menu.AddChild(LabelFor(message));
        menu.AddChild(ButtonFor("Повторить", () =>
        {
            if (city == null) ReadCity();
            else if (districtStart != null) BeginAt(districtStart, roadStartPending, alignRoadStart);
            else ShowDistricts();
        }, true));
        if (city != null) menu.AddChild(ButtonFor("К районам", ReturnToDistricts));
        else menu.AddChild(ButtonFor("Выйти", () => RequestQuit()));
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
        pauseMotion = !streamHolding && !RaceHoldsCar ? (car.LinearVelocity, car.AngularVelocity) : null;
        ReleaseDrivingInput();
        car.Freeze = true;
        HoldTraffic();
        stage = Stage.Pause;
        SetTouchVisible(false);
        MuteAudio(true);
        SaveProfile();
        Menu("Пауза", height: 470);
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
        var slider = new HSlider { MinValue = 0, MaxValue = 1, Step = .01, Value = volume, CustomMinimumSize = new Vector2(130, 26) };
        slider.ValueChanged += value => volume = (float)value;
        SettingRow("Громкость", slider);
        var buttons = new HBoxContainer();
        menu.AddChild(buttons);
        buttons.AddChild(ButtonFor("К районам", () => { SaveProfile(); ReturnToDistricts(); }));
        buttons.AddChild(ButtonFor("На дорогу", () => { Recover(); DiscontinueRacePosition(); Resume(); }));
        if (race != null) buttons.AddChild(ButtonFor("Покинуть заезд", () => { EndRace(); Resume(); }));
        menu.AddChild(LabelFor("WASD / стрелки · движение   Пробел · ручник\nГаз + Shift · нитро   R · на дорогу   E · начать заезд", 14));
        menu.AddChild(ButtonFor("Продолжить поездку", Resume, true));
    }

    private void Setting(string title, string[] items, int selectedIndex, Action<int> change)
    {
        var choice = new OptionButton();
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
        car.Freeze = streamHolding || RaceHoldsCar;
        if (!car.Freeze && pauseMotion is { } motion)
        {
            car.LinearVelocity = motion.Linear;
            car.AngularVelocity = motion.Angular;
        }
        pauseMotion = null;
        stage = Stage.Driving;
        ShowDriving();
        MuteAudio(false);
        SaveProfile();
    }

    private void ShowLicenses()
    {
        Menu("Источники данных", height: 230);
        menu.AddChild(LabelFor("Дороги и контуры зданий — © OpenStreetMap contributors, ODbL 1.0. Высоты — Mapzen Terrain Tiles. Модели — Street Racer. Движок — Godot Engine."));
        menu.AddChild(ButtonFor("К выбору района", ShowDistricts, true));
    }

    private void UpdateDrivingHud()
    {
        if (car == null) return;
        var speed = new Vector2(car.LinearVelocity.X, car.LinearVelocity.Z).Length();
        street.Text = (string.IsNullOrWhiteSpace(road?.Name) ? "Санкт-Петербург" : road.Name) +
            $" · {odometer / 1000:F2} км" + (road == null ? "" : "\n" + LaneCaption(road));
        meter.Text = $"{speed * 3.6f:0} км/ч\n{(car.LinearVelocity.Dot(-car.GlobalBasis.Z) < -.4f ? "R" : (Mathf.Clamp((int)(speed / 10) + 1, 1, 6)).ToString())}  ·  {(car.Boosting ? "Ускорение" : "Нитро")}";
        nitro.Value = car.Nitro;
        if (Math.Abs(car.Slip) > .32f) meter.Text += " · Занос";
        mini.PositionOnMap = car.Position;
        mini.PlayerHeading = -car.GlobalBasis.Z;
        if (seconds >= mapAt)
        {
            mapAt = seconds + .065f;
            mini.QueueRedraw();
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
        volume = Mathf.Clamp(profile.GetValue("settings", "volume", .45).AsSingle(), 0, 1);
    }

    private void SaveProfile()
    {
        profile.SetValue("ride", "district", selected);
        if (lastPose is { Length: 4 } && car != null)
        {
            profile.SetValue("ride", "pose", lastPose);
            profile.SetValue("ride", "valid", true);
            profile.SetValue("ride", "filtered_elevation", city?.TileCache?.Terrain != null);
        }
        profile.SetValue("settings", "quality", quality);
        profile.SetValue("settings", "traffic", density);
        profile.SetValue("settings", "weather", weather);
        profile.SetValue("settings", "touch", touch);
        profile.SetValue("settings", "navigator", navigator);
        profile.SetValue("settings", "hour", hour);
        profile.SetValue("settings", "volume", volume);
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
            var updateHeight = city?.TileCache?.Terrain != null && !profile.GetValue("ride", "filtered_elevation", false).AsBool();
            BeginAt(pose, findRoad: updateHeight, alignSpawn: updateHeight);
        }
        else BeginDistrict(selected);
    }

    private double Best(string id) => profile.GetValue("records", id, 0.0).AsDouble();
    private static string FormatTime(double seconds) => $"{(int)(seconds / 60)}:{seconds % 60:00.00}".Replace(',', '.');
}
