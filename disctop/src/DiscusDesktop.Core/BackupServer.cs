using System.Collections.Concurrent;
using System.Text.Json;
using DiscusDesktop.Core.Subsonic;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.Core;

/// <summary>What the server holds of the person's own: hearts, likes, dislikes and playlists.</summary>
public sealed record ServerState(BackupMarks Marks, List<BackupPlaylist> Playlists)
{
    /// <summary>Throws when any of it cannot be read: a part that is missing must not look like one that is empty.</summary>
    public static async Task<ServerState> ReadAsync(SubsonicClient client, CancellationToken ct = default)
    {
        static List<BackupSong> Songs(IEnumerable<Track> tracks) => tracks.Select(t => BackupSong.Of(QueueStore.Entry.From(t), null)).ToList();
        var now = await ServerRestore.ReadAsync(client, ct);
        var artists = (await ServerRestore.Call(client.GetArtistsAsync, ct)).Where(a => a.Starred).Select(a => a.Name).ToList();
        var albums = await ServerRestore.AlbumsAsync(client, AlbumOrder.Starred, ct);
        return new ServerState(
            new BackupMarks(Songs(now.Hearted), Songs(now.Liked.Values), Songs(now.Disliked.Values), null,
                albums.Where(a => a.Starred).Select(a => new BackupAlbum(a.Artist, a.Name)).ToList(), artists),
            now.Playlists.Where(p => !p.Info.ReadOnly).Select(p => new BackupPlaylist(p.Info.Name, Songs(p.Songs))).ToList());
    }
}

/// <summary>A playlist to make (no <paramref name="Id"/>) or to add songs to.</summary>
public sealed record PlaylistChange(string? Id, string Name, List<string> Add, List<string> Before);

/// <summary>What a restore would add on the server, worked out without changing anything there.</summary>
public sealed record ServerPlan(List<string> Hearts, List<string> Likes, List<string> Dislikes, List<string> Albums, List<string> Artists,
    List<PlaylistChange> Playlists, int MarksDifferent, int MarksNotFound, int PlaylistSongsNotFound, List<string> Skipped)
{
    public int Marks => Hearts.Count + Likes.Count + Dislikes.Count + Albums.Count + Artists.Count;
}

/// <summary>Puts hearts, likes and playlists back on the server. It only adds. Each change is noted in a file before it is sent, so
/// that exactly those can be taken back.</summary>
public static class ServerRestore
{
    public const string MarksKind = "server-likes", PlaylistsKind = "server-playlists";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    internal static async Task<T> Call<T>(Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        return await call(limit.Token);
    }

    private static Task Call(Func<CancellationToken, Task> call, CancellationToken ct) => Call(async c =>
    {
        await call(c);
        return true;
    }, ct);

    internal sealed record Now(IReadOnlyList<Track> Hearted, Dictionary<string, Track> Liked, Dictionary<string, Track> Disliked,
        List<(PlaylistInfo Info, IReadOnlyList<Track> Songs)> Playlists);

    internal static async Task<Now> ReadAsync(SubsonicClient client, CancellationToken ct)
    {
        var hearted = await Call(client.GetStarredSongsAsync, ct);
        var lists = await Call(client.GetPlaylistsAsync, ct);
        async Task<Dictionary<string, Track>> Marked(string name)
        {
            var songs = new Dictionary<string, Track>();
            foreach (var list in LibraryService.MarkLists(client, lists, name))
                foreach (var t in await Call(c => client.GetPlaylistTracksAsync(list.Id, c), ct))
                    songs.TryAdd(t.Id, t);
            return songs;
        }
        var liked = await Marked(LibraryService.LikesList);
        var disliked = await Marked(LibraryService.DislikesList);
        var playlists = new List<(PlaylistInfo, IReadOnlyList<Track>)>();
        foreach (var p in lists.Where(p => !LibraryService.IsMarkList(p.Name) && (p.Owner is null || p.Owner.Equals(client.Username, StringComparison.OrdinalIgnoreCase))))
            playlists.Add((p, await Call(c => client.GetPlaylistTracksAsync(p.Id, c), ct)));
        return new Now(hearted, liked, disliked, playlists);
    }

