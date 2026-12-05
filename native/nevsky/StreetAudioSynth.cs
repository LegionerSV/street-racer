using System;
using Godot;

internal enum TrafficSound { Car, Van, Heavy, Rival, Rail }

internal readonly record struct NearbyVehicleAudio(long Id, TrafficSound Kind, float Level, float Pan, float Pace, float Doppler);

internal sealed class StreetAudioSynth
{
    internal const int SampleRate = 32000;
    internal const int BufferSize = 256;
    private const float Tau = 2 * MathF.PI;
    private readonly DriveAudioState engine = new();
    private readonly EngineGrainPlayer? recordedEngine;
    private readonly RoadAudioPlayer roadPlayer = new(RoadAudioSamples.Shared);
    private readonly TrafficVoice[] voices = new TrafficVoice[10];
    private readonly Random details = new(5149);
    private Noise noiseLeft = new(147881), noiseRight = new(991791);
    private CitySound city, cityTarget;
    private RoadAudio road, roadTarget;
    private float rpm = 920, load, volume, engineVolume, effectsVolume, boost, boostTarget;
    private DriveAudioMix targetMix;
    private float passLeft, passRight, leftTarget, rightTarget;
    private float crank, exhaust, lastImpact, impact, strikePhase, transmission;
    private float daylight = 1, splash, birdPhase, birdPan, stationPhase;
    private float rain, rainTarget, rainLeft, rainRight, raindrop, dropPhase, dropPan;
    private int nextBird = 2 * SampleRate, birdAge, birdLength, nextSplash;
    private int nextDrop;
    private bool gull;
    private double time;
    internal int Gear => engine.Gear;
    internal bool UsesRecordedEngine => recordedEngine != null;

    internal StreetAudioSynth(EngineGrainBank? bank = null)
    {
        if (bank != null) recordedEngine = new EngineGrainPlayer(bank);
    }

    internal void SetFrame(DriveAudioInput input, CitySound ambient, float left, float right,
        ReadOnlySpan<NearbyVehicleAudio> nearby, float night, DriveAudioMix mix, float dt, float rainfall = 0)
    {
        engine.Step(input, dt);
        roadTarget = DriveAudioState.Road(input);
        cityTarget = ambient;
        leftTarget = left;
        rightTarget = right;
        daylight = Mathf.Lerp(.64f, 1, 1 - night);
        targetMix = mix;
        boostTarget = input.Boost ? 1 : 0;
        rainTarget = rainfall;
        if (input.Impact > .2f && input.Impact > lastImpact + .13f)
            impact = Math.Min(1, input.Impact);
        lastImpact = input.Impact;

        foreach (ref var voice in voices.AsSpan()) voice.Target = 0;
        foreach (var source in nearby)
        {
            int index = 0;
            for (int i = 0; i < voices.Length; i++)
            {
                if (voices[i].Id == source.Id) { index = i; break; }
                if (voices[i].Target == 0 && (voices[index].Target > 0 || voices[i].Gain < voices[index].Gain)) index = i;
            }
            ref var voice = ref voices[index];
            if (voice.Id != source.Id && voice.Gain > .025f) continue;
            if (voice.Id != source.Id)
                voice = new TrafficVoice { Id = source.Id, Pan = source.Pan, Phase = (source.Id % 23) * (.25f / 23) };
            voice.Kind = source.Kind;
            voice.Target = source.Level;
            voice.PanTarget = source.Pan;
            voice.Pace = source.Pace;
            var variation = 1 + (source.Id % 13 - 6) * .013f;
            voice.Frequency = source.Doppler * variation * (source.Kind switch
            {
                TrafficSound.Rival => 60 + source.Pace * 105,
                TrafficSound.Heavy => 29 + source.Pace * 60,
                TrafficSound.Van => 38 + source.Pace * 62,
                TrafficSound.Rail => 39 + source.Pace * 23,
                _ => 41 + source.Pace * 90
            });
        }
    }

