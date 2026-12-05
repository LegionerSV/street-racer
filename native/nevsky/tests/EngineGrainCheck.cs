using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Godot;

public partial class EngineGrainCheck : Node
{
    public override void _Ready()
    {
        try
        {
            CheckMetadata();
            var bank = EngineGrainBank.Load() ?? throw new InvalidOperationException("Не загрузились записи мотора.");
            CheckVoice(bank);
            CheckSteadyLoad(bank);
            CheckBassShelf();
            CheckUpperRegister(bank);
            var output = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--engine-grain-ab=", StringComparison.Ordinal));
            if (output != null) WriteComparison(bank, output[18..]);
            GD.Print($"PASS: гранулярный мотор, нагрузка и сброс, общий диапазон {bank.MinimumRpm}–{bank.MaximumRpm} об/мин");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void CheckMetadata()
    {
        var empty = Array.Empty<float>();
        var samples = new float[2 * EngineGrainBank.BandSize(6)];
        Require(EngineGrainBank.Create(6, [], empty, [], empty) == null, "Пустая разметка отклоняется");
        Require(EngineGrainBank.Create(6, [2500, 4000], samples, [2200, 4300], empty) == null,
            "Без записи сброса доступен штатный синтез");
        Require(EngineGrainBank.Create(6, [4000, 2500], samples, [2200, 4300], samples) == null,
            "Обороты в разметке должны возрастать");
        Require(EngineGrainBank.Create(6, [4400, 5800], samples, [2200, 4300], samples) == null,
            "Нужен общий диапазон двух записей");
        Require(EngineGrainBank.Create(4, [2500, 4000], samples, [2200, 4300], samples) == null,
            "Длина фрагмента соответствует числу цилиндров");
        var bank = EngineGrainBank.Create(6, [2500, 4000], samples, [2200, 4300], samples);
        Require(bank is { MinimumRpm: 2500, MaximumRpm: 4000 }, "Поддерживается общий диапазон записей");
        Require(bank!.Coverage(3200) == 1 && bank.Coverage(1650) == 0 && bank.Coverage(5100) == 0,
            "За пределами записи микшер переходит к штатному синтезу");
    }

    private static void CheckVoice(EngineGrainBank bank)
    {
        var on = new EngineGrainPlayer(bank);
        var off = new EngineGrainPlayer(bank);
        var rpm = (bank.MinimumRpm + bank.MaximumRpm) * .5f;
        var energyOn = 0d;
        var energyOff = 0d;
        var difference = 0d;
        var largestStep = 0f;
        var prior = 0f;
        for (int i = 0; i < StreetAudioSynth.SampleRate / 2; i++)
        {
            var a = on.Sample(rpm, 1);
            var b = off.Sample(rpm, 0);
            Require(float.IsFinite(a) && float.IsFinite(b), "Конечный сигнал на двух режимах нагрузки");
            energyOn += a * a;
            energyOff += b * b;
            difference += (a - b) * (a - b);
            if (i > 0) largestStep = Math.Max(largestStep, Math.Abs(a - prior));
            prior = a;
        }
        Require(energyOn > 4 && energyOff > 1 && difference > .25 * Math.Min(energyOn, energyOff),
            "Под нагрузкой и при сбросе звучат разные записи на одинаковых оборотах");
        Require(largestStep < .25f, "Границы гранул без резких скачков");

        var standard = Render(null);
        var prototype = Render(bank);
        Require(standard.Zip(prototype, (a, b) => (a - b).LengthSquared()).Sum() > 5,
            "A/B использует разные моторы при одинаковом вводе");
    }

    private static void CheckSteadyLoad(EngineGrainBank bank)
    {
        const float rpm = 6000;
        var player = new EngineGrainPlayer(bank);
        var framesPerCycle = (int)(120 * StreetAudioSynth.SampleRate / rpm);
        const int windows = 48;
        var previous = 0d;
        var differences = 0d;
        for (int window = 0; window < windows; window++)
        {
            var energy = 0d;
            for (int i = 0; i < framesPerCycle; i++)
            {
                var sample = player.Sample(rpm, 1);
                energy += sample * sample;
            }
            var level = 10 * Math.Log10(energy / framesPerCycle);
            if (window >= 4) differences += (level - previous) * (level - previous);
            previous = level;
        }
        var roughness = Math.Sqrt(differences / (windows - 4));
        Require(roughness < .8, $"Стыки заметны по уровню на постоянных оборотах: {roughness:F2} дБ");
        GD.Print($"Постоянные 6000 об/мин · смена уровня между циклами {roughness:F2} дБ");
    }

    private static void CheckBassShelf()
    {
        var shelf = new EngineBassShelf();
        var bass = GainAt(100);
        var detail = GainAt(1400);
        Require(bass is > 1.12 and < 1.26 && detail is >= 1 and < 1.04,
            "Бас слегка усиливается, а верхняя середина остаётся читаемой");
        shelf.Reset();
        Require(shelf.Apply(0) == 0, "После восстановления басовый фильтр не тянет прежний хвост");

        double GainAt(int frequency)
        {
            shelf.Reset();
            double input = 0, output = 0;
            for (int i = 0; i < 8192; i++)
            {
                var dry = .5f * MathF.Sin(MathF.Tau * frequency * i / StreetAudioSynth.SampleRate);
                var wet = shelf.Apply(dry);
                if (i < 2048) continue;
                input += dry * dry;
                output += wet * wet;
            }
            return Math.Sqrt(output / input);
        }
    }

    private static void CheckUpperRegister(EngineGrainBank bank)
    {
        foreach (var rpm in new[] { 6380, 6500, 6800, 7300, 7500, 7810 })
        {
            var player = new EngineGrainPlayer(bank);
            var previous = 0f;
            var body = 0d;
            var edge = 0d;
            const int count = 8192;
            for (int i = 0; i < count; i++)
            {
                var sample = player.Sample(rpm, 1);
                body += sample * sample;
                if (i > 0) edge += (sample - previous) * (sample - previous);
                previous = sample;
            }
            var rms = Math.Sqrt(body / count);
            var detail = Math.Sqrt(edge / (count - 1));
            GD.Print($"{rpm} об/мин · RMS {rms:F3} · быстрые составляющие {detail:F3}");
            Require(player.Coverage(rpm) > .99f && rms is > .13 and < .36 && detail > .036,
                $"Запись должна сохранять плотность и обертоны под нагрузкой при {rpm} об/мин");
        }
    }

    private static Vector2[] Render(EngineGrainBank? bank)
    {
        var synth = new StreetAudioSynth(bank);
        const float dt = StreetAudioSynth.BufferSize / (float)StreetAudioSynth.SampleRate;
        var clip = new Vector2[StreetAudioSynth.BufferSize * 1080];
        for (int from = 0; from < clip.Length; from += StreetAudioSynth.BufferSize)
        {
            var time = from / (float)StreetAudioSynth.SampleRate;
            var (speed, throttle) = time switch
            {
                < .7f => (0f, 0f),
                < 2.8f => (10.3f * (time - .7f), 1f),
                < 4.6f => (21.63f + 2.8f * (time - 2.8f), 1f),
                < 5.2f => (26.67f, .52f),
                _ => (Math.Max(13, 26.67f - 3.45f * (time - 5.2f)), 0f)
            };
            synth.SetFrame(new DriveAudioInput(speed, throttle, true, 0, 0, false, false, 0),
                default, 0, 0, [], 0, new(.6f), dt);
            synth.Fill(clip.AsSpan(from, StreetAudioSynth.BufferSize));
        }
        return clip;
    }

    private static void WriteComparison(EngineGrainBank bank, string path)
    {
        var reference = Render(null);
        var candidate = Render(bank);
        var gap = 3 * StreetAudioSynth.SampleRate / 4;
        var bytes = new byte[(reference.Length + gap + candidate.Length) * 4];
        Encode(reference, 0);
        Encode(candidate, reference.Length + gap);
        var target = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var wave = new AudioStreamWav { MixRate = StreetAudioSynth.SampleRate,
            Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = true, Data = bytes };
        Require(wave.SaveToWav(target) == Error.Ok, "Не удалось сохранить сравнение моторов");

        void Encode(Vector2[] frames, int offset)
        {
            var rms = MathF.Sqrt(frames.Average(frame => frame.LengthSquared()) * .5f);
            var peak = frames.Max(frame => Math.Max(Math.Abs(frame.X), Math.Abs(frame.Y)));
            var gain = Math.Min(.066f / rms, .58f / peak);
            for (int i = 0; i < frames.Length; i++)
            {
                var edge = DriveAudioState.Ease(Math.Min(i, frames.Length - i - 1) / 4400f) * gain;
                var position = 4 * (i + offset);
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(position, 2), ToPcm(frames[i].X * edge));
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(position + 2, 2), ToPcm(frames[i].Y * edge));
            }
        }

        static short ToPcm(float value) => (short)Mathf.RoundToInt(Math.Clamp(value, -1, 1) * short.MaxValue);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