    internal static async Task<List<Album>> AlbumsAsync(SubsonicClient client, AlbumOrder order, CancellationToken ct)
    {
        const int page = 500;
        var albums = new List<Album>();
        while (true)
        {
            var next = await Call(c => client.GetAlbumsAsync(albums.Count, page, c, order), ct);
            albums.AddRange(next);
            if (next.Count < page)
                return albums;
        }
    }

    // ---- working it out ----

    public static async Task<ServerPlan> PlanAsync(Backup backup, SubsonicClient client, IProgress<(int Done, int Of)>? progress = null, CancellationToken ct = default)
    {
        List<BackupSong> Songs(string part) => (backup.Items<BackupSong>("likes.json", "server", part) ?? []).Where(s => !string.IsNullOrWhiteSpace(s.Title)).ToList();
        var (hearted, liked, disliked) = (Songs("hearted"), Songs("liked"), Songs("disliked"));
        var playlists = (backup.Items<BackupPlaylist>("playlists.json", "playlists") ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p.Name) && p.Songs is not null && !LibraryService.IsMarkList(p.Name))
            .Select(p => p with { Songs = p.Songs.Where(s => !string.IsNullOrWhiteSpace(s?.Title)).ToList() }).ToList();
        var now = await ReadAsync(client, ct);

