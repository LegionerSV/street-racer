using System;
using System.Buffers.Binary;
using Godot;

internal static class AudioPcm16
{
    internal static float[] Read(string path)
    {
        var data = FileAccess.FileExists(path) ? FileAccess.GetFileAsBytes(path).AsSpan() : [];
        if (data.Length < 4 || data.Length % 2 != 0) return [];
        var samples = new float[data.Length / 2];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(2 * i, 2)) / 32768f;
        return samples;
    }
}
