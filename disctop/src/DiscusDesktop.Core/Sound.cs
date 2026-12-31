using System.Collections.Concurrent;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>Four rough measures of how a stretch of a song sounds, for songs whose tags say little.</summary>
/// <param name="Loudness">Average level in dB below full scale.</param>
/// <param name="Brightness">Octaves: log2 of the average frequency of the signal.</param>
/// <param name="Tempo">Beats a minute, 0 when no steady beat was found. Half and double count as the same.</param>
/// <param name="Punch">How uneven the level is: low for a drone, high for sharp hits.</param>
public sealed record SoundTraits(double Loudness, double Brightness, double Tempo, double Punch)
{
    private const int FramesPerSecond = 100;

    /// <summary>Measures mono samples; null when there is under five seconds or only silence.</summary>
    public static SoundTraits? Of(ReadOnlySpan<float> mono, int rate)
    {
        var hop = rate / FramesPerSecond;
        if (hop == 0 || mono.Length < rate * 5)
            return null;
        var frames = new double[mono.Length / hop];
        double total = 0, change = 0;
        for (var f = 0; f < frames.Length; f++)
        {
            double sum = 0;
            for (var i = f * hop; i < (f + 1) * hop; i++)
            {
                sum += mono[i] * (double)mono[i];
                if (i > 0)
                {
                    var d = mono[i] - (double)mono[i - 1];
                    change += d * d;
                }
            }
            total += sum;
            frames[f] = Math.Sqrt(sum / hop);
        }
        var rms = Math.Sqrt(total / (frames.Length * hop));
        if (rms < 1e-4)
            return null;
        var mean = frames.Average();
        var punch = Math.Sqrt(frames.Average(v => (v - mean) * (v - mean))) / mean;
        var frequency = Math.Sqrt(change / total) * rate / (2 * Math.PI);
        return new SoundTraits(20 * Math.Log10(rms), Math.Log2(Math.Max(frequency, 20)), TempoOf(frames), punch);
    }

    /// <summary>The beat period that the rises in level repeat at most strongly, from 60 to 180 a minute.</summary>
    private static double TempoOf(double[] frames)
    {
        var rise = new double[frames.Length];
        for (var i = 1; i < frames.Length; i++)
            rise[i] = Math.Max(0, frames[i] - frames[i - 1]);
        // spread each rise a little, so a beat that falls between two frames still lines up with the next
        var x = new double[rise.Length];
        for (var i = 1; i + 1 < rise.Length; i++)
            x[i] = (rise[i - 1] + 2 * rise[i] + rise[i + 1]) / 4;
        var mean = x.Average();
        for (var i = 0; i < x.Length; i++)
            x[i] -= mean;
        var power = x.Sum(v => v * v) / x.Length;
        if (power <= 0)
            return 0;

        double best = 0, bestLag = 0;
        for (var lag = FramesPerSecond * 60 / 180; lag <= FramesPerSecond && lag < x.Length; lag++)
        {
            double sum = 0;
            for (var i = lag; i < x.Length; i++)
                sum += x[i] * x[i - lag];
            var match = sum / (x.Length - lag) / power;
            if (match > best)
                (best, bestLag) = (match, lag);
        }
        return best < 0.15 ? 0 : 60.0 * FramesPerSecond / bestLag;
    }

    /// <summary>0 to 1.</summary>
    public double LikenessTo(SoundTraits other)
    {
        static double Near(double gap, double far) => 1 - Math.Min(Math.Abs(gap) / far, 1);
        var sum = 2 * Near(Loudness - other.Loudness, 12) + 2 * Near(Brightness - other.Brightness, 2) + Near(Punch - other.Punch, 1);
        var weight = 5.0;
        if (Tempo > 0 && other.Tempo > 0)
        {
            var octaves = Math.Abs(Math.Log2(Tempo / other.Tempo));
            sum += 2 * Near(Math.Min(octaves, Math.Abs(octaves - 1)), 0.35);
            weight += 2;
        }
        return sum / weight;
    }
}

/// <summary>The measures of the songs on this PC, kept beside the settings so each file is read once. A file that changes
/// size or date is measured again. Safe to read while the measuring thread writes.</summary>
public sealed class SoundCache
{
    private const int Now = 2; // raised when songs have to be measured again

    // no sound: unreadable or silent, not tried again
    private sealed record Entry(long Size, long Modified, SoundTraits? Sound, DjSound? Dj = null, int Version = 0);

    /// <summary>The name a song that is only on the server goes by here: it has no file, and its address holds a login.</summary>
    public static string ServerKey(string id) => "server:" + id;

    private static bool IsServer(string file) => file.StartsWith("server:", StringComparison.Ordinal);

    private readonly string _path;
    private readonly ConcurrentDictionary<string, Entry> _songs = new(StringComparer.OrdinalIgnoreCase);

    public SoundCache(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                foreach (var (file, entry) in JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) ?? [])
                    _songs[file] = entry;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    public SoundTraits? Get(string file) => _songs.GetValueOrDefault(file)?.Sound;

    /// <summary>What Auto DJ knows about the song; null when it has not been measured, or could not be.</summary>
    public DjSound? Dj(string file) => _songs.GetValueOrDefault(file)?.Dj;

    /// <summary>True when the song was tried and could not be read. Does not look at the file, so it is quick.</summary>
    public bool Unreadable(string file) => _songs.GetValueOrDefault(file) is { Version: Now, Sound: null };

    /// <summary>Whether the file as it is now has been measured (or has failed to be).</summary>
    public bool Has(string file)
    {
        if (!_songs.TryGetValue(file, out var e) || e.Version != Now)
            return false;
        if (IsServer(file))
            return true;
        var info = new FileInfo(file);
        return info.Exists && e.Size == info.Length && e.Modified == info.LastWriteTimeUtc.Ticks;
    }

    public void Put(string file, SoundTraits? sound, DjSound? dj = null)
    {
        if (IsServer(file))
        {
            _songs[file] = new Entry(0, 0, sound, dj, Now);
            return;
        }
        var info = new FileInfo(file);
        if (info.Exists)
            _songs[file] = new Entry(info.Length, info.LastWriteTimeUtc.Ticks, sound, dj, Now);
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
