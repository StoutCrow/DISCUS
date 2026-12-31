using System.Text;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>A barcode of some release of an album; the format when MusicBrainz says it.</summary>
public sealed record AlbumCode(string Barcode, string? Format = null);

// The wish list and what a scanned barcode is (docs/wish-list.md).
public sealed partial class OwnedDiscs
{
    private readonly AlbumBarcodes? _codes;

    private OwnedDiscs? Wishes { get; }

    /// <summary>Every disc wanted: wished for, and not got since.</summary>
    public IReadOnlyList<OwnedDisc> Wanted()
    {
        var owned = Winners();
        return Wishes!.All().Where(wish => StillWanted(wish, owned)).ToList();
    }

    private bool StillWanted(OwnedDisc wish, Dictionary<(string Format, string Key), OwnedDisc> owned) =>
        owned.TryGetValue((wish.Format, wish.Key), out var disc)
            ? disc.Removed == true && disc.ChangedAt < wish.ChangedAt
            : !_old.GetValueOrDefault(wish.Key).HasFlag(Words.First(w => w.Word == wish.Format).Flag);

    public Func<LibraryGroup, OwnedFormats> WantedLookup()
    {
        var wanted = Wanted().Select(d => (d.Format, d.Key)).ToHashSet();
        return album =>
        {
            var key = OwnedDisc.KeyOf(album.Artist, album.Name);
            return Words.Where(w => wanted.Contains((w.Word, key))).Aggregate(OwnedFormats.None, (all, w) => all | w.Flag);
        };
    }

    /// <summary>Puts a disc on the wish list, or takes it off. Throws like <see cref="Add(OwnedDisc)"/>.</summary>
    public void Wish(OwnedDisc disc, bool wanted = true) =>
        Wishes!.Add(disc, Winners().GetValueOrDefault((disc.Format, disc.Key))?.ChangedAt ?? 0, removed: !wanted);

    /// <summary>The discs owned or wished that this barcode belongs to, one of each album: by the number on their own line
    /// (a wish that has ended still names its album), or one of those looked up for it. Each comes in the format the number
    /// is for, when that is known, which may not be a format owned. More than one album means the user has to pick.</summary>
    public IReadOnlyList<OwnedDisc> ByBarcode(string barcode)
    {
        var code = barcode.TrimStart('0');
        var discs = All().Concat(Wanted()).ToList();
        var numbered = All().Concat(Wishes!.Winners().Values).Where(d => d.Barcode?.TrimStart('0') == code)
            .Select(d => (d.Key, Format: (string?)d.Format));
        var listed = _codes!.Find(code).OrderBy(hit => hit.Code.Format is null).Select(hit => (hit.Key, hit.Code.Format));
        return numbered.Concat(listed).SelectMany(hit =>
        {
            var disc = discs.Where(d => d.Key == hit.Key).OrderByDescending(d => d.Format == hit.Format).FirstOrDefault();
            if (disc is null)
                return Array.Empty<OwnedDisc>();
            var format = hit.Format ?? disc.Format;
            // the release on the line is another pressing unless the number is the line's own
            return [disc with { Format = format, ReleaseId = format == disc.Format && disc.Barcode?.TrimStart('0') == code ? disc.ReleaseId : null }];
        }).DistinctBy(d => d.Key).ToList();
    }

    /// <summary>One disc of each album owned or wished whose barcodes have not been looked up.</summary>
    public IReadOnlyList<OwnedDisc> WithoutBarcodes() =>
        All().Concat(Wanted()).DistinctBy(d => d.Key).Where(d => !_codes!.Has(d.Key)).ToList();

    public void KeepBarcodes(OwnedDisc disc, IReadOnlyList<AlbumCode> codes) => _codes!.Keep(disc.Artist, disc.Album, codes);

    // ---- backups (docs/backup.md) ----

