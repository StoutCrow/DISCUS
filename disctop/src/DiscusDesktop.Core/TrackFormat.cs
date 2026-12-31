using System.Globalization;

namespace DiscusDesktop.Core;

/// <summary>The small format badge: the file type, then quality when it is known.</summary>
public static class TrackFormat
{
    /// <summary>"FLAC 16/44.1" for lossless, "MP3 320" for lossy; unknown parts are left out. Null without a file type.</summary>
    public static string? Badge(string? suffix, int bitDepth, int sampleRate, int kbps)
    {
        var type = (suffix ?? "").TrimStart('.').ToUpperInvariant();
        if (type.Length == 0)
            return null;
        if (type is "M4A" or "MP4")
            type = bitDepth > 0 ? "ALAC" : "AAC";
        if (type is "FLAC" or "ALAC" or "WAV" or "AIFF" or "AIF" && bitDepth > 0 && sampleRate > 0)
            return string.Create(CultureInfo.InvariantCulture, $"{type} {bitDepth}/{sampleRate / 1000.0:0.#}");
        return type is "MP3" or "AAC" or "OGG" or "OPUS" or "WMA" && kbps > 0 ? $"{type} {kbps}" : type;
    }

    /// <summary>Formats semicolon-delimited artist strings cleanly for display without mutating track metadata.</summary>
    public static string FormatDisplayArtist(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
            return "";
        if (!artist.Contains(';'))
            return artist.Trim();
        return string.Join(", ", artist.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0));
    }

    /// <summary>The badge read from a file on disk; just the type when the file cannot be read.</summary>
    public static string? FromFile(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            var p = file.Properties;
            return Badge(Path.GetExtension(path), p?.BitsPerSample ?? 0, p?.AudioSampleRate ?? 0, p?.AudioBitrate ?? 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            return Badge(Path.GetExtension(path), 0, 0, 0);
        }
    }
}
