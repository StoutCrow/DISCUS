using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core.Flick;

/// <summary>Turns a sent queue into songs that play here, and a queue here into one that can be sent. Songs are matched by
/// the rule shared with the listening history (<see cref="SongGroups"/>): server id when the title matches too, then the
/// MusicBrainz id, then title, artist and album with a length within 3 seconds.</summary>
public static class FlickSongs
{
    private const int ListFrom = 50; // above this many songs, read the server's list instead of asking song by song
    private const int PageSize = 500;

    /// <summary>The playable songs, the place in them, how many were left out, and how many of those could not be checked in
    /// time (the rest are not here). Null when the song the queue was at is not here. The current song is looked up first;
    /// the others get until <paramref name="deadline"/>, so the answer reaches the other device before it gives up.</summary>
    public static async Task<(IReadOnlyList<Track> Tracks, int Index, int Skipped, int Unchecked)?> FindAsync(
        FlickHandoff handoff, IReadOnlyList<Track> local, SubsonicClient? client, TimeSpan deadline, CancellationToken ct = default)
    {
        var here = new SongGroups();
        foreach (var t in local)
            here.Add(QueueStore.Entry.From(t), t);
        var found = new Track?[handoff.Songs.Count];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(deadline);
        found[handoff.Index] = (await FindOneAsync(handoff.Songs[handoff.Index], here, client, limit.Token, ct)).Track;
        if (found[handoff.Index] is null)
            return null;
        // a long queue on a slow server: a few pages of the whole library are far quicker than a request a song
        var (listed, complete) = client is not null && handoff.Songs.Count > ListFrom
            ? await ListAsync(client, limit.Token, ct)
            : (null, false);
        var slots = new SemaphoreSlim(16);
        var same = new Dictionary<FlickSong, Task<(Track? Track, bool Checked)>>(); // a song queued twice is looked up once
        var rest = new List<(int At, Task<(Track? Track, bool Checked)> Song)>();
        for (var i = 0; i < handoff.Songs.Count; i++)
        {
            if (i == handoff.Index)
                continue;
            var song = handoff.Songs[i];
            if (!same.TryGetValue(song, out var looking))
                same[song] = looking = LookAsync(song);
            rest.Add((i, looking));
        }
        var unchecked_ = 0;
        foreach (var (at, song) in rest)
        {
            var (track, wasChecked) = await song;
            found[at] = track;
            if (track is null && !wasChecked)
                unchecked_++;
        }
        ct.ThrowIfCancellationRequested();
        var tracks = found.Where(t => t is not null).Select(t => t!).ToList();
        return (tracks, found.Take(handoff.Index).Count(t => t is not null), found.Length - tracks.Count, unchecked_);

        async Task<(Track?, bool)> LookAsync(FlickSong song)
        {
            if (listed?.Find(Wanted(song)) is { } onServer)
                return (onServer, true);
            if (complete)
                return (Local(song, here), true); // the whole list was read: not on the server
            try
            {
                await slots.WaitAsync(limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (Local(song, here), false); // out of time: what this PC already knows
            }
            try
            {
                return await FindOneAsync(song, here, client, limit.Token, ct);
            }
            finally
            {
                slots.Release();
            }
        }
    }

    /// <summary>The server's songs, four pages at a time. Complete is false when time ran out, the server failed, or it
    /// gives no list for an empty search; what did arrive is still used.</summary>
    private static async Task<(SongGroups? Songs, bool Complete)> ListAsync(SubsonicClient client, CancellationToken limit, CancellationToken ct)
    {
        var songs = new SongGroups();
        var any = false;
        try
        {
            for (var offset = 0; ; offset += 4 * PageSize)
            {
                var pages = await Task.WhenAll(Enumerable.Range(0, 4)
                    .Select(i => client.SearchSongsAsync("", offset + i * PageSize, PageSize, limit)));
                foreach (var t in pages.SelectMany(p => p))
                {
                    songs.Add(QueueStore.Entry.From(t), t);
                    any = true;
                }
                if (pages.Any(p => p.Count < PageSize))
                    return (songs, any);
            }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or SubsonicException
            || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return (songs, false);
        }
    }

    private static QueueStore.Entry Wanted(FlickSong s) => new(s.TrackId ?? "", s.Title, s.Artist, s.Album, null, s.DurationSec, false,
        null, null, null, null, null, Mbid: s.Mbid);

    private static Track? Local(FlickSong song, SongGroups here) => here.Find(Wanted(song));

    /// <summary>Checked is false when the server could not be asked, so "not found" is not known.</summary>
    private static async Task<(Track? Track, bool Checked)> FindOneAsync(FlickSong song, SongGroups here, SubsonicClient? client, CancellationToken limit, CancellationToken ct)
    {
        var asked = true;
        if (client is not null)
        {
            var wanted = Wanted(song);
            try
            {
                if (!string.IsNullOrEmpty(song.TrackId))
                    try
                    {
                        if (await client.GetSongAsync(song.TrackId, limit) is { } byId && SongGroups.SameText(byId.Title, song.Title))
                            return (byId, true);
                    }
                    catch (SubsonicException)
                    {
                        // no such id on this server: look by what the song is
                    }
                var results = new SongGroups();
                foreach (var t in await client.SearchSongsAsync($"{song.Title} {song.Artist}".Trim(), 0, 100, limit))
                    results.Add(QueueStore.Entry.From(t), t);
                if (results.Find(wanted) is { } match)
                    return (match, true);
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or SubsonicException
                || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                asked = false; // the server is slow or away: this PC's own files still count
            }
        }
        return (Local(song, here), asked);
    }

    /// <summary>The queue from the current song on, as it is sent. A server song carries its id, a file on this PC none.</summary>
    public static FlickHandoff FromQueue(string id, IReadOnlyList<Track> queue, int index, TimeSpan position, bool playing,
        RepeatMode repeat, Func<Track, string?>? serverId = null)
    {
        var songs = queue.Skip(index).Take(FlickMessages.MaxSongs)
            .Select(t => ToSend(t, serverId?.Invoke(t)))
            .ToList();
        return new FlickHandoff(id, 0, (long)position.TotalMilliseconds, playing, repeat, songs);
    }

    /// <summary>One song as it is sent.</summary>
    public static FlickSong ToSend(Track t, string? serverId = null)
    {
        return new FlickSong(t.Source == TrackSource.Server ? t.Id : serverId, t.Mbid, Cut(t.Title), Cut(t.Artist), Cut(t.Album), t.Duration.TotalSeconds);

        static string Cut(string? text) => text is null ? "" : text.Length > 300 ? text[..300] : text;
    }
}
