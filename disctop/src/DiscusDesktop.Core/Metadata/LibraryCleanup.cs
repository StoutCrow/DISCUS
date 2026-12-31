using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DiscusDesktop.Core.Local;

namespace DiscusDesktop.Core.Metadata;

/// <summary>One audio file as the cleanup sees it. Tags are the file's own: a blank title stays blank here.</summary>
public sealed record SongFile(string Path, string? Title, string? Artist, string? Album, uint Track, uint Disc, string? Isrc,
    TimeSpan Length, string Codec, int Kbps, bool Lossless, long Size, DateTime Modified, bool HasCover, bool Rough = false)
{
    /// <summary>What Find song info or Find album info can fill in.</summary>
    public IReadOnlyList<string> Missing => new[]
    {
        string.IsNullOrWhiteSpace(Title) ? "title" : null,
        string.IsNullOrWhiteSpace(Artist) ? "artist" : null,
        string.IsNullOrWhiteSpace(Album) ? "album" : null,
        HasCover ? null : "cover",
    }.OfType<string>().ToList();
}

/// <summary>Copies of one song, best first, and why each one after the first matched it.</summary>
public sealed record CopyGroup(IReadOnlyList<SongFile> Files, IReadOnlyList<string> Why);

public sealed record RemovalResult(string Path, string? Error);

/// <summary>Finds second copies, weak files and missing tags in a music folder, and removes only what was chosen.</summary>
public static partial class LibraryCleanup
{
    private static readonly string[] Extensions = [".mp3", ".flac", ".m4a", ".ogg", ".opus", ".wav", ".wma"];

    private const double SameLength = 2; // seconds

    [GeneratedRegex(@"\b(live|remix(ed)?|remaster(ed)?|acoustic|demo|instrumental|unplugged|sessions?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VersionWords();

    public static IReadOnlyList<SongFile> Scan(string root, CancellationToken ct = default) =>
        // listed first, so a folder that cannot be read throws a plain IOException and not one wrapped by the parallel part
        Files(root).Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()) && !LocalLibraryScanner.IsSyncLeftover(root, f)).ToList()
            .AsParallel().AsOrdered().WithDegreeOfParallelism(4).WithCancellation(ct)
            .Select(f => Read(f, root)).OfType<SongFile>().ToList();