    internal void ResetDrive()
    {
        engine.Reset();
        recordedEngine?.Reset();
        road = roadTarget = default;
        rpm = 920;
        load = boost = boostTarget = impact = lastImpact = 0;
        passLeft = passRight = leftTarget = rightTarget = 0;
    }

    internal void Fill(Span<Vector2> buffer)
    {
        foreach (ref var sample in buffer)
        {
            time += 1d / SampleRate;
            noiseLeft.Step();
            noiseRight.Step();
            rpm = Approach(rpm, engine.Rpm, .0026f);
            load = Approach(load, engine.Load, .0017f);
            volume = Approach(volume, targetMix.Master, .0026f);
            engineVolume = Approach(engineVolume, targetMix.Engine, .0026f);
            effectsVolume = Approach(effectsVolume, targetMix.Effects, .0026f);
            boost = Approach(boost, boostTarget, .0011f);
            passLeft = Approach(passLeft, leftTarget, .0028f);
            passRight = Approach(passRight, rightTarget, .0028f);
            road = new RoadAudio(Approach(road.Roll, roadTarget.Roll), Approach(road.Wet, roadTarget.Wet),
                Approach(road.Gravel, roadTarget.Gravel), Approach(road.Slip, roadTarget.Slip, roadTarget.Slip > road.Slip ? .0038f : .0007f),
                Approach(road.Wind, roadTarget.Wind),
                Approach(road.Speed, roadTarget.Speed, .0008f));
            city = new CitySound(Approach(city.City, cityTarget.City), Approach(city.Gulf, cityTarget.Gulf),
                Approach(city.River, cityTarget.River), Approach(city.Canal, cityTarget.Canal), Approach(city.Pan, cityTarget.Pan, .00055f),
                Approach(city.Park, cityTarget.Park), Approach(city.Station, cityTarget.Station));

            var motor = Motor(out var carEffects) * engineVolume;
            var tyres = roadPlayer.Tyres(road);
            var pass = roadPlayer.Pass(passLeft, passRight, tyres);
            var roadGain = DriveAudioState.FastRoadGain(road.Speed);
            var left = carEffects + (tyres + pass.X) * roadGain + OpenAir(noiseLeft);
            var right = carEffects + (tyres + pass.Y) * roadGain + OpenAir(noiseRight);
            AddCity(ref left, ref right);
            AddRain(ref left, ref right);
            AddTraffic(ref left, ref right);
            sample = new Vector2(Limit((motor + left * effectsVolume) * volume), Limit((motor + right * effectsVolume) * volume));
        }
    }

    private float Motor(out float effects)
    {
        // Два выхлопных импульса на оборот, с чередованием амплитуды между парами цилиндров.
        var uneven = .009f * Wave((float)(time % 20) * 7.3f) * (1 - DriveAudioState.Ease((rpm - 960) / 1700));
        Advance(ref crank, rpm / 60 * (1 + uneven));
        var fire = crank * 2;
        var body = .44f * Wave(fire) + .28f * Wave(fire * 2 - .09f) + .16f * Wave(fire * 3 - .15f);
        var edge = .24f * Wave(fire * 4 - .19f) + .15f * Wave(fire * 5 - .23f) + .09f * Wave(fire * 7 - .31f);
        var alternating = .12f * Wave(crank + .13f) + .09f * Wave(crank * 3 - .21f);
        exhaust = Approach(exhaust, body + alternating, .42f);
        var breathing = (.5f + .5f * Wave(fire - .12f)) * (noiseLeft.Middle + noiseRight.Middle);
        var intake = Wave(crank * 6 + .3f) * .011f + breathing * .048f;
        Advance(ref transmission, 80 + rpm * .051f);
        Advance(ref strikePhase, 42 + 80 * impact);
        var noise = noiseLeft.Middle + noiseRight.Middle;
        effects = impact * (.22f * Wave(strikePhase) + .21f * noise) + noise * .085f * boost;
        impact *= .99946f;
        var combustion = exhaust * (.122f + load * .205f) + edge * (.02f + load * .128f) + intake * load;
        var coverage = recordedEngine?.Coverage(rpm) ?? 0;
        if (recordedEngine != null) combustion = Mathf.Lerp(combustion, recordedEngine.Sample(rpm, load), coverage);
        var whine = Wave(transmission) * .016f * road.Roll * (1 - .65f * coverage * EngineGrainPlayer.UpperRegister(rpm));
        return combustion + whine;
    }

