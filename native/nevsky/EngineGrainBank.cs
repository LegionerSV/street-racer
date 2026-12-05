using System;
using System.Text.Json;
using Godot;

internal sealed class EngineGrainBank
{
    private const string Asset = "res://assets/audio/prototype-engine";
    internal const int CycleSamples = 128;
    private const int EdgeBlendRpm = 480;

    private sealed record Manifest(int Cylinders, int[] OnRpm, int[] OffRpm);
    private sealed record Track(int[] Rpm, float[] Samples);
    private readonly Track on, off;
    internal int Cylinders { get; }
    internal int MinimumRpm { get; }
    internal int MaximumRpm { get; }
    internal static int BandSize(int cylinders) => 4 * cylinders * CycleSamples;

    private EngineGrainBank(int cylinders, Track on, Track off)
    {
        this.on = on;
        this.off = off;
        Cylinders = cylinders;
        MinimumRpm = Math.Max(on.Rpm[0], off.Rpm[0]);
        MaximumRpm = Math.Min(on.Rpm[^1], off.Rpm[^1]);
    }

    internal static EngineGrainBank? Load()
    {
        using var file = FileAccess.Open(Asset + ".json", FileAccess.ModeFlags.Read);
        if (file == null) return null;
        try
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(file.GetAsText());
            return manifest is { OnRpm: not null, OffRpm: not null }
                ? Create(manifest.Cylinders, manifest.OnRpm, AudioPcm16.Read(Asset + "-on.pcm"),
                    manifest.OffRpm, AudioPcm16.Read(Asset + "-off.pcm"))
                : null;
        }
        catch (JsonException) { return null; }
    }

    internal static EngineGrainBank? Create(int cylinders, int[] onRpm, float[] onSamples, int[] offRpm, float[] offSamples)
    {
        if (cylinders is < 2 or > 12 || !Valid(onRpm, onSamples) || !Valid(offRpm, offSamples)) return null;
        var bank = new EngineGrainBank(cylinders, new Track(onRpm, onSamples), new Track(offRpm, offSamples));
        return bank.MaximumRpm > bank.MinimumRpm ? bank : null;

        bool Valid(int[] rpm, float[] samples)
        {
            if (rpm.Length is < 2 or > 64 || samples.Length != rpm.Length * BandSize(cylinders)) return false;
            if (rpm[0] < 600 || rpm[^1] > 12000) return false;
            for (int i = 1; i < rpm.Length; i++) if (rpm[i] <= rpm[i - 1]) return false;
            return true;
        }
    }

    internal float Coverage(float rpm)
    {
        var distance = Math.Max(MinimumRpm - rpm, rpm - MaximumRpm);
        return 1 - DriveAudioState.Ease(distance / EdgeBlendRpm);
    }

    internal GrainPair Select(float rpm, int variant) => new(Select(on, rpm, variant), Select(off, rpm, variant));

    private GrainBlend Select(Track track, float rpm, int variant)
    {
        var upper = 1;
        while (upper < track.Rpm.Length - 1 && rpm > track.Rpm[upper]) upper++;
        var lower = upper - 1;
        var blend = Math.Clamp((rpm - track.Rpm[lower]) / (track.Rpm[upper] - track.Rpm[lower]), 0, 1);
        var bandSize = BandSize(Cylinders);
        var grainSize = bandSize / 2;
        return new GrainBlend(track.Samples, lower * bandSize + variant * grainSize,
            upper * bandSize + variant * grainSize, grainSize, blend);
    }

    internal readonly record struct GrainPair(GrainBlend On, GrainBlend Off)
    {
        internal float Sample(float position, float load) => Mathf.Lerp(Off.Sample(position), On.Sample(position), load);
    }

    internal readonly record struct GrainBlend(float[] Samples, int Lower, int Upper, int Size, float Blend)
    {
        internal float Sample(float position)
        {
            var index = Math.Min((int)position, Size - 1);
            var next = Math.Min(index + 1, Size - 1);
            var fraction = position - index;
            var low = Mathf.Lerp(Samples[Lower + index], Samples[Lower + next], fraction);
            var high = Mathf.Lerp(Samples[Upper + index], Samples[Upper + next], fraction);
            return Mathf.Lerp(low, high, Blend);
        }
    }
}

internal sealed class EngineGrainPlayer(EngineGrainBank bank)
{
    private static readonly float PresenceBlend = 1 - MathF.Exp(-MathF.Tau * 950 / StreetAudioSynth.SampleRate);
    private EngineGrainBank.GrainPair outgoing, incoming;
    private float phase;
    private float presenceLow;
    private uint variation = 92743;
    private bool ready;
    private EngineBassShelf bass;

    internal float Coverage(float rpm) => bank.Coverage(rpm);

    internal float Sample(float rpm, float load)
    {
        if (!ready)
        {
            outgoing = incoming = bank.Select(rpm, 0);
            ready = true;
        }

        var hop = bank.Cylinders;
        var position = phase * EngineGrainBank.CycleSamples;
        // Перекрытие охватывает полный четырёхтактный цикл двигателя.
        var value = Mathf.Lerp(outgoing.Sample(position + hop * EngineGrainBank.CycleSamples, load),
            incoming.Sample(position, load), DriveAudioState.Ease(phase / hop));
        phase += rpm * bank.Cylinders / (120 * StreetAudioSynth.SampleRate);
        if (phase >= hop)
        {
            phase -= hop;
            outgoing = incoming;
            variation = unchecked(1664525u * variation + 1013904223u);
            incoming = bank.Select(rpm, (int)(variation >> 31));
        }
        value = bass.Apply(value);
        presenceLow += (value - presenceLow) * PresenceBlend;
        var upper = UpperRegister(rpm) * DriveAudioState.Ease(load / .75f);
        return value * (1 + .26f * upper) + (value - presenceLow) * (.44f * upper);
    }

    internal static float UpperRegister(float rpm) => DriveAudioState.Ease((rpm - 6000) / 500);

    internal void Reset()
    {
        phase = 0;
        presenceLow = 0;
        ready = false;
        variation = 92743;
        bass.Reset();
    }
}

internal struct EngineBassShelf
{
    private static readonly float Blend = 1 - MathF.Exp(-MathF.Tau * 190 / StreetAudioSynth.SampleRate);
    private float low;

    internal float Apply(float sample)
    {
        low += (sample - low) * Blend;
        return sample + .22f * low;
    }

    internal void Reset() => low = 0;
}
