using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core;

/// <summary>One page of a list. <see cref="Message"/> says why it is short or empty (server down, error, nothing found).
/// <see cref="Superseded"/> holds dedupe keys of local tracks shown on an earlier page that this page's server tracks replace
/// (server wins): the caller drops those local rows.</summary>
public sealed record ListResult(IReadOnlyList<Track> Tracks, string? Message = null, bool HasMore = false, IReadOnlyList<string>? Superseded = null);

/// <summary>One page of albums, with the same <see cref="Superseded"/> rule as <see cref="ListResult"/> (keys are <see cref="LibraryGroup.Key"/>).</summary>
public sealed record GroupPage(IReadOnlyList<LibraryGroup> Groups, string? Message = null, bool HasMore = false, IReadOnlyList<string>? Superseded = null);

/// <summary>Every list: asks the server (paged where the API pages) and adds matching local tracks right after the first
/// server page, skipping local copies of server tracks (server first, server wins; a later server page that lists a local
/// track already shown replaces it, see <see cref="ListResult.Superseded"/>). Local tracks come from one in-memory scan;
/// a server failure never hides them.</summary>
public sealed partial class LibraryService
{
    public const int PageSize = 50;
    public const int AlbumPage = 500;
    private const string LocalMark = "local|"; // in a seen set: this key was shown from the local library

    private IReadOnlyList<Track> _local = [];

    private IReadOnlyList<PlaylistInfo> _localLists = [];
    private bool _down; // the last server call failed: kept offline songs then stand in for the server

