using System.Text.Json;

namespace DiscusDesktop.Core;

public enum ReplayGainMode
{
    Off,
    Track,
    Album,
    /// <summary>Even volume: album gain for an album played in order, track gain otherwise (see <see cref="Levelling"/>).</summary>
    Auto,
}

public static class ReplayGain
{
    public const double MinDb = -20, MaxDb = 15;

    /// <summary>Linear factor for a track. Uses the chosen kind (the other kind when it is missing); 1 when off or untagged.
    /// Never lets the tagged peak pass full scale, and never boosts a track whose peak is unknown.</summary>
    public static double Multiplier(ReplayGainInfo? info, ReplayGainMode mode)
    {
        if (mode == ReplayGainMode.Off || info is null)
            return 1;
        var album = mode == ReplayGainMode.Album;
        var db = album ? info.AlbumGain ?? info.TrackGain : info.TrackGain ?? info.AlbumGain;
        if (db is not { } g || double.IsNaN(g) || double.IsInfinity(g))
            return 1;
        var peak = album ? info.AlbumPeak ?? info.TrackPeak : info.TrackPeak ?? info.AlbumPeak;
        var lin = Math.Pow(10, Math.Clamp(g, MinDb, MaxDb) / 20);
        if (peak is > 0 and var p && !double.IsInfinity(p))
            lin = Math.Min(lin, 1 / p);
        else if (lin > 1)
            lin = 1;
        return lin;
    }

    /// <summary>Parses a tag value such as "-6.54 dB" (null when it is not a number).</summary>
    public static double? ParseDb(string? text) =>
        double.TryParse((text ?? "").Replace("dB", "", StringComparison.OrdinalIgnoreCase).Trim(),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
}

public static class CrossfadePlan
{
    public const int MaxSeconds = 12;

    /// <summary>How long to overlap <paramref name="current"/> into <paramref name="next"/>. Zero when crossfade is off, there is no next
    /// track, or both are consecutive tracks of the same album (those play gapless). Never longer than half of either track.</summary>
    public static TimeSpan Length(Track current, Track? next, int settingSeconds)
    {
        if (next is null || settingSeconds <= 0 || SameAlbum(current, next))
            return TimeSpan.Zero;
        var length = TimeSpan.FromSeconds(Math.Min(settingSeconds, MaxSeconds));
        foreach (var t in new[] { current, next })
            if (t.Duration > TimeSpan.Zero && t.Duration / 2 < length)
                length = t.Duration / 2;
        return length;
    }

    public static bool SameAlbum(Track a, Track b) =>
        a.Source == b.Source && !string.IsNullOrWhiteSpace(a.Album)
        && (a.AlbumId is null || b.AlbumId is null || a.AlbumId == b.AlbumId) // two self-titled albums are not one
        && UnifiedLibrary.Normalize(a.Album) == UnifiedLibrary.Normalize(b.Album)
        && UnifiedLibrary.Normalize(a.AlbumBy) == UnifiedLibrary.Normalize(b.AlbumBy);
}

/// <summary>What the sleep timer wants right now.</summary>
public readonly record struct SleepState(TimeSpan Remaining, double FadeLevel, bool Done);

/// <summary>Stops playback after 15/30/45/60 minutes or at the end of the current track, fading out over the last seconds.</summary>
public sealed class SleepTimer
{
    public static readonly TimeSpan Fade = TimeSpan.FromSeconds(10);

    private DateTime? _deadline;

    public bool Active => _deadline is not null || EndOfTrack;

    public bool EndOfTrack { get; private set; }

    public void Start(TimeSpan length, DateTime now)
    {
        EndOfTrack = false;
        _deadline = now + length;
    }

    public void StartEndOfTrack()
    {
        _deadline = null;
        EndOfTrack = true;
    }

    public void Cancel()
    {
        _deadline = null;
        EndOfTrack = false;
    }

    /// <summary>Time left (until the deadline, or until the track ends), the volume factor 0..1 and whether to stop now.
    /// End-of-track mode never says Done: the track's own end stops playback.</summary>
    public SleepState Evaluate(DateTime now, TimeSpan trackRemaining)
    {
        var remaining = EndOfTrack ? trackRemaining : (_deadline ?? now) - now;
        if (!Active)
            return new SleepState(TimeSpan.Zero, 1, false);
        if (remaining < TimeSpan.Zero)
            remaining = TimeSpan.Zero;
        var level = remaining >= Fade ? 1 : remaining.TotalSeconds / Fade.TotalSeconds;
        return new SleepState(remaining, level, !EndOfTrack && remaining <= TimeSpan.Zero);
    }

    public static string Countdown(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}

public static class ScrobbleRules
{
    public static readonly TimeSpan MaxNeeded = TimeSpan.FromMinutes(4);

