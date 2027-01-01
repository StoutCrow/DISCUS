using System.Globalization;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>What a file can be turned into.</summary>
public sealed record ConvertTarget(string Name, string Extension, bool Video, string[] Options);

/// <summary>Format converting with the FFmpeg already on the computer. Pure sums; the app runs the program.</summary>
public static partial class Converter
{
    // the first video stream that is a cover picture, not a film: kept where the format has room for one
    private static readonly string[] Cover = ["-map", "0:a:0", "-map", "0:disp:attached_pic?", "-c:v", "copy", "-disposition:v", "attached_pic"];
    private static readonly string[] SoundOnly = ["-map", "0:a:0", "-vn"];
    private static readonly string[] Picture =
        ["-map", "0:V:0", "-map", "0:a?", "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"];

    public static IReadOnlyList<ConvertTarget> Targets { get; } =
    [
        new("FLAC (lossless)", ".flac", false, [.. Cover, "-c:a", "flac"]),
        new("MP3 320k", ".mp3", false, [.. Cover, "-c:a", "libmp3lame", "-b:a", "320k", "-id3v2_version", "3"]),
        new("AAC 256k (.m4a)", ".m4a", false, [.. Cover, "-c:a", "aac", "-b:a", "256k"]),
        new("Opus 160k", ".opus", false, [.. SoundOnly, "-c:a", "libopus", "-b:a", "160k"]),
        new("WAV", ".wav", false, [.. SoundOnly, "-c:a", "pcm_s24le"]),
        new("MP4, H.264 (plays anywhere)", ".mp4", true, [.. Picture, "-c:v", "libx264", "-crf", "20"]),
        new("MP4, H.265 (smaller, slower)", ".mp4", true, [.. Picture, "-c:v", "libx265", "-crf", "24", "-tag:v", "hvc1"]),
        new("MKV, no re-encoding (instant)", ".mkv", true, ["-map", "0", "-c", "copy"]),
    ];

    /// <summary>The whole command line. It never overwrites, and reads only files on this computer.</summary>
    public static IReadOnlyList<string> Arguments(string input, string output, ConvertTarget target) =>
        ["-hide_banner", "-nostdin", "-n", "-protocol_whitelist", "file,pipe", "-i", input,
         .. target.Options, "-map_metadata", "0", "-progress", "pipe:1", "-nostats", output];

    /// <summary>A name in <paramref name="folder"/> that nothing has yet: "Song.mp3", then "Song (2).mp3".</summary>
    public static string OutputPath(string input, string folder, string extension, Func<string, bool> exists)
    {
        var name = Path.GetFileNameWithoutExtension(input);
        var path = Path.Combine(folder, name + extension);
        for (var n = 2; exists(path); n++)
            path = Path.Combine(folder, $"{name} ({n}){extension}");
        return path;
    }

    /// <summary>The length of the source, from the "Duration:" line FFmpeg writes about it; null for other lines.</summary>
    public static double? Duration(string line) =>
        DurationLine().Match(line) is { Success: true } m && TimeSpan.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var length)
            ? length.TotalSeconds : null;

    /// <summary>How far along, 0 to 1, from a "-progress" line; null for other lines.</summary>
    public static double? Progress(string line, double duration) =>
        duration > 0 && line.StartsWith("out_time_us=", StringComparison.Ordinal)
            && long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var done)
            ? Math.Clamp(done / 1e6 / duration, 0, 1) : null;

    /// <summary>The first <paramref name="program"/> in the folders of a PATH value.</summary>
    public static string? Find(string program, string? path, Func<string, bool> exists) =>
        (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, program)).FirstOrDefault(exists);

    [GeneratedRegex(@"^\s*Duration: (\d+:\d\d:\d\d(\.\d+)?)")]
    private static partial Regex DurationLine();
}
