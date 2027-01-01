using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>One record, CD or tape: a line of the format in docs/owned-discs.md.</summary>
public sealed record OwnedDisc(string Format, string Artist, string Album, int? Year = null, string? Barcode = null,
    string? ReleaseId = null, long AddedAt = 0, long ChangedAt = 0, bool? Removed = null)
{
    /// <summary>What a newer version wrote and this one does not know; it is kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }

    [JsonIgnore]
    public string Key => KeyOf(Artist, Album);

    /// <summary>By artist and name, so a disc and the digital album are one item. A name of symbols only ("+", "÷")
    /// normalizes to nothing, so it is added as written.</summary>
    public static string KeyOf(string? artist, string album)
    {
        var name = UnifiedLibrary.Normalize(album);
        return $"{UnifiedLibrary.Normalize(artist)}|{(name.Length > 0 ? name : album.Trim())}";
    }
}

/// <summary>The discs the user owns, shared with the phone app. This PC's lines are kept in its settings folder and published
/// to the synced folder, if one is chosen; other devices' files are only read. Never written to a music file or sent to a
/// server. Not for use from several threads.</summary>
public sealed partial class OwnedDiscs
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // "+" stays "+"
    };

    private sealed record Header(string? Type, int Version, string? Device, string? Name);

    private static readonly (OwnedFormats Flag, string Word)[] Words =
        [(OwnedFormats.Record, "record"), (OwnedFormats.Cd, "cd"), (OwnedFormats.Tape, "tape")];

    private readonly string _own;
    private readonly (string Folder, string Prefix, string Type) _kind;
    private readonly string? _root;
    private readonly string _device;
    private readonly Dictionary<(string Format, string Key), OwnedDisc> _mine = [];
    private readonly Dictionary<string, List<OwnedDisc>> _others = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _unreadable;

    // marks made before discs were shared: only normalized names, so each waits for its album before it gets a line
    private readonly Dictionary<string, OwnedFormats> _old;
    private readonly long _oldMade;

    /// <param name="settingsDir">Disctop's settings folder.</param>
    /// <param name="sharedRoot">The synced folder the user chose, or null. It is never created here.</param>
    public OwnedDiscs(string settingsDir, string? sharedRoot = null) : this(settingsDir, sharedRoot, wishes: false)
    {
        Wishes = new OwnedDiscs(settingsDir, sharedRoot, wishes: true);
        _codes = new AlbumBarcodes(settingsDir, sharedRoot, _device);
        _codes.Read();
    }

    /// <summary>The wish list is the same kind of file as the owned discs, in a folder of its own (docs/wish-list.md).</summary>
    private OwnedDiscs(string settingsDir, string? sharedRoot, bool wishes)
    {
        _kind = wishes ? ("wishes", "wishes", "discus-wishes") : ("discs", "discs", "discus-discs");
        _own = Path.Combine(settingsDir, wishes ? "wished-discs.jsonl" : "owned-discs.jsonl");
        _root = string.IsNullOrWhiteSpace(sharedRoot) ? null : sharedRoot;
        _device = HistoryFiles.DeviceId(Path.Combine(settingsDir, "device-id.txt"));
        var old = Path.Combine(settingsDir, "owned-discs.json"); // never written again: an older build still reads it
        _old = wishes ? [] : KeptJson.Read<Dictionary<string, OwnedFormats>>(old, out _) ?? [];
        _oldMade = _old.Count > 0 ? new DateTimeOffset(File.GetLastWriteTimeUtc(old)).ToUnixTimeMilliseconds() : 0;
        try
        {
            if (File.Exists(_own))
            {
                var lines = File.ReadAllLines(_own, Encoding.UTF8);
                // the next save drops what cannot be read, so a damaged file is kept beside it first
                if (lines.Length > 0 && (Parse<Header>(lines[0]) is null
                        || lines.Skip(1).Any(l => !string.IsNullOrWhiteSpace(l) && Parse<OwnedDisc>(l) is null)))
                    File.Copy(_own, _own + ".bad", overwrite: true);
                foreach (var disc in Lines(lines.Skip(1)))
                    _mine[(disc.Format, disc.Key)] = disc;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unreadable = true;
        }
        Read();
    }

    private string? SharedFolder => _root is null ? null : HistoryFiles.FolderIn(_root, _kind.Folder);

    /// <summary>Reads the other devices' files again. One that cannot be read keeps what was read before.</summary>
    public void Read()
    {
        Wishes?.Read();
        _codes?.Read();
        if (SharedFolder is not { } folder)
            return;
        string[] files;
        try
        {
            if (!Directory.Exists(folder))
            {
                Publish();
                return;
            }
            files = Directory.GetFiles(folder, $"{_kind.Prefix}-*.jsonl");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        var theirs = files.Where(f => f.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(f).Contains("sync-conflict", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(f).Equals($"{_kind.Prefix}-{_device}.jsonl", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var gone in _others.Keys.Except(theirs, StringComparer.OrdinalIgnoreCase).ToList())
            _others.Remove(gone);
        foreach (var file in theirs)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                if (Parse<Header>(reader.ReadLine()) is not { Version: 1 } header || header.Type != _kind.Type)
                    continue;
                var text = new List<string>();
                while (reader.ReadLine() is { } line)
                    text.Add(line);
                _others[file] = Lines(text).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // open elsewhere: what was read before still holds
            }
        }
        Publish();
    }

    private static IEnumerable<OwnedDisc> Lines(IEnumerable<string> lines) =>
        lines.Select(Parse<OwnedDisc>).OfType<OwnedDisc>()
            .Where(d => Words.Any(w => w.Word == d.Format) && !string.IsNullOrWhiteSpace(d.Album))
            .Select(d => d.Artist is null ? d with { Artist = "" } : d);

    private static T? Parse<T>(string? line) where T : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<T>(line, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The line that counts for each disc: the last changed one; on a tie one that keeps the disc.</summary>
    private Dictionary<(string Format, string Key), OwnedDisc> Winners()
    {
        var all = _others.SelectMany(f => f.Value.Select(d => (Disc: d, File: Path.GetFileName(f.Key))))
            .Concat(_mine.Values.Select(d => (Disc: d, File: $"{_kind.Prefix}-{_device}.jsonl")));
        return all.GroupBy(x => (x.Disc.Format, x.Disc.Key)).ToDictionary(g => g.Key, g => g
            .OrderByDescending(x => x.Disc.ChangedAt).ThenBy(x => x.Disc.Removed == true)
            .ThenByDescending(x => x.File, StringComparer.OrdinalIgnoreCase).First().Disc);
    }

    /// <summary>Every disc owned, by artist and album.</summary>
    public IReadOnlyList<OwnedDisc> All() => Winners().Values.Where(d => d.Removed != true)
        .OrderBy(d => d.Artist, StringComparer.CurrentCultureIgnoreCase)
        .ThenBy(d => d.Album, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The formats owned of one album. Cheap enough for one album; use <see cref="Lookup"/> for a whole library.</summary>
    public OwnedFormats Of(LibraryGroup album) => Lookup()(album);

    public Func<LibraryGroup, OwnedFormats> Lookup()
    {
        var winners = Winners();
        return album =>
        {
            var key = OwnedDisc.KeyOf(album.Artist, album.Name);
            var old = _old.GetValueOrDefault(key);
            var owned = OwnedFormats.None;
            foreach (var (flag, word) in Words)
                if (winners.TryGetValue((word, key), out var disc) ? disc.Removed != true : old.HasFlag(flag))
                    owned |= flag;
            return owned;
        };
    }

    /// <summary>Gives the old marks of these albums their lines, under the names the library knows them by.</summary>
    public void Adopt(IEnumerable<LibraryGroup> albums)
    {
        if (_old.Count == 0 || _unreadable)
            return;
        var winners = Winners();
        var added = new List<OwnedDisc>();
        foreach (var album in albums)
        {
            var key = OwnedDisc.KeyOf(album.Artist, album.Name);
            if (!_old.TryGetValue(key, out var marked))
                continue;
            foreach (var (flag, word) in Words)
                if (marked.HasFlag(flag) && !winners.ContainsKey((word, key)) && !added.Any(d => d.Format == word && d.Key == key))
                    added.Add(new OwnedDisc(word, album.Artist ?? "", album.Name, album.Year > 0 ? album.Year : null,
                        AddedAt: _oldMade, ChangedAt: _oldMade));
        }
        if (added.Count > 0)
            Save(added);
    }

    /// <summary>Adds or takes off one format and saves. Throws when this PC's file cannot be read or written.</summary>
    public OwnedFormats Toggle(LibraryGroup album, OwnedFormats format)
    {
        var word = Words.First(w => w.Flag == format).Word;
        var disc = new OwnedDisc(word, album.Artist ?? "", album.Name, album.Year > 0 ? album.Year : null);
        if (Of(album).HasFlag(format))
            Remove(disc);
        else
            Add(disc);
        return Of(album);
    }

    /// <summary>The disc as owned now, or null.</summary>
    public OwnedDisc? Find(string format, string? artist, string album) =>
        Winners().TryGetValue((format, OwnedDisc.KeyOf(artist, album)), out var disc) && disc.Removed != true ? disc : null;

    /// <summary>Adds a disc, or changes what is known about it.</summary>
    public void Add(OwnedDisc disc) => Save([Changed(Winners(), disc, removed: false)]);

    /// <summary>Adds those not on the shelf yet, written once, and returns them.</summary>
    public IReadOnlyList<OwnedDisc> AddNew(IEnumerable<OwnedDisc> discs)
    {
        var winners = Winners();
        var added = discs.Where(d => !winners.TryGetValue((d.Format, d.Key), out var here) || here.Removed == true)
            .Select(d => Changed(winners, d, removed: false)).ToList();
        if (added.Count > 0)
            Save(added);
        return added;
    }

    /// <param name="after">The new line is at least newer than this, whatever the clocks say.</param>
    private void Add(OwnedDisc disc, long after, bool removed) => Save([Changed(Winners(), disc, removed, after: after)]);

    public void Remove(OwnedDisc disc) => Save([Changed(Winners(), disc, removed: true)]);

    /// <summary>Puts <paramref name="now"/> in place of <paramref name="was"/>: other names or another format make it
    /// another disc, so the old one is taken away.</summary>
    public void Correct(OwnedDisc was, OwnedDisc now)
    {
        var winners = Winners();
        now = now with { AddedAt = now.AddedAt > 0 ? now.AddedAt : was.AddedAt, More = now.More ?? was.More };
        if ((was.Format, was.Key) == (now.Format, now.Key))
            Save([Changed(winners, now, removed: false, exact: true)]);
        else
            Save([Changed(winners, was, removed: true), Changed(winners, now, removed: false, exact: true)]);
    }

    /// <param name="exact">A correction: a field left empty stays empty instead of being kept from before.</param>
    private static OwnedDisc Changed(Dictionary<(string Format, string Key), OwnedDisc> winners, OwnedDisc disc, bool removed,
        bool exact = false, long after = 0)
    {
        var before = winners.GetValueOrDefault((disc.Format, disc.Key));
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return disc with
        {
            Year = exact ? disc.Year : disc.Year ?? before?.Year,
            Barcode = exact ? disc.Barcode : disc.Barcode ?? before?.Barcode,
            ReleaseId = exact ? disc.ReleaseId : disc.ReleaseId ?? before?.ReleaseId,
            More = disc.More ?? before?.More,
            AddedAt = before is { Removed: not true } ? before.AddedAt : disc.AddedAt > 0 ? disc.AddedAt : now,
            ChangedAt = Math.Max(now, Math.Max(before?.ChangedAt ?? 0, after) + 1),
            Removed = removed ? true : null,
        };
    }

    private void Save(IReadOnlyList<OwnedDisc> discs)
    {
        if (_unreadable)
            throw new IOException("Your saved discs could not be read, so they were left as they are. Restart Disctop and try again.");
        var before = _mine.ToDictionary();
        foreach (var disc in discs)
            _mine[(disc.Format, disc.Key)] = disc;
        try
        {
            Write(_own, _own + ".tmp", Text(_mine.Values));
        }
        catch
        {
            _mine.Clear();
            foreach (var (key, disc) in before)
                _mine[key] = disc;
            throw;
        }
        Publish();
    }

    private string Text(IEnumerable<OwnedDisc> discs)
    {
        var text = new StringBuilder(JsonSerializer.Serialize(new Header(_kind.Type, 1, _device, "PC"), Json)).Append('\n');
        foreach (var disc in discs.OrderBy(d => d.AddedAt).ThenBy(d => d.Key, StringComparer.Ordinal))
            text.Append(JsonSerializer.Serialize(disc, Json)).Append('\n');
        return text.ToString();
    }

    private static void Write(string path, string temp, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>This PC's lines into the synced folder, when they differ from what is there.</summary>
    private void Publish()
    {
        if (SharedFolder is not { } folder || _unreadable || _mine.Count == 0 || !Directory.Exists(_root))
            return;
        try
        {
            var path = Path.Combine(folder, $"{_kind.Prefix}-{_device}.jsonl");
            var text = Text(_mine.Values);
            if (!File.Exists(path) || File.ReadAllText(path) != text)
                Write(path, Path.Combine(folder, $"~syncthing~{_kind.Prefix}-{_device}.tmp"), text); // a name Syncthing leaves alone
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder is away or the file open: written at the next change or read
        }
    }
}
