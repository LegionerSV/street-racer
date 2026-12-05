using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class StreetAudioCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            CheckEngine();
            CheckRoadNoise();
            CheckPass();
            await CheckPassGeometry();
            CheckRoadSamples();
            CheckShore();
            CheckPetersburgShore();
            CheckMix();
            CheckAudioSettings();
            CheckRain();
            foreach (var argument in OS.GetCmdlineUserArgs())
                if (argument.StartsWith("--road-audio-preview=", StringComparison.Ordinal))
                    WritePreview(argument[21..]);
            GD.Print("PASS: двигатель, шины, воздух, берег, дождь и позиционный микс");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void CheckEngine()
    {
        var engine = new DriveAudioState();
        var driving = new DriveAudioInput(0, 0, true, 0, 0, false, false, 0);
        Step(engine, driving, 60);
        var idle = engine.Rpm;
        Step(engine, driving with { Throttle = 1 }, 60);
        Require(engine.Rpm > idle + 900 && engine.Load > .8f, "Обороты и нагрузка растут с места");
        Step(engine, driving with { Speed = 17, Throttle = 1 }, 60);
        var first = engine.Rpm;
        engine.Step(driving with { Speed = 20, Throttle = 1 }, 1f / 60);
        Require(engine.Gear == 2 && engine.Shift > 0, "Переход с первой на вторую");
        Step(engine, driving with { Speed = 20, Throttle = 1 }, 30);
        Require(engine.Rpm < first - 600, "Падение оборотов после переключения");
        Step(engine, driving with { Speed = 19 }, 60);
        Require(engine.Gear == 2 && engine.Load < .1f && engine.Shift == 0, "Сброс газа без дребезга передач");
        Step(engine, driving with { Speed = 11 }, 30);
        Require(engine.Gear == 1, "Понижающая передача на торможении");
        Step(engine, driving with { Speed = 20, Grounded = false, Throttle = 1 }, 60);
        Require(engine.Gear == 1 && engine.Rpm > 3000, "Свободные обороты в воздухе");
        Step(engine, driving with { Speed = -6, Throttle = .65f }, 60);
        Require(engine.Gear == 1 && engine.Rpm < 5500, "Задний ход остаётся в нижнем диапазоне");
        engine.Reset();
        Require(engine.Gear == 1 && engine.Shift == 0 && engine.Rpm < 1200, "Восстановление сбрасывает звук переключения");
    }

    private static void CheckRoadNoise()
    {
        var dry = new DriveAudioInput(22, 0, true, 0, 0, false, false, 0);
        var baseRoad = DriveAudioState.Road(dry);
        var wet = DriveAudioState.Road(dry with { Wetness = 1 });
        var dirt = DriveAudioState.Road(dry with { OffRoad = true });
        var sliding = DriveAudioState.Road(dry with { Slip = .5f });
        var airborne = DriveAudioState.Road(dry with { Grounded = false });
        var straightLock = dry with { RearBrakeForce = 5100 };
        Require(baseRoad.Roll > .1f && baseRoad.Wind > 0 && baseRoad.Slip == 0, "Качение и воздух на сухом асфальте");
        Require(wet.Wet > 0 && dirt.Gravel > 0 && sliding.Slip > .2f, "Вода, грунт и занос звучат отдельно");
        Require(airborne.Roll == 0 && airborne.Slip == 0 && airborne.Wind > 0, "Без контакта остаётся воздух");
        Require(DriveAudioState.Road(dry with { Speed = 0 }) == default, "На остановке шины и воздух затихают");
        Require(DriveAudioState.Road(straightLock).Slip > .5f,
            "Заблокированная резина звучит при прямом скольжении без бокового угла");
        Require(DriveAudioState.Road(straightLock with { Speed = 0 }).Slip == 0 &&
            DriveAudioState.Road(straightLock with { Grounded = false }).Slip == 0,
            "Ручник на остановке и в воздухе не даёт визга резины");
        Require(DriveAudioState.Road(dry with { Slip = .055f }).Slip == 0,
            "При лёгком уводе в обычном повороте слышно только качение");
        var cityGain = DriveAudioState.FastRoadGain(18);
        var roadGain = DriveAudioState.FastRoadGain(38);
        var highwayGain = DriveAudioState.FastRoadGain(58);
        var maximumGain = DriveAudioState.FastRoadGain(120);
        Require(DriveAudioState.FastRoadGain(0) == 1 && cityGain == 1 && roadGain > cityGain && highwayGain > roadGain &&
            highwayGain < maximumGain && maximumGain == 1.30f && DriveAudioState.FastRoadGain(-120) == maximumGain,
            "Шины и пролёты усиливаются плавно и максимум на 30 процентов");
    }

    private static void CheckPass()
    {
        var pass = new SidePassAudio();
        Require(pass.Step(32, default, .035f) == 0, "Нет пролёта на пустой дороге");
        Require(pass.Step(8, new SideClearance(1.5f, 1.5f, null), .035f) == 0, "Тихий проезд вблизи на малой скорости");
        var lead = pass.Step(32, new SideClearance(1.7f, null, null), .035f);
        var peak = pass.Step(32, new SideClearance(null, 1.7f, null), .035f);
        var tail = pass.Step(32, new SideClearance(null, null, 1.7f), .04f);
        Require(lead > 0 && peak > lead * 3 && tail < peak && tail > lead,
            "Короткий пролёт нарастает спереди, достигает пика сбоку и гаснет сзади");
        for (int i = 0; i < 30; i++) pass.Step(32, new SideClearance(1.7f, 1.7f, 1.7f), .035f);
        Require(pass.Step(32, new SideClearance(1.7f, 1.7f, 1.7f), .035f) < peak * .3f,
            "Вдоль сплошной стены остаётся слабое отражение без повторных всплесков");
        for (int i = 0; i < 20; i++) pass.Step(32, default, .035f);
        Require(pass.Step(32, new SideClearance(null, 1.4f, null), .035f) > peak,
            "Отдельный предмет рядом даёт новый импульс");
        pass.Reset();
        Require(pass.Step(0, default, .035f) == 0, "После восстановления нет остатка пролёта");
    }

    private async Task CheckPassGeometry()
    {
        AddObstacle(new Vector3(3, 0, 0), 4);
        AddObstacle(new Vector3(1.5f, 0, 0), 2);
        AddObstacle(new Vector3(-3, 0, 0), 1);
        AddObstacle(new Vector3(0, 3, 0), 4);
        AddObstacle(new Vector3(0, 5, 0), 1);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var space = GetViewport().World3D.DirectSpaceState;
        using var ray = new PhysicsRayQueryParameters3D { HitBackFaces = true };
        Require(Probe(Vector3.Right) is > 2.4f and < 2.6f, "Сбоку виден трафик за кузовом игрока");
        Require(Probe(Vector3.Left) is > 2.4f and < 2.6f, "Сбоку видна ограда");
        Require(Probe(Vector3.Forward) == null, "На свободной стороне нет препятствия");
        Require(Probe(Vector3.Up, vertical: true) is > 4.4f and < 4.6f, "Дождь приглушает перекрытие над машиной");

        float? Probe(Vector3 direction, bool vertical = false) =>
            StreetDriveAudio.ObstacleDistance(space, ray, Vector3.Zero, direction * 8, vertical);

        void AddObstacle(Vector3 position, uint layer)
        {
            var body = new StaticBody3D { Position = position, CollisionLayer = layer };
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One } });
            AddChild(body);
        }
    }

    private static void CheckRoadSamples()
    {
        var sources = RoadAudioSamples.Shared;
        foreach (var clip in new[] { sources.Asphalt, sources.Wet, sources.Gravel, sources.Skid, sources.Air })
        {
            Require(clip.Length > 8000, "Дорожный микс загружает подготовленные записи");
            Require(Array.TrueForAll(clip, value => float.IsFinite(value) && Math.Abs(value) <= 1), "Запись без клиппинга");
            Require(Math.Abs(clip[0] - clip[^1]) < .045, "Стык петли без скачка амплитуды");
        }

        var dryInput = new DriveAudioInput(28, 0, true, 0, 0, false, false, 0);
        var dry = new RoadAudioPlayer(sources);
        var wet = new RoadAudioPlayer(sources);
        var dirt = new RoadAudioPlayer(sources);
        var free = new RoadAudioPlayer(sources);
        var sliding = new RoadAudioPlayer(sources);
        var dryState = DriveAudioState.Road(dryInput);
        var wetState = DriveAudioState.Road(dryInput with { Wetness = 1 });
        var dirtState = DriveAudioState.Road(dryInput with { OffRoad = true });
        var freeState = DriveAudioState.Road(dryInput with { Grounded = false });
        var skidState = DriveAudioState.Road(dryInput with { RearBrakeForce = 5100 });
        var dryEnergy = 0f;
        var wetDifference = 0f;
        var dirtDifference = 0f;
        var skidDifference = 0f;
        var left = 0f;
        var right = 0f;
        for (int i = 0; i < 4096; i++)
        {
            var sample = dry.Tyres(dryState);
            var wetDelta = wet.Tyres(wetState) - sample;
            var dirtDelta = dirt.Tyres(dirtState) - sample;
            var skidDelta = sliding.Tyres(skidState) - sample;
            dryEnergy += sample * sample;
            wetDifference += wetDelta * wetDelta;
            dirtDifference += dirtDelta * dirtDelta;
            skidDifference += skidDelta * skidDelta;
            Require(free.Tyres(freeState) == 0, "В воздухе запись шин не подмешивается");
            var pass = dry.Pass(1, 0, sample);
            left += pass.X * pass.X;
            right += pass.Y * pass.Y;
        }
        Require(dryEnergy > .2 && wetDifference > dryEnergy * .25f && dirtDifference > dryEnergy * .25f,
            "Асфальт, вода и гравий дают разные дорожные слои");
        Require(skidDifference > dryEnergy * .05f, "Скольжение подмешивает отдельную запись резины");
        Require(left > right * 10, "Близкий пролёт слева имеет явную сторону");
    }

    private static void CheckShore()
    {
        var rectangle = new[] { new Vector3(0, 0, -50), new(70, 0, -50), new(70, 0, 70), new(0, 0, 70) };
        var sea = new MapArea("test", 1, [], rectangle, []);
        var map = new StreetSoundMap(new CityHydrography([sea], []));
        var close = map.At(new Vector3(-12, 0, 0), Vector3.Right, null, 0, 0, false);
        var inland = map.At(new Vector3(-150, 0, 0), Vector3.Right, null, 0, 0, false);
        var away = map.At(new Vector3(-400, 0, 0), Vector3.Right, null, 0, 0, false);
        var covered = map.At(new Vector3(-12, 0, 0), Vector3.Right, null, 0, 0, true);
        Require(close.Gulf > inland.Gulf && inland.Gulf > 0 && away.Gulf == 0 && close.Pan > .7f,
            "Залив затихает с расстоянием и слышен со стороны берега");
        Require(covered.Gulf < close.Gulf, "В тоннеле берег приглушён");
        var empty = new StreetSoundMap(new CityHydrography([], []));
        var canal = empty.At(Vector3.Zero, Vector3.Right, new Vector3(-10, 0, 0), .4f, 0, false);
        Require(canal.Canal > 0 && canal.Pan < -.7f && canal.City > 0 && canal.Park > 0,
            "Неполные данные допускают канал, городской фон и парк одновременно");
    }

    private static void CheckPetersburgShore()
    {
        var city = CityData.Read();
        var centre = city.ToLocal(59.9368, 30.3190);
        var map = new StreetSoundMap(CityHydrography.Read(city.ToLocal), centre);
        var gulf = map.At(city.ToLocal(59.98162, 30.19213), Vector3.Right, null, 0, 0, false);
        var quay = map.At(city.ToLocal(59.94150, 30.31345), Vector3.Right, null, 0, 0, false);
        var inland = map.At(city.ToLocal(59.931, 30.365), Vector3.Right, null, 0, 0, false);
        var approach = map.At(city.ToLocal(59.940014, 30.310113), Vector3.Right, null, 0, 0, false);
        var square = map.At(city.ToLocal(59.93889, 30.31600), Vector3.Right, null, 0, 0, false);
        GD.Print($"Нева · набережная {quay.River:F2} · подъезд {approach.River:F2} · площадь {square.River:F2}");
        Require(gulf.Gulf > .85f && gulf.River == 0 && quay.River is > .4f and < .70f && quay.Gulf == 0,
            "Берега Финского залива и Дворцовой набережной используют разные профили");
        Require(approach.River < .03f && square.River == 0 && square.Canal == 0,
            "Плеск ограничен набережной, на подъезде с Дворцового проезда почти тишина");
        Require(square.City > inland.City + .09f, "На площади заметнее фоновый шум центра");
        var riverBank = new StreetSoundMap(new CityHydrography([], [new MapArea("test", 1, [],
            [new(0, 0, -50), new(30, 0, -50), new(30, 0, 50), new(0, 0, 50)], [])]));
        var renderedRiver = riverBank.At(new Vector3(-12, 0, 0), Vector3.Right, Vector3.Zero, 0, 0, false);
        var distantCanal = map.At(centre, Vector3.Right, centre + Vector3.Right * 24, 0, 0, false);
        Require(renderedRiver.River > .5f && renderedRiver.Canal == 0 && distantCanal.Canal == 0,
            "Локальная геометрия не дублирует Неву, и слышны только близкие каналы");
        Require(inland.Gulf == 0 && inland.River == 0 && inland.City > gulf.City,
            "Вдали от воды остаётся городской фон");
    }

    private static void CheckMix()
    {
        var synth = new StreetAudioSynth();
        var stopped = new DriveAudioInput(0, 0, true, 0, 0, false, false, 0);
        synth.SetFrame(stopped, default, 0, 0, [], 0, new(1), .1f);
        var buffer = new Vector2[StreetAudioSynth.BufferSize];
        synth.Fill(buffer);
        Require(Array.Exists(buffer, sample => sample.X != 0 && sample.X == sample.Y), "Звук холостого хода по центру");
        synth.SetFrame(stopped, default, 0, 0, [new NearbyVehicleAudio(10, TrafficSound.Heavy, 1, .7f, .8f, 1)], 0, new(1), .1f);
        float left = 0, right = 0;
        for (int i = 0; i < 25; i++)
        {
            synth.Fill(buffer);
            foreach (var sample in buffer)
            {
                Require(sample.IsFinite() && Math.Abs(sample.X) <= 1 && Math.Abs(sample.Y) <= 1, "Чистый PCM без клиппинга");
                left += sample.X * sample.X;
                right += sample.Y * sample.Y;
            }
        }
        Require(right > left * 1.08f, "Тяжёлый автомобиль справа звучит справа");
        synth.SetFrame(stopped, default, 0, 0, [], 0, new(0), .1f);
        for (int i = 0; i < 100; i++) synth.Fill(buffer);
        Require(Array.TrueForAll(buffer, sample => sample.Length() < .0001f), "Настройка нулевой громкости глушит весь микс");
    }

    private static void CheckAudioSettings()
    {
        using var configuration = new ConfigFile();
        Require(StreetGame.ReadAudioMix(configuration) == new DriveAudioMix(.45f), "В новом профиле стандартная громкость");
        configuration.SetValue("settings", "volume", .38f);
        Require(StreetGame.ReadAudioMix(configuration) == new DriveAudioMix(.38f), "Старый профиль сохраняет общую громкость");
        configuration.SetValue("settings", "engine_volume", 0);
        Require(StreetGame.ReadAudioMix(configuration) == new DriveAudioMix(.38f, 0), "Частичный профиль сохраняет явный ноль");
        configuration.SetValue("settings", "effects_volume", .27f);
        Require(StreetGame.ReadAudioMix(configuration) == new DriveAudioMix(.38f, 0, .27f), "Обе настройки загружаются отдельно");
        configuration.SetValue("settings", "engine_volume", float.NaN);
        configuration.SetValue("settings", "effects_volume", "неизвестно");
        Require(StreetGame.ReadAudioMix(configuration) == new DriveAudioMix(.38f), "Ошибочные и неизвестные значения используют стандартную громкость");
        configuration.SetValue("settings", "engine_volume", 2f);
        Require(StreetGame.ReadAudioMix(configuration) == new DriveAudioMix(.38f), "Громкость ограничена диапазоном ползунка");

        var (_, motorStereo, motorEnergy) = Render(new(.6f, 1, 0));
        var (_, effectsStereo, effectsEnergy) = Render(new(.6f, 0, 1));
        var (peak, _, _) = Render(new(0));
        Require(motorStereo == 0 && effectsStereo > .01 && motorEnergy > .01 && effectsEnergy > .01 && peak == 0,
            "Двигатель и эффекты глушатся независимо, общая громкость глушит весь микс");

        static (float Peak, double Stereo, double Energy) Render(DriveAudioMix mix)
        {
            var synth = new StreetAudioSynth(EngineGrainBank.Load());
            synth.SetFrame(new DriveAudioInput(35, 1, true, 0, 0, false, false, .6f),
                new CitySound(.6f, 0, 0, 0, 0, 0, 0), .7f, 0, [], 0, mix, .1f, 1);
            var frames = new Vector2[8192];
            synth.Fill(frames);
            return (frames.Max(sample => Math.Max(Math.Abs(sample.X), Math.Abs(sample.Y))),
                frames.Sum(sample => Math.Abs(sample.X - sample.Y)), frames.Sum(sample => sample.LengthSquared()));
        }
    }

    private static void CheckRain()
    {
        var synth = new StreetAudioSynth();
        var stopped = new DriveAudioInput(0, 0, true, 0, 0, false, false, 0);
        var buffer = new Vector2[StreetAudioSynth.BufferSize];
        var dry = Difference(0);
        var open = Difference(1);
        var sheltered = Difference(.15f);
        Require(dry.Energy == 0 && open.Energy > .005f && sheltered.Energy < open.Energy * .3f,
            "Капли слышны на месте и приглушаются под перекрытием");
        Require(open.Detail < open.Energy * .55f,
            $"Шум дождя слишком резкий: доля быстрых перепадов {open.Detail / open.Energy:F2}");

        (float Energy, float Detail) Difference(float rain)
        {
            synth.SetFrame(stopped, default, 0, 0, [], 0, new(1), .1f, rain);
            for (int i = 0; i < 160; i++) synth.Fill(buffer);
            float energy = 0, detail = 0, previous = 0;
            for (int i = 0; i < 24; i++)
            {
                synth.Fill(buffer);
                foreach (var sample in buffer)
                {
                    var side = sample.X - sample.Y;
                    energy += side * side;
                    detail += (side - previous) * (side - previous);
                    previous = side;
                }
            }
            return (energy, detail);
        }
    }

    private static void Step(DriveAudioState engine, DriveAudioInput input, int frames)
    {
        for (int i = 0; i < frames; i++) engine.Step(input, 1f / 60);
    }

    private static void WritePreview(string output)
    {
        Directory.CreateDirectory(output);
        var playback = new RoadAudioPlayer(RoadAudioSamples.Shared);
        WriteWav(Path.Combine(output, "tyres.wav"), 8.8f, time =>
        {
            var section = (int)(time / 2.2f);
            var position = time % 2.2f;
            var speed = 13 + 13 * DriveAudioState.Ease(position / 1.65f);
            var lockBlend = section == 3 ? DriveAudioState.Ease((position - .9f) / .55f) : 0;
            var slip = section == 3 ? .44f * DriveAudioState.Ease(position / .65f) * (1 - lockBlend) : 0;
            var input = new DriveAudioInput(speed, 0, true, slip,
                section == 1 ? 1 : 0, section == 2, false, 0, 4300 * lockBlend);
            var sound = playback.Tyres(DriveAudioState.Road(input)) * .64f * Fade(position, 2.05f);
            return Vector2.One * sound;
        });

        var left = new SidePassAudio();
        var right = new SidePassAudio();
        const float speed = 27.8f;
        var rolling = DriveAudioState.Road(new DriveAudioInput(speed, 0, true, 0, 0, false, false, 0));
        WriteWav(Path.Combine(output, "passing.wav"), 5.2f, time =>
        {
            var leftLevel = left.Step(speed, Probe(1.02f, .8f, 1.45f), 1f / StreetAudioSynth.SampleRate);
            var rightLevel = right.Step(speed, time < 3.25f ? Probe(2.42f, .85f, 2.23f) : Probe(4.12f, 24, 1.85f),
                1f / StreetAudioSynth.SampleRate);
            var tyre = playback.Tyres(rolling);
            return (.28f * tyre * Vector2.One + playback.Pass(leftLevel, rightLevel, tyre)) * (.68f * Fade(time, 5.2f));

            SideClearance Probe(float when, float length, float distance)
            {
                var location = (time - when) * speed;
                return new SideClearance(Hit(location + 3.2f), Hit(location), Hit(location - 3.2f));
                float? Hit(float x) => Math.Abs(x) <= length * .5f ? distance : null;
            }
        });

        var engine = new StreetAudioSynth();
        var block = new Vector2[StreetAudioSynth.BufferSize];
        var engineIndex = block.Length;
        WriteWav(Path.Combine(output, "engine-synth.wav"), 3.8f, time =>
        {
            if (engineIndex >= block.Length)
            {
                var rpm = Mathf.Lerp(4050, 5650, DriveAudioState.Ease(time / 2.6f));
                engine.SetFrame(new DriveAudioInput(0, (rpm - 920) / (6650 - 920), false, 0, 0, false, false, 0),
                    default, 0, 0, [], 0, new(.63f), block.Length / (float)StreetAudioSynth.SampleRate);
                engine.Fill(block);
                engineIndex = 0;
            }
            return block[engineIndex++] * Fade(time, 3.8f);
        });
    }

    private static float Fade(float time, float duration) =>
        DriveAudioState.Ease(time / .14f) * DriveAudioState.Ease((duration - time) / .16f);

    private static void WriteWav(string path, float seconds, Func<float, Vector2> sample)
    {
        var frames = (int)(seconds * StreetAudioSynth.SampleRate);
        var data = new byte[frames * 4];
        for (int i = 0; i < frames; i++)
        {
            var frame = sample(i / (float)StreetAudioSynth.SampleRate);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 4, 2), ToPcm(frame.X));
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 4 + 2, 2), ToPcm(frame.Y));
        }
        var wav = new AudioStreamWav { MixRate = StreetAudioSynth.SampleRate,
            Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = true, Data = data };
        Require(wav.SaveToWav(path) == Error.Ok, $"Не удалось записать {path}");

        static short ToPcm(float value) => (short)Mathf.RoundToInt(Math.Clamp(value, -1, 1) * short.MaxValue);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
