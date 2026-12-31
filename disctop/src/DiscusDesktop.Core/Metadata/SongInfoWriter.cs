using System.Text;
using TagLib;
using File = System.IO.File;

namespace DiscusDesktop.Core.Metadata;

/// <summary>What to save. Null or empty parts are left as they are.</summary>
public sealed record SongChanges(string? Lyrics = null, string? FirstReleased = null, IReadOnlyList<Credit>? Credits = null, byte[]? Cover = null,
    string? Title = null, string? Artist = null, string? Album = null, string? AlbumArtist = null)
{
    public bool TouchesAudio => FirstReleased is not null || Credits is { Count: > 0 } || Cover is not null
        || Title is not null || Artist is not null || Album is not null || AlbumArtist is not null;
}

/// <summary>Dates and credits already in the file.</summary>
public sealed record SongTags(string? FirstReleased, IReadOnlyList<Credit> Credits);

/// <summary>What one save replaced, so it can be put back.</summary>
public sealed record SaveRecord(string SongPath, string? AudioBackup, string? LyricsPath, string? LyricsBackup);

/// <summary>Writes lyrics to a .lrc beside the song, and dates, credits and cover into the file's tags. Everything replaced is
/// copied under the backup folder first. Title, artist and album change only when the user corrects them (Navidrome then
/// treats the song as renamed). Release-date tags are never written.</summary>
public static class SongInfoWriter
{
    private static readonly string[] Roles = ["composer", "lyricist", "producer", "engineer", "mixer", "performer"];
    private const string Itunes = "com.apple.iTunes";

