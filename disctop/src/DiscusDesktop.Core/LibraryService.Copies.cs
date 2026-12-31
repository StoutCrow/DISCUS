using System.Collections.Concurrent;
using System.Text.Json;

namespace DiscusDesktop.Core;

// A song that is on the server and on this PC is one song (SongCopies says which are). While the server answers its row is the
// server's, without the server it is the file's; heart, rating, like and plays of both count for either. docs/song-copies.md
public sealed partial class LibraryService
{
    /// <summary>What the server said about a song, before anything of this PC is added to it. No address: that carries the login.</summary>
    private sealed record ServerSong(QueueStore.Entry Song, long Size, string? Advisory, int Year, int Plays, DateTime? Played, string? Isrc, Mark Mark = Mark.None)
    {
        public static ServerSong From(Track t) => new(QueueStore.Entry.From(t), t.Size, t.Advisory, t.Year, t.PlayCount, t.Played, t.Isrc);

        /// <summary>Whether this could change which songs are the same.</summary>
        public bool Reads(ServerSong other) => (Song.Title, Song.Artist, Song.Album, Song.Seconds, Size, Advisory)
            == (other.Song.Title, other.Song.Artist, other.Song.Album, other.Song.Seconds, other.Size, other.Advisory);

        public Track ToTrack(string uri) => new()
        {
            Id = Song.Id, Title = Song.Title, Artist = Song.Artist, Album = Song.Album, AlbumArtist = Song.AlbumArtist, Genre = Song.Genre,
            Duration = TimeSpan.FromSeconds(Song.Seconds), Source = TrackSource.Server, PlaybackUri = uri, CoverArtId = Song.CoverArtId,
            ArtistId = Song.ArtistId, AlbumId = Song.AlbumId, Gain = Song.Gain, Format = Song.Format, Starred = Song.Starred, Rating = Song.Rating,
            Mbid = Song.Mbid, Isrc = Isrc, Year = Year, Size = Size, Advisory = Advisory, PlayCount = Plays, Played = Played,
        };
    }

    /// <summary>What a copy that went away held, kept for the one that is left until it comes back.</summary>
    private sealed record Kept(string From, bool Starred, int Rating, Mark Mark, int Plays, DateTime? Played)
    {
        public bool Holds => Starred || Rating > 0 || Mark != Mark.None || Plays > 0;
    }

    private sealed record CopiesFile(string? Server, List<ServerSong> Songs, Dictionary<string, Kept> Kept);

    private readonly object _copyLock = new(), _copyFileLock = new();
    private ConcurrentDictionary<string, ServerSong> _known = new();
    private ConcurrentDictionary<string, Kept> _kept = new(StringComparer.OrdinalIgnoreCase);
    private volatile SongCopies _copies = SongCopies.None;
    private string? _knownOf;
    private volatile bool _whole; // the server has told of every song it has

    /// <summary>Where the server's song list is kept for the next start; null keeps none.</summary>
    public string? CopiesPath { get; set; }

    /// <summary>True for a server id and a path of this PC that the user said are different songs.</summary>
    public Func<string, string, bool>? IsSplit { get; set; }

    /// <summary>Other songs were joined than the last list said. Comes on any thread.</summary>
    public event Action? CopiesFound;

    public static string SplitKey(string serverId, string path) => $"{serverId}|{path}";

    private bool Up => Client is not null && !_down;

    /// <summary>Reads the kept song list of this server, so songs are joined before the server has answered.</summary>
    public void LoadCopies(string server)
    {
        try
        {
            if (CopiesPath is null || JsonSerializer.Deserialize<CopiesFile>(File.ReadAllText(CopiesPath)) is not { } file || file.Server != server)
                return;
            lock (_copyLock)
            {
                if (_known.IsEmpty)
                    _known = new(file.Songs.Select(s => KeyValuePair.Create(s.Song.Id, s)));
                _kept = new(file.Kept, StringComparer.OrdinalIgnoreCase);
                _knownOf = server;
            }
            FindCopies();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // read from the server again
        }
    }

    /// <summary>Reads every song of the server, so that each copy is found wherever it sits in a list.</summary>
    public async Task LearnServerAsync(string server)
    {
        if (_knownOf != server)
            ForgetServer();
        _knownOf = server;
        var before = _copies.Pairs.ToHashSet();
        await ReadAllAsync(again: true);
        if (!before.SetEquals(_copies.Pairs))
            CopiesFound?.Invoke();
    }

    /// <summary>Signed out, or another server: nothing is known of its songs.</summary>
    public void ForgetServer()
    {
        lock (_copyLock)
        {
            _known = new();
            _kept = new(StringComparer.OrdinalIgnoreCase);
            _knownOf = null;
            _whole = false;
        }
        FindCopies();
    }

    /// <summary>Works out again which songs are the same; also after a split or its undo.</summary>
    public void FindCopies()
    {
        lock (_copyLock)
            _copies = new SongCopies(_known.Values.OrderBy(s => s.Song.Id, StringComparer.Ordinal).Select(s => s.ToTrack("")), _local, IsSplit);
        Dress(_local);
        Dress(_serverAll);
        _merged = null;
    }

