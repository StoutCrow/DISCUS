using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>A playlist or album of the server that the phones download: a line of the format in docs/truck-list.md.</summary>
public sealed record TruckPick(string Kind, string Id, string Name, string? Artist = null, long AddedAt = 0, long ChangedAt = 0, bool? Removed = null)
{
    [JsonIgnore]
    public (string Kind, string Id) Key => (Kind, Id);
}

public sealed record TruckFailure(string? Title, string? Artist, string? Reason);

/// <summary>How far one phone is with one pick.</summary>
public sealed record TruckItem(string Kind, string Id, string? Name = null, string? Artist = null, long ChangedAt = 0, int Songs = 0, int Ready = 0,
    long Bytes = 0, long? ReadAt = null, bool? NotFound = null, int SkippedCount = 0, int FailedCount = 0, IReadOnlyList<TruckFailure>? Failed = null)
{
    [JsonIgnore]
    public (string Kind, string Id) Key => (Kind, Id);
}

/// <summary>What one phone last reported.</summary>
public sealed record TruckPhone(string Device, string Name, long CheckedAt, string State, long TotalBytes, long? FreeBytes, long? NeedBytes,
    IReadOnlyList<TruckItem> Items)
{
    public TruckItem? Find((string Kind, string Id) key) => Items.FirstOrDefault(i => i.Key == key);
}

/// <summary>The truck list: what the phones download from the server for listening without a network. This PC's picks are kept in its
/// settings folder and published to the synced folder; the other PCs' picks and the phones' reports are only read.</summary>
public sealed class TruckList
{
    private const string PicksType = "discus-truck", StatusType = "discus-truck-status";
    private static readonly TimeSpan Forgotten = TimeSpan.FromDays(90);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record Header(string? Type, int Version, string? Device, string? Name, int? Count = null);

    private sealed record Status(string? Type, int Version, string? Device, string? Name, long CheckedAt, string? State, long TotalBytes,
        long? FreeBytes, long? NeedBytes, List<TruckItem?>? Items);

    private readonly string _own;
    private readonly string? _root;
    private readonly string _device;
    private readonly object _gate = new(); // the page reads the shared folder off the UI thread
    private readonly Dictionary<(string Kind, string Id), TruckPick> _mine = [];
    private readonly Dictionary<string, List<TruckPick>> _others = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TruckPhone> _phones = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _unreadable;

