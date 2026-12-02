using System;
using System.Buffers.Binary;
using System.IO;
using Godot;

internal sealed class StreamElevation(float[] values, int width, float minX, float minZ, float step)
{
    private const string Asset = "res://assets/city/terrain.bin";

    internal static StreamElevation? Read()
    {
        if (!Godot.FileAccess.FileExists(Asset)) return null;
        using var file = Godot.FileAccess.Open(Asset, Godot.FileAccess.ModeFlags.Read);
        if (file == null || !file.GetBuffer(4).AsSpan().SequenceEqual("DEM1"u8))
            throw new InvalidDataException("Не удалось открыть сетку высот Петербурга.");
        var width = (int)file.Get32();
        var x = file.GetFloat();
        var z = file.GetFloat();
        var step = file.GetFloat();
        if (width is < 2 or > 2048 || !float.IsFinite(x) || !float.IsFinite(z) || !(step > 0 && float.IsFinite(step)) ||
            file.GetLength() != (ulong)(20 + sizeof(float) * width * width))
            throw new InvalidDataException("Сетка высот Петербурга повреждена.");
        var payload = file.GetBuffer(width * width * sizeof(float));
        var values = new float[width * width];
        if (BitConverter.IsLittleEndian) Buffer.BlockCopy(payload, 0, values, 0, payload.Length);
        else for (var i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(i * 4, 4));
        return new StreamElevation(values, width, x, z, step);
    }

    internal float At(float x, float z, bool road = false)
    {
        var gx = Math.Clamp((x - minX) / step, 0, width - 1);
        var gz = Math.Clamp((z - minZ) / step, 0, width - 1);
        var ix = Math.Min((int)gx, width - 2);
        var iz = Math.Min((int)gz, width - 2);
        var u = gx - ix;
        var v = gz - iz;
        if (!road)
            return Mathf.Lerp(Mathf.Lerp(Value(ix, iz), Value(ix + 1, iz), u),
                Mathf.Lerp(Value(ix, iz + 1), Value(ix + 1, iz + 1), u), v);
        return Cubic(Row(iz - 1), Row(iz), Row(iz + 1), Row(iz + 2), v);

        float Row(int row) => Cubic(Value(ix - 1, row), Value(ix, row), Value(ix + 1, row), Value(ix + 2, row), u);
    }

    private float Value(int x, int z) => values[Math.Clamp(z, 0, width - 1) * width + Math.Clamp(x, 0, width - 1)];

    // Монотонный кубический профиль из браузера не добавляет новых пиков между отсчётами.
    private static float Cubic(float a, float b, float c, float d, float t)
    {
        var m = Slope(b - a, c - b);
        var n = Slope(c - b, d - c);
        var t2 = t * t;
        var t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * b + (t3 - 2 * t2 + t) * m + (-2 * t3 + 3 * t2) * c + (t3 - t2) * n;
    }

    private static float Slope(float a, float b) => a * b <= 0 ? 0 : 2 * a * b / (a + b);
}