    /// <summary>What is owned, wanted and looked up, all devices put together, in the shared format. Waiting counts the old marks
    /// that have no line yet. Throws when this PC's own file could not be read.</summary>
    internal (string Discs, string Wishes, string Codes, int Waiting) Export()
    {
        if (_unreadable || Wishes!._unreadable)
            throw new IOException("Your saved discs could not be read.");
        var owned = Winners();
        var waiting = _old.Count(o => o.Value != OwnedFormats.None && !Words.Any(w => o.Value.HasFlag(w.Flag) && owned.ContainsKey((w.Word, o.Key))));
        return (Text(All()), Wishes.Text(Wanted()), _codes!.Export(), waiting);
    }

    /// <summary>Adds the discs, wishes and barcodes that are not here. With <paramref name="into"/> the changed files are written there
    /// under their own names, not to the real ones; without it this only counts.</summary>
    internal (List<OwnedDisc> Owned, List<OwnedDisc> Wished) PutBack(IEnumerable<OwnedDisc> owned, IEnumerable<OwnedDisc> wished,
        IEnumerable<AlbumBarcodes.Line> codes, string? into)
    {
        if (_unreadable || Wishes!._unreadable)
            throw new IOException("Your saved discs could not be read.");
        static IEnumerable<OwnedDisc> Good(IEnumerable<OwnedDisc> discs) => discs
            .Where(d => Words.Any(w => w.Word == d.Format) && !string.IsNullOrWhiteSpace(d.Album))
            .Select(d => d with { Artist = d.Artist ?? "", Removed = null }).DistinctBy(d => (d.Format, d.Key));
        var here = Winners();
        var add = Good(owned).Where(d => !here.TryGetValue((d.Format, d.Key), out var is_) ? !_old.GetValueOrDefault(d.Key).HasFlag(Words.First(w => w.Word == d.Format).Flag)
            : is_.Removed == true).Select(d => Changed(here, d, removed: false)).ToList();
        var wishes = Wishes.Winners();
        var wanted = Wanted().Select(d => (d.Format, d.Key)).ToHashSet();
        var got = All().Concat(add).Select(d => (d.Format, d.Key)).ToHashSet();
        var wish = Good(wished).Where(d => !wanted.Contains((d.Format, d.Key)) && !got.Contains((d.Format, d.Key)))
            .Select(d => Changed(wishes, d, removed: false, after: here.GetValueOrDefault((d.Format, d.Key))?.ChangedAt ?? 0)).ToList();
        if (into is not null)
        {
            void Put(OwnedDiscs kind, List<OwnedDisc> added)
            {
                if (added.Count == 0)
                    return;
                var keys = added.Select(d => (d.Format, d.Key)).ToHashSet();
                var file = Path.Combine(into, Path.GetFileName(kind._own));
                Write(file, file + ".tmp", kind.Text(kind._mine.Values.Where(d => !keys.Contains((d.Format, d.Key))).Concat(added)));
            }
            Put(this, add);
            Put(Wishes, wish);
            _codes!.PutBack(codes, into);
        }
        return (add, wish);
    }
}

