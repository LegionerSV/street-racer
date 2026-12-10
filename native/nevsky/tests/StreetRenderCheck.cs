using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class StreetRenderCheck : Node
{
    public override void _Ready()
    {
        var failures = 0;
        foreach (var (highway, width, lanes, local) in new[]
        {
            ("trunk", "14", "4", false), ("secondary", "6.8", "2", false),
            ("residential", "8.5", "2", false), ("residential", "", "", true),
            ("service", "4", "1", true), ("unclassified", "5.5", "", true),
            ("", "", "", false)
        })
        {
            var road = new MapWay(1, [1, 2], new Dictionary<string, string>
                { ["highway"] = highway, ["width"] = width, ["lanes"] = lanes });
            Check(StreetMapBuilder.IsLocalAsphalt(road, StreamLanes.Read(road)) == local,
                $"Класс асфальта {highway} · {width} м · {lanes} полос");
        }

        var residential = new MapWay(2, [1, 2], new Dictionary<string, string> { ["highway"] = "residential" });
        var noShoulder = residential with { Tags = new(residential.Tags) { ["shoulder"] = "no" } };
        var leftOnly = residential with { Tags = new(residential.Tags) { ["shoulder"] = "left" } };
        var overrideRight = leftOnly with { Tags = new(leftOnly.Tags) { ["shoulder:right"] = "yes" } };
        var arterial = residential with { Tags = new(residential.Tags) { ["highway"] = "primary" } };
        var unlit = arterial with { Tags = new(arterial.Tags) { ["lit"] = "no" } };
        var explicitlyLit = residential with { Tags = new(residential.Tags) { ["lit"] = "yes" } };
        Check(StreetMapBuilder.LampSpacing(arterial, 12, false) == 32 &&
              StreetMapBuilder.LampSpacing(residential, 6.8f, true) == 28 &&
              StreetMapBuilder.LampSpacing(residential, 6.8f, false) == null &&
              StreetMapBuilder.LampSpacing(unlit, 12, true) == null &&
              StreetMapBuilder.LampSpacing(explicitlyLit, 6.8f, false) == 28 &&
              StreetMapBuilder.LampSpacing(explicitlyLit, 4, true) == null,
            "Шаг фонарей зависит от класса дороги, тротуара, ширины и явной разметки освещения");
        Check(StreamRoadside.Shoulder(residential, true) && StreamRoadside.Shoulder(residential, false) &&
              !StreamRoadside.Shoulder(noShoulder, true) && !StreamRoadside.Shoulder(noShoulder, false) &&
              StreamRoadside.Shoulder(leftOnly, true) && !StreamRoadside.Shoulder(leftOnly, false) &&
              StreamRoadside.Shoulder(overrideRight, false),
            "Кромка местной улицы учитывает запрет, сторону и уточнение стороны из карты");
        Check(StreamFacades.Surface("", "residential", false) == MapSurface.BarePlasterFacade &&
              StreamFacades.Surface("stone", "residential", false) == MapSurface.BareStoneFacade &&
              StreamFacades.Surface("brick", "residential", false) == MapSurface.BareBrickFacade,
            "Фасад без данных о материале получает штукатурку, явная кладка сохраняется");

        var roadside = new StreamRoadside();
        roadside.Add(new StreamRoadside.Road(new Vector3(0, 0, -8), new Vector3(0, 0, 8), 3,
            residential.Id, false, false, false, false, LeftA: Vector3.Right * 3, LeftB: Vector3.Right * 3));
        Check(roadside.PierBlocksRoad(new Vector3(3.2f, 4, 0), Vector3.Right, .52f, 1.5f, -.4f, 4) &&
              !roadside.PierBlocksRoad(new Vector3(4.5f, 4, 0), Vector3.Right, .52f, 1.5f, -.4f, 4) &&
              roadside.PierBlocksRoad(new Vector3(0, 4, 8.4f), Vector3.Right, .52f, 1.5f, -.4f, 4) &&
              !roadside.PierBlocksRoad(new Vector3(0, 4, 10.1f), Vector3.Right, .52f, 1.5f, -.4f, 4) &&
              !roadside.PierBlocksRoad(Vector3.Up * 7, Vector3.Right, .52f, 1.5f, 3, 7),
            "Опора учитывает габарит у кромки и торца дороги, свободную обочину и дорогу ниже фундамента");
        var strip = new MeshTriangles();
        StreamJunctions.AddOutside(strip, [new(2.94f, .02f, -1), new(3.48f, .02f, -1), new(3.48f, .02f, 1),
            new(2.94f, .02f, 1)], new Rect2(-10, -10, 20, 20), [], roadside, residential.Id, clipSameWay: true);
        var shoulderVertices = strip.Finish().Vertices;
        Check(shoulderVertices.Length > 0 && shoulderVertices.All(vertex => vertex.X >= 2.999f),
            "Кромка пристыковывается к полотну и обрезается по дороге той же улицы");

        var evening = StreetDaylight.SunDirection(59.9343, 30.3351, 17);
        var azimuth = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(evening.X, -evening.Z)), 360);
        var altitude = Mathf.RadToDeg(Mathf.Asin(evening.Y));
        Check(Math.Abs(azimuth - 256.2) < .15 && Math.Abs(altitude - 34.8) < .15,
            $"15 июня, 17:00 МСК · азимут {azimuth:F1}°, высота {altitude:F1}°");

        var morning = StreetDaylight.SunDirection(59.9343, 30.3351, 7);
        var midnight = StreetDaylight.SunDirection(59.9343, 30.3351, 1);
        Check(morning.X > 0 && morning.Y > 0 && evening.X < 0 && midnight.Y < 0,
            "Утром солнце на востоке, вечером на западе, ночью под горизонтом");
        Check(StreetDaylight.CloudCover(.16f) == 0 && StreetDaylight.CloudCover(.9f) == 1 &&
              StreetDaylight.CloudCover(.6f) is > 0 and < 1,
            "Переход между ясным и пасмурным небом плавный");

        CheckSkyPhotoProfile(Check);
        CheckLocalReflections(Check);
        var crossingSign = StreetMapBuilder.CrossingSign();
        var blueFaces = crossingSign.Normals.Zip(crossingSign.Colors!)
            .Where(item => item.Second == new Color("#23599a")).Select(item => item.First).ToArray();
        Check(blueFaces.Any(normal => normal.Dot(Vector3.Forward) > .95f) &&
            blueFaces.Any(normal => normal.Dot(Vector3.Back) > .95f),
            "Знак перехода имеет синее поле с обеих сторон одной стойки");
        foreach (var clip in new[] { 850f, 1200f, 1700f })
        {
            var transition = StreetHorizon.TowerEnterRange(clip);
            var visibleUntil = Mathf.Min(clip, LakhtaTowerArt.ViewDistance);
            Check(transition.X > 0 && transition.X < transition.Y && transition.Y <= visibleUntil,
                $"Дальний силуэт Лахта Центра готов до отсечения ближнего при дальности камеры {clip:F0} м");
        }
        GetTree().Quit(failures == 0 ? 0 : 1);
        void Check(bool success, string message)
        {
            if (!success) failures++;
            GD.Print((success ? "PASS: " : "FAIL: ") + message);
        }
    }

    private static void CheckSkyPhotoProfile(Action<bool, string> check)
    {
        var (lat, lon) = (59.9343, 30.3351);
        var afternoon = StreetDaylight.SunDirection(lat, lon, 16).Y;
        var night = StreetDaylight.SunDirection(lat, lon, 1).Y;
        var wetSunset = StreetDaylight.SunDirection(lat, lon, StreetDaylight.WetSunsetHour).Y;
        check(StreetDaylight.ClearPhotoWeight(afternoon, 0, true) == 1 &&
              StreetDaylight.ClearPhotoWeight(.34f, 0, true) is > 0 and < 1,
            "Днём используется HDR-панорама, при низком солнце переход плавный");
        check(StreetDaylight.ClearPhotoWeight(night, 0, true) == 0 &&
              StreetDaylight.ClearPhotoWeight(wetSunset, 1, true) == 0 &&
              StreetDaylight.ClearPhotoWeight(afternoon, 1, true) == 0 &&
              StreetDaylight.ClearPhotoWeight(afternoon, .5f, true) == .5f &&
              StreetDaylight.ClearPhotoWeight(afternoon, 0, false) == 0,
            "Ночью, в мокром закате и при отсутствии текстуры работает прежнее небо");

        var environment = new Godot.Environment();
        var sky = StreetDaylight.CreateSky(environment, true, out var panoramaAvailable);
        check(panoramaAvailable &&
              sky.GetShaderParameter("clear_sky").AsGodotObject() is Texture2D texture &&
              texture.GetSize() == new Vector2(2048, 1024) &&
              sky.GetShaderParameter("overcast_sky").AsGodotObject() is Texture2D &&
              environment.Sky.SkyMaterial == sky,
            "Ясная и пасмурная панорамы доступны игровому шейдеру");
    }

    private void CheckLocalReflections(Action<bool, string> check)
    {
        var owner = new Node3D();
        AddChild(owner);
        var ready = false;
        var reflections = new StreetReflections(owner, (_, _) => ready);
        var daylight = Vector3.Up;
        var speed = Vector3.Right * 40;
        var near = Vector3.Zero;
        var preparing = Vector3.Right * 15;
        const uint receivers = StreetReflections.VehicleLayer | StreetReflections.BuildingGlassLayer;

        reflections.Update(near, speed, daylight, 0, 0, 0);
        check(owner.GetChildCount() == 0, "Проба ждёт окончания загрузки геометрии");

        ready = true;
        reflections.Update(near, speed, daylight, 0, 0, 1, allowCapture: false);
        check(owner.GetChildCount() == 0, "Захват уступает кадр обновлению мира");
        reflections.Update(near, speed, daylight, 0, 0, 2);
        var first = owner.GetChildOrNull<ReflectionProbe>(0);
        check(first != null && first.ReflectionMask == 0 && first.UpdateMode == ReflectionProbe.UpdateModeEnum.Once &&
            (first.CullMask & StreetReflections.VehicleLayer) == 0 &&
            first.AmbientMode == ReflectionProbe.AmbientModeEnum.Disabled,
            "Проба готовится без участия в отражениях");
        if (first == null) return;

        reflections.Update(near, speed, daylight, 0, 0, 12);
        var firstOrigin = first.GlobalPosition;
        check(first.ReflectionMask == receivers, "Обработанная проба отражается в лаке и остеклении");

        ready = false;
        reflections.Update(preparing, speed, daylight, 0, 0, 13);
        check(owner.GetChildCount() == 1 && first.GlobalPosition == firstOrigin,
            "При частичной геометрии следующего квартала остаётся прежняя карта");
        ready = true;
        reflections.Update(preparing, speed, daylight, 0, 0, 14, allowCapture: false);
        check(owner.GetChildCount() == 1, "Следующая проба пропускает занятый кадр");

        reflections.Update(preparing, speed, daylight, 0, 0, 15);
        var second = owner.GetChildOrNull<ReflectionProbe>(1);
        check(second != null && second.GlobalPosition.X > preparing.X && second.ReflectionMask == 0 &&
            first.GlobalPosition == firstOrigin && first.ReflectionMask == receivers,
            "Следующая проба заранее снимает квартал, текущая продолжает работать");
        if (second == null) return;
        var secondOrigin = second.GlobalPosition;

        reflections.Update(Vector3.Right * 25, speed, daylight, 0, 0, 25);
        check(first.GlobalPosition == firstOrigin && second.GlobalPosition == secondOrigin &&
            first.ReflectionMask == receivers && second.ReflectionMask == receivers,
            "Перекрывающиеся объёмы смешивают готовые отражения без переноса");
        reflections.Update(Vector3.Right * 25, -speed, daylight, 0, 0, 26);
        check(owner.GetChildCount() == 2 && first.GlobalPosition == firstOrigin && second.GlobalPosition == secondOrigin,
            "При развороте используется уже готовая проба");

        var parked = Vector3.Right * 42;
        reflections.Update(parked, Vector3.Zero, Vector3.Right, .7f, .8f, 27);
        check(owner.GetChildCount() == 2 && owner.GetChild<ReflectionProbe>(1).ReflectionMask == 0,
            "Смена погоды готовит новую карту и у стоящей машины между пробами");
        reflections.Update(parked, Vector3.Zero, Vector3.Right, .7f, .8f, 37);
        check(owner.GetChildCount() == 1 && owner.GetChild<ReflectionProbe>(0).ReflectionMask == receivers,
            "После обновления погоды остаётся одна карта");

        reflections.Reset();
        reflections.Reset();
        check(owner.GetChildCount() == 0, "Сброс освобождает обе пробы");
        reflections.Update(near, speed, daylight, 0, 0, 50);
        check(owner.GetChildCount() == 1, "Повторный выезд готовит пробу заново");
        reflections.Update(near, speed, daylight, 0, 0, 60);
        var recovered = new Vector3(300, 12, 0);
        ready = false;
        reflections.Update(recovered, Vector3.Zero, daylight, 0, 0, 61, allowCapture: false);
        check(owner.GetChildCount() == 1, "Перенос машины ждёт загрузки нового места");
        ready = true;
        reflections.Update(recovered, Vector3.Zero, daylight, 0, 0, 62, allowCapture: false);
        check(owner.GetChildCount() == 2 && owner.GetChild<ReflectionProbe>(1).GlobalPosition.X == recovered.X,
            "Вне зоны покрытия проба готовится сразу после загрузки без ожидания свободного кадра");
    }
}
