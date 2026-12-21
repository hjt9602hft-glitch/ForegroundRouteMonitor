using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace RouteMonitor.Overlay;

public sealed record OverlayDragReport(int Frames, double DurationMs, double AvgIntervalMs, double MaxIntervalMs, double P95IntervalMs, double EstimatedFps);

public sealed class OverlayDragMetrics
{
    public static string DefaultReportPath => Path.Combine(Path.GetTempPath(), "frm-overlay-drag.json");

    readonly List<double> _intervalsMs = [];
    long _start;
    long _last;

    public void Begin()
    {
        _intervalsMs.Clear();
        _start = Stopwatch.GetTimestamp();
        _last = _start;
    }

    public void OnFrame()
    {
        var now = Stopwatch.GetTimestamp();
        if (_last != 0)
            _intervalsMs.Add((now - _last) * 1000.0 / Stopwatch.Frequency);
        _last = now;
    }

    public OverlayDragReport End()
    {
        var duration = (Stopwatch.GetTimestamp() - _start) * 1000.0 / Stopwatch.Frequency;
        return FromIntervals(_intervalsMs, duration);
    }

    public static OverlayDragReport FromIntervals(IReadOnlyList<double> intervalsMs, double durationMs)
    {
        if (intervalsMs.Count == 0) return new(0, durationMs, 0, 0, 0, 0);
        var sorted = intervalsMs.OrderBy(x => x).ToArray();
        var avg = sorted.Average();
        var max = sorted[^1];
        var p95Index = Math.Clamp((int)Math.Ceiling(sorted.Length * 0.95) - 1, 0, sorted.Length - 1);
        var fps = avg > 0.0001 ? 1000.0 / avg : 0;
        return new OverlayDragReport(sorted.Length, durationMs, avg, max, sorted[p95Index], fps);
    }

    public static void Write(OverlayDragReport report, string? path = null)
    {
        try
        {
            File.WriteAllText(path ?? DefaultReportPath, JsonSerializer.Serialize(report));
        }
        catch { }
    }
}