    private float OpenAir(Noise noise) =>
        (.44f * noise.Middle + .81f * noise.Bass + .12f * noise.High) * .32f * road.Wind * (1 - .18f * load);

    private void AddCity(ref float left, ref float right)
    {
        var t = (float)(time % 600);
        var openness = 1 - .38f * load - .22f * road.Wind;
        var swell = DriveAudioState.Ease(.48f + .30f * Wave(t * .22f) + .16f * Wave(t * .113f + .23f));
        var broadSurf = .70f * city.Gulf * (.16f + .84f * swell);
        if (--nextSplash <= 0)
        {
            splash = .48f + details.NextSingle() * .52f;
            nextSplash = details.Next(SampleRate / 3, 2 * SampleRate);
        }
        splash *= .99958f;
        var shore = city.River * (.10f + .9f * splash) + city.Canal * (.045f + .96f * splash * splash);
        var wake = (noiseLeft.Middle + noiseRight.Middle) * shore * .18f;
        var watery = wake + (noiseLeft.High + noiseRight.High) * (broadSurf * .11f + splash * city.Canal * .10f);
        Pan(watery * openness, city.Pan * .74f, ref left, ref right);
        var rustle = city.Park * (.09f + .055f * Wave(t * .33f));
        Advance(ref stationPhase, 53 + 2.8f * Wave(t * .21f));
        var station = city.Station * (.018f * Wave(stationPhase) + .22f * (noiseLeft.Bass + noiseRight.Bass));
        left += openness * (station + .31f * city.City * daylight * noiseLeft.Bass +
            (broadSurf * .65f + .10f * city.City + rustle) * noiseLeft.Middle);
        right += openness * (station + .31f * city.City * daylight * noiseRight.Bass +
            (broadSurf * .65f + .10f * city.City + rustle) * noiseRight.Middle);

        if (--nextBird <= 0)
        {
            gull = city.Gulf + city.River > .25f;
            if (gull || city.Park * daylight > .35f)
            {
                birdAge = birdLength = gull ? details.Next(13000, 22500) : details.Next(4700, 9000);
                birdPan = Mathf.Clamp((gull ? city.Pan * .67f : 0) + (details.NextSingle() - .5f) * .67f, -1, 1);
                nextBird = details.Next(5 * SampleRate, 12 * SampleRate);
            }
            else nextBird = SampleRate / 2;
        }
        if (birdAge <= 0) return;
        var age = 1 - (float)--birdAge / birdLength;
        var envelope = Math.Max(0, Wave(.5f * age));
        var quiver = gull ? .72f + .28f * Wave(age * 5.2f) : .59f + .41f * Wave(age * 3.65f);
        var pitch = gull ? 990 + 500 * Wave(age * .62f) - 480 * age : 2450 + 530 * Wave(age * 2.7f);
        Advance(ref birdPhase, pitch);
        var call = Wave(birdPhase) + .39f * Wave(birdPhase * 2 - .12f) + .19f * Wave(birdPhase * 3);
        var habitat = gull ? Math.Min(1, city.Gulf + city.River) : city.Park * daylight;
        Pan(call * envelope * quiver * habitat * openness * (gull ? .078f : .035f), birdPan, ref left, ref right);
    }