    public SubsonicClient? Client { get; set; }
    public OfflineCache? Offline { get; set; }
    public LocalStars? Stars { get; set; }
    public LocalRatings? Ratings { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(15);

    public bool HasLocal => _local.Count > 0;

    public IReadOnlyList<Track> LocalTracks => _local;

    /// <summary>Local tracks, then (only while the server is unreachable) the songs kept offline. Evaluated lazily, so a server
    /// call made first can switch the offline songs in.</summary>
    private IEnumerable<Track> Pool()
    {
        foreach (var t in _local)
            yield return t;
        if (_down && Offline is not null)
            foreach (var t in Offline.Tracks())
            {
                Dress(t);
                yield return t;
            }
    }

    public void SetLocalPlaylists(IEnumerable<PlaylistInfo> lists) => _localLists = lists.ToList();

    /// <summary>Replaces the cached local scan (called once per scan, not per query).</summary>
    public void SetLocal(IEnumerable<Track> tracks)
    {
        var (had, joined) = (_local, _copies);
        _local = tracks.ToList();
        _byKey = null;
        FindCopies();
        LocalChanged(had, joined);
        AllSongsChanged?.Invoke();
    }

    /// <summary>Every song: the server's search3 with an empty query, a page at a time; local songs follow the first page.
    /// Pass the same <paramref name="seen"/> set for every page of one list so later local tracks skip earlier server ones.</summary>
    public async Task<ListResult> SongsAsync(int page = 0, HashSet<string>? seen = null, CancellationToken ct = default)
    {
        seen ??= [];
        var r = await SearchAsync("", page, seen, ct);
        return r.HasMore && AllListed(seen) ? r with { HasMore = false } : r;
    }

    public Task<ListResult> SearchAsync(string query, int page = 0, HashSet<string>? seen = null, CancellationToken ct = default) =>
        PageAsync(page, seen, Pool().Where(t => Matches(t, query)),
            (c, off) => Client!.SearchSongsAsync(query, off, PageSize, c), ct);

    public Task<ListResult> GenreAsync(string genre, int page = 0, HashSet<string>? seen = null, CancellationToken ct = default)
    {
        var key = UnifiedLibrary.Normalize(genre);
        return PageAsync(page, seen, Pool().Where(t => UnifiedLibrary.Normalize(t.Genre) == key),
            (c, off) => Client!.GetSongsByGenreAsync(genre, off, PageSize, c), ct);
    }

    /// <summary>A server song by its id, or null when the server has no such song; throws when it cannot be reached.</summary>
    public async Task<Track?> ServerSongAsync(string id)
    {
        if (Client is not { } client)
            return null;
        try
        {
            return await client.GetSongAsync(id) is { } song ? Arrive([song])[0] : null;
        }
        catch (SubsonicException)
        {
            return null;
        }
    }

    public async Task<ListResult> StarredAsync(CancellationToken ct = default)
    {
        var r = await PageAsync(0, null, Pool().Where(t => t.Starred), (c, _) => Client!.GetStarredSongsAsync(c), ct, paged: false);
        return r.Tracks.Count == 0 && r.Message is NotConnected or "Nothing found."
            ? r with { Message = "No favorites yet. Press the heart on a song to keep it here." } : r;
    }

    /// <summary>A server random list of <paramref name="count"/>, then a few random local tracks (all local when the server fails).</summary>
    public async Task<ListResult> RandomAsync(int count, CancellationToken ct = default)
    {
        var shuffled = _local.DistinctBy(UnifiedLibrary.DedupeKey).OrderBy(_ => System.Random.Shared.Next()).ToList();
        var r = await PageAsync(0, null, shuffled.Take(Math.Max(1, count / 5)), (c, _) => Client!.GetRandomSongsAsync(count, c), ct, paged: false);
        return r.Message is null || _local.Count == 0 ? r : r with { Tracks = shuffled.Take(count).ToList() };
    }

    /// <summary>Stars or unstars a track: on the server for server tracks, in the local stars file for local ones.
    /// Returns null on success, else a message saying what went wrong.</summary>
    public async Task<string?> ToggleStarAsync(Track track, CancellationToken ct = default)
    {
        if (track.Source == TrackSource.Local && Up && ServerCopy(track) is { } there)
        {
            there.Starred = track.Starred;
            var problem = await ToggleStarAsync(there, ct);
            track.Starred = there.Starred;
            return problem;
        }
        if (track.Source == TrackSource.Local)
        {
            if (Stars is null)
                return "Stars are not available.";
            if (track.Starred && _copies.ServerFor(track.Id) is { } made && _known.GetValueOrDefault(made.Id)?.Song.Starred == true)
                return MadeThere;
            try
            {
                if (track.Starred && !Stars.Contains(track.Id))
                    track.Starred = false; // kept from a copy that is gone
                else
                    Stars.Toggle(track);
                if (_kept.TryGetValue(track.Id, out var kept) && !track.Starred)
                {
                    _kept[track.Id] = kept with { Starred = false };
                    SaveCopies();
                }
                await SetMarkAsync(track, Mark.None, ct); // a new heart replaces the mark; a removed one leaves none
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"Could not save the favorite: {ex.Message}";
            }
        }
        if (Client is null)
            return "Connect to the server to change favorites of its songs.";
        try
        {
            var on = !track.Starred;
            await WithTimeout(async c =>
            {
                if (on)
                    await Client.StarAsync(track.Id, c);
                else
                    await Client.UnstarAsync(track.Id, c);
                return 0;
            }, ct);
            track.Starred = on;
            Took(track.Id, s => s with { Song = s.Song with { Starred = on } }, path => Stars?.Clear(path), k => k with { Starred = false });
            Follow(track);
            await SetMarkAsync(track, Mark.None, ct); // if this fails the heart still stands
            return null;
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            return Describe(ex, "The favorite was not changed.");
        }
    }

    /// <summary>Server genres then local-only ones, by normalized name; the server's spelling wins and local songs are counted in.</summary>
    public async Task<(IReadOnlyList<LibraryGroup> Groups, string? Message)> GenresAsync(CancellationToken ct = default)
    {
        var local = LocalGroups(GroupKind.Genre, t => t.Genre);
        var alone = LocalGroups(GroupKind.Genre, t => t.Genre, joined: false);
        var (server, message) = await ServerListAsync(async c =>
            (await Client!.GetGenresAsync(c)).Select(g =>
            {
                var k = UnifiedLibrary.Normalize(g.Name);
                return new LibraryGroup(GroupKind.Genre, k, g.Name, g.Count + (alone.TryGetValue(k, out var l) ? l.Count : 0));
            }).ToList(), ct);
        const string none = "No genres yet. Songs with a genre tag show up here.";
        return Merge(server, local.Values, message == NotConnected && local.Count == 0 ? null : message, none);
    }

    /// <summary>Server artists then local-only ones.</summary>
    public async Task<(IReadOnlyList<LibraryGroup> Groups, string? Message)> ArtistsAsync(CancellationToken ct = default)
    {
        var local = LocalGroups(GroupKind.Artist, t => t.Artist, count: false);
        var (server, message) = await ServerListAsync(async c =>
            (await Client!.GetArtistsAsync(c))
                .Select(a => new LibraryGroup(GroupKind.Artist, UnifiedLibrary.Normalize(a.Name), a.Name, 0, a.Id, Starred: a.Starred)).ToList(), ct);
        if (message is null)
        {
            // "Ann; Ben" is no artist of its own when all their songs are the server's too and found under Ann
            var there = server.Select(g => g.Key).ToHashSet();
            var needed = _local.Where(t => t.Copy is null || !there.Contains(UnifiedLibrary.Normalize(t.AlbumBy)))
                .Select(t => UnifiedLibrary.Normalize(t.Artist)).ToHashSet();
            foreach (var key in local.Keys.Where(k => !needed.Contains(k)).ToList())
                local.Remove(key);
        }
        return Merge(server, local.Values, message, "No artists found.");
    }

    /// <summary>The names of an artist's albums in the library, for their page: the server's, then those of songs on this PC,
    /// where a guest beside the artist counts too. ServerRead is false when the server's could not be had.</summary>
    public async Task<(IReadOnlyList<string> Names, bool ServerRead)> AlbumNamesAsync(string artist, string? serverId, CancellationToken ct = default)
    {
        var (server, problem) = await ServerListAsync(async c => serverId is null ? []
            : (await Client!.GetArtistAlbumsAsync(serverId, c)).Select(a => new LibraryGroup(GroupKind.Album, a.Id, a.Name, 0)).ToList(), ct);
        var key = UnifiedLibrary.Normalize(artist);
        var local = Pool().Where(t => !string.IsNullOrWhiteSpace(t.Album)
            && (key.Length > 0 ? UnifiedLibrary.Normalize(t.Artist).Contains(key) : t.Artist == artist)).Select(t => t.Album!);
        return (server.Select(g => g.Name).Concat(local).Distinct().ToList(), problem is null);
    }

    /// <summary>The albums of one artist that are owned, the server's first, for "More by" under an album.</summary>
    public async Task<IReadOnlyList<LibraryGroup>> AlbumsByAsync(string artist, CancellationToken ct = default)
    {
        var who = UnifiedLibrary.Normalize(artist);
        if (who.Length == 0)
            return [];
        var (server, _) = await ServerListAsync(async c =>
        {
            var found = new List<LibraryGroup>();
            foreach (var mine in (await Client!.GetArtistsAsync(c)).Where(a => UnifiedLibrary.Normalize(a.Name) == who))
                found.AddRange((await Client.GetArtistAlbumsAsync(mine.Id, c))
                    .Select(a => new LibraryGroup(GroupKind.Album, AlbumKey(artist, a.Name), a.Name, 0, a.Id, artist, CoverArtId: a.CoverArtId, Year: a.Year)));
            return found;
        }, ct);
        var local = Pool().Where(t => !Covered(t) && !string.IsNullOrWhiteSpace(t.Album) && UnifiedLibrary.Normalize(t.AlbumBy) == who)
            .Select(t => new LibraryGroup(GroupKind.Album, AlbumKey(artist, t.Album!), t.Album!, 0, null, artist,
                t.Source == TrackSource.Local ? t.PlaybackUri : null, Year: t.Year));
        return server.Concat(local).DistinctBy(g => g.Key).OrderBy(g => g.Year).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    /// <summary>One album by artist and name, wherever in the list it would sit: the server's, else the songs on this PC.
    /// No album with ServerRead false means it could not be told, not that it is missing.</summary>
    public async Task<(LibraryGroup? Album, bool ServerRead)> FindAlbumAsync(string artist, string album, CancellationToken ct = default)
    {
        var key = AlbumKey(artist, album);
        var (server, problem) = await ServerListAsync(async c =>
        {
            var found = new List<LibraryGroup>();
            var who = UnifiedLibrary.Normalize(artist);
            foreach (var mine in (await Client!.GetArtistsAsync(c)).Where(a => UnifiedLibrary.Normalize(a.Name) == who))
                found.AddRange((await Client.GetArtistAlbumsAsync(mine.Id, c))
                    .Where(a => AlbumKey(artist, a.Name) == key)
                    .Select(a => new LibraryGroup(GroupKind.Album, key, a.Name, 0, a.Id, a.Artist, Starred: a.Starred, CoverArtId: a.CoverArtId, Year: a.Year, Genre: a.Genre)));
            return found;
        }, ct);
        if (server.Count > 0)
            return (server[0], true);
        var here = Pool().FirstOrDefault(t => AlbumKey(t.AlbumBy, t.Album) == key);
        return (here is null ? null : new LibraryGroup(GroupKind.Album, key, here.Album!, 0, null, here.AlbumBy), problem is null);
    }

    /// <summary>How the album list is ordered. Only the name order includes albums that are on this PC alone: the
    /// others come from the server's own history.</summary>
    public AlbumOrder AlbumOrder { get; set; }

    // the server's album ids per artist and name: more than one for self-titled albums
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Collections.Immutable.ImmutableHashSet<string>> _albumIds = new();

    /// <summary>One page of server albums (getAlbumList2, by name unless <see cref="AlbumOrder"/> says otherwise, <see cref="AlbumPage"/> a page, no cap). Local-only albums
    /// (matched by artist and album name) follow the first page; pass the same <paramref name="seen"/> set for every page of one list.</summary>
    public async Task<GroupPage> AlbumsAsync(int page = 0, HashSet<string>? seen = null, CancellationToken ct = default, AlbumOrder? order = null)
    {
        seen ??= [];
        var by = order ?? AlbumOrder;
        // how long a release is stands only in the files' tags, also for the server's albums
        var known = ReleasesHere();
        var (server, message) = await ServerListAsync(async c =>
            (await Client!.GetAlbumsAsync(page * AlbumPage, AlbumPage, c, by))
                .Select(a => (Album: a, Key: AlbumKey(a.Artist, a.Name)))
                .Select(a => new LibraryGroup(GroupKind.Album, a.Key, a.Album.Name, 0, a.Album.Id, a.Album.Artist, Starred: a.Album.Starred, CoverArtId: a.Album.CoverArtId, Year: a.Album.Year, Genre: a.Album.Genre,
                    Release: known.GetValueOrDefault(a.Key).With(a.Album.ReleaseType, a.Album.SongCount, TimeSpan.FromSeconds(a.Album.DurationSeconds)).Look(a.Album.Name))).ToList(), ct);
        var groups = new List<LibraryGroup>();
        List<string>? superseded = null;
        foreach (var g in server)
        {
            if (!seen.Add("id:" + g.ServerId)) // by id: an artist can have several albums of one name
                continue;
            _albumIds.AddOrUpdate(g.Key, _ => [g.ServerId!], (_, ids) => ids.Add(g.ServerId!));
            if (seen.Add(g.Key) && seen.Contains(LocalMark + g.Key))
                (superseded ??= []).Add(g.Key);
            groups.Add(g);
        }
        if (by != AlbumOrder.Name)
        {
            if (Client is null || message is not null)
                message = "This order comes from the server. Connect to it, or sort by name.";
            else if (page == 0 && groups.Count == 0)
                message = "No albums to show in this order yet.";
        }
        else if (page == 0)
        {
            var local = new Dictionary<string, LibraryGroup>();
            var pool = Pool().Where(t => !string.IsNullOrWhiteSpace(t.Album)).ToList();
            // an album whose every song is the server's too is listed with the server's, also under a name of its own
            var alone = pool.Where(t => !Covered(t)).Select(t => AlbumKey(t.AlbumBy, t.Album)).ToHashSet();
            foreach (var t in pool)
            {
                var k = AlbumKey(t.AlbumBy, t.Album);
                if (!alone.Contains(k))
                    continue;
                local.TryAdd(k, new LibraryGroup(GroupKind.Album, k, t.Album!, 0, null, t.AlbumBy, t.Source == TrackSource.Local ? t.PlaybackUri : null));
                var g = local[k]; // the first song may lack what a later one has
                if ((g.Year == 0 && t.Year > 0) || (string.IsNullOrWhiteSpace(g.Genre) && !string.IsNullOrWhiteSpace(t.Genre)))
                    local[k] = g with { Year = g.Year > 0 ? g.Year : t.Year, Genre = string.IsNullOrWhiteSpace(g.Genre) ? t.Genre : g.Genre };
            }
            foreach (var k in local.Keys.ToList())
                local[k] = local[k] with { Release = known.GetValueOrDefault(k).Look(local[k].Name) };
            foreach (var g in local.Values.Where(g => !seen.Contains(g.Key)).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
                if (seen.Add(LocalMark + g.Key))
                    groups.Add(g);
            if (message is null && groups.Count == 0)
                message = "No albums found.";
        }
        // a second page of random albums would only be another random draw
        return new GroupPage(groups, message, message is null && by != AlbumOrder.Random && server.Count >= AlbumPage, superseded);
    }

    /// <summary>What is known of a release besides its name: its type tag, the songs it has by the tags, and those that are here.</summary>
    private readonly record struct ReleaseFacts(string? Type, int Total, int Here, TimeSpan Length)
    {
        public ReleaseFacts With(string? type, int here, TimeSpan length) =>
            new(type ?? Type, Total, Math.Max(Here, here), length > Length ? length : Length);

        /// <summary>Seven songs here are proof of an album; fewer prove nothing.</summary>
        public ReleaseLook Look(string name) => ReleaseLabels.Release(name, Type, Total > 0 ? Math.Max(Total, Here) : Here >= 7 ? Here : 0, Length);
    }

    private Dictionary<string, ReleaseFacts> ReleasesHere()
    {
        var found = new Dictionary<string, ReleaseFacts>();
        foreach (var t in Pool().Where(t => !string.IsNullOrWhiteSpace(t.Album)))
        {
            var k = AlbumKey(t.AlbumBy, t.Album);
            var f = found.GetValueOrDefault(k);
            found[k] = new(f.Type ?? t.ReleaseType, Math.Max(f.Total, t.AlbumTotal), f.Here + 1, f.Length + t.Duration);
        }
        return found;
    }

    /// <summary>The labels of an album from its own songs, for its page.</summary>
    public static ReleaseLook ReleaseOf(string name, IReadOnlyList<Track> songs) => new ReleaseFacts(
        songs.Select(t => t.ReleaseType ?? t.Copy?.ReleaseType).FirstOrDefault(t => t is not null),
        songs.Select(t => Math.Max(t.AlbumTotal, t.Copy?.AlbumTotal ?? 0)).DefaultIfEmpty().Max(), songs.Count,
        TimeSpan.FromTicks(songs.Sum(t => t.Duration.Ticks))).Look(name);

    /// <summary>The tracks of an artist or album: the server's (if it has the group), then local ones not already there.</summary>
    public async Task<ListResult> GroupTracksAsync(LibraryGroup group, CancellationToken ct = default)
    {
        var elsewhere = new HashSet<string>(); // songs of another server album with this name; filled before local is read
        var local = group.Kind == GroupKind.Album
            ? Pool().Where(t => AlbumKey(t.AlbumBy, t.Album) == group.Key && !elsewhere.Contains(UnifiedLibrary.DedupeKey(t)))
            : Pool().Where(t => UnifiedLibrary.Normalize(t.Artist) == group.Key);
        if (group.ServerId is null)
            return new ListResult(local.Select(Listed).DistinctBy(UnifiedLibrary.DedupeKey).ToList());
        return await PageAsync(0, null, local, async (c, _) =>
        {
            if (group.Kind == GroupKind.Album)
            {
                foreach (var twin in _albumIds.GetValueOrDefault(group.Key, []).Remove(group.ServerId))
                    elsewhere.UnionWith(Arrive(await Client!.GetAlbumTracksAsync(twin, c)).Select(UnifiedLibrary.DedupeKey));
                return await Client!.GetAlbumTracksAsync(group.ServerId, c);
            }
            var tracks = new List<Track>();
            foreach (var album in await Client!.GetArtistAlbumsAsync(group.ServerId, c))
                tracks.AddRange(await Client.GetAlbumTracksAsync(album.Id, c));
            return tracks;
        }, ct, paged: false);
    }

    /// <summary>The server has this song too, and answers.</summary>
    private bool Covered(Track t) => t.Copy is not null && t.Source == TrackSource.Local && Up;

    private static string AlbumKey(string? artist, string? album) =>
        $"{UnifiedLibrary.Normalize(artist)}|{UnifiedLibrary.Normalize(album)}";

    private Dictionary<string, LibraryGroup> LocalGroups(GroupKind kind, Func<Track, string?> name, bool count = true, bool joined = true)
    {
        var groups = new Dictionary<string, LibraryGroup>();
        foreach (var t in _local)
        {
            if (name(t) is not { Length: > 0 } n || string.IsNullOrWhiteSpace(n) || !joined && t.Copy is not null)
                continue;
            var k = UnifiedLibrary.Normalize(n);
            groups[k] = groups.TryGetValue(k, out var g)
                ? g with { Count = count ? g.Count + 1 : 0 }
                : new LibraryGroup(kind, k, n, count ? 1 : 0);
        }
        return groups;
    }

    private async Task<(List<LibraryGroup> Groups, string? Message)> ServerListAsync(
        Func<CancellationToken, Task<List<LibraryGroup>>> call, CancellationToken ct)
    {
        if (Client is null)
        {
            _down = true;
            return ([], NotConnected);
        }
        try
        {
            var r = (await WithTimeout(call, ct), (string?)null);
            _down = false;
            return r;
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            _down = true;
            return ([], Describe(ex));
        }
    }

    private const string NotConnected = "Not connected to a server. Showing local music only.";

    private static (IReadOnlyList<LibraryGroup>, string?) Merge(
        List<LibraryGroup> server, IEnumerable<LibraryGroup> local, string? message, string empty)
    {
        var known = server.Select(g => g.Key).ToHashSet();
        var all = server.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Concat(local.Where(g => !known.Contains(g.Key)).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
            .ToList();
        if (message is null && all.Count == 0)
            message = empty;
        return (all, message);
    }

    /// <summary>Server tracks of this page first; on the first page local matches follow, minus any track the server listed
    /// on this page. Later pages skip what is in <paramref name="seen"/> and name the local rows they replace.</summary>
    private async Task<ListResult> PageAsync(int page, HashSet<string>? seen, IEnumerable<Track> localMatches,
        Func<CancellationToken, int, Task<IReadOnlyList<Track>>> server, CancellationToken ct, bool paged = true)
    {
        seen ??= [];
        IReadOnlyList<Track> remote = [];
        string? message = null;
        if (Client is null)
        {
            message = "Not connected to a server. Showing local music only.";
            _down = true;
        }
        else
        {
            try
            {
                remote = await WithTimeout(c => server(c, page * PageSize), ct);
                _down = false;
            }
            catch (Exception ex) when (IsServerFailure(ex, ct))
            {
                message = Describe(ex);
                _down = true;
            }
        }
        Arrive(remote);
        MarkOffline(remote);

        var tracks = new List<Track>();
        List<string>? superseded = null;
        foreach (var t in remote)
        {
            var key = UnifiedLibrary.DedupeKey(t);
            if (!seen.Add(key))
                continue;
            if (seen.Contains(LocalMark + key))
                (superseded ??= []).Add(key); // a local copy is already on screen: the server's replaces it
            tracks.Add(t);
        }
        var hasMore = paged && message is null && remote.Count >= PageSize;
        if (page == 0)
            foreach (var t in localMatches.Select(Listed))
            {
                var key = UnifiedLibrary.DedupeKey(t);
                // a joined song is the server's row already, so its own page has nothing to replace
                if (!seen.Contains(key) && seen.Add(t.Source == TrackSource.Server && Up ? key : LocalMark + key))
                    tracks.Add(t);
            }
        if (message is null && tracks.Count == 0 && page == 0)
            message = "Nothing found.";
        if (page > 0 && hasMore && tracks.Count == 0)
            return await PageAsync(page + 1, seen, localMatches, server, ct); // all of it was listed with the songs of this PC
        return new ListResult(tracks, message, hasMore, superseded);
    }

    private void MarkOffline(IEnumerable<Track> tracks)
    {
        if (Offline is null)
            return;
        foreach (var t in tracks)
            if (t.Source == TrackSource.Server && Offline.Has(t.Id))
                t.IsOffline = true;
    }

    private async Task<T> WithTimeout<T>(Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        return await call(cts.Token);
    }

    // A caller's own cancellation is not a server failure; a timeout is.
    private static bool IsServerFailure(Exception ex, CancellationToken ct) =>
        !ct.IsCancellationRequested && ex is HttpRequestException or SubsonicException or TaskCanceledException
            or System.Text.Json.JsonException or InvalidOperationException or NotSupportedException;

    private static string Describe(Exception ex, string then = "Showing local music only.") => ex switch
    {
        SubsonicException s => $"Server error: {s.Message} {then}",
        TaskCanceledException => $"Server did not answer in time. {then}",
        _ => $"Server unreachable. {then}",
    };

    private static bool Matches(Track t, string q) =>
        t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
        (t.Artist?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (t.Album?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (t.Genre?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);

    // ---- lyrics ----

    /// <summary>Lyrics for a track: a server track asks getLyricsBySongId then legacy getLyrics; a local track reads its .lrc or tag.
    /// Null when there are none (or the server cannot be reached).</summary>
    public async Task<Lyrics?> LyricsAsync(Track track, CancellationToken ct = default) =>
        await OwnLyricsAsync(track, ct) is { } own ? own
        : (track.Source == TrackSource.Local ? ServerCopy(track) : LocalCopy(track)) is { } other ? await OwnLyricsAsync(other, ct) : null;

    private async Task<Lyrics?> OwnLyricsAsync(Track track, CancellationToken ct)
    {
        if (track.Source == TrackSource.Local)
            return await Task.Run(() => LocalLyrics.Read(track.PlaybackUri), ct);
        if (Client is null)
            return null;
        try
        {
            try
            {
                if (await WithTimeout(c => Client.GetLyricsBySongIdAsync(track.Id, c), ct) is { } found)
                    return found;
            }
            catch (SubsonicException)
            {
                // an older server without the OpenSubsonic call: try the legacy one
            }
            return await WithTimeout(c => Client.GetLyricsAsync(track.Artist, track.Title, c), ct);
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            return null;
        }
    }

    // ---- playlists ----

    private static LibraryGroup ToGroup(PlaylistInfo p) => p.Source == TrackSource.Local
        ? new LibraryGroup(GroupKind.Playlist, "local|" + p.Id, p.Name, p.Count, null, "Local", p.Path)
        : new LibraryGroup(GroupKind.Playlist, "server|" + p.Id, p.Name, p.Count, p.Id, ReadOnly: p.ReadOnly, CoverArtId: p.CoverArtId);

    /// <summary>Server playlists, then the local M3U lists (read-only, marked Local).</summary>
    public async Task<(IReadOnlyList<LibraryGroup> Groups, string? Message)> PlaylistsAsync(CancellationToken ct = default)
    {
        var (server, message) = await ServerListAsync(async c =>
            (await Client!.GetPlaylistsAsync(c)).Where(p => !IsMarkList(p.Name)).Select(ToGroup).ToList(), ct);
        var all = SmartGroups().Concat(server.Concat(OwnGroups()).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
            .Concat(_localLists.Select(ToGroup).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)).ToList();
        // without a server a new playlist is made on this PC, so there is always a way to make one
        if (all.Count == 0 && (message is null || message == NotConnected && Own is not null))
            message = "No playlists yet. Press New playlist to make one.";
        return (all, message);
    }

    public async Task<ListResult> PlaylistTracksAsync(LibraryGroup group, CancellationToken ct = default)
    {
        if (group.Kind == GroupKind.Smart)
            return await SmartTracksAsync(group, ct);
        if (group.IsOwn)
            return OwnTracks(group);
        if (group.ServerId is null)
        {
            var tracks = new List<Track>();
            foreach (var path in M3u.Read(group.LocalPath ?? ""))
            {
                var known = _local.FirstOrDefault(t => string.Equals(t.Id, path, StringComparison.OrdinalIgnoreCase))
                            ?? (File.Exists(path) ? Local.LocalLibraryScanner.ReadTrack(path) : null);
                if (known is not null)
                    tracks.Add(known);
            }
            return new ListResult(tracks, tracks.Count == 0 ? "This playlist has no songs we can find." : null);
        }
        if (Client is null)
            return new ListResult([], "Connect to the server to open its playlists.");
        try
        {
            var tracks = Arrive(await WithTimeout(c => Client.GetPlaylistTracksAsync(group.ServerId, c), ct)).ToList();
            MarkOffline(tracks);
            if (Stars is not null)
                foreach (var t in tracks.Where(t => t.Source == TrackSource.Local))
                    t.Starred = Stars.Contains(t.Id);
            return new ListResult(tracks, tracks.Count == 0 ? "This playlist is empty. Add songs from any list." : null);
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            return new ListResult([], Describe(ex, "Try again."));
        }
    }

    /// <summary>Runs a playlist change; null on success, else what went wrong.</summary>
    private async Task<string?> ChangePlaylistAsync(Func<SubsonicClient, CancellationToken, Task> change, string failed, CancellationToken ct,
        bool limitWhole = true)
    {
        if (Client is null)
            return "Connect to the server to change its playlists.";
        try
        {
            if (limitWhole)
                await WithTimeout(async c =>
                {
                    await change(Client, c);
                    return 0;
                }, ct);
            else
                await change(Client, ct);
            return null;
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            return Describe(ex, failed);
        }
    }

    public const string ReadOnlyMessage = "Local playlists are read-only.";
    public const string LocalNotAddable = "Local songs cannot be added to a server playlist.";
    public const string ServerReadOnlyMessage = "The songs in this playlist can't be changed: it is a smart playlist or someone else's.";

    /// <summary>Why this playlist's songs cannot be changed, or null when they can.</summary>
    internal static string? Locked(LibraryGroup g) => g.ServerId is null ? ReadOnlyMessage : g.ReadOnly ? ServerReadOnlyMessage : null;

    public Task<string?> CreatePlaylistAsync(string name, IEnumerable<Track> tracks, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Task.FromResult<string?>("Give the playlist a name.");
        var seed = tracks.Select(t => Up ? ServerCopy(t) ?? t : t).ToList();
        // a server playlist cannot hold a song of this PC, and without a server there is nowhere else to keep one
        if (Own is not null && (Client is null || seed.Any(t => t.Source == TrackSource.Local)))
            return Task.FromResult(CreateOwn(name, seed));
        var ids = seed.Where(t => t.Source == TrackSource.Server).Select(t => t.Id).ToList();
        return ChangePlaylistAsync(async (c, k) => await c.CreatePlaylistAsync(name.Trim(), ids, k), "The playlist was not created.", ct);
    }

    public Task<string?> RenamePlaylistAsync(LibraryGroup g, string name, CancellationToken ct = default) =>
        g.ServerId is null ? Task.FromResult<string?>(ReadOnlyMessage)
        : g.IsOwn && !string.IsNullOrWhiteSpace(name) ? Task.FromResult(ChangeOwn(g, l => l with { Name = name.Trim() }))
        : string.IsNullOrWhiteSpace(name) ? Task.FromResult<string?>("Give the playlist a name.")
        : ChangePlaylistAsync((c, k) => c.RenamePlaylistAsync(g.ServerId, name.Trim(), k), "The playlist was not renamed.", ct);

    public Task<string?> DeletePlaylistAsync(LibraryGroup g, CancellationToken ct = default) =>
        g.ServerId is null ? Task.FromResult<string?>(ReadOnlyMessage)
        : g.IsOwn ? Task.FromResult(Own?.Remove(g.ServerId[OwnPlaylists.Prefix.Length..]) == true ? null : NotSaved)
        : ChangePlaylistAsync((c, k) => c.DeletePlaylistAsync(g.ServerId, k), "The playlist was not deleted.", ct);

    public Task<string?> AddToPlaylistAsync(LibraryGroup g, Track t, CancellationToken ct = default) =>
        Locked(g) is { } why ? Task.FromResult<string?>(why)
        : g.IsOwn ? Task.FromResult(ChangeOwn(g, l => l with { Songs = [.. l.Songs, QueueStore.Entry.From(t)] }))
        : t.Source == TrackSource.Local && ServerCopy(t) is { } there ? AddToPlaylistAsync(g, there, ct)
        : t.Source == TrackSource.Local ? Task.FromResult<string?>(LocalNotAddable)
        : ChangePlaylistAsync((c, k) => c.AddToPlaylistAsync(g.ServerId!, t.Id, k), "The song was not added.", ct);

    /// <summary>Puts these songs, in this order, in place of what the playlist holds.</summary>
    public Task<string?> ReplacePlaylistAsync(LibraryGroup g, IReadOnlyList<string> songIds, CancellationToken ct = default) =>
        Locked(g) is { } why ? Task.FromResult<string?>(why)
        : g.IsOwn ? Task.FromResult(ReplaceOwn(g, songIds))
        : ChangePlaylistAsync((c, k) => c.ReplacePlaylistAsync(g.ServerId!, songIds, Timeout, k), "The change did not finish.", ct, limitWhole: false);

    /// <summary>The song ids a server playlist holds now.</summary>
    public async Task<(List<string> Ids, string? Error)> PlaylistIdsAsync(LibraryGroup g, CancellationToken ct = default)
    {
        if (g.IsOwn)
            return OwnIds(g);
        List<string> ids = [];
        var error = await ChangePlaylistAsync(async (c, k) => ids = (await c.GetPlaylistTracksAsync(g.ServerId!, k)).Select(t => t.Id).ToList(),
            "The playlist could not be read.", ct);
        return (ids, error);
    }

    /// <summary>Removes the song at <paramref name="index"/> (its position in the playlist).</summary>
    public Task<string?> RemoveFromPlaylistAsync(LibraryGroup g, int index, CancellationToken ct = default) =>
        Locked(g) is { } why ? Task.FromResult<string?>(why)
        : g.IsOwn ? Task.FromResult(RemoveOwn(g, index))
        : ChangePlaylistAsync((c, k) => c.RemoveFromPlaylistAsync(g.ServerId!, index, k), "The song was not removed.", ct);

    // ---- mixes and shuffle ----

    private const int MostSeeds = 50, ServerSample = 500, FavoritesInShuffle = 40;

    /// <summary>Sorting by this, highest first, shuffles so that heavier songs tend to come early; disliked ones come last.</summary>
    public static double ShuffleKey(int weight, Random rng) => weight <= Never ? rng.NextDouble() - 1 : Math.Pow(rng.NextDouble(), 1.0 / weight);

    /// <summary>Songs like the seeds, from the server and this PC (see <see cref="SongMix"/>). A server call that fails or is
    /// too slow only leaves its songs out.</summary>
    public async Task<IReadOnlyList<MixPick>> MixAsync(MixRequest request, CancellationToken ct = default)
    {
        // the first seed is the song asked about: always kept
        var seeds = request.Seeds.Take(1).Concat(request.Seeds.Skip(1).OrderBy(_ => System.Random.Shared.Next())).Take(MostSeeds).ToList();
        if (seeds.Count == 0)
            return [];

        IReadOnlyList<Track>[] lists = [];
        List<Task<IReadOnlyList<Track>>> similar = [], others = [];
        if (Client is { } client)
        {
            // all at once under one deadline, so a slow or unsupported call neither stacks up nor loses the rest
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(Timeout);
            async Task<IReadOnlyList<Track>> Try(Func<CancellationToken, Task<IReadOnlyList<Track>>> call)
            {
                try
                {
                    return await call(deadline.Token);
                }
                catch (Exception ex) when (IsServerFailure(ex, ct))
                {
                    return [];
                }
            }
            foreach (var id in seeds.Select(s => s.ArtistId).OfType<string>().Distinct().Take(3))
                similar.Add(Try(c => client.GetSimilarSongsAsync(id, SongMix.Size, c)));
            foreach (var artist in seeds.Select(s => s.Artist).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct().Take(3))
                others.Add(Try(c => client.GetTopSongsAsync(artist!, SongMix.Size, c)));
            async Task<IReadOnlyList<Track>> ByGenre()
            {
                var genres = await RelatedGenresAsync(client, seeds, ct);
                var found = await Task.WhenAll(genres.Select(g => Try(c => client.GetSongsByGenreAsync(g, 0, ServerSample, c))));
                return found.SelectMany(l => l).ToList();
            }
            others.Add(ByGenre());
            others.Add(Try(client.GetStarredSongsAsync));
            others.Add(Try(c => client.GetRandomSongsAsync(ServerSample, c)));
            var marks = RefreshMarksAsync(ct); // beside the other calls, so a slow server is waited for once
            lists = await Task.WhenAll(similar.Concat(others));
            await marks;
        }

        var server = Arrive(lists.SelectMany(l => l).ToList()).ToList();
        if (_marksOf == Client)
            server.AddRange(_likes.Values); // the random sample may miss them
        MarkOffline(server);
        var pool = server.Concat(Pool().Select(Listed)).ToList(); // server first: it wins over the local copy of a song

        // a queue restored from disk or a playlist entry can lack the year or genre the library copy has
        var known = new Dictionary<string, Track>();
        foreach (var t in pool.Where(t => t.Year > 0 || t.Genre is { Length: > 0 }))
            known.TryAdd(SongMix.SongKey(t), t);
        var full = seeds.Select(s => (s.Year == 0 || string.IsNullOrEmpty(s.Genre)) && known.TryGetValue(SongMix.SongKey(s), out var k) ? k : s).ToList();

        return SongMix.Build(request with
        {
            Seeds = full,
            Taste = Weights(),
            Sound = t => LocalCopy(t) is { } file ? request.Sound(file) : null, // a server song sounds like its copy here
            Similar = lists.Take(similar.Count).SelectMany(l => l).Select(SongMix.SongKey).ToHashSet(),
        }, pool, System.Random.Shared);
    }

    /// <summary>The server's genres that share a word with the seeds', closest first: the random sample alone would miss
    /// most of a big library's matching songs.</summary>
    private async Task<IReadOnlyList<string>> RelatedGenresAsync(SubsonicClient client, List<Track> seeds, CancellationToken ct)
    {
        var words = seeds.SelectMany(s => SongMix.GenreWords(s.Genre)).ToHashSet();
        if (words.Count == 0)
            return [];
        try
        {
            return (await WithTimeout(client.GetGenresAsync, ct))
                .Select(g => (g.Name, Shared: SongMix.GenreWords(g.Name).Count(words.Contains), g.Count))
                .Where(g => g.Shared > 0).OrderByDescending(g => g.Shared).ThenByDescending(g => g.Count)
                .Take(5).Select(g => g.Name).ToList();
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<Track>> StarredOnServerAsync(CancellationToken ct)
    {
        if (Client is not { } client)
            return [];
        try
        {
            var songs = Arrive(await WithTimeout(client.GetStarredSongsAsync, ct));
            MarkOffline(songs);
            return songs;
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            return [];
        }
    }
    /// <summary>A shuffled mix of server random songs and local songs, for the Shuffle all button.</summary>
    public async Task<IReadOnlyList<Track>> ShuffleAllAsync(CancellationToken ct = default)
    {
        // the three server calls side by side, so a slow server is waited for once
        var marks = RefreshMarksAsync(ct);
        var random = Client is null ? null : PageAsync(0, null, [], (c, _) => Client.GetRandomSongsAsync(200, c), ct, paged: false);
        var starred = StarredOnServerAsync(ct);
        var server = random is null ? [] : (await random).Tracks;
        var hearted = await starred;
        await marks;
        var weight = Weights();
        // a random draw of a big library would hardly ever hold a favorite: some are always put in
        var favorites = _local.Where(t => weight(t) > Plain).Concat(hearted).ToList();
        if (_marksOf == Client)
            favorites.AddRange(_likes.Values);
        var seen = new HashSet<string>();
        var pool = server.Concat(favorites.OrderBy(_ => System.Random.Shared.Next()).Take(FavoritesInShuffle))
            .Concat(_local.OrderBy(_ => System.Random.Shared.Next()).Take(200)).Select(Listed)
            .Where(t => weight(t) > Never && seen.Add(UnifiedLibrary.DedupeKey(t)));
        return pool.OrderByDescending(t => ShuffleKey(weight(t), System.Random.Shared)).ToList();
    }
}