    /// <summary>A play counts after half the track or four minutes, whichever comes first (four minutes when the length is unknown).</summary>
    public static bool ShouldSubmit(TimeSpan played, TimeSpan duration) =>
        duration > TimeSpan.Zero ? played >= duration / 2 || played >= MaxNeeded : played >= MaxNeeded;

    /// <summary>Only server tracks are ever scrobbled.</summary>
    public static bool Eligible(Track track) => track.Source == TrackSource.Server;
}

public sealed record ScrobbleEntry(string Id, long UnixMs, string? Server = null, bool MaybeSent = false);

/// <summary>Plays waiting to be sent, kept in a JSON file so they survive a restart.</summary>
public sealed class ScrobbleQueue
{
    private readonly string _path;
    private readonly List<ScrobbleEntry> _items;

    public ScrobbleQueue(string path)
    {
        _path = path;
        try
        {
            _items = JsonSerializer.Deserialize<List<ScrobbleEntry>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _items = [];
        }
    }

    public int Count => _items.Count;

    public IReadOnlyList<ScrobbleEntry> Items => _items;

    public void Add(ScrobbleEntry e)
    {
        _items.Add(e);
        Save();
    }

    public void Replace(ScrobbleEntry old, ScrobbleEntry e)
    {
        var i = _items.IndexOf(old);
        if (i >= 0)
            _items[i] = e;
        Save();
    }

    public void Remove(ScrobbleEntry e)
    {
        _items.Remove(e);
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_items));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the queue still works in memory
        }
    }
}

/// <summary>Counts how long a track has really played and says when it should be submitted; one instance per track.</summary>
public sealed class ScrobbleTracker
{
    private TimeSpan _played;

    public ScrobbleTracker(Track track, DateTimeOffset startedAt)
    {
        Track = track;
        StartedAt = startedAt;
    }

    public Track Track { get; }
    public DateTimeOffset StartedAt { get; }
    public bool Submitted { get; private set; }

    /// <summary>All the time this play has really played, also after it counted.</summary>
    public TimeSpan Played => _played;

    /// <summary>Set once the play is in the history, to add the rest of its time there.</summary>
    public long? HistoryStart { get; set; }

    /// <summary>Adds time played while it was playing; true exactly once, when the rule is first met.</summary>
    public bool AddPlayed(TimeSpan delta)
    {
        _played += delta;
        // local plays count too (for the history here); only server ones are ever sent
        if (Submitted || !ScrobbleRules.ShouldSubmit(_played, Track.Duration))
            return false;
        Submitted = true;
        return true;
    }
}

public static class EqPresets
{
    public static readonly double[] Bands = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    public const double MaxDb = 12;

    public static readonly IReadOnlyDictionary<string, double[]> All = new Dictionary<string, double[]>
    {
        ["Flat"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["Bass boost"] = [6, 5, 4, 2, 0, 0, 0, 0, 0, 0],
        ["Treble boost"] = [0, 0, 0, 0, 0, 1, 2, 4, 5, 6],
        ["Rock"] = [4, 3, 2, 0, -1, 0, 2, 3, 4, 4],
        ["Pop"] = [-1, 1, 3, 4, 3, 0, -1, -1, 1, 2],
        ["Jazz"] = [3, 2, 1, 2, -2, -2, 0, 1, 2, 3],
        ["Classical"] = [4, 3, 2, 1, -1, -1, 0, 2, 3, 4],
        ["Vocal"] = [-2, -2, -1, 1, 4, 4, 3, 1, 0, -1],
    };

    /// <summary>Starting points for what is listened on: general shapes, not measured for any model. They only cut, to leave
    /// headroom.</summary>
    public static readonly IReadOnlyDictionary<string, double[]> Devices = new Dictionary<string, double[]>
    {
        ["Headphones"] = [0, 0, -1, -3, -4, -4, -3, -2, -1, -1],
        ["Earbuds"] = [0, -1, -2, -4, -5, -6, -5, -4, -3, -4],
        ["Laptop speakers"] = [-9, -7, -2, 0, -1, -3, -2, -1, -1, -2],
        ["Small speakers"] = [-6, -3, 0, -1, -3, -3, -3, -2, -1, -1],
    };

    /// <summary>The preset whose gains equal <paramref name="gains"/>, the person's own first, or "Custom".</summary>
    public static string NameOf(IReadOnlyList<double> gains, IReadOnlyDictionary<string, double[]>? own = null) =>
        (own ?? Enumerable.Empty<KeyValuePair<string, double[]>>()).Concat(All).Concat(Devices)
            .FirstOrDefault(p => p.Value.Length == gains.Count && p.Value.Zip(gains).All(z => Math.Abs(z.First - z.Second) < 0.05)).Key ?? "Custom";
}