    /// <summary>Gives rows that came from somewhere else (a restored queue) what is known of their song.</summary>
    public void Dress(IEnumerable<Track> tracks)
    {
        foreach (var t in tracks)
            Dress(t);
    }

    private void Dress(Track t)
    {
        t.SongKey = _copies.KeyOf(t);
        t.Copy = _copies.Other(t);
        var kept = _kept.GetValueOrDefault(t.Id);
        var path = t.Source == TrackSource.Local ? t.Id : t.Copy?.Id;
        var there = _known.GetValueOrDefault(t.Source == TrackSource.Server ? t.Id : t.Copy?.Id ?? "");
        if (t.Source == TrackSource.Server && there is null)
            return; // not one of this server's: it stays as it came
        var told = there is not null || kept is not null;
        if (told || Stars is not null)
            t.Starred = there?.Song.Starred == true || (path is not null && Stars?.Contains(path) == true) || kept?.Starred == true;
        if (told || Ratings is not null)
            t.Rating = there?.Song.Rating is > 0 and var given ? given
                : path is not null && Ratings?.Of(path) is > 0 and var own ? own : kept?.Rating ?? 0;
        if (!told)
            return;
        t.PlayCount = Math.Max(there?.Plays ?? 0, kept?.Plays ?? 0);
        t.Played = there?.Played > kept?.Played || kept?.Played is null ? there?.Played : kept.Played;
    }

    /// <summary>Every answer of the server goes through here before it is listed.</summary>
    private IReadOnlyList<Track> Arrive(IReadOnlyList<Track> tracks)
    {
        var news = false;
        foreach (var t in tracks.Where(t => t.Source == TrackSource.Server))
        {
            var said = ServerSong.From(t);
            if (!_known.TryGetValue(t.Id, out var had) || !had.Reads(said))
                news = true;
            _known[t.Id] = said with { Mark = had?.Mark ?? Mark.None };
        }
        if (news)
            FindCopies();
        Dress(tracks);
        return tracks;
    }

