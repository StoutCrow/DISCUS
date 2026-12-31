using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>What to change in one song. Lyrics: null leaves them, "" takes them out, anything else goes to the .lrc beside the song.</summary>
public sealed record SongEdit(string Path, IReadOnlyDictionary<string, string> Values, CoverEdit? Cover = null, string? Lyrics = null)
{
    public bool TouchesAudio => Values.Count > 0 || Cover is not null || Lyrics is { Length: 0 };
}

/// <summary>How one song went; no error means it is done.</summary>
public sealed record EditResult(string Path, string? Error);

/// <summary>A favorite or rating as it was before a save, to put back with it: "server" or "local" and the song's id there.</summary>
public sealed record MarkBefore(string Source, string Id, string Title, string Key, string Value);

/// <summary>A save that can be undone.</summary>
public sealed record EditBatch(string Folder, DateTime When, int Songs);

/// <summary>Saves edits to many songs, each on its own: one that fails is reported and left as it was, the rest go on. What was replaced is
/// kept so that a whole save can be undone, also after a restart. Only the tag part of a file is kept, not a copy of the sound.</summary>
public sealed class EditHistory(string root)
{
    private const string Journal = "edits.jsonl";
    private const int Keep = 20; // saves that can still be undone

    /// <summary>The song before: its first and last bytes (Head, Tail) around the sound, which stays in the song itself; or a whole copy.</summary>
    private sealed record Entry(string Path, string? Backup, long Head, long MiddleStart, long MiddleLength, string? Before, string? After,
        string? Lyrics, string? LyricsBackup, string? LyricsAfter, MarkBefore? Mark = null);

    // ---- saving ----

    /// <param name="progress">Songs done so far, called from the working thread.</param>
    /// <param name="ct">Stops after the song under way; what is saved stays saved and can be undone.</param>
    /// <param name="marks">Favorites and ratings the caller has changed as part of this save, as they were.</param>
    public IReadOnlyList<EditResult> Save(IReadOnlyList<SongEdit> edits, Action<int>? progress = null, CancellationToken ct = default, IReadOnlyList<MarkBefore>? marks = null)
    {
        var folder = System.IO.Path.Combine(root, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}");
        Directory.CreateDirectory(folder);
        foreach (var mark in marks ?? [])
            File.AppendAllText(System.IO.Path.Combine(folder, Journal), JsonSerializer.Serialize(new Entry("", null, 0, 0, 0, null, null, null, null, null, mark)) + "\n");
        var results = new List<EditResult>();
        for (var i = 0; i < edits.Count && !ct.IsCancellationRequested; i++)
        {
            string? error = null;
            try
            {
                SaveOne(edits[i], folder, i);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = Explain(ex);
            }
            catch (Exception ex) // TagLib# throws all sorts on a damaged file
            {
                error = $"This file could not be read or saved. ({ex.Message})";
            }
            results.Add(new EditResult(edits[i].Path, error));
            progress?.Invoke(results.Count);
        }
        if (!File.Exists(System.IO.Path.Combine(folder, Journal)))
            Directory.Delete(folder, true);
        Tidy();
        return results;
    }

    private const int SharingViolation = unchecked((int)0x80070020);

    private static string Explain(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => "The file is no longer there.",
        { HResult: SharingViolation } => "The file is in use. If this song is playing, press Stop and try again.",
        UnauthorizedAccessException => "The file is in use or read-only. If this song is playing, press Stop and try again.",
        _ => ex.Message,
    };

