namespace DiscusDesktop.Core;

public enum BurnMode
{
    AudioCd,
    DataCd,
}

public enum BurnPhase
{
    Idle,
    Verifying,
    Writing,
    Finalizing,
    Complete,
    Failed,
}

public sealed record BurnTrack(Track Track, string? LocalPath, long FileBytes);

/// <summary>Pure planning, capacity, and filename logic for burning Audio CDs and Data CDs.</summary>
public static class DiscBurnPlan
{
    public const int AudioSectorBytes = 2352;
    public const int AudioSampleRate = 44100;
    public const int AudioChannels = 2;
    public const int AudioBits = 16;
    public const int AudioBytesPerSecond = 176400;
    public const int Cd74Seconds = 4440;
    public const int Cd80Seconds = 4800;
    public const long DataCdBytes = 700L * 1024 * 1024;

    private const int MaxJolietFileNameLength = 64;

    private static readonly HashSet<char> InvalidChars = BuildInvalidChars();

    private static HashSet<char> BuildInvalidChars()
    {
        var set = new HashSet<char>(Path.GetInvalidFileNameChars());
        foreach (var c in new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|', ';' })
            set.Add(c);
        return set;
    }

    /// <summary>Rounds <paramref name="pcmBytes"/> up to the nearest multiple of <see cref="AudioSectorBytes"/> (2352 bytes).</summary>
    public static long PadToAudioSector(long pcmBytes)
    {
        if (pcmBytes <= 0)
            return 0;
        var rem = pcmBytes % AudioSectorBytes;
        return rem == 0 ? pcmBytes : pcmBytes + (AudioSectorBytes - rem);
    }

    /// <summary>Total audio duration in seconds across all <paramref name="tracks"/>.</summary>
    public static double AudioSeconds(IReadOnlyList<BurnTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        double total = 0;
        for (var i = 0; i < tracks.Count; i++)
        {
            var seconds = tracks[i].Track.Duration.TotalSeconds;
            if (seconds > 0)
                total += seconds;
        }
        return total;
    }

    /// <summary>Total file size in bytes across all <paramref name="tracks"/>.</summary>
    public static long DataBytes(IReadOnlyList<BurnTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        long total = 0;
        for (var i = 0; i < tracks.Count; i++)
        {
            var bytes = tracks[i].FileBytes;
            if (bytes > 0)
                total += bytes;
        }
        return total;
    }

    /// <summary>Returns whether <paramref name="tracks"/> fit within <paramref name="capacitySecondsOrBytes"/> for the given <paramref name="mode"/>.</summary>
    public static bool Fits(BurnMode mode, IReadOnlyList<BurnTrack> tracks, double capacitySecondsOrBytes)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (capacitySecondsOrBytes < 0)
            return false;
        return mode switch
        {
            BurnMode.AudioCd => AudioSeconds(tracks) <= capacitySecondsOrBytes,
            BurnMode.DataCd => DataBytes(tracks) <= capacitySecondsOrBytes,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    /// <summary>Generates collision-free, ISO9660/Joliet-safe filenames in the form <c>01 - Artist - Title.ext</c>.</summary>
    public static IReadOnlyList<string> UniqueDataNames(IReadOnlyList<BurnTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(tracks.Count);
        var digits = tracks.Count >= 100 ? "D3" : "D2";

        for (var i = 0; i < tracks.Count; i++)
        {
            var bt = tracks[i];
            var index = (i + 1).ToString(digits);
            var artist = SanitizeSegment(bt.Track.Artist, "Unknown Artist");
            var title = SanitizeSegment(bt.Track.Title, "Track");
            var ext = SanitizeExtension(bt.LocalPath);

            var baseName = $"{index} - {artist} - {title}";
            var candidate = TruncateForJoliet(baseName, ext, suffix: "");
            var n = 2;
            while (!used.Add(candidate))
            {
                candidate = TruncateForJoliet(baseName, ext, $" ({n})");
                n++;
            }

            result.Add(candidate);
        }

        return result;
    }

    private static string SanitizeSegment(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        Span<char> buf = value.Length <= 256 ? stackalloc char[value.Length] : new char[value.Length];
        var len = 0;
        var prevSpace = false;

        foreach (var ch in value)
        {
            var clean = ch < 32 || InvalidChars.Contains(ch) ? '_' : ch;
            if (char.IsWhiteSpace(clean))
            {
                if (!prevSpace && len > 0)
                {
                    buf[len++] = ' ';
                    prevSpace = true;
                }
            }
            else
            {
                buf[len++] = clean;
                prevSpace = false;
            }
        }

        var trimmed = new string(buf[..len]).Trim(' ', '.');
        return trimmed.Length == 0 ? fallback : trimmed;
    }

    private static string SanitizeExtension(string? localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath))
            return "";

        var ext = Path.GetExtension(localPath);
        if (string.IsNullOrEmpty(ext))
            return "";

        var chars = new List<char>(ext.Length);
        foreach (var ch in ext)
        {
            if (ch >= 32 && !InvalidChars.Contains(ch) && !char.IsWhiteSpace(ch))
                chars.Add(ch);
        }
        return chars.Count > 1 && chars[0] == '.' ? new string(chars.ToArray()) : "";
    }