    /// <summary>The whole list of the server: what is not in it is gone, and what only it held goes to the copy that is left.</summary>
    private void ArriveAll(IReadOnlyList<Track> tracks)
    {
        var (had, joined) = (_known, _copies);
        var now = new ConcurrentDictionary<string, ServerSong>(tracks.DistinctBy(t => t.Id).Select(t =>
            KeyValuePair.Create(t.Id, ServerSong.From(t) with { Mark = _marksOf == Client ? ListedMark(t.Id) : had.GetValueOrDefault(t.Id)?.Mark ?? Mark.None })));
        lock (_copyLock)
            _known = now;
        _whole = true;
        FindCopies();
        var here = _local.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in had.Values.Where(s => !now.ContainsKey(s.Song.Id)))
            if (joined.LocalFor(gone.Song.Id) is { } file && here.Contains(file.Id))
                Keep(_copies.ServerFor(file.Id)?.Id ?? file.Id, new Kept(gone.Song.Id, gone.Song.Starred, gone.Song.Rating, gone.Mark, gone.Plays, gone.Played));
        foreach (var (id, kept) in _kept)
            if (now.ContainsKey(kept.From))
                _kept.TryRemove(id, out _); // it is back and speaks for itself
        Dress(_local);
        Dress(tracks);
        SaveCopies();
    }

    /// <summary>Files that are gone leave their heart, rating and like to the server's copy.</summary>
    private void LocalChanged(IReadOnlyList<Track> had, SongCopies joined)
    {
        var here = _local.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var gone in had.Where(t => !here.Contains(t.Id)))
            if (joined.ServerFor(gone.Id) is { } there && _known.ContainsKey(there.Id))
                changed |= Keep(there.Id, new Kept(gone.Id, Stars?.Contains(gone.Id) == true, Ratings?.Of(gone.Id) ?? 0, Marks?.Of(gone.Id) ?? Mark.None, 0, null));
        foreach (var (id, kept) in _kept)
            if (here.Contains(kept.From))
                changed |= _kept.TryRemove(id, out _);
        if (changed)
        {
            Dress(_local);
            SaveCopies();
        }
    }

    private bool Keep(string id, Kept marks)
    {
        if (!marks.Holds)
            return false;
        _kept[id] = marks;
        return true;
    }

    private void SaveCopies()
    {
        if (CopiesPath is not { } path || _knownOf is not { } server)
            return;
        var file = new CopiesFile(server, [.. _known.Values], new(_kept));
        _ = Task.Run(() =>
        {
            try
            {
                lock (_copyFileLock)
                    KeptJson.Write(path, file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // read from the server again next time
            }
        });
    }

    /// <summary>Every song of the server is in this list already, so there is no next page to ask for.</summary>
    private bool AllListed(HashSet<string> seen) => _whole && _known.Values.All(s => seen.Contains(UnifiedLibrary.DedupeKey(Keyed(s))));

    private Track Keyed(ServerSong s)
    {
        var t = s.ToTrack("");
        t.SongKey = _copies.KeyOf(t);
        return t;
    }

    // ---- the other copy ----

    /// <summary>The row to list for a song of this PC: the server's while it answers and has the song, else the file's.</summary>
    private Track Listed(Track t)
    {
        if (t.Source != TrackSource.Local || !Up || _copies.ServerFor(t.Id) is not { } there || ServerTrack(there.Id) is not { } song)
            return t;
        MarkOffline([song]);
        return song;
    }

    private Track? ServerTrack(string id)
    {
        if (!_known.TryGetValue(id, out var s))
            return null;
        var song = s.ToTrack(Client?.BuildStreamUrl(id, s.Song.Format) ?? "");
        Dress(song);
        return song;
    }

    /// <summary>The server's copy of a song: itself when it is the server's, else the one joined with it.</summary>
    public Track? ServerCopy(Track track) => track.Source == TrackSource.Server ? track
        : _copies.ServerFor(track.Id) is { } there ? ServerTrack(there.Id) : null;

    /// <summary>The file on this PC for a track: itself when local, else the song joined with it.</summary>
    public Track? LocalCopy(Track track)
    {
        if (track.Source == TrackSource.Local)
            return track;
        if (_known.TryGetValue(track.Id, out _))
            return _copies.LocalFor(track.Id);
        // the server has not told of it yet: a restored queue, or a list from elsewhere
        return (_byKey ??= _local.ToLookup(UnifiedLibrary.TagKey))[UnifiedLibrary.TagKey(track)]
            .FirstOrDefault(t => SongCopies.SameRecording(track, t) && IsSplit?.Invoke(track.Id, t.Id) != true);
    }

    private ILookup<string, Track>? _byKey; // built at the first look after a scan: this runs at every track change

    /// <summary>Songs of the other side that the user said are not this one.</summary>
    public IReadOnlyList<Track> PartedFrom(Track track) => IsSplit is not { } split ? []
        : track.Source == TrackSource.Server ? _local.Where(t => split(track.Id, t.Id)).ToList()
        : _known.Keys.Where(id => split(id, track.Id)).Select(ServerTrack).OfType<Track>().ToList();

    /// <summary>Where else a song plays from when <paramref name="failed"/> could not be opened; null when nowhere.</summary>
    public string? OtherAddress(Track track, string failed)
    {
        if (!failed.StartsWith("http", StringComparison.OrdinalIgnoreCase) && failed.Length > 0)
            return Client is { } client && ServerCopy(track) is { } there ? client.BuildStreamUrl(there.Id, there.Format) : null;
        return LocalCopy(track) is { } file && File.Exists(file.PlaybackUri) ? file.PlaybackUri : null;
    }

    /// <summary>A play of the file and a play of the server's song are plays of one song.</summary>
    public QueueStore.Entry OneSong(QueueStore.Entry e) =>
        e.Local && _copies.ServerFor(e.Id) is { } there && _known.TryGetValue(there.Id, out var s) ? s.Song : e;

    // ---- marks of a joined song: the server keeps them, and what the file had is taken off with them ----

    private const string MadeThere = "This was set on the server. Connect to it to change that.";

    /// <summary>The server took a change: what this PC held for the song no longer counts.</summary>
    private void Took(string serverId, Func<ServerSong, ServerSong> change, Action<string> clear, Func<Kept, Kept> without)
    {
        if (_known.TryGetValue(serverId, out var s))
            _known[serverId] = change(s);
        var file = _copies.LocalFor(serverId);
        try
        {
            if (file is not null)
                clear(file.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // it shows again at the next start; the server has the change
        }
        foreach (var id in new[] { serverId, file?.Id }.OfType<string>())
            if (_kept.TryGetValue(id, out var kept))
                _kept[id] = without(kept);
        if (file is not null)
            Dress(file);
        SaveCopies();
    }

    /// <summary>Rates a song, 0 to take it off. Throws when it could not be saved.</summary>
    public async Task RateAsync(Track track, int rating, CancellationToken ct = default)
    {
        if (track.Source == TrackSource.Local && Up && ServerCopy(track) is { } there)
        {
            await RateAsync(there, rating, ct);
            track.Rating = rating;
            return;
        }
        if (track.Source == TrackSource.Local)
        {
            if (ServerCopy(track)?.Id is { } id && _known[id].Song.Rating > 0)
                throw new InvalidOperationException(MadeThere);
            (Ratings ?? throw new InvalidOperationException("Ratings are not available.")).Set(track, rating);
            return;
        }
        if (Client is not { } client)
            throw new InvalidOperationException("Connect to the server to rate its songs.");
        await client.SetRatingAsync(track.Id, rating, ct);
        track.Rating = rating;
        Took(track.Id, s => s with { Song = s.Song with { Rating = rating } }, path => Ratings?.Clear(path), k => k with { Rating = 0 });
        Follow(track);
    }

    private Mark ListedMark(string id) => _dislikes.ContainsKey(id) ? Mark.Disliked : _likes.ContainsKey(id) ? Mark.Liked : Mark.None;
}
