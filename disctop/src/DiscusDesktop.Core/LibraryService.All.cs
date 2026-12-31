using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core;

public enum SongOrder
{
    Title,
    Artist,
    Album,
    Newest,
}

/// <summary>The whole library in memory: every song of the server, read once and again when it is old, and the songs on this PC.
/// The search and the Songs list work on it, so what they find does not hang on how the server searches or on its first page.</summary>
public sealed partial class LibraryService
{
    private const int AllPage = 500;

    private IReadOnlyList<Track> _serverAll = [];
    private SubsonicClient? _serverAllOf;
    private bool _serverAllWhole;
    private long _serverAllAt;
    private Task<string?>? _readingAll;
    private SubsonicClient? _readingAllOf;
    private (object Server, object Local, int Offline, bool Down) _mergedOf;
    private IReadOnlyList<Track>? _merged;

    /// <summary>How long the server's list is used before it is read again.</summary>
    public TimeSpan AllStaysFresh { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>There is more or other to find: the server's list came in, or the music folder was read.</summary>
    public event Action? AllSongsChanged;

    /// <summary>The server's whole list is here. False too for a server that does not list its songs.</summary>
    public bool AllRead => Client is not null && _serverAllOf == Client && _serverAllWhole && _serverAll.Count > 0;

    /// <summary>Reads the server's songs unless they were read lately. Null when they are here, else what went wrong; an older
    /// list stays in use. <paramref name="again"/> reads them however new the list is.</summary>
    public Task<string?> ReadAllAsync(bool again = false)
    {
        if (Client is not { } client)
            return Task.FromResult<string?>(NotConnected);
        if (_readingAll is { IsCompleted: false } && _readingAllOf == client)
            return _readingAll;
        if (!again && _serverAllOf == client && _serverAllWhole && Environment.TickCount64 - _serverAllAt < AllStaysFresh.TotalMilliseconds)
            return Task.FromResult<string?>(null);
        _readingAllOf = client;
        return _readingAll = ReadAllOfAsync(client);
    }

    private async Task<string?> ReadAllOfAsync(SubsonicClient client)
    {
        var ids = new HashSet<string>();
        var all = new List<Track>();
        var (offset, told) = (0, 0);
        try
        {
            while (true)
            {
                var page = await WithTimeout(c => client.SearchSongsAsync("", offset, AllPage, c), default);
                if (client != Client)
                    return NotConnected;
                offset += page.Count;
                var before = all.Count;
                all.AddRange(page.Where(t => ids.Add(t.Id)));
                if (all.Count == before) // the end, or a server that gives the same page again
                    break;
                // the first time, what has come so far can be used already; told less and less often, as each telling costs a look at all
                if (all.Count >= told * 2 && !(_serverAllOf == client && _serverAllWhole))
                {
                    told = all.Count;
                    TakeAll(client, all.ToList(), whole: false);
                }
            }
        }
        catch (Exception ex) when (IsServerFailure(ex, default))
        {
            _down = all.Count == 0;
            return Describe(ex, "Only part of your library could be read.");
        }
        _down = false;
        TakeAll(client, all, whole: true);
        return null;
    }

    private void TakeAll(SubsonicClient client, IReadOnlyList<Track> songs, bool whole)
    {
        // which of them are on this PC too, and what this PC knows of them
        if (whole)
            ArriveAll(songs);
        else
            Arrive(songs);
        MarkOffline(songs);
        (_serverAll, _serverAllOf, _serverAllWhole, _serverAllAt) = (songs, client, whole, Environment.TickCount64);
        AllSongsChanged?.Invoke();
    }

    /// <summary>Everything known now, each song once: the server's, then those only on this PC, then (without a server) those kept offline.
    /// A song in both places is the server's row while the server answers, else the file's.
    /// The same list object comes back until something changed.</summary>
    public IReadOnlyList<Track> AllSongs()
    {
        var server = Client is not null && _serverAllOf == Client ? _serverAll : [];
        var offline = Client is null || _down ? Offline?.Tracks().ToList() ?? [] : [];
        var of = ((object)server, (object)_local, offline.Count, _down);
        if (_merged is not null && ReferenceEquals(_mergedOf.Server, server) && ReferenceEquals(_mergedOf.Local, _local) && _mergedOf.Offline == offline.Count && _mergedOf.Down == _down)
            return _merged;
        _mergedOf = of;
        Dress(offline);
        return _merged = (_down ? _local.Concat(server) : server.Concat(_local)).Concat(offline).DistinctBy(UnifiedLibrary.DedupeKey).ToList();
    }

    /// <summary>Every song in the order asked for.</summary>
    public async Task<ListResult> AllSongsAsync(SongOrder order)
    {
        var problem = await ReadAllAsync();
        if (Client is not null && !AllRead && problem is null)
            return await SongsAsync(); // this server lists nothing for an empty search, or has no songs
        var songs = AllSongs();
        var sorted = await Task.Run(() => Sorted(songs, order));
        return new ListResult(sorted, sorted.Count == 0 && problem is null ? "Nothing found." : problem);
    }

    /// <summary>The songs that fit what was typed, best first, by the same rules as the search box.</summary>
    public async Task<ListResult> FindSongsAsync(string query, CancellationToken ct = default)
    {
        var problem = await ReadAllAsync();
        ct.ThrowIfCancellationRequested();
        var songs = AllSongs();
        var found = await Task.Run(() =>
        {
            var entries = songs.Select(FindEntry.Of).ToList();
            var fit = Finder.Best(entries, query, int.MaxValue);
            return (fit.Count > 0 ? fit : Finder.Closest(entries, query, 50)).Select(e => (Track)e.Target).ToList();
        }, ct);
        if (Client is not null && !AllRead) // not all of the server's songs are here: ask it as well
        {
            var asked = await SearchAsync(query, ct: ct);
            found = found.Concat(asked.Tracks).DistinctBy(UnifiedLibrary.DedupeKey).ToList();
        }
        return new ListResult(found, found.Count == 0 && problem is null ? "Nothing found." : problem);
    }

    /// <summary>Artists, albums or genres in one alphabet, whichever side they come from. The Beatles are under B, a favorite is not moved.</summary>
    public static List<LibraryGroup> ByName(IEnumerable<LibraryGroup> groups) =>
        groups.OrderBy(g => g.Kind == GroupKind.Artist ? Who(g.Name) : Name(g.Name), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => Who(g.Artist), StringComparer.CurrentCultureIgnoreCase).ToList();

    // a name that opens with a quote or a dot is not before A
    private static string Name(string? s) => s is null ? "" : s.TrimStart(' ', '"', '\'', '(', '[', '.', '\u2026', '\u201C', '\u2018', '-') is { Length: > 0 } bare ? bare : s;

    private static string Who(string? s) => Name(s) is var n && n.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && n.Length > 4 ? n[4..] : Name(s);

    public static List<Track> Sorted(IEnumerable<Track> songs, SongOrder order)
    {
        var by = StringComparer.CurrentCultureIgnoreCase;
        static DateTime When(Track t) => t.Added ?? (t.Source == TrackSource.Local ? File.GetCreationTime(t.PlaybackUri) : DateTime.MinValue);
        return (order switch
        {
            SongOrder.Artist => songs.OrderBy(t => string.IsNullOrWhiteSpace(t.Artist)).ThenBy(t => Who(t.AlbumBy), by).ThenBy(t => t.Year).ThenBy(t => Name(t.Album), by).ThenBy(t => Name(t.Title), by),
            SongOrder.Album => songs.OrderBy(t => string.IsNullOrWhiteSpace(t.Album)).ThenBy(t => Name(t.Album), by).ThenBy(t => Who(t.AlbumBy), by).ThenBy(t => Name(t.Title), by),
            SongOrder.Newest => songs.Select(t => (t, At: When(t))).OrderByDescending(x => x.At).ThenBy(x => Name(x.t.Title), by).Select(x => x.t),
            _ => songs.OrderBy(t => Name(t.Title), by).ThenBy(t => Who(t.Artist), by),
        }).ToList();
    }

    /// <summary>A heart or rating changed on one list's copy of a song: the whole list's copy of it follows.</summary>
    public void Follow(Track track)
    {
        foreach (var other in _serverAll.Where(t => t.Id == track.Id && track.Source == TrackSource.Server && !ReferenceEquals(t, track)))
            (other.Starred, other.Rating) = (track.Starred, track.Rating);
    }
}