    /// <param name="settingsDir">Disctop's settings folder.</param>
    /// <param name="sharedRoot">The synced folder the user chose, or null. It is never created here.</param>
    public TruckList(string settingsDir, string? sharedRoot = null)
    {
        _own = Path.Combine(settingsDir, "truck.jsonl");
        _root = string.IsNullOrWhiteSpace(sharedRoot) ? null : sharedRoot;
        _device = HistoryFiles.DeviceId(Path.Combine(settingsDir, "device-id.txt"));
        try
        {
            if (File.Exists(_own))
            {
                var lines = File.ReadAllLines(_own, Encoding.UTF8);
                // the next save drops what cannot be read, so a damaged file is kept beside it first
                if (lines.Any(l => !string.IsNullOrWhiteSpace(l) && Parse<Header>(l) is null))
                    File.Copy(_own, _own + ".bad", overwrite: true);
                foreach (var pick in Good(lines.Select(Parse<TruckPick>)))
                    _mine[pick.Key] = pick;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unreadable = true;
        }
        Read();
    }

    /// <summary>A shared folder is chosen, so a phone can see the picks.</summary>
    public bool Shared => _root is not null;

    private string? Folder => _root is null ? null : HistoryFiles.FolderIn(_root, "truck");

    // ---- reading ----

    /// <summary>Reads the other devices' files again, and publishes this PC's picks if they are not there as they are here. A file
    /// that cannot be read keeps what was read from it before.</summary>
    public void Read()
    {
        lock (_gate)
        {
            if (Folder is not { } folder)
                return;
            try
            {
                if (Directory.Exists(folder))
                {
                    Refresh(_others, Theirs(folder, "picks-*.jsonl", ".jsonl"), ReadPicks);
                    Refresh(_phones, Theirs(folder, "status-*.json", ".json"), ReadStatus);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
            Publish();
        }
    }

    private List<string> Theirs(string folder, string pattern, string ending) => Directory.GetFiles(folder, pattern)
        .Where(f => f.EndsWith(ending, StringComparison.OrdinalIgnoreCase) // Windows also finds longer endings
            && !Path.GetFileName(f).Contains("sync-conflict", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(f).Equals($"picks-{_device}.jsonl", StringComparison.OrdinalIgnoreCase)).ToList();

    private static void Refresh<T>(Dictionary<string, T> known, List<string> files, Func<string, T?> read) where T : class
    {
        foreach (var gone in known.Keys.Except(files, StringComparer.OrdinalIgnoreCase).ToList())
            known.Remove(gone);
        foreach (var file in files)
        {
            try
            {
                if (read(ReadShared(file)) is { } value)
                    known[file] = value;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // open elsewhere: what was read before still holds
            }
        }
    }

    private static string ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static List<TruckPick>? ReadPicks(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length > 0 && Parse<Header>(lines[0]) is { Type: PicksType, Version: 1 } header
            && lines.Skip(1).Count(l => Parse<Header>(l) is not null) >= (header.Count ?? 0) // fewer whole lines than it says: cut off
            ? Good(lines.Skip(1).Select(Parse<TruckPick>)).ToList() : null;
    }

    private static TruckPhone? ReadStatus(string text)
    {
        if (Parse<Status>(text) is not { Type: StatusType, Version: 1, Device.Length: > 0 } s)
            return null;
        var items = (s.Items ?? []).OfType<TruckItem>().Where(i => IsKind(i.Kind) && !string.IsNullOrEmpty(i.Id)).Select(i =>
        {
            var songs = Math.Max(0, i.Songs);
            var ready = Math.Clamp(i.Ready, 0, songs);
            var failed = i.Failed?.OfType<TruckFailure>().ToList();
            return i with
            {
                Songs = songs, Ready = ready, SkippedCount = Math.Clamp(i.SkippedCount, 0, songs - ready), Bytes = Math.Max(0, i.Bytes),
                Failed = failed, FailedCount = Math.Max(Math.Max(0, i.FailedCount), failed?.Count ?? 0),
            };
        }).DistinctBy(i => i.Key).ToList();
        return new TruckPhone(s.Device, string.IsNullOrWhiteSpace(s.Name) ? "Phone" : s.Name.Trim(), Math.Max(0, s.CheckedAt), s.State ?? "",
            Math.Max(0, s.TotalBytes), s.FreeBytes is >= 0 ? s.FreeBytes : null, s.NeedBytes is > 0 ? s.NeedBytes : null, items);
    }

    private static bool IsKind(string? kind) => kind is "playlist" or "album";

    private static IEnumerable<TruckPick> Good(IEnumerable<TruckPick?> picks) => picks.OfType<TruckPick>()
        .Where(p => IsKind(p.Kind) && !string.IsNullOrEmpty(p.Id)).Select(p => string.IsNullOrWhiteSpace(p.Name) ? p with { Name = p.Id } : p);

    private static T? Parse<T>(string? text) where T : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<T>(text, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---- what is picked ----

    /// <summary>The line that counts for each pick: the last changed one; on a tie one that keeps it.</summary>
    private Dictionary<(string Kind, string Id), TruckPick> Winners() =>
        _others.SelectMany(f => f.Value.Select(p => (Pick: p, File: Path.GetFileName(f.Key))))
            .Concat(_mine.Values.Select(p => (Pick: p, File: $"picks-{_device}.jsonl")))
            .GroupBy(x => x.Pick.Key).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Pick.ChangedAt).ThenBy(x => x.Pick.Removed == true)
                .ThenByDescending(x => x.File, StringComparer.OrdinalIgnoreCase).First().Pick);

    /// <summary>What is on the list, in the order it was picked.</summary>
    public IReadOnlyList<TruckPick> All()
    {
        lock (_gate)
            return Live(Winners());
    }

    private static List<TruckPick> Live(Dictionary<(string Kind, string Id), TruckPick> winners) =>
        winners.Values.Where(p => p.Removed != true).OrderBy(p => p.AddedAt).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public bool Has(string kind, string id)
    {
        lock (_gate)
            return Winners().TryGetValue((kind, id), out var pick) && pick.Removed != true;
    }

    /// <summary>The phones that report, the last one to check in first. One that was silent for 90 days is left out while another is in use.</summary>
    public IReadOnlyList<TruckPhone> Phones(DateTimeOffset now)
    {
        lock (_gate)
        {
            var phones = _phones.Values.OrderByDescending(p => p.CheckedAt).DistinctBy(p => p.Device).ToList();
            return phones.Where((p, i) => i == 0 || TruckSays.Age(p, now) < Forgotten).ToList();
        }
    }

    /// <summary>What a phone still has though it is not on the list. Leaving: it was taken off here and goes at the phone's next check.
    /// Otherwise no list mentions it, and the phone keeps it until someone takes it off.</summary>
    public IReadOnlyList<(TruckPick Pick, bool Leaving)> Remains(DateTimeOffset now)
    {
        lock (_gate)
        {
            var winners = Winners();
            return Phones(now).SelectMany(p => p.Items).DistinctBy(i => i.Key)
                .Select(i => winners.TryGetValue(i.Key, out var pick) ? (Pick: pick, Leaving: true)
                    : (Pick: new TruckPick(i.Kind, i.Id, i.Name ?? i.Id, i.Artist, ChangedAt: i.ChangedAt), Leaving: false))
                .Where(x => !x.Leaving || x.Pick.Removed == true).ToList();
        }
    }

    // ---- changing it ----

    /// <summary>Puts it on the list, or back on it. Throws when this PC's file cannot be read or written.</summary>
    public void Add(string kind, string id, string name, string? artist = null) =>
        Change(new TruckPick(kind, id, name, kind == "album" && !string.IsNullOrWhiteSpace(artist) ? artist : null), removed: false);

    public void Remove(TruckPick pick) => Change(pick, removed: true);

    private void Change(TruckPick pick, bool removed)
    {
        lock (_gate)
        {
            if (_unreadable)
                throw new IOException("Your truck list could not be read, so it was left as it is. Restart Disctop and try again.");
            var had = _mine.TryGetValue(pick.Key, out var before);
            _mine[pick.Key] = Changed(Winners(), pick, removed);
            try
            {
                Write(_own, _own + ".tmp", Text(_mine.Values));
            }
            catch
            {
                if (had)
                    _mine[pick.Key] = before!;
                else
                    _mine.Remove(pick.Key);
                throw;
            }
            Publish();
        }
    }

    /// <summary>At least newer than the line that counts, whatever the clocks say.</summary>
    private static TruckPick Changed(Dictionary<(string Kind, string Id), TruckPick> winners, TruckPick pick, bool removed)
    {
        var before = winners.GetValueOrDefault(pick.Key);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return pick with
        {
            AddedAt = before is not null && (removed || before.Removed != true) ? before.AddedAt : now,
            ChangedAt = Math.Max(now, Math.Max(before?.ChangedAt ?? 0, pick.ChangedAt) + 1),
            Removed = removed ? true : null,
        };
    }

    // ---- writing ----

    /// <param name="counted">In the shared file the first line says how many follow, so a reader can tell one that was cut off.</param>
    private string Text(IEnumerable<TruckPick> picks, bool counted = false)
    {
        var lines = picks.OrderBy(p => p.AddedAt).ThenBy(p => p.Kind, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
        var text = new StringBuilder(JsonSerializer.Serialize(new Header(PicksType, 1, _device, "PC", counted ? lines.Count : null), Json)).Append('\n');
        foreach (var pick in lines)
            text.Append(JsonSerializer.Serialize(pick, Json)).Append('\n');
        return text.ToString();
    }

    private static void Write(string path, string temp, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    private void Publish()
    {
        if (Folder is not { } folder || _unreadable || !Directory.Exists(_root))
            return;
        try
        {
            var path = Path.Combine(folder, $"picks-{_device}.jsonl");
            var known = File.Exists(path) ? ReadShared(path) : null;
            if (known is null && _mine.Count == 0)
                return;
            var text = Text(_mine.Values, counted: true);
            if (text != known)
                Write(path, Path.Combine(folder, $"~syncthing~picks-{_device}.tmp"), text); // a name Syncthing leaves alone
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder is away or the file open: written at the next change or read
        }
    }

    // ---- backups (docs/backup.md) ----

    /// <summary>What is on the list, all PCs put together. Throws when this PC's own file could not be read.</summary>
    internal string Export()
    {
        if (_unreadable)
            throw new IOException("Your truck list could not be read.");
        return Text(All());
    }

    /// <summary>Counts the picks that are not on the list now. With <paramref name="into"/> the changed file is written there, not to the real one.</summary>
    internal int PutBack(IEnumerable<TruckPick> picks, string? into)
    {
        if (_unreadable)
            throw new IOException("Your truck list could not be read.");
        var here = Winners();
        var add = Good(picks).DistinctBy(p => p.Key).Where(p => !here.TryGetValue(p.Key, out var now) || now.Removed == true)
            .Select(p => Changed(here, p, removed: false) with { AddedAt = p.AddedAt }).ToList();
        if (into is not null && add.Count > 0)
        {
            var file = Path.Combine(into, Path.GetFileName(_own));
            var keys = add.Select(p => p.Key).ToHashSet();
            Write(file, file + ".tmp", Text(_mine.Values.Where(p => !keys.Contains(p.Key)).Concat(add)));
        }
        return add.Count;
    }
}

/// <summary>The words for what the phones report.</summary>
public static class TruckSays
{
    private static readonly TimeSpan Quiet = TimeSpan.FromDays(3);

    /// <summary>How long ago the phone checked in. A time in the future is a wrong clock, and counts as now.</summary>
    public static TimeSpan Age(TruckPhone phone, DateTimeOffset now) =>
        TimeSpan.FromMilliseconds(Math.Max(0, now.ToUnixTimeMilliseconds() - phone.CheckedAt));

    /// <summary>Silent for so long that what it said may no longer be so.</summary>
    public static bool IsQuiet(TruckPhone phone, DateTimeOffset now) => Age(phone, now) > Quiet;

    public static string Seen(TruckPhone phone, DateTimeOffset now)
    {
        var age = Age(phone, now);
        return age.TotalMinutes < 2 ? "Checked in just now"
            : age.TotalHours < 1 ? $"Checked in {(int)age.TotalMinutes} minutes ago"
            : age.TotalDays < 1 ? $"Checked in {Count((int)age.TotalHours, "hour")} ago"
            : !IsQuiet(phone, now) ? $"Checked in {Count((int)age.TotalDays, "day")} ago"
            : phone.CheckedAt == 0 ? "Has not said when it last checked in"
            : $"Has not checked in for {(int)age.TotalDays} days. What you see here is from then. Open Discus on the phone to bring it up to date";
    }

    public static string State(TruckPhone phone) => phone.State switch
    {
        "idle" => "Nothing left to download",
        "downloading" => "Downloading",
        "waitingForWifi" => "Waiting for Wi-Fi",
        "full" => (phone.NeedBytes is { } need ? $"The phone is full. The rest needs about {Size(need)} more." : "The phone is full.")
            + " Take something off here, or make room on the phone",
        "noServer" => "It cannot reach your music server",
        "signedOut" => "It is not signed in to your music server",
        "off" => "Truck list is turned off on the phone",
        _ => "It cannot go on right now",
    };

    public static string Space(TruckPhone phone) =>
        $"{Size(phone.TotalBytes)} for the truck list" + (phone.FreeBytes is { } free ? $", {Size(free)} free" : "");

    /// <summary>The phone found none of the picks: it is most likely signed in to another server than this PC. Leave out picks this PC does
    /// not find either.</summary>
    public static bool OtherServer(TruckPhone phone, IReadOnlyList<TruckPick> picks) =>
        picks.Select(p => phone.Find(p.Key)).OfType<TruckItem>().ToList() is { Count: > 0 } seen && seen.All(i => i.NotFound == true);

    /// <summary>How one phone is doing with one pick.</summary>
    /// <param name="songsNow">How many songs the server has in it now, when that is known here.</param>
    public static string Pick(TruckPick pick, TruckPhone? phone, int? songsNow = null)
    {
        if (phone is null)
            return "Waiting for your phone";
        if (phone.Find(pick.Key) is not { } item || item.ChangedAt < pick.ChangedAt)
            return "The phone has not seen this yet. Open Discus on the phone";
        var size = item.Bytes > 0 ? $", {Size(item.Bytes)}" : "";
        if (item.NotFound == true)
            return "The phone did not find it on your music server" + (item.Ready > 0 ? $". It keeps the {Count(item.Ready, "song")} it has{size}" : "");
        if (item.ReadAt is null && item.Songs == 0)
            return phone.State is "idle" or "downloading" ? "Waiting to download" : "Not downloaded yet";
        if (item.Songs == 0)
            return "It has no songs";
        var failed = item.FailedCount > 0 ? $". {item.FailedCount} failed and will be tried again" : "";
        var changed = songsNow is { } n && n != item.Songs ? $". It has {Count(n, "song")} now: the phone follows at its next check" : "";
        var left = item.SkippedCount > 0 ? $", {item.SkippedCount} left out on the phone" : "";
        var wanted = item.Songs - item.SkippedCount;
        return (item.Ready == wanted ? $"Ready: {Count(item.Ready, "song")}" : $"{item.Ready} of {Count(wanted, "song")} ready") + left + size + failed + changed;
    }

    public static string Reason(string? reason) => reason switch
    {
        "notFound" => "not on the server any more",
        "server" => "the server gave an error",
        "file" => "the file could not be used",
        _ => "it did not work",
    };

    /// <summary>Why this cannot go on the truck list, or null when it can. The phone downloads from the music server, so it has to be there.</summary>
    public static string? WhyNot(LibraryGroup group) => group switch
    {
        { Kind: GroupKind.Smart } => $"{group.Name} is a smart playlist, which your music server does not have. The truck list takes playlists and albums from the server.",
        { Kind: GroupKind.Album or GroupKind.Playlist, ServerId: { Length: > 0 }, IsOwn: false } => null,
        { Kind: GroupKind.Album or GroupKind.Playlist } => $"{group.Name} is only on this PC, not on your music server. Your phone downloads from the server, so it cannot get this.",
        _ => "The truck list takes playlists and albums.",
    };

    public static string Size(long bytes) => bytes switch
    {
        >= 1_000_000_000 => $"{bytes / 1e9:0.#} GB",
        >= 1_000_000 => $"{bytes / 1e6:0} MB",
        > 0 => "under 1 MB",
        _ => "0 MB",
    };

    public static string Count(int n, string thing) => $"{n} {thing}{(n == 1 ? "" : "s")}";
}
