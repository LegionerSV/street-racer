using System;
using System.Diagnostics;
using System.Text.Json;
using Godot;

internal sealed class StreamReport : IDisposable
{
    private readonly FileAccess? log;
    private readonly int[] frameHistogram = new int[251];
    private int frames;
    private int sinceSave;
    private int heldFrames;
    private long previousFrame;
    private double frameMilliseconds;

    internal StreamReport(int tiles)
    {
        const string prefix = "--stream-report=";
        var report = System.Array.Find(OS.GetCmdlineUserArgs(), value => value.StartsWith(prefix, StringComparison.Ordinal));
        log = FileAccess.Open(report == null ? "user://streaming-last.jsonl" : report[prefix.Length..], FileAccess.ModeFlags.Write);
        Record("start", new { tiles, display = DisplayServer.GetName(), gpu = RenderingServer.GetVideoAdapterName(), width = DisplayServer.WindowGetSize().X,
            height = DisplayServer.WindowGetSize().Y });
    }

    internal void Frame()
    {
        var now = Stopwatch.GetTimestamp();
        var previous = previousFrame;
        previousFrame = now;
        if (previous == 0) return;
        var ms = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
        frameMilliseconds += ms;
        frameHistogram[Math.Clamp((int)Math.Ceiling(ms), 0, frameHistogram.Length - 1)]++;
        frames++;
        if (++sinceSave >= 300)
        {
            Snapshot();
            sinceSave = 0;
        }
    }

    internal void PauseFrames() => previousFrame = 0;
    internal void Hold() => heldFrames++;

    internal void Record(string kind, object data)
    {
        if (log == null) return;
        log.StoreLine(JsonSerializer.Serialize(new { kind, ms = Time.GetTicksMsec(), data }));
        log.Flush();
    }

    private void Snapshot()
    {
        if (frames == 0) return;
        Record("frames", new { frames, meanMs = frameMilliseconds / frames, p50Ms = Percentile(.5),
            p95Ms = Percentile(.95), p99Ms = Percentile(.99),
            over50ms = Over(50), physicsWaitTicks = heldFrames, managedBytes = GC.GetTotalMemory(false) });
    }

    private int Over(int ms)
    {
        var count = 0;
        for (int i = ms + 1; i < frameHistogram.Length; i++) count += frameHistogram[i];
        return count;
    }

    private int Percentile(double p)
    {
        var min = Math.Ceiling(frames * p);
        var total = 0;
        for (int i = 0; i < frameHistogram.Length; i++)
        {
            total += frameHistogram[i];
            if (total >= min) return i;
        }
        return frameHistogram.Length - 1;
    }

    public void Dispose()
    {
        Snapshot();
        log?.Dispose();
    }
}