    private static string TruncateForJoliet(string baseName, string ext, string suffix)
    {
        var maxBase = MaxJolietFileNameLength - ext.Length - suffix.Length;
        if (maxBase < 1)
            maxBase = 1;

        var trimmedBase = baseName.Length > maxBase ? baseName[..maxBase].TrimEnd(' ', '.') : baseName;
        if (trimmedBase.Length == 0)
            trimmedBase = "track";

        return string.Concat(trimmedBase, suffix, ext);
    }

    /// <summary>Maps a burn/rip stage description and progress fraction to a discrete visual phase.</summary>
    public static BurnPhase ClassifyPhase(string? stage, double fraction)
    {
        if (!string.IsNullOrWhiteSpace(stage))
        {
            if (stage.Contains("fail", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("error", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("cancel", StringComparison.OrdinalIgnoreCase))
                return BurnPhase.Failed;

            if (stage.Contains("complete", StringComparison.OrdinalIgnoreCase)
                || stage.Equals("Done", StringComparison.OrdinalIgnoreCase))
                return BurnPhase.Complete;
        }

        if (fraction >= 1.0)
            return BurnPhase.Complete;

        if (!string.IsNullOrWhiteSpace(stage))
        {
            if (stage.Contains("finaliz", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("eject", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("scanning", StringComparison.OrdinalIgnoreCase))
                return BurnPhase.Finalizing;

            if (stage.Contains("verif", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("prepar", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("decod", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("stag", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("creat", StringComparison.OrdinalIgnoreCase))
                return BurnPhase.Verifying;

            if (stage.Contains("burn", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("writ", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("ripp", StringComparison.OrdinalIgnoreCase)
                || stage.Contains("extract", StringComparison.OrdinalIgnoreCase))
                return BurnPhase.Writing;
        }

        if (fraction >= 0.90)
            return BurnPhase.Finalizing;
        if (fraction >= 0.45)
            return BurnPhase.Writing;
        return BurnPhase.Verifying;
    }

    /// <summary>Converts a 0..1 progress fraction into a WPF-safe arc sweep angle (0..359.99 degrees).</summary>
    public static double ArcSweepDegrees(double fraction) =>
        Math.Clamp(fraction, 0.0, 1.0) * 359.99;

    /// <summary>Computes a point on a circle starting at 12 o'clock (0 degrees) moving clockwise.</summary>
    public static (double X, double Y) ArcPoint(double centerX, double centerY, double radius, double angleDegrees)
    {
        var rad = (angleDegrees - 90.0) * (Math.PI / 180.0);
        return (centerX + radius * Math.Cos(rad), centerY + radius * Math.Sin(rad));
    }
}
