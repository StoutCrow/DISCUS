using System.Diagnostics;
using System.IO;

namespace DiscusDesktop.App;

/// <summary>Debug builds, or with DISCUS_STAGE_LOG set: every 10 s one line in stage-log.txt (beside settings.json) with the frame
/// times (average and 95th percentile) and what each part of a drawn frame took on the UI thread. The graphics card's share shows only
/// in the frame times.</summary>
internal sealed class StageLog
{
#if DEBUG
    private readonly bool _on = true;
#else
    private readonly bool _on = Environment.GetEnvironmentVariable("DISCUS_STAGE_LOG") is { Length: > 0 };
#endif
    private readonly List<double> _gaps = [];
    private readonly Dictionary<string, double> _parts = [];
    private double _seconds;
    private long _mark;
    private int _drawn;

    public int Beats { get; set; }

    /// <summary>Starts timing a drawn frame.</summary>
    public void Begin()
    {
        _drawn++;
        _mark = Stopwatch.GetTimestamp();
    }

    /// <summary>The time since the last mark belongs to <paramref name="name"/>.</summary>
    public void Part(string name)
    {
        var now = Stopwatch.GetTimestamp();
        _parts[name] = _parts.GetValueOrDefault(name) + (now - _mark) * 1000.0 / Stopwatch.Frequency;
        _mark = now;
    }

    /// <summary>Time spent on <paramref name="name"/> outside the drawn frames' marks.</summary>
    public void Add(string name, double ms) => _parts[name] = _parts.GetValueOrDefault(name) + ms;

    /// <summary>One screen refresh; writes the line when 10 s are up.</summary>
    public void Frame(double gap, Func<string> state)
    {
        if (!_on || gap <= 0)
            return;
        _gaps.Add(gap);
        _seconds += gap;
        if (_seconds < 10)
            return;
        _gaps.Sort();
        var parts = string.Join(" ", _parts.Select(p => FormattableString.Invariant($"{p.Key}={p.Value / Math.Max(1, _drawn):0.00}")));
        try
        {
            File.AppendAllText(Path.Combine(App.SettingsDir, "stage-log.txt"), FormattableString.Invariant(
                $"{DateTime.Now:s} {state()} beats={Beats} avgFrameMs={1000 * _seconds / _gaps.Count:0.0} p95FrameMs={1000 * _gaps[(int)(_gaps.Count * 0.95)]:0.0} worstFrameMs={1000 * _gaps[^1]:0} drawn={_drawn} {parts}{Environment.NewLine}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // only a log
        }
        _gaps.Clear();
        _parts.Clear();
        (_seconds, _drawn, Beats) = (0, 0, 0);
    }
}