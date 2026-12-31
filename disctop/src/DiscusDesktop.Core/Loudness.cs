using System.Collections.Concurrent;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>How loud a song is: integrated loudness (ITU-R BS.1770, in LUFS), highest sample (1 = full scale) and length.</summary>
public sealed record Loudness(double Lufs, double Peak, double Seconds);

/// <summary>Measures a stereo float stream fed to it in pieces: K-weighting, 400 ms blocks every 100 ms, both gates.</summary>
public sealed class LoudnessMeter
{
    private readonly int _rate, _step; // frames in 100 ms
    private readonly Biquad[] _shelf = new Biquad[2], _high = new Biquad[2];
    private readonly List<double> _steps = []; // summed power of each 100 ms
    private double _sum, _peak;
    private int _inStep;
    private long _frames;

    public LoudnessMeter(int sampleRate)
    {
        _rate = sampleRate;
        _step = sampleRate / 10;
        for (var ch = 0; ch < 2; ch++)
        {
            var k = Math.Tan(Math.PI * 1681.974450955533 / sampleRate);
            const double q = 0.7071752369554196;
            var vh = Math.Pow(10, 3.999843853973347 / 20);
            var vb = Math.Pow(vh, 0.4996667741545416);
            var a0 = 1 + k / q + k * k;
            _shelf[ch] = new Biquad((vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0,
                2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
            k = Math.Tan(Math.PI * 38.13547087602444 / sampleRate);
            const double q2 = 0.5003270373238773;
            a0 = 1 + k / q2 + k * k;
            _high[ch] = new Biquad(1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q2 + k * k) / a0);
        }
    }

    public void Add(float[] samples, int count)
    {
        for (var i = 0; i + 1 < count; i += 2)
        {
            for (var ch = 0; ch < 2; ch++)
            {
                var s = float.IsFinite(samples[i + ch]) ? samples[i + ch] : 0; // one bad sample would stay in the filters
                _peak = Math.Max(_peak, Math.Abs(s));
                var v = _high[ch].Next(_shelf[ch].Next(s));
                _sum += v * v;
            }
            _frames++;
            if (++_inStep < _step)
                continue;
            _steps.Add(_sum);
            _sum = 0;
            _inStep = 0;
        }
    }

    /// <summary>Null for silence, or less than 400 ms of sound.</summary>
    public Loudness? Result()
    {
        var blocks = new List<double>();
        for (var i = 3; i < _steps.Count; i++)
            blocks.Add((_steps[i] + _steps[i - 1] + _steps[i - 2] + _steps[i - 3]) / (4.0 * _step));
        var loud = blocks.Where(p => Lufs(p) > -70).ToList();
        if (loud.Count == 0)
            return null;
        var gate = Lufs(loud.Average()) - 10;
        return new Loudness(Lufs(loud.Where(p => Lufs(p) > gate).Average()), _peak, _frames / (double)_rate);
    }

    private static double Lufs(double power) => -0.691 + 10 * Math.Log10(power);

    private struct Biquad(double b0, double b1, double b2, double a1, double a2)
    {
        private double _z1, _z2;

        public double Next(double x)
        {
            var y = b0 * x + _z1;
            _z1 = b1 * x - a1 * y + _z2;
            _z2 = b2 * x - a2 * y;
            return y;
        }
    }
}

/// <summary>The "Even volume" setting's arithmetic. Levels are matched to the ReplayGain 2 reference, so measured songs
/// line up with tagged ones. Nothing is boosted past its own highest sample.</summary>
public static class Levelling
{
    public const double Reference = -18; // LUFS
    public const double UnknownDb = -6; // for a song nothing is known about, until more have been measured

    /// <summary>One song on its own. <paramref name="fallbackDb"/> is used when there is neither a tag nor a measure.</summary>
    public static float Track(Track song, Loudness? measured, double fallbackDb)
    {
        var tag = song.Gain;
        var db = Finite(tag?.TrackGain) ?? Finite(tag?.AlbumGain) ?? (measured is null ? null : Reference - measured.Lufs);
        var peak = tag?.TrackPeak ?? measured?.Peak ?? tag?.AlbumPeak;
        return Linear(db ?? Math.Min(fallbackDb, 0), peak);
    }