    /// <summary>Every file under the folder, leaving out dot folders (Syncthing keeps old versions in .stversions) and links,
    /// which would show one file twice.</summary>
    private static IEnumerable<string> Files(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder))
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                yield return file;
        foreach (var sub in Directory.EnumerateDirectories(folder))
            if (!IsHidden(Path.GetFileName(sub)) && (File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0)
                foreach (var file in Files(sub))
                    yield return file;
    }

    // an album folder can start with an ellipsis ("...baby one more time"), which hides nothing
    private static bool IsHidden(string folder) => folder.StartsWith('.') && !folder.StartsWith("...", StringComparison.Ordinal);

    private static SongFile? Read(string path, string root)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            var tag = file.Tag;
            var p = file.Properties;
            var info = new FileInfo(path);
            var length = p?.Duration ?? TimeSpan.Zero;
            var kbps = p?.AudioBitrate ?? 0;
            var rough = kbps <= 0 && length.TotalSeconds > 0;
            if (rough)
                kbps = (int)(info.Length * 8 / 1000 / length.TotalSeconds); // roughly: tags and pictures count too
            var codec = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            if (codec == "M4A")
                codec = p?.BitsPerSample > 0 ? "ALAC" : "AAC";
            return new SongFile(path, tag.Title, Local.LocalLibraryScanner.Credit(file, tag.Performers), tag.Album, tag.Track, tag.Disc, tag.ISRC, length, codec, kbps,
                codec is "FLAC" or "ALAC" or "WAV", info.Length, info.LastWriteTimeUtc,
                tag.Pictures.Length > 0 || LocalCover.Read(path, root) is not null, rough);
        }
        catch (Exception) // as the library scan does: TagLib# throws all sorts on a damaged file
        {
            return null; // unreadable: nothing is said about it, and it is never offered for removal
        }
    }

    /// <summary>A copy is the same artist, title and album at the same length, or the very same bytes. A live version, remix
    /// or remaster says so in its title or album and so does not match. The same song on another album matches only when asked.</summary>
    public static IReadOnlyList<CopyGroup> Copies(IEnumerable<SongFile> files, bool acrossAlbums = false)
    {
        var all = files.ToList();
        var hashes = all.GroupBy(f => f.Size).Where(g => g.Count() > 1).SelectMany(g => g)
            .Select(f => (f.Path, Hash: HashOf(f.Path))).Where(h => h.Hash is not null)
            .ToDictionary(h => h.Path, h => h.Hash!);
        var groups = new List<(List<SongFile> Files, List<string> Why)>();
        // only files with the same artist and title can match (identical bytes mean identical tags), so compare within those
        foreach (var bucket in all.GroupBy(f => BucketOf(f, hashes)))
        {
            var found = new List<(List<SongFile> Files, List<string> Why)>();
            // best first, so the first of a group is the one the others are measured against (lengths cannot chain)
            foreach (var file in bucket.OrderByDescending(f => f.Lossless).ThenByDescending(f => f.Kbps).ThenBy(f => f.Path.Length).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            {
                var joined = false;
                foreach (var group in found)
                    if (Why(group.Files[0], file, hashes, acrossAlbums) is { } why)
                    {
                        group.Files.Add(file);
                        group.Why.Add(why);
                        joined = true;
                        break;
                    }
                if (!joined)
                    found.Add(([file], []));
            }
            groups.AddRange(found);
        }
        return groups.Where(g => g.Files.Count > 1)
            .Select(g => new CopyGroup(g.Files, g.Why))
            .OrderBy(g => g.Files[0].Artist, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Files[0].Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string BucketOf(SongFile f, IReadOnlyDictionary<string, string> hashes)
    {
        var (artist, title) = (UnifiedLibrary.Normalize(f.Artist), UnifiedLibrary.Normalize(f.Title));
        return artist.Length > 0 && title.Length > 0 ? $"{artist}|{title}" : hashes.GetValueOrDefault(f.Path) ?? f.Path;
    }

    private static string? Why(SongFile a, SongFile b, IReadOnlyDictionary<string, string> hashes, bool acrossAlbums)
    {
        if (hashes.TryGetValue(a.Path, out var x) && hashes.TryGetValue(b.Path, out var y) && x == y)
            return "Exactly the same file";
        var (artist, title) = (UnifiedLibrary.Normalize(a.Artist), UnifiedLibrary.Normalize(a.Title));
        if (artist.Length == 0 || title.Length == 0 || artist != UnifiedLibrary.Normalize(b.Artist) || title != UnifiedLibrary.Normalize(b.Title))
            return null;
        if (a.Length <= TimeSpan.Zero || b.Length <= TimeSpan.Zero || Math.Abs((a.Length - b.Length).TotalSeconds) > SameLength)
            return null;
        if (!string.IsNullOrWhiteSpace(a.Isrc) && !string.IsNullOrWhiteSpace(b.Isrc) && !a.Isrc.Equals(b.Isrc, StringComparison.OrdinalIgnoreCase))
            return null;
        if (UnifiedLibrary.Normalize(a.Album) == UnifiedLibrary.Normalize(b.Album))
        {
            // two tracks of one album can share a name (a reprise): their numbers tell them apart
            if (a.Track > 0 && b.Track > 0 && a.Track != b.Track || a.Disc > 0 && b.Disc > 0 && a.Disc != b.Disc)
                return null;
            return UnifiedLibrary.Normalize(a.Album).Length > 0
                ? "Same artist, title, album and length"
                : "Same artist, title and length (neither has an album)";
        }
        return acrossAlbums && Versions(a.Album) == Versions(b.Album) ? "Same artist, title and length on a different album" : null;
    }

    private static string Versions(string? album) =>
        string.Join(",", VersionWords().Matches(album ?? "").Select(m => m.Value.ToLowerInvariant()).Order());

    private static string? HashOf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Lossy files below a rate that suits their codec: Opus sounds good far lower than MP3.</summary>
    public static bool IsLowQuality(SongFile f) => !f.Lossless && f.Kbps > 0 && f.Kbps < f.Codec switch
    {
        "OPUS" => 96,
        "AAC" or "OGG" => 128,
        _ => 160,
    };

    /// <summary>How a copy compares with the best one. Rates of different lossy codecs cannot be compared.</summary>
    public static string Compare(SongFile best, SongFile other) =>
        best.Lossless && !other.Lossless ? "Lower quality: the best copy is lossless"
        : !best.Lossless && !other.Lossless && best.Codec != other.Codec ? "Different format: rates cannot be compared"
        : !other.Lossless && other.Kbps < best.Kbps * 0.85 ? "Lower quality: lower bitrate"
        : "About the same quality";

    /// <summary>The local M3U playlists under the folder that list each file.</summary>
    public static ILookup<string, string> PlaylistsOf(string root) =>
        Files(root).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".m3u" or ".m3u8" && !LocalLibraryScanner.IsSyncLeftover(root, f))
            .SelectMany(list => M3u.Read(list).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(song => (Song: song, Name: Path.GetFileNameWithoutExtension(list))))
            .ToLookup(x => x.Song, x => x.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Hands each chosen file to <paramref name="recycle"/>. Refuses the lot if a group would keep no copy, and
    /// skips a file that changed since the scan or lies outside the folder. Lyric files stay: two copies can share one.</summary>
    public static IReadOnlyList<RemovalResult> Remove(string root, IReadOnlyList<CopyGroup> groups, IReadOnlySet<string> chosen, Action<string> recycle)
    {
        foreach (var group in groups)
            if (group.Files.Any(f => chosen.Contains(f.Path)) && !group.Files.Any(f => !chosen.Contains(f.Path) && Unchanged(f)))
                throw new InvalidOperationException(
                    $"Keep at least one copy of {group.Files[0].Title ?? Path.GetFileName(group.Files[0].Path)}. Nothing was removed.");

        var inside = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var results = new List<RemovalResult>();
        foreach (var file in groups.SelectMany(g => g.Files).Where(f => chosen.Contains(f.Path)))
        {
            string? error = null;
            if (!Path.GetFullPath(file.Path).StartsWith(inside, StringComparison.OrdinalIgnoreCase))
                error = "It is outside the music folder.";
            else if (!Unchanged(file))
                error = "It changed or moved since it was checked.";
            else
            {
                try
                {
                    recycle(file.Path);
                    if (File.Exists(file.Path))
                        error = "It is still there.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    error = ex.Message;
                }
            }
            results.Add(new RemovalResult(file.Path, error));
        }
        return results;
    }

    private static bool Unchanged(SongFile file)
    {
        var now = new FileInfo(file.Path);
        return now.Exists && now.Length == file.Size && now.LastWriteTimeUtc == file.Modified;
    }
}
