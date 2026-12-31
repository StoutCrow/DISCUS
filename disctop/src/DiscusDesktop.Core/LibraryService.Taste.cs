using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core;

public enum Mark
{
    None,
    Liked,
    Disliked,
}

/// <summary>Likes and dislikes on local songs, kept in the settings folder; the music files are not touched.</summary>
public sealed class LocalMarks
{
    private readonly string _path;
    private readonly Dictionary<string, string> _marks;
    private readonly bool _unreadable;

    public LocalMarks(string path)
    {
        _path = path;
        _marks = KeptJson.Read<Dictionary<string, string>>(path, out _unreadable) ?? [];
    }

    public Mark Of(string trackId) => _marks.GetValueOrDefault(trackId) switch
    {
        "like" => Mark.Liked,
        "dislike" => Mark.Disliked,
        _ => Mark.None,
    };

    /// <summary>Saves the mark. Throws when the file cannot be written.</summary>
    public void Set(string trackId, Mark mark)
    {
        if (Of(trackId) == mark)
            return;
        if (_unreadable)
            throw new IOException("The saved likes could not be read, so they were left as they are. Restart Disctop and try again.");
        if (mark == Mark.None)
            _marks.Remove(trackId);
        else
            _marks[trackId] = mark == Mark.Liked ? "like" : "dislike";
        KeptJson.Write(_path, _marks);
    }
}

// Like, dislike and heart, saved the way docs/likes.md says so that the phone app reads the same.
public sealed partial class LibraryService
{
    public const string LikesList = "Discus likes", DislikesList = "Discus dislikes";

    public const string HeartedMessage = "This song is a favorite, which counts for more than a like or dislike. Remove it from favorites first.";

    /// <summary>How much a shuffle or mix wants a song; <see cref="Never"/> is a disliked one.</summary>
    public const int Never = 0, Plain = 1, Liked = 2, Hearted = 3;

    public LocalMarks? Marks { get; set; }

    private IReadOnlyDictionary<string, Track> _likes = new Dictionary<string, Track>(), _dislikes = new Dictionary<string, Track>();
    private SubsonicClient? _marksOf; // the server the two above were read from
    private readonly SemaphoreSlim _marking = new(1, 1); // one read or change at a time: a slow read must not undo a new mark

    public static bool IsMarkList(string name) => name is LikesList or DislikesList || BurnRequest.NameIn(name) is not null;

    public Mark MarkOf(Track t)
    {
        if (t.Starred)
            return Mark.None; // the heart stands in for both
        var (id, path) = t.Source == TrackSource.Server ? (t.Id, _copies.LocalFor(t.Id)?.Id) : (_copies.ServerFor(t.Id)?.Id, t.Id);
        var mark = id is not null && _marksOf == Client ? ListedMark(id) : Mark.None;
        if (mark == Mark.None && path is not null && Marks is not null)
            mark = Marks.Of(path);
        return mark == Mark.None && _kept.TryGetValue(t.Id, out var kept) ? kept.Mark : mark;
    }

    /// <summary>The weight of each song as things stand now. A local copy of a marked server song, or the other way round,
    /// counts as that song.</summary>
    public Func<Track, int> Weights()
    {
        HashSet<string> liked = [], disliked = [];
        if (_marksOf == Client)
        {
            liked.UnionWith(_likes.Values.Where(t => !t.Starred).Select(SongMix.SongKey));
            disliked.UnionWith(_dislikes.Values.Where(t => !t.Starred).Select(SongMix.SongKey));
        }
        foreach (var t in _local)
            if (MarkOf(t) is var mark && mark != Mark.None)
                (mark == Mark.Liked ? liked : disliked).Add(SongMix.SongKey(t));
        return t =>
        {
            if (t.Starred)
                return Hearted;
            if (!_kept.IsEmpty && _kept.TryGetValue(t.Id, out var kept) && kept.Mark != Mark.None)
                return kept.Mark == Mark.Liked ? Liked : Never;
            var key = SongMix.SongKey(t);
            return disliked.Contains(key) ? Never : liked.Contains(key) ? Liked : Plain;
        };
    }