    private static void SaveOne(SongEdit edit, string folder, int number)
    {
        var path = edit.Path;
        var lrc = System.IO.Path.ChangeExtension(path, ".lrc");
        var entry = new Entry(path, null, 0, 0, 0, null, null, null, null, null);
        if (edit.Lyrics is { } typed && HasWordTimes(path) && LrcParser.Parse(typed) is not { HasWords: true })
            throw new IOException("Its lyrics are timed word by word, and these are not, so they were kept. Nothing was changed.");
        var work = System.IO.Path.Combine(folder, $"{number}-work{System.IO.Path.GetExtension(path)}");
        try
        {
            if (edit.TouchesAudio)
            {
                File.Copy(path, work);
                File.SetAttributes(work, FileAttributes.Normal);
                TagSheet.Write(work, edit.Values, edit.Cover, edit.Lyrics is { Length: 0 });
                entry = Remember(entry, path, work, System.IO.Path.Combine(folder, $"{number}.bak"));
            }
            if (edit.Lyrics is { } lyrics && (lyrics.Length > 0 || File.Exists(lrc)))
            {
                string? old = null;
                if (File.Exists(lrc))
                    File.Copy(lrc, old = System.IO.Path.Combine(folder, $"{number}.lrc"));
                entry = entry with { Lyrics = lrc, LyricsBackup = old, LyricsAfter = lyrics.Length == 0 ? null : HashOf(new MemoryStream(Encoding.UTF8.GetBytes(lyrics))) };
            }
            // written first: if the PC stops in between, the undo still knows about this song
            File.AppendAllText(System.IO.Path.Combine(folder, Journal), JsonSerializer.Serialize(entry) + "\n");
            if (edit.TouchesAudio)
                SongInfoWriter.Replace(work, path);
            if (entry.Lyrics is not null)
            {
                if (edit.Lyrics!.Length == 0)
                    File.Delete(lrc);
                else
                    File.WriteAllText(lrc, edit.Lyrics, new UTF8Encoding(false));
            }
        }
        catch
        {
            // half done (the lyrics failed after the song was saved): back to how it was. An untouched song is left alone by this
            if (entry.Before is not null || entry.Lyrics is not null)
                try { UndoOne(entry, folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* stays in the journal for Undo */ }
            throw;
        }
        finally
        {
            File.Delete(work);
        }
    }

    private static bool HasWordTimes(string path) => LocalLyrics.Read(path) is { HasWords: true };

    private static Entry Remember(Entry entry, string path, string work, string backup)
    {
        using var before = File.OpenRead(path);
        using var after = File.OpenRead(work);
        var (hashBefore, hashAfter) = (HashOf(before), HashOf(after));
        entry = entry with { Backup = backup, Before = hashBefore, After = hashAfter };
        // the sound sits untouched between the tags: find it in both files
        var (a, b) = (Middle(path), Middle(work));
        if (a.Length > 0 && a.Length == b.Length && SameBytes(before, a.Start, after, b.Start, a.Length))
        {
            using var kept = File.Create(backup);
            CopyRange(before, 0, a.Start, kept);
            CopyRange(before, a.Start + a.Length, before.Length - a.Start - a.Length, kept);
            return entry with { Head = a.Start, MiddleStart = b.Start, MiddleLength = a.Length };
        }
        File.Copy(path, backup);
        return entry;
    }

    private static (long Start, long Length) Middle(string path)
    {
        using var file = TagLib.File.Create(path);
        var (start, end) = (file.InvariantStartPosition, file.InvariantEndPosition);
        return start >= 0 && end > start && end <= new FileInfo(path).Length ? (start, end - start) : (0, 0);
    }

    // ---- undoing ----

    /// <summary>The newest save that can be undone, or null.</summary>
    public EditBatch? Latest() => Batches().FirstOrDefault() is { } folder
        ? new EditBatch(folder, Directory.GetCreationTime(folder), Read(folder).Select(e => e.Mark?.Id ?? e.Path).Distinct().Count()) : null;

    /// <summary>The favorites and ratings of that save, for the caller to put back; ask before <see cref="Undo"/>.</summary>
    public IReadOnlyList<MarkBefore> MarksOf(EditBatch batch) => Read(batch.Folder).Select(e => e.Mark).OfType<MarkBefore>().ToList();

    /// <summary>Puts every song of that save back. A song that was changed again since is left alone and said so.</summary>
    public IReadOnlyList<EditResult> Undo(EditBatch batch, Action<int>? progress = null)
    {
        var results = new List<EditResult>();
        var left = new List<Entry>();
        foreach (var entry in Read(batch.Folder).Where(e => e.Mark is null))
        {
            string? error = null;
            try
            {
                UndoOne(entry, batch.Folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = Explain(ex);
                if (ex is not ChangedSinceException)
                    left.Add(entry); // worth another try
            }
            results.Add(new EditResult(entry.Path, error));
            progress?.Invoke(results.Count);
        }
        if (left.Count == 0)
            Directory.Delete(batch.Folder, true);
        else
            File.WriteAllLines(System.IO.Path.Combine(batch.Folder, Journal), left.Select(e => JsonSerializer.Serialize(e)));
        return results;
    }

    private sealed class ChangedSinceException() : IOException("It was changed again since, so it was left as it is.");

    private static void UndoOne(Entry entry, string folder)
    {
        if (entry.Before is not null)
        {
            string now;
            using (var stream = File.OpenRead(entry.Path))
                now = HashOf(stream);
            if (now != entry.Before) // else it is back already
            {
                if (now != entry.After)
                    throw new ChangedSinceException();
                var work = System.IO.Path.Combine(folder, $"undo-{Guid.NewGuid():N}{System.IO.Path.GetExtension(entry.Path)}");
                try
                {
                    Rebuild(entry, work);
                    SongInfoWriter.Replace(work, entry.Path);
                }
                finally
                {
                    File.Delete(work);
                }
            }
        }
        if (entry.Lyrics is not { } lrc)
            return;
        if (File.Exists(lrc))
        {
            string now;
            using (var stream = File.OpenRead(lrc))
                now = HashOf(stream);
            if (entry.LyricsAfter != now)
            {
                if (entry.LyricsBackup is not null && File.ReadAllBytes(entry.LyricsBackup).AsSpan().SequenceEqual(File.ReadAllBytes(lrc)))
                    return;
                throw new ChangedSinceException();
            }
        }
        if (entry.LyricsBackup is not null)
            SongInfoWriter.Replace(entry.LyricsBackup, lrc);
        else
            File.Delete(lrc);
    }

    private static void Rebuild(Entry entry, string work)
    {
        using (var made = File.Create(work))
        using (var kept = File.OpenRead(entry.Backup!))
        {
            if (entry.MiddleLength == 0)
                kept.CopyTo(made);
            else
            {
                CopyRange(kept, 0, entry.Head, made);
                using (var song = File.OpenRead(entry.Path))
                    CopyRange(song, entry.MiddleStart, entry.MiddleLength, made);
                CopyRange(kept, entry.Head, kept.Length - entry.Head, made);
            }
        }
        using var check = File.OpenRead(work);
        if (HashOf(check) != entry.Before)
            throw new IOException("The kept copy is damaged, so the song was left as it is.");
    }

    // ---- the folders ----

    private IEnumerable<string> Batches() => !Directory.Exists(root) ? [] : Directory.EnumerateDirectories(root)
        .Where(f => File.Exists(System.IO.Path.Combine(f, Journal))).OrderByDescending(System.IO.Path.GetFileName, StringComparer.Ordinal);

    private static List<Entry> Read(string folder)
    {
        var entries = new List<Entry>();
        foreach (var line in File.ReadLines(System.IO.Path.Combine(folder, Journal)))
            try
            {
                if (JsonSerializer.Deserialize<Entry>(line) is { } entry)
                    entries.Add(entry);
            }
            catch (JsonException)
            {
                // a line cut off when the PC stopped: that song had not been touched yet
            }
        return entries;
    }

    private void Tidy()
    {
        foreach (var old in Batches().Skip(Keep).ToList())
            try
            {
                Directory.Delete(old, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // next time
            }
    }

    // ---- bytes ----

    private static string HashOf(Stream stream)
    {
        stream.Position = 0;
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void CopyRange(Stream from, long start, long length, Stream to)
    {
        from.Position = start;
        var buffer = new byte[81920];
        while (length > 0)
        {
            var read = from.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (read == 0)
                throw new EndOfStreamException();
            to.Write(buffer, 0, read);
            length -= read;
        }
    }

    private static bool SameBytes(Stream a, long startA, Stream b, long startB, long length)
    {
        (a.Position, b.Position) = (startA, startB);
        var (x, y) = (new byte[81920], new byte[81920]);
        while (length > 0)
        {
            var size = (int)Math.Min(x.Length, length);
            if (a.ReadAtLeast(x.AsSpan(0, size), size, false) != size || b.ReadAtLeast(y.AsSpan(0, size), size, false) != size
                || !x.AsSpan(0, size).SequenceEqual(y.AsSpan(0, size)))
                return false;
            length -= size;
        }
        return true;
    }
}
