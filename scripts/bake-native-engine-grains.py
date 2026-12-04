"""Build phase-aligned grains from editboy23's CC0 Supra dyno recording."""

import argparse
import array
import json
import math
from pathlib import Path
import subprocess
import sys


RATE = 32000
CYLINDERS = 6
CYCLE_SAMPLES = 128
ENGINE_CYCLE_SAMPLES = CYLINDERS * CYCLE_SAMPLES
RECORDING_VARIATION = .32

# Time in seconds and approximate firing frequency in Hz.
ON_LOAD = (
    (2.98, 129), (3.20, 144), (3.48, 161), (5.67, 155), (8.47, 163),
    (9.08, 174), (6.34, 186), (6.69, 201), (20.55, 211), (21.00, 222),
    (21.50, 234), (21.80, 244), (22.25, 262), (22.50, 272), (22.74, 284),
    (22.95, 303), (23.19, 315), (23.46, 331), (23.71, 344), (23.90, 354),
    (24.16, 368), (24.48, 384), (24.80, 397), (25.12, 405),
)
LIFT_OFF = (
    (28.65, 116), (28.50, 125), (28.35, 136), (28.18, 150), (28.00, 163),
    (27.86, 175), (27.63, 193), (27.49, 201), (27.36, 211), (27.24, 220),
    (27.15, 230), (27.00, 244), (26.88, 252), (26.74, 264), (26.61, 276),
    (26.49, 286), (26.34, 302), (26.20, 322), (26.06, 338), (25.93, 355),
    (25.83, 370), (25.76, 383),
)


def read_audio(ffmpeg, path):
    pcm = subprocess.run(
        [ffmpeg, "-nostdin", "-v", "error", "-i", str(path), "-af",
         "highpass=f=78:p=2,lowpass=f=5100:p=2", "-t", "29", "-ac", "1", "-ar", str(RATE),
         "-c:a", "pcm_f32le", "-f", "f32le", "-"],
        check=True, stdout=subprocess.PIPE,
    ).stdout
    audio = array.array("f", pcm)
    if sys.byteorder != "little":
        audio.byteswap()
    if len(audio) < 28.8 * RATE:
        raise ValueError("Нужна полная версия записи Supra длительностью 35,5 секунды.")
    return audio


def power(samples, frequency):
    coefficient = 2 * math.cos(math.tau * frequency / RATE)
    recent = previous = 0.0
    for sample in samples:
        recent, previous = sample + coefficient * recent - previous, recent
    return max(0, recent * recent + previous * previous - coefficient * recent * previous)


def windowed(audio, center, radius):
    return [audio[center + i] * (.5 + .5 * math.cos(math.pi * i / radius))
            for i in range(-radius, radius)]


def firing_frequency(window, estimate, half_steps):
    candidates = [estimate + i * .5 for i in range(-half_steps, half_steps + 1)]
    return max(candidates, key=lambda hz: power(window, hz) + .42 * power(window, 2 * hz) + .21 * power(window, 3 * hz))


def smooth_cycles(samples):
    cycles = [samples[start:start + ENGINE_CYCLE_SAMPLES]
              for start in range(0, len(samples), ENGINE_CYCLE_SAMPLES)]
    reference = [sum(values) / len(cycles) for values in zip(*cycles)]
    levels = [math.sqrt(sum(value * value for value in cycle) / ENGINE_CYCLE_SAMPLES) for cycle in cycles]
    target_level = sum(levels) / len(cycles)
    smoothed = []
    for cycle, level in zip(cycles, levels):
        gain = min(1.16, max(.86, target_level / max(level, 1e-8)))
        smoothed.append([(1 - RECORDING_VARIATION) * average + RECORDING_VARIATION * gain * value
                         for average, value in zip(reference, cycle)])
    first, middle, last = smoothed
    return first + middle + middle + last


def cut_band(audio, time, estimate):
    center = round(time * RATE)
    radius = round(.047 * RATE)
    window = windowed(audio, center, radius)
    frequency = firing_frequency(window, estimate, 13)
    side_step = .034
    side_frames = round(side_step * RATE)
    early = firing_frequency(windowed(audio, center - side_frames, radius), frequency, 22)
    late = firing_frequency(windowed(audio, center + side_frames, radius), frequency, 22)
    sweep = max(-165, min(165, (late - early) / (2 * side_step)))
    radians = math.tau * frequency / RATE
    chirp = math.pi * sweep / (RATE * RATE)
    phases = [(i - radius) * (radians + chirp * (i - radius)) for i in range(len(window))]
    real = sum(value * math.cos(phase) for value, phase in zip(window, phases))
    imaginary = -sum(value * math.sin(phase) for value, phase in zip(window, phases))
    phase_bias = math.atan2(imaginary, real) / math.tau
    samples = []
    for i in range(3 * ENGINE_CYCLE_SAMPLES):
        cycles = -3 * CYLINDERS // 2 + i / CYCLE_SAMPLES - phase_bias
        # Invert the phase ramp to keep firing pulses aligned across engine cycles.
        seconds = 2 * cycles / (frequency + math.sqrt(frequency * frequency + 2 * sweep * cycles))
        at = center + seconds * RATE
        sample = int(at)
        fraction = at - sample
        samples.append(audio[sample] * (1 - fraction) + audio[sample + 1] * fraction)
    return round(frequency * 120 / CYLINDERS), smooth_cycles(samples)


def write_bank(audio, output):
    tracks = {name: sorted(cut_band(audio, t, hz) for t, hz in anchors)
              for name, anchors in (("on", ON_LOAD), ("off", LIFT_OFF))}
    peak = max(abs(value) for track in tracks.values() for _, grain in track for value in grain)
    gain = min(.92, .8 / peak)
    output.mkdir(parents=True, exist_ok=True)
    for name, track in tracks.items():
        pcm = array.array("h", (round(value * gain * 32767) for _, grain in track for value in grain))
        if sys.byteorder != "little":
            pcm.byteswap()
        (output / f"prototype-engine-{name}.pcm").write_bytes(pcm.tobytes())
    manifest = {"Cylinders": CYLINDERS, "OnRpm": [rpm for rpm, _ in tracks["on"]],
                "OffRpm": [rpm for rpm, _ in tracks["off"]]}
    (output / "prototype-engine.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(manifest))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--output", type=Path, default=Path("native/nevsky/assets/audio"))
    args = parser.parse_args()
    write_bank(read_audio(args.ffmpeg, args.source), args.output)


if __name__ == "__main__":
    main()