    /// <summary>Reads the two lists again. One that cannot be read keeps what it held.</summary>
    public async Task RefreshMarksAsync(CancellationToken ct = default)
    {
        if (Client is not { } client)
            return;
        await _marking.WaitAsync(ct);
        try
        {
            if (_marksOf != client)
            {
                _likes = new Dictionary<string, Track>();
                _dislikes = new Dictionary<string, Track>();
                _marksOf = client;
            }
            var all = await WithTimeout(client.GetPlaylistsAsync, ct);
            async Task<Dictionary<string, Track>> Read(string name)
            {
                var songs = new Dictionary<string, Track>();
                foreach (var list in MarkLists(client, all, name))
                    foreach (var t in Arrive(await WithTimeout(c => client.GetPlaylistTracksAsync(list.Id, c), ct)))
                        songs[t.Id] = t;
                return songs;
            }
            _likes = await Read(LikesList);
            _dislikes = await Read(DislikesList);
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
        }
        finally
        {
            _marking.Release();
        }
    }

    internal static IEnumerable<PlaylistInfo> MarkLists(SubsonicClient client, IReadOnlyList<PlaylistInfo> all, string name) =>
        all.Where(p => p.Name == name && (p.Owner is null || p.Owner.Equals(client.Username, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Id, StringComparer.Ordinal);

    /// <summary>Likes, dislikes or (with <see cref="Mark.None"/>) unmarks a song. Null on success, else what went wrong.</summary>
    public async Task<string?> SetMarkAsync(Track track, Mark mark, CancellationToken ct = default)
    {
        if (track.Starred && mark != Mark.None)
            return HeartedMessage;
        if (track.Source == TrackSource.Local && Up && ServerCopy(track) is { } there)
            return await SetMarkAsync(there, mark, ct);
        if (track.Source == TrackSource.Local)
        {
            if (Marks is null)
                return "Likes are not available.";
            try
            {
                Marks.Set(track.Id, mark);
                if (_kept.TryGetValue(track.Id, out var kept) && kept.Mark != Mark.None)
                {
                    _kept[track.Id] = kept with { Mark = Mark.None };
                    SaveCopies();
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"Could not save that: {ex.Message}";
            }
        }
        if (Client is not { } client)
            return "Connect to the server to like or dislike its songs.";
        if (_marksOf != client)
            await RefreshMarksAsync(ct); // the lists changed below are read again there
        await _marking.WaitAsync(ct);
        try
        {
            var all = await WithTimeout(client.GetPlaylistsAsync, ct);
            // the old mark goes first, so a failure leaves the song with none
            if (mark != Mark.Liked)
                await Unlist(LikesList);
            if (mark != Mark.Disliked)
                await Unlist(DislikesList);
            if (mark != Mark.None)
                await Enlist(mark == Mark.Liked ? LikesList : DislikesList);
            Took(track.Id, s => s with { Mark = mark }, path => Marks?.Set(path, Mark.None), k => k with { Mark = Mark.None });
            return null;

            async Task Unlist(string name)
            {
                foreach (var list in MarkLists(client, all, name))
                {
                    var songs = await WithTimeout(c => client.GetPlaylistTracksAsync(list.Id, c), ct);
                    var at = songs.Select((t, i) => (t.Id, i)).Where(x => x.Id == track.Id).Select(x => x.i).ToList();
                    if (at.Count > 0)
                        await WithTimeout(async c => { await client.EditPlaylistAsync(list.Id, at, [], c); return 0; }, ct);
                }
                Remember(name, false);
            }

            async Task Enlist(string name)
            {
                if (MarkLists(client, all, name).FirstOrDefault() is not { } list)
                    await WithTimeout(c => client.CreatePlaylistAsync(name, [track.Id], c), ct);
                else if ((await WithTimeout(c => client.GetPlaylistTracksAsync(list.Id, c), ct)).All(t => t.Id != track.Id))
                    await WithTimeout(async c => { await client.AddToPlaylistAsync(list.Id, track.Id, c); return 0; }, ct);
                Remember(name, true);
            }
        }
        catch (Exception ex) when (IsServerFailure(ex, ct))
        {
            return Describe(ex, "Try again.");
        }
        finally
        {
            _marking.Release();
        }

        void Remember(string name, bool on)
        {
            var next = new Dictionary<string, Track>(name == LikesList ? _likes : _dislikes);
            if (on)
                next[track.Id] = track;
            else
                next.Remove(track.Id);
            if (name == LikesList)
                _likes = next;
            else
                _dislikes = next;
        }
    }
}