/// <summary>The barcodes looked up for albums, shared so a scan is recognised offline. A list of facts: every code from
/// every file counts, and nothing is taken away.</summary>
internal sealed class AlbumBarcodes
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record Header(string? Type, int Version, string? Device, string? Name);
    internal sealed record Line(string? Artist, string? Album, IReadOnlyList<AlbumCode>? Codes, long At);

    private readonly string _own, _device;
    private readonly string? _root;
    private readonly Dictionary<string, Line> _mine = [];
    private readonly Dictionary<string, List<Line>> _others = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _unreadable;

    public AlbumBarcodes(string settingsDir, string? sharedRoot, string device)
    {
        (_own, _device) = (Path.Combine(settingsDir, "album-barcodes.jsonl"), device);
        _root = string.IsNullOrWhiteSpace(sharedRoot) ? null : sharedRoot;
        try
        {
            if (File.Exists(_own))
                foreach (var line in Lines(File.ReadAllLines(_own, Encoding.UTF8).Skip(1)))
                    _mine[KeyOf(line)] = line;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unreadable = true;
        }
        // the owned discs' Read(), which follows, reads the others
    }

    private static string KeyOf(Line line) => OwnedDisc.KeyOf(line.Artist, line.Album!);

    private string? SharedFolder => _root is null ? null : HistoryFiles.FolderIn(_root, "wishes");

    private IEnumerable<Line> All => _mine.Values.Concat(_others.Values.SelectMany(l => l));

    public bool Has(string key) => All.Any(l => KeyOf(l) == key);

    public IEnumerable<(string Key, AlbumCode Code)> Find(string stripped) =>
        from line in All
        from code in line.Codes!
        where code.Barcode?.TrimStart('0') == stripped
        select (KeyOf(line), code);

    public void Keep(string artist, string album, IReadOnlyList<AlbumCode> codes)
    {
        if (_unreadable)
            throw new IOException("Your saved barcodes could not be read, so they were left as they are. Restart Disctop and try again.");
        var line = new Line(artist, album, codes, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _mine[KeyOf(line)] = line;
        Write(_own, _own + ".tmp", Text(_mine.Values));
        Publish();
    }

    public string Export() => Text(All.GroupBy(KeyOf).Select(g => g.MaxBy(l => l.At)!));

    public void PutBack(IEnumerable<Line> lines, string into)
    {
        var added = lines.Where(l => !string.IsNullOrWhiteSpace(l.Album) && l.Codes is not null).DistinctBy(KeyOf).Where(l => !Has(KeyOf(l))).ToList();
        if (added.Count == 0 || _unreadable)
            return;
        var file = Path.Combine(into, Path.GetFileName(_own));
        Write(file, file + ".tmp", Text(_mine.Values.Concat(added)));
    }

    public void Read()
    {
        if (SharedFolder is not { } folder)
            return;
        try
        {
            if (Directory.Exists(folder))
            {
                var theirs = Directory.GetFiles(folder, "barcodes-*.jsonl").Where(f => f.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(f).Contains("sync-conflict", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(f).Equals($"barcodes-{_device}.jsonl", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var gone in _others.Keys.Except(theirs, StringComparer.OrdinalIgnoreCase).ToList())
                    _others.Remove(gone);
                foreach (var file in theirs)
                {
                    try
                    {
                        var text = File.ReadAllLines(file, Encoding.UTF8);
                        if (text.Length > 0 && Parse<Header>(text[0]) is { Type: "discus-barcodes", Version: 1 })
                            _others[file] = Lines(text.Skip(1)).ToList();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // open elsewhere: what was read before still holds
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        Publish();
    }

    private static IEnumerable<Line> Lines(IEnumerable<string> lines) =>
        lines.Select(Parse<Line>).OfType<Line>().Where(l => !string.IsNullOrWhiteSpace(l.Album) && l.Codes is not null);

    private static T? Parse<T>(string line) where T : class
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

    private string Text(IEnumerable<Line> lines) => string.Concat(new object[] { new Header("discus-barcodes", 1, _device, "PC") }
        .Concat(lines.OrderBy(l => l.At).ThenBy(KeyOf, StringComparer.Ordinal))
        .Select(o => JsonSerializer.Serialize(o, o.GetType(), Json) + "\n"));

    private static void Write(string path, string temp, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    private void Publish()
    {
        if (SharedFolder is not { } folder || _unreadable || _mine.Count == 0 || !Directory.Exists(_root))
            return;
        try
        {
            var path = Path.Combine(folder, $"barcodes-{_device}.jsonl");
            var text = Text(_mine.Values);
            if (!File.Exists(path) || File.ReadAllText(path) != text)
                Write(path, Path.Combine(folder, $"~syncthing~barcodes-{_device}.tmp"), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder is away or the file open: written at the next change or read
        }
    }
}