    private void AddTraffic(ref float left, ref float right)
    {
        foreach (ref var voice in voices.AsSpan())
        {
            if (voice.Gain < .00004f && voice.Target == 0) continue;
            voice.Gain = Approach(voice.Gain, voice.Target, voice.Target > voice.Gain ? .00081f : .00041f);
            voice.Pan = Approach(voice.Pan, voice.PanTarget, .0012f);
            voice.Pitch = voice.Pitch <= 0 ? voice.Frequency : Approach(voice.Pitch, voice.Frequency, .0013f);
            Advance(ref voice.Phase, voice.Pitch);
            var body = .45f * Wave(voice.Phase) + .33f * Wave(voice.Phase * 2 - .18f);
            var sport = voice.Kind == TrafficSound.Rival;
            var rail = voice.Kind == TrafficSound.Rail;
            var edge = (sport ? .34f : .16f) * Wave(voice.Phase * 3 - .12f) + (sport ? .23f : .077f) * Wave(voice.Phase * 5);
            var rolling = (noiseLeft.Middle + noiseRight.Middle) * voice.Pace * .48f;
            if (rail)
            {
                Advance(ref voice.Roll, 5 + voice.Pace * 6.5f);
                var joint = DriveAudioState.Ease((Wave(voice.Roll) - .70f) / .30f);
                rolling += joint * (.38f * (noiseLeft.High + noiseRight.High) + .22f * Wave(voice.Phase * 6));
            }
            var level = voice.Gain * (sport ? .265f : rail ? .245f : .185f);
            Pan((body + edge + rolling) * level, voice.Pan, ref left, ref right);
        }
    }

    private void AddRain(ref float left, ref float right)
    {
        rain = Approach(rain, rainTarget, .00010f);
        if (rain < .0005f) return;
        rainLeft = Approach(rainLeft, .095f * noiseLeft.High + .17f * noiseLeft.Middle + .04f * noiseLeft.Bass, .13f);
        rainRight = Approach(rainRight, .095f * noiseRight.High + .17f * noiseRight.Middle + .04f * noiseRight.Bass, .13f);
        left += rain * rainLeft;
        right += rain * rainRight;
        if (--nextDrop <= 0)
        {
            raindrop = .43f + details.NextSingle() * .57f;
            dropPan = details.NextSingle() * 1.65f - .825f;
            dropPhase = 0;
            nextDrop = details.Next(620, 4800);
        }
        Advance(ref dropPhase, 180 + 480 * raindrop);
        var drop = (Wave(dropPhase) * .042f + noiseLeft.High * .036f) * raindrop * rain;
        raindrop *= .9968f;
        Pan(drop, dropPan, ref left, ref right);
    }

    private static void Pan(float sample, float pan, ref float left, ref float right)
    {
        left += sample * (.71f - pan * .47f);
        right += sample * (.71f + pan * .47f);
    }

    private static float Approach(float from, float to, float blend = .000075f) => from + (to - from) * blend;
    private static float Wave(float cycles) => MathF.Sin(cycles * Tau);
    private static float Limit(float value) => value / MathF.Sqrt(1 + value * value);

    private static void Advance(ref float phase, float frequency)
    {
        phase += frequency / SampleRate;
        if (phase >= 1) phase -= 1;
    }

    private struct Noise(uint seed)
    {
        private uint bits = seed;
        private float medium, slow, fast;
        internal readonly float Middle => fast - slow;
        internal readonly float Bass => slow;
        internal float High { get; private set; }

        internal void Step()
        {
            bits ^= bits << 13;
            bits ^= bits >> 17;
            bits ^= bits << 5;
            var raw = (int)bits * (1f / int.MaxValue);
            fast = Approach(fast, raw, .115f);
            medium = Approach(medium, raw, .30f);
            slow = Approach(slow, fast, .026f);
            High = medium - fast;
        }
    }

    private struct TrafficVoice
    {
        internal long Id;
        internal TrafficSound Kind;
        internal float Phase, Roll, Gain, Target, Pan, PanTarget, Frequency, Pitch, Pace;
    }
}
