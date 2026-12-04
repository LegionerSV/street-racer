using System;
using Godot;

internal sealed class RoadAudioSamples
{
    private static RoadAudioSamples? shared;
    internal static RoadAudioSamples Shared => shared ??= new RoadAudioSamples();
    internal float[] Asphalt { get; } = Load("asphalt");
    internal float[] Wet { get; } = Load("wet-asphalt");
    internal float[] Gravel { get; } = Load("gravel");
    internal float[] Skid { get; } = Load("skid");
    internal float[] Air { get; } = Load("passing-air");

    private static float[] Load(string name)
    {
        var path = $"res://assets/audio/{name}.pcm";
        var samples = AudioPcm16.Read(path);
        if (samples.Length == 0) GD.PushWarning($"Не удалось загрузить дорожный звук {path}.");
        return samples;
    }
}

internal sealed class RoadAudioPlayer(RoadAudioSamples samples)
{
    private float asphaltAt, wetAt, gravelAt, skidAt, airAt;
    private float farAirAt = 731 % Math.Max(1, samples.Air.Length);

    internal float Tyres(RoadAudio road)
    {
        var rate = Mathf.Lerp(.68f, 1.36f, DriveAudioState.Ease(road.Speed / 48));
        var asphalt = Math.Max(0, road.Roll - road.Wet * .68f - road.Gravel * .95f);
        var cut = road.Roll > .0001f ? 1 - Math.Min(.70f, (.70f * road.Gravel + .30f * road.Wet) / road.Roll) : 1;
        var dry = Read(samples.Asphalt, ref asphaltAt, rate) * (.72f * asphalt);
        var spray = Read(samples.Wet, ref wetAt, rate) * (.64f * road.Wet);
        var stones = Read(samples.Gravel, ref gravelAt, rate) * (.74f * road.Gravel);
        var scrub = Read(samples.Skid, ref skidAt, .91f + .24f * road.Slip) * (.58f * road.Slip * cut);
        return dry + spray + stones + scrub;
    }

    internal Vector2 Pass(float left, float right, float tyres)
    {
        if (left + right < .0001f) return Vector2.Zero;
        var rate = .86f + .25f * Math.Max(left, right);
        var near = Read(samples.Air, ref airAt, rate) * .68f + tyres * .36f;
        var far = Read(samples.Air, ref farAirAt, rate) * .11f + tyres * .07f;
        return new Vector2(near * left + far * right, near * right + far * left);
    }

    private static float Read(float[] clip, ref float position, float rate)
    {
        if (clip.Length < 2) return 0;
        var index = (int)position;
        var next = index + 1 == clip.Length ? 0 : index + 1;
        var sample = Mathf.Lerp(clip[index], clip[next], position - index);
        position += rate;
        if (position >= clip.Length) position -= clip.Length;
        return sample;
    }
}