    /// <summary>Songs of one album played in order: one gain for all of them, so their differences stay.</summary>
    public static float Album(IReadOnlyList<Track> songs, Func<Track, Loudness?> measured, double fallbackDb)
    {
        var tagged = songs.Select(s => s.Gain).FirstOrDefault(g => Finite(g?.AlbumGain) is not null);
        double power = 0, seconds = 0, peak = 0;
        var peaksKnown = true;
        foreach (var song in songs)
        {
            var m = measured(song);
            var lufs = m?.Lufs ?? (Finite(song.Gain?.TrackGain) is { } g ? Reference - g : (double?)null);
            var p = song.Gain?.TrackPeak ?? m?.Peak;
            peaksKnown &= p is > 0;
            peak = Math.Max(peak, p ?? 0);
            if (lufs is not { } l)
                continue;
            var weight = m?.Seconds ?? Math.Max(1, song.Duration.TotalSeconds);
            power += weight * Math.Pow(10, l / 10);
            seconds += weight;
        }
        var db = tagged?.AlbumGain ?? (seconds > 0 ? Reference - 10 * Math.Log10(power / seconds) : Math.Min(fallbackDb, 0));
        return Linear(db, tagged?.AlbumPeak ?? (peaksKnown ? peak : null));
    }

    private static double? Finite(double? v) => v is { } d && double.IsFinite(d) ? d : null;

    private static float Linear(double db, double? peak)
    {
        var lin = Math.Pow(10, Math.Clamp(db, ReplayGain.MinDb, ReplayGain.MaxDb) / 20);
        if (peak is > 0 and var p && double.IsFinite(p))
            return (float)Math.Min(lin, 1 / p);
        return (float)Math.Min(lin, 1); // unknown peak: never boosted
    }
}

/// <summary>Measured loudness, kept beside the settings. A file that changes size or date is measured again; a server
/// song is kept by server and id. Safe to read while the measuring thread writes.</summary>
public sealed class LoudnessCache
{
    private sealed record Entry(long Size, long Modified, Loudness? Loudness); // none: unreadable or silent, not tried again

    private readonly string _path;
    private readonly ConcurrentDictionary<string, Entry> _songs = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _medianStale = true;
    private double _median = Levelling.UnknownDb;

    public LoudnessCache(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                foreach (var (key, entry) in JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) ?? [])
                    _songs[key] = entry;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary><paramref name="key"/> is a file path or <see cref="ServerKey"/>.</summary>
    public Loudness? Get(string key) => Current(key)?.Loudness;

    /// <summary>Whether it has been measured (or has failed to be) as it is now.</summary>
    public bool Has(string key) => Current(key) is not null;

    public static string ServerKey(string? server, string id) => $"server|{server}|{id}";

    private Entry? Current(string key)
    {
        if (!_songs.TryGetValue(key, out var e))
            return null;
        if (key.StartsWith("server|", StringComparison.Ordinal))
            return e;
        var (size, modified) = Stamp(key);
        return e.Size == size && e.Modified == modified ? e : null;
    }

    private static (long, long) Stamp(string key)
    {
        if (key.StartsWith("server|", StringComparison.Ordinal))
            return (0, 0);
        var info = new FileInfo(key);
        return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : (-1, -1);
    }

    public void Put(string key, Loudness? loudness)
    {
        var (size, modified) = Stamp(key);
        if (size < 0)
            return;
        _songs[key] = new Entry(size, modified, loudness);
        _medianStale = true;
    }

    /// <summary>The middle gain of what has been measured, the best guess for a song that has not been.</summary>
    public double TypicalGain()
    {
        if (!_medianStale)
            return _median;
        _medianStale = false;
        var all = _songs.Values.Where(e => e.Loudness is not null).Select(e => Levelling.Reference - e.Loudness!.Lufs).Order().ToList();
        return _median = all.Count == 0 ? Levelling.UnknownDb : all[all.Count / 2];
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_songs.ToDictionary()));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