    public static SaveRecord Save(string songPath, SongChanges changes, string backupRoot)
    {
        var folder = Path.Combine(backupRoot, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(folder);
        var record = new SaveRecord(songPath, null, null, null);
        try
        {
            if (changes.TouchesAudio)
            {
                var backup = Path.Combine(folder, Path.GetFileName(songPath));
                File.Copy(songPath, backup);
                // tag a copy outside the library, check it, then swap it in: a failure leaves the song as it was
                var work = Path.Combine(folder, "work" + Path.GetExtension(songPath));
                File.Copy(songPath, work);
                try
                {
                    changes = WithAlbumArtist(songPath, changes);
                    Tag(work, changes);
                    Check(songPath, work, changes);
                    Replace(work, songPath);
                }
                finally
                {
                    File.Delete(work);
                }
                record = record with { AudioBackup = backup };
            }
            if (changes.Lyrics is { Length: > 0 } lyrics)
            {
                var lrc = Path.ChangeExtension(songPath, ".lrc");
                string? old = null;
                if (File.Exists(lrc))
                {
                    old = Path.Combine(folder, Path.GetFileName(lrc));
                    File.Copy(lrc, old);
                }
                record = record with { LyricsPath = lrc, LyricsBackup = old };
                File.WriteAllText(lrc, lyrics, new UTF8Encoding(false));
            }
        }
        catch
        {
            Undo(record);
            throw;
        }
        return record;
    }

    /// <summary>Saves several songs as one: if any fails, the ones already saved are put back.</summary>
    public static IReadOnlyList<SaveRecord> SaveAll(IEnumerable<(string Path, SongChanges Changes)> songs, string backupRoot)
    {
        var done = new List<SaveRecord>();
        try
        {
            foreach (var (path, changes) in songs)
                done.Add(Save(path, changes, backupRoot));
        }
        catch (Exception ex)
        {
            UndoAll(done);
            var name = songs.ElementAtOrDefault(done.Count).Path;
            throw new IOException($"{System.IO.Path.GetFileName(name)}: {ex.Message}", ex);
        }
        return done;
    }

    public static void UndoAll(IEnumerable<SaveRecord> records)
    {
        foreach (var record in records.Reverse())
            Undo(record);
    }

    /// <summary>An album artist that only repeats the artist follows the correction.</summary>
    private static SongChanges WithAlbumArtist(string path, SongChanges changes)
    {
        if (changes.Artist is null || changes.AlbumArtist is not null)
            return changes;
        using var file = TagLib.File.Create(path);
        return file.Tag.AlbumArtists.Length > 0 && file.Tag.AlbumArtists.SequenceEqual(file.Tag.Performers)
            ? changes with { AlbumArtist = changes.Artist }
            : changes;
    }

    public static void Undo(SaveRecord record)
    {
        if (record.AudioBackup is not null)
            Replace(record.AudioBackup, record.SongPath);
        if (record.LyricsBackup is not null)
            Replace(record.LyricsBackup, record.LyricsPath!);
        else if (record.LyricsPath is not null && File.Exists(record.LyricsPath))
            File.Delete(record.LyricsPath);
    }

    /// <summary>Copies beside the target and renames over it, so the target is never half written. The new time stamp is what
    /// makes Syncthing and Navidrome notice.</summary>
    internal static void Replace(string source, string target)
    {
        var temp = target + ".discus-tmp";
        try
        {
            File.Copy(source, temp, true);
            File.SetLastWriteTimeUtc(temp, DateTime.UtcNow);
            File.Move(temp, target, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static void Check(string original, string tagged, SongChanges changes)
    {
        using var a = TagLib.File.Create(original);
        using var b = TagLib.File.Create(tagged);
        if (Math.Abs((a.Properties.Duration - b.Properties.Duration).TotalSeconds) > 0.5 || Kept(a.Tag, changes) != Kept(b.Tag, changes)
            || changes.Title is { } title && b.Tag.Title != title || changes.Artist is { } artist && Local.LocalLibraryScanner.Credit(b, b.Tag.Performers) != artist
            || changes.Album is { } album && b.Tag.Album != album
            || b.Tag.Pictures.Length < a.Tag.Pictures.Length)
            throw new IOException("The tagged copy did not match the song, so nothing was changed.");
    }

    /// <summary>The tags a save must never change.</summary>
    private static string Kept(Tag t, SongChanges c) => string.Join("\u001f", c.Title is null ? t.Title : "", c.Album is null ? t.Album : "",
        c.Artist is null ? string.Join(";", t.Performers) : "", c.AlbumArtist is null ? string.Join(";", t.AlbumArtists) : "",
        string.Join(";", t.Genres), t.Track, t.TrackCount, t.Disc, t.DiscCount, t.Year, t.Comment, t.Lyrics,
        t.ReplayGainTrackGain, t.ReplayGainAlbumGain);

    private static void Tag(string path, SongChanges changes)
    {
        using var file = TagLib.File.Create(path);
        // TagLib# cuts an ID3 2.3 involved-people list down to its first word when it saves
        if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: 3 } old && old.GetFrames().Any(f => f.FrameId.ToString() == "IPLS"))
            throw new IOException("This file has an older contributor list that a save would damage, so nothing was changed.");
        var byRole = (changes.Credits ?? []).GroupBy(c => c.Role).ToDictionary(g => g.Key, g => g.Select(c => c.ToString()).Distinct().ToArray());
        foreach (var role in Roles)
            if (byRole.TryGetValue(role, out var names))
                Set(file, role, names);
        if (changes.FirstReleased is { Length: > 0 } date)
            Set(file, "originaldate", [date]);
        // one value each, as typed: splitting would make an ID3 2.3 file join them with "/"
        if (changes.Title is { } title)
            file.Tag.Title = title;
        if (changes.Artist is { } artist)
            file.Tag.Performers = [artist];
        if (changes.Album is { } album)
            file.Tag.Album = album;
        if (changes.AlbumArtist is { } albumArtist)
            file.Tag.AlbumArtists = [albumArtist];
        if (changes.Cover is { } image)
        {
            var cover = new Picture(new ByteVector(image))
            {
                Type = PictureType.FrontCover,
                MimeType = image is [0x89, 0x50, ..] ? "image/png" : "image/jpeg",
            };
            // first place is the one shown; the file's other pictures stay (the first old one is the cover being replaced)
            var others = file.Tag.Pictures.Skip(1).Where(p => p.Type != PictureType.FrontCover);
            file.Tag.Pictures = [cover, .. others];
        }
        KeepDateFrames(file, path);
        file.Save();
    }

    /// <summary>TagLib# rewrites ID3 2.3 dates when it saves and can swap day and month, so the file's own date frames are put back.</summary>
    private static void KeepDateFrames(TagLib.File file, string path)
    {
        if (file.GetTag(TagTypes.Id3v2) is not TagLib.Id3v2.Tag { Version: 3 } id3)
            return;
        var frames = RawFrames(path, "TYER", "TDAT", "TIME");
        if (frames.Count == 0)
            return;
        id3.RemoveFrames("TDRC");
        foreach (var (id, data) in frames)
            id3.AddFrame(new TagLib.Id3v2.UnknownFrame(Id(id), new ByteVector(data)));
    }

    /// <summary>The bytes of the named frames in the ID3 2.3 tag at the start of a file (MP3).</summary>
    internal static List<(string Id, byte[] Data)> RawFrames(string path, params string[] wanted)
    {
        var found = new List<(string, byte[])>();
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        var head = reader.ReadBytes(10);
        if (head.Length < 10 || head[0] != 'I' || head[1] != 'D' || head[2] != '3' || head[3] != 3)
            return found;
        var end = 10 + (head[6] << 21 | head[7] << 14 | head[8] << 7 | head[9]);
        while (stream.Position + 10 <= end)
        {
            var frame = reader.ReadBytes(10);
            var size = frame[4] << 24 | frame[5] << 16 | frame[6] << 8 | frame[7];
            if (frame[0] == 0 || size <= 0 || size > end - stream.Position)
                break;
            var data = reader.ReadBytes(size);
            var id = Encoding.ASCII.GetString(frame, 0, 4);
            if (wanted.Contains(id))
                found.Add((id, data));
        }
        return found;
    }

    private static ByteVector Id(string id) => new(Encoding.ASCII.GetBytes(id));

    private static void Set(TagLib.File file, string name, string[] values)
    {
        if (name == "composer")
        {
            file.Tag.Composers = values;
            return;
        }
        var upper = name.ToUpperInvariant();
        if (file is TagLib.Mpeg4.File)
        {
            ((TagLib.Mpeg4.AppleTag)file.GetTag(TagTypes.Apple, true)).SetDashBox(Itunes, name, string.Join("; ", values));
        }
        else if (file.GetTag(TagTypes.Xiph, true) is TagLib.Ogg.XiphComment xiph)
        {
            xiph.SetField(upper, values);
        }
        else if (file.GetTag(TagTypes.Id3v2, true) is TagLib.Id3v2.Tag id3)
        {
            var frame = TagLib.Id3v2.UserTextInformationFrame.Get(id3, name, true);
            frame.Text = [string.Join("; ", values)];
        }
        else
        {
            throw new IOException($"This file type cannot hold {name} tags, so nothing was changed.");
        }
    }

    private static string[] Frame(TagLib.Id3v2.Tag id3, string id) =>
        TagLib.Id3v2.TextInformationFrame.Get(id3, Id(id), false)?.Text ?? [];

    /// <summary>The title tag as the file has it; null when blank or unreadable.</summary>
    public static string? ReadTitle(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            return file.Tag.Title;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CorruptFileException or UnsupportedFormatException)
        {
            return null;
        }
    }

    public static SongTags Read(string path)
    {
        using var file = TagLib.File.Create(path);
        var credits = new List<Credit>();
        foreach (var role in Roles)
            credits.AddRange(Get(file, role).Select(v => new Credit(role, v)));
        return new SongTags(Get(file, "originaldate").FirstOrDefault(), credits);
    }

    private static IEnumerable<string> Get(TagLib.File file, string name)
    {
        if (name == "composer")
            return file.Tag.Composers;
        string[] values = [];
        if (file is TagLib.Mpeg4.File)
        {
            if (file.GetTag(TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple && apple.GetDashBox(Itunes, name) is { } box)
                values = [box];
        }
        else if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
        {
            values = xiph.GetField(name.ToUpperInvariant());
        }
        else if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
        {
            values = TagSheet.Txxx(id3, name).FirstOrDefault()?.Text ?? [];
            // what other taggers write instead
            if (values.Length == 0 && name == "originaldate")
                values = [.. Frame(id3, "TDOR"), .. Frame(id3, "TORY")];
            if (values.Length == 0 && name == "lyricist")
                values = Frame(id3, "TEXT");
        }
        return values.Where(v => v.Length > 0).SelectMany(v => v.Split("; ", StringSplitOptions.RemoveEmptyEntries));
    }
}