        // songs already read are known without asking
        var known = new Dictionary<string, Track>();
        foreach (var t in now.Hearted.Concat(now.Liked.Values).Concat(now.Disliked.Values).Concat(now.Playlists.SelectMany(p => p.Songs)))
            known.TryAdd(t.Id, t);
        var wanted = hearted.Concat(liked).Concat(disliked).Concat(playlists.SelectMany(p => p.Songs)).Distinct().ToList();
        var found = new ConcurrentDictionary<BackupSong, string>();
        var target = new SubsonicPlaylists(client);
        var done = 0;
        await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (song, stop) =>
        {
            if (await FindAsync(song, client, target, known, stop) is { } id)
                found[song] = id;
            progress?.Report((Interlocked.Increment(ref done), wanted.Count));
        });

        var (different, missing) = (0, 0);
        var stars = now.Hearted.Select(t => t.Id).ToHashSet();
        List<string> Missing(List<BackupSong> songs, Func<string, bool> there, Func<string, bool> other)
        {
            var add = new List<string>();
            foreach (var song in songs)
                if (!found.TryGetValue(song, out var id))
                    missing++;
                else if (there(id) || add.Contains(id))
                    continue;
                else if (other(id))
                    different++;
                else
                    add.Add(id);
            return add;
        }
        var hearts = Missing(hearted, stars.Contains, id => now.Liked.ContainsKey(id) || now.Disliked.ContainsKey(id));
        // a song with a heart needs neither of the others
        var likes = Missing(liked, id => stars.Contains(id) || hearts.Contains(id) || now.Liked.ContainsKey(id), now.Disliked.ContainsKey);
        var dislikes = Missing(disliked, id => stars.Contains(id) || hearts.Contains(id) || now.Disliked.ContainsKey(id), id => now.Liked.ContainsKey(id) || likes.Contains(id));

        var (albums, artists) = (new List<string>(), new List<string>());
        if (backup.Items<BackupAlbum>("likes.json", "server", "albums")?.Where(a => !string.IsNullOrWhiteSpace(a.Album)).ToList() is { Count: > 0 } wantedAlbums)
        {
            var there = (await AlbumsAsync(client, AlbumOrder.Name, ct)).ToLookup(a => OwnedDisc.KeyOf(a.Artist, a.Name));
            foreach (var key in wantedAlbums.Select(a => OwnedDisc.KeyOf(a.Artist, a.Album)).Distinct())
                if (!there.Contains(key))
                    missing++;
                else if (!there[key].Any(a => a.Starred))
                    albums.Add(there[key].First().Id);
        }
        if (backup.Items<string>("likes.json", "server", "artists") is { Count: > 0 } wantedArtists)
        {
            var there = (await Call(client.GetArtistsAsync, ct)).ToLookup(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase);
            foreach (var name in wantedArtists.Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!there.Contains(name))
                    missing++;
                else if (!there[name].Any(a => a.Starred))
                    artists.Add(there[name].First().Id);
        }

        var changes = new List<PlaylistChange>();
        var skipped = new List<string>();
        var unfound = 0;
        foreach (var p in playlists)
        {
            var ids = p.Songs.Where(found.ContainsKey).Select(s => found[s]).ToList();
            unfound += p.Songs.Count - ids.Count;
            var same = now.Playlists.Where(n => n.Info.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count > 1)
                skipped.Add($"{p.Name}: there are {same.Count} playlists with this name on the server");
            else if (same is [{ Info.ReadOnly: true }])
                skipped.Add($"{p.Name}: read-only on the server");
            else if (same is [var one])
            {
                // a song listed twice stays listed twice: each one there answers for one in the backup
                var there = one.Songs.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Count());
                var add = new List<string>();
                foreach (var id in ids)
                    if (there.GetValueOrDefault(id) is var left and > 0)
                        there[id] = left - 1;
                    else
                        add.Add(id);
                if (add.Count > 0)
                    changes.Add(new PlaylistChange(one.Info.Id, one.Info.Name, add, one.Songs.Select(t => t.Id).ToList()));
            }
            else if (ids.Count > 0)
                changes.Add(new PlaylistChange(null, p.Name, ids, []));
        }
        return new ServerPlan(hearts, likes, dislikes, albums, artists, changes, different, missing, unfound, skipped);
    }

    private static async Task<string?> FindAsync(BackupSong song, SubsonicClient client, IPlaylistTarget target, Dictionary<string, Track> known, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(song.TrackId))
        {
            if (!known.TryGetValue(song.TrackId, out var track))
                try
                {
                    track = await Call(c => client.GetSongAsync(song.TrackId, c), ct);
                }
                catch (SubsonicException) // no such song: another server, or it was taken off
                {
                }
            if (track is not null && SongGroups.SameText(track.Title, song.Title))
                return track.Id;
        }
        var wanted = new SyncSong("", song.Title, song.Artist, song.Album, TimeSpan.FromSeconds(double.IsFinite(song.DurationSec) ? Math.Clamp(song.DurationSec, 0, 1e6) : 0), Mbid: song.Mbid);
        return await Call(c => PlaylistSync.SearchAsync(wanted, target, c), ct) is { Match: SyncMatch.Add, Found: { } match } ? match.Id : null;
    }

    // ---- doing it ----

    /// <summary>One change as it is noted. <paramref name="Had"/>: how often each of the songs was in the playlist before.</summary>
    private sealed record Step(int N, string Do, string? Id = null, string? Name = null, List<string>? Songs = null, Dictionary<string, int>? Had = null);

    private sealed record Line(string? Server = null, string? User = null, Step? Step = null, int? Made = null, string? MadeId = null, int? Undone = null,
        bool? Done = null);

    private static string FileIn(string folder) => Path.Combine(folder, "restore", "server.jsonl");

    /// <summary>Whether changes on a server can be taken back.</summary>
    public static bool CanUndo(string folder) => File.Exists(FileIn(folder));

    /// <summary>A new restore is about to start: the notes of an older one are no longer of the last.</summary>
    public static void Forget(string folder)
    {
        if (CanUndo(folder))
            File.Delete(FileIn(folder));
    }

    private static List<Line> Lines(string folder) => !CanUndo(folder) ? [] : File.ReadLines(FileIn(folder)).Select(l =>
    {
        try
        {
            return JsonSerializer.Deserialize<Line>(l, Backup.Json);
        }
        catch (JsonException) // cut short by a crash, so it was not sent either
        {
            return null;
        }
    }).OfType<Line>().ToList();

    private static void Note(string folder, Line line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileIn(folder))!);
        File.AppendAllText(FileIn(folder), JsonSerializer.Serialize(line, Backup.Json) + "\n");
    }

    /// <summary>Makes the changes of the ticked kinds. Throws when the server stops answering; what was done until then is noted, and running the restore
    /// again does the rest.</summary>
    public static async Task<string> ApplyAsync(ServerPlan plan, IReadOnlyCollection<string> kinds, SubsonicClient client, string server, string folder,
        IProgress<(int Done, int Of)>? progress = null, CancellationToken ct = default)
    {
        var marks = kinds.Contains(MarksKind);
        var lists = kinds.Contains(PlaylistsKind) ? plan.Playlists : [];
        var all = (marks ? plan.Hearts.Count + plan.Albums.Count + plan.Artists.Count + 2 : 0) + lists.Count;
        var (n, marked, made, grown, skipped) = (0, 0, 0, 0, new List<string>());
        // one that was cut off goes on in the same notes, so both halves can be taken back
        var before = Lines(folder);
        if (before.Any(l => l.Done == true) || before.FirstOrDefault() is not { } head || head.Server != server || head.User != client.Username)
        {
            Forget(folder);
            Note(folder, new Line(server, client.Username));
        }
        else
            n = before.Max(l => l.Step?.N ?? 0);
        var first = n;

        async Task Do(Step step, Func<CancellationToken, Task> send)
        {
            Note(folder, new Line(Step: step));
            await Call(send, ct);
            progress?.Report((n - first, all));
        }

        if (marks)
        {
            // read again: a heart given since the preview is not ours to take back
            var stars = (await Call(client.GetStarredSongsAsync, ct)).Select(t => t.Id).ToHashSet();
            foreach (var id in plan.Hearts.Where(id => !stars.Contains(id)))
            {
                await Do(new Step(++n, "heart", id), c => client.StarAsync(id, c));
                marked++;
            }
            foreach (var id in plan.Albums)
            {
                await Do(new Step(++n, "album", id), c => client.StarGroupAsync(GroupKind.Album, id, true, c));
                marked++;
            }
            foreach (var id in plan.Artists)
            {
                await Do(new Step(++n, "artist", id), c => client.StarGroupAsync(GroupKind.Artist, id, true, c));
                marked++;
            }
            foreach (var (name, songs) in new[] { (LibraryService.LikesList, plan.Likes), (LibraryService.DislikesList, plan.Dislikes) })
            {
                if (songs.Count == 0)
                    continue;
                var list = LibraryService.MarkLists(client, await Call(client.GetPlaylistsAsync, ct), name).FirstOrDefault();
                var there = list is null ? [] : (await Call(c => client.GetPlaylistTracksAsync(list.Id, c), ct)).Select(t => t.Id).ToHashSet();
                var add = songs.Where(id => !there.Contains(id)).ToList();
                if (add.Count == 0)
                    continue;
                if (list is null)
                    await Create(name, add);
                else
                    await Do(new Step(++n, "add", list.Id, name, add, []), c => client.EditPlaylistAsync(list.Id, [], add, c));
                marked += add.Count;
            }
        }
        foreach (var change in lists)
        {
            var there = (await Call(client.GetPlaylistsAsync, ct)).Where(p => p.Name.Equals(change.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (change.Id is null)
            {
                if (there.Count > 0 && !lists.Any(o => o != change && o.Id is null && o.Name.Equals(change.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    skipped.Add($"{change.Name}: made on the server since you looked");
                    continue;
                }
                await Create(change.Name, change.Add);
                made++;
                continue;
            }
            if (there.All(p => p.Id != change.Id)
                || !(await Call(c => client.GetPlaylistTracksAsync(change.Id, c), ct)).Select(t => t.Id).SequenceEqual(change.Before))
            {
                skipped.Add($"{change.Name}: changed on the server since you looked");
                continue;
            }
            await Do(new Step(++n, "add", change.Id, change.Name, change.Add, change.Before.Where(change.Add.Contains).GroupBy(i => i).ToDictionary(g => g.Key, g => g.Count())),
                c => client.EditPlaylistAsync(change.Id, [], change.Add, c));
            grown++;
        }
        var lines = new List<string>();
        if (marked > 0)
            lines.Add($"Favorites, likes and dislikes: {marked}");
        if (made + grown > 0)
            lines.Add($"Playlists: {made} made, {grown} filled up");
        lines.AddRange(skipped.Select(s => $"Left alone. {s}"));
        if (n == 0)
            Forget(folder);
        else
            Note(folder, new Line(Done: true));
        return lines.Count == 0 ? "Nothing on the server had to change." : "Restored on the server:\n" + string.Join("\n", lines);

        async Task Create(string name, List<string> songs)
        {
            string? id = null;
            await Do(new Step(++n, "make", null, name, songs), async c => id = await client.CreatePlaylistAsync(name, songs, c));
            Note(folder, new Line(Made: n, MadeId: id));
        }
    }

    // ---- taking it back ----

    /// <summary>Takes back what was noted, newest first, on the same server. Throws when the server stops answering; the rest can be taken back later.</summary>
    public static async Task<string> UndoAsync(SubsonicClient client, string server, string folder, IProgress<(int Done, int Of)>? progress = null, CancellationToken ct = default)
    {
        var lines = Lines(folder);
        if (lines.FirstOrDefault(l => l.Server is not null) is not { } head || head.Server != server || !string.Equals(head.User, client.Username, StringComparison.OrdinalIgnoreCase))
            throw new SyncException("The restore changed another server or account. Sign in there first to take it back.");
        var undone = lines.Select(l => l.Undone).OfType<int>().ToHashSet();
        var made = lines.Where(l => l.Made is not null).ToDictionary(l => l.Made!.Value, l => l.MadeId);
        var steps = lines.Select(l => l.Step).OfType<Step>().Where(s => !undone.Contains(s.N)).OrderByDescending(s => s.N).ToList();
        var stars = (await Call(client.GetStarredSongsAsync, ct)).Select(t => t.Id).ToHashSet();
        var kept = new List<string>();
        var done = 0;
        foreach (var step in steps)
        {
            var id = step.Id!;
            switch (step.Do)
            {
                case "heart" when stars.Contains(id):
                    await Call(c => client.UnstarAsync(id, c), ct);
                    break;
                case "album" or "artist":
                    await Call(c => client.StarGroupAsync(step.Do == "album" ? GroupKind.Album : GroupKind.Artist, id, false, c), ct);
                    break;
                case "add" or "make":
                    var lists = await Call(client.GetPlaylistsAsync, ct);
                    var songs = step.Songs ?? [];
                    var marks = LibraryService.IsMarkList(step.Name ?? "");
                    if (step.Do == "make" && (id = made.GetValueOrDefault(step.N)) is null)
                    {
                        // no answer came back: it is ours if it has the name and exactly the songs
                        foreach (var p in lists.Where(p => p.Name == step.Name))
                            if ((await Call(c => client.GetPlaylistTracksAsync(p.Id, c), ct)).Select(t => t.Id).SequenceEqual(songs))
                                id = p.Id;
                    }
                    if (id is null || lists.All(p => p.Id != id))
                        break; // gone already
                    var there = (await Call(c => client.GetPlaylistTracksAsync(id, c), ct)).Select(t => t.Id).ToList();
                    if (step.Do == "make" && there.SequenceEqual(songs))
                        await Call(c => client.DeletePlaylistAsync(id, c), ct);
                    else if (step.Do == "make" && !marks)
                        kept.Add($"{step.Name}: changed since then, so it stays");
                    else
                    {
                        // the last ones go, and never more than were added
                        var remove = songs.GroupBy(s => s).SelectMany(g => there.Select((s, i) => (s, i)).Where(x => x.s == g.Key).Select(x => x.i)
                            .Skip(step.Had?.GetValueOrDefault(g.Key) ?? 0).TakeLast(g.Count())).ToList();
                        if (remove.Count > 0)
                            await Call(c => client.EditPlaylistAsync(id, remove, [], c), ct);
                    }
                    break;
            }
            Note(folder, new Line(Undone: step.N));
            progress?.Report((++done, steps.Count));
        }
        Forget(folder);
        return "The restore was taken back on the server." + string.Concat(kept.Select(k => "\n" + k));
    }
}
