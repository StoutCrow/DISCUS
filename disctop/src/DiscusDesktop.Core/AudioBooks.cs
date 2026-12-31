using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

public sealed record AudioPart(string Path, double Seconds);

public sealed record AudioChapter(string Name, double Start);

/// <summary>An audiobook found in the folder the person chose. <paramref name="Id"/> is its place in that folder.</summary>
public sealed record AudioBook(string Id, string Title, string? By, IReadOnlyList<AudioPart> Parts, IReadOnlyList<AudioChapter> Chapters, string? Picture)
{
    public double Seconds { get; } = Parts.Sum(p => p.Seconds);

    /// <summary>The file, and the place in it, that is this far into the book.</summary>
    public (int Part, double At) Find(double seconds)
    {
        seconds = Math.Clamp(seconds, 0, Seconds);
        for (var i = 0; i < Parts.Count - 1; i++)
        {
            if (seconds < Parts[i].Seconds)
                return (i, seconds);
            seconds -= Parts[i].Seconds;
        }
        return (Parts.Count - 1, seconds);
    }

    public double StartOf(int part) => Parts.Take(part).Sum(p => p.Seconds);

    public int ChapterAt(double seconds)
    {
        var at = 0;
        for (var i = 0; i < Chapters.Count && Chapters[i].Start <= seconds + 0.5; i++)
            at = i;
        return at;
    }

    /// <summary>Whether a place in a reading of this length is a place in this one (docs/owned-discs.md, "How far a book is").</summary>
    public bool SameLength(double length) => Math.Abs(length - Seconds) <= Math.Max(60, Seconds / 100);
}

/// <summary>Finds the audiobooks in a folder. Nothing in it is changed.</summary>
public static partial class AudioBooks
{
    private static readonly HashSet<string> Sound = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4a", ".m4b", ".flac", ".ogg", ".opus", ".wma", ".wav" };

    /// <summary>One .m4b is a book, and so is a folder of other sound files, with its "CD 1", "CD 2" folders. Files straight in
    /// <paramref name="root"/> are a book each. Throws an IOException when the folder is not there.</summary>
    public static IReadOnlyList<AudioBook> Find(string root, BookCovers? covers = null, CancellationToken ct = default)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"The audiobook folder {root} is not there.");
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var files = Directory.EnumerateFiles(root, "*", options).Where(f => Sound.Contains(Path.GetExtension(f)) && !Path.GetFileName(f).StartsWith('.'));
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string BookOf(string file)
        {
            var folder = Path.GetDirectoryName(file)!;
            if (Path.GetExtension(file).Equals(".m4b", StringComparison.OrdinalIgnoreCase) || folder.Equals(full, StringComparison.OrdinalIgnoreCase))
                return file;
            var up = Path.GetDirectoryName(folder)!;
            return DiscFolder().IsMatch(Path.GetFileName(folder)) && !up.Equals(full, StringComparison.OrdinalIgnoreCase) ? up : folder;
        }
        var books = new List<AudioBook>();
        foreach (var group in files.Select(Path.GetFullPath).GroupBy(BookOf, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (Read(full, group.Key, group.ToList(), covers) is { } book)
                books.Add(book);
        }
        return books.OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static AudioBook? Read(string root, string at, List<string> files, BookCovers? covers)
    {
        var parts = new List<(string Path, string Folder, uint Disc, uint Track, double Seconds, string? Name)>();
        string? title = null, by = null;
        byte[]? picture = null;
        foreach (var file in files.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
        {
            try
            {
                using var tagged = TagLib.File.Create(file);
                var tag = tagged.Tag;
                if (tagged.Properties.Duration <= TimeSpan.Zero)
                    continue;
                title ??= Said(tag.Album);
                by ??= Said(string.Join(", ", tag.AlbumArtists)) ?? Said(string.Join(", ", tag.Performers));
                picture ??= tag.Pictures.FirstOrDefault()?.Data?.Data;
                parts.Add((file, Path.GetDirectoryName(file)!, tag.Disc, tag.Track, tagged.Properties.Duration.TotalSeconds, Said(tag.Title)));
            }
            catch (Exception)
            {
                // a damaged file is no part of the book; TagLib throws nearly anything at one
            }
        }
        if (parts.Count == 0)
            return null;
        // folders "CD 1" and "CD 2" count when the tags do not say the disc
        var inOrder = parts.OrderBy(p => p.Disc).ThenBy(p => p.Folder, Natural).ThenBy(p => p.Track).ThenBy(p => p.Path, Natural).ToList();
        var chapters = new List<AudioChapter>();
        if (inOrder.Count == 1)
            chapters = Chapters(inOrder[0].Path).Where(c => c.Start < inOrder[0].Seconds).ToList();
        else
        {
            var start = 0.0;
            foreach (var part in inOrder)
            {
                chapters.Add(new AudioChapter(part.Name ?? Path.GetFileNameWithoutExtension(part.Path), start));
                start += part.Seconds;
            }
        }
        var id = Path.GetRelativePath(root, at).Replace('\\', '/');
        return new AudioBook(id, title ?? (File.Exists(at) ? Path.GetFileNameWithoutExtension(at) : Path.GetFileName(at)), by,
            inOrder.Select(p => new AudioPart(p.Path, p.Seconds)).ToList(), chapters.Count > 1 ? chapters : [], Picture(id, picture, covers));
    }

    private static string? Said(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Picture(string id, byte[]? picture, BookCovers? covers)
    {
        if (picture is not { Length: > 0 } || covers is null)
            return null;
        // named after the picture too, so another one in the file is seen
        var name = "own-" + Convert.ToHexString(SHA256.HashData([.. Encoding.UTF8.GetBytes(id), .. picture]))[..16];
        try
        {
            return covers.Kept(name) ?? covers.Keep(name, picture);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^(cd|dis[ck]|part|side)\s*[-_.]?\s*\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex DiscFolder();

    /// <summary>"2" before "10".</summary>
    private static readonly IComparer<string> Natural = Comparer<string>.Create((a, b) =>
        string.Compare(Digits().Replace(a, m => m.Value.PadLeft(12, '0')), Digits().Replace(b, m => m.Value.PadLeft(12, '0')), StringComparison.CurrentCultureIgnoreCase));

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    // ---- chapters of an .m4b ----

    /// <summary>The chapter list most tools write (moov, udta, chpl); empty when there is none.
    /// shortcut: a book with only a QuickTime chapter track shows no chapters, read that too when one turns up.</summary>
    public static IReadOnlyList<AudioChapter> Chapters(string file)
    {
        if (Path.GetExtension(file).ToLowerInvariant() is not (".m4b" or ".m4a"))
            return [];
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var (from, to) = (0L, stream.Length);
            foreach (var name in new[] { "moov", "udta", "chpl" })
                if (Atom(stream, name, from, to) is { } atom)
                    (from, to) = atom;
                else
                    return [];
            if (to - from is < 9 or > 1024 * 1024)
                return [];
            var data = new byte[to - from];
            stream.Position = from;
            stream.ReadExactly(data);
            // version and flags (4), reserved (4 in version 1), then the number of chapters
            var at = data[0] == 1 ? 8 : 4;
            var count = data[at++];
            var found = new List<AudioChapter>();
            for (var i = 0; i < count && at + 9 <= data.Length; i++)
            {
                var start = BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(at)) / 1e7;
                var length = data[at + 8];
                at += 9;
                if (at + length > data.Length || start < 0)
                    break;
                found.Add(new AudioChapter(Said(Encoding.UTF8.GetString(data, at, length)) ?? $"Chapter {i + 1}", start));
                at += length;
            }
            return found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Where the inside of the first atom of this name is, between two places in the file.</summary>
    private static (long From, long To)? Atom(Stream stream, string name, long from, long to)
    {
        var head = new byte[16];
        while (from + 8 <= to)
        {
            stream.Position = from;
            stream.ReadExactly(head, 0, 8);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head), inside = 8;
            if (size == 1 && from + 16 <= to)
            {
                stream.ReadExactly(head, 8, 8);
                (size, inside) = (BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8)), 16);
            }
            else if (size == 0)
                size = to - from;
            if (size < inside || size > to - from)
                return null;
            if (Encoding.ASCII.GetString(head, 4, 4) == name)
                return (from + inside, from + size);
            from += size;
        }
        return null;
    }
}

/// <param name="At">When it was left there, ms since 1970 UTC.</param>
public sealed record AudioPlace(double Seconds, long At, double Speed = 1);

/// <summary>Where each audiobook was left on this PC, saved often; the shared fact is only written on a pause.</summary>
public sealed class AudioPlaces
{
    private readonly string _path;
    private readonly bool _unread;
    private readonly Dictionary<string, AudioPlace> _places;

    public AudioPlaces(string folder)
    {
        _path = Path.Combine(folder, "audiobook-places.json");
        _places = KeptJson.Read<Dictionary<string, AudioPlace>>(_path, out _unread) ?? [];
    }

    public AudioPlace? Of(AudioBook book) => _places.GetValueOrDefault(book.Id);

    /// <summary>Where to go on: here, or where another device was later, if it plays the same reading.</summary>
    public double Resume(AudioBook book, BookPlace? shared)
    {
        var here = Of(book);
        return shared is { Heard: true, Of: { } length } && book.SameLength(length) && shared.ChangedAt > (here?.At ?? 0) ? shared.Value : here?.Seconds ?? 0;
    }

    /// <summary>Throws an IOException or UnauthorizedAccessException when it cannot be saved.</summary>
    public void Keep(AudioBook book, double seconds, double speed)
    {
        if (_unread)
            throw new IOException("audiobook-places.json could not be read, so it was left as it is. Restart Disctop and try again.");
        _places[book.Id] = new AudioPlace(Math.Floor(seconds), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), speed);
        KeptJson.Write(_path, _places);
    }
}