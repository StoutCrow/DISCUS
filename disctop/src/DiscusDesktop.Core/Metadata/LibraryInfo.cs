using System.Text;
using DiscusDesktop.Core.Local;

namespace DiscusDesktop.Core.Metadata;

/// <summary>Working on many local songs: which belong to an album, which lack synced lyrics, and adding lyric files.</summary>
public static class LibraryInfo
{
    /// <summary>The songs on this PC from the same album: same album name and same album artist (or artist).</summary>
    public static IReadOnlyList<Track> AlbumOf(IEnumerable<Track> local, Track song)
    {
        var album = UnifiedLibrary.Normalize(song.Album);
        if (album.Length == 0)
            return [];
        var owner = Owner(song);
        return local.Where(t => UnifiedLibrary.Normalize(t.Album) == album && Owner(t) == owner).ToList();
    }

    private static string Owner(Track t)
    {
        try
        {
            using var file = TagLib.File.Create(t.PlaybackUri);
            return UnifiedLibrary.Normalize(file.Tag.FirstAlbumArtist ?? t.Artist);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            return UnifiedLibrary.Normalize(t.Artist);
        }
    }

    /// <summary>The recording a song can safely be matched to without asking: same title and the same length.</summary>
    public static SongMatch? Confident(IEnumerable<SongMatch> matches, Track song) => matches.FirstOrDefault(m =>
        UnifiedLibrary.Normalize(m.Title) == UnifiedLibrary.Normalize(SongInfoClient.CleanTitle(song.Title))
        && m.Length is { } l && Math.Abs((l - song.Duration).TotalSeconds) <= 3);

    private static string LyricFile(Track t) => Path.ChangeExtension(t.PlaybackUri, ".lrc");

    /// <summary>Songs with no lyric file and no synced lyrics inside, that have enough to be looked up.</summary>
    public static IReadOnlyList<Track> MissingLyrics(IEnumerable<Track> local) => local
        .Where(t => !string.IsNullOrWhiteSpace(t.Artist) && t.Duration > TimeSpan.Zero && !File.Exists(LyricFile(t)))
        .Where(t => LocalLyrics.Read(t.PlaybackUri) is not { Synced: true })
        .DistinctBy(LyricFile, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Writes a new lyric file beside the song. Never replaces one: returns null if a file is already there.</summary>
    public static (string Path, string Text)? AddLyrics(Track song, string text)
    {
        var path = LyricFile(song);
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(text);
        }
        catch (IOException) when (File.Exists(path))
        {
            return null;
        }
        return (path, text);
    }

    /// <summary>Removes the files added, leaving any that were changed since.</summary>
    public static void RemoveLyrics(IEnumerable<(string Path, string Text)> added)
    {
        foreach (var (path, text) in added)
            if (File.Exists(path) && File.ReadAllText(path) == text)
                File.Delete(path);
    }
}