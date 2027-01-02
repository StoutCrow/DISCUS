using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>What was played, for the listening stats and the mixes. A play counts when it would be scrobbled. This PC's plays
/// are kept beside the settings, with the server they came from. When a shared folder is set, a copy without any server
/// details goes there for the phone app, and the phone's plays are read from it (see <see cref="HistoryFiles"/>).
/// Plays read from another device are only counted, never sent to the server.</summary>
public sealed partial class PlayHistory
{
    private const int Kept = 20_000; // years of listening; the oldest go first

    public sealed record Play(DateTime At, string? Server, QueueStore.Entry Song, long StartedAt = 0, long PlayedMs = 0,
        bool Restored = false);

    public sealed record Count(Play Last, int Plays, IReadOnlyList<Play> All);

    public sealed record Summary(int Plays, TimeSpan Time, IReadOnlyList<Count> Songs, IReadOnlyList<(string Name, int Plays)> Artists);

    private readonly string _path;
    private readonly List<Play> _plays = [];
    private readonly Dictionary<long, int> _byStart = [];
    private HistoryFiles? _shared;

    public PlayHistory(string path)
    {
        _path = path;
        try
        {
            var converted = false;
            foreach (var line in File.ReadLines(path))
                try
                {
                    if (JsonSerializer.Deserialize<Play>(line) is not { Song.Title: not null } play)
                        continue;
                    if (play.StartedAt == 0) // written before plays had a start time: it was counted at the threshold
                    {
                        var needed = Needed(play.Song.Seconds);
                        play = play with
                        {
                            StartedAt = FreeStart(new DateTimeOffset(play.At - needed).ToUnixTimeMilliseconds()),
                            PlayedMs = (long)needed.TotalMilliseconds,
                        };
                        converted = true;
                    }
                    Put(play);
                }
                catch (JsonException) // a line cut short by a crash
                {
                }
            if (_plays.Count > Kept || converted)
            {
                if (_plays.Count > Kept)
                {
                    _plays.RemoveRange(0, _plays.Count - Kept);
                    Reindex();
                }
                File.WriteAllLines(path + ".tmp", _plays.Select(p => JsonSerializer.Serialize(p)));
                File.Move(path + ".tmp", path, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static TimeSpan Needed(double seconds) => seconds > 0 && seconds / 2 < ScrobbleRules.MaxNeeded.TotalSeconds
        ? TimeSpan.FromSeconds(seconds / 2)
        : ScrobbleRules.MaxNeeded;

    private long FreeStart(long ms)
    {
        while (_byStart.ContainsKey(ms))
            ms++;
        return ms;
    }

    private void Put(Play play) // a start time written twice: the last one wins
    {
        if (_byStart.TryGetValue(play.StartedAt, out var i))
            _plays[i] = play;
        else
        {
            _byStart[play.StartedAt] = _plays.Count;
            _plays.Add(play);
        }
    }

    private void Reindex()
    {
        _byStart.Clear();
        for (var i = 0; i < _plays.Count; i++)
            _byStart[_plays[i].StartedAt] = i;
    }

    /// <summary>The same song whichever copy was played.</summary>
    public static string Key(Track t) => UnifiedLibrary.DedupeKey(t);

    /// <summary>Uses a shared folder (or none) from now on: reads the other devices' plays and writes this PC's.</summary>
    public void Share(HistoryFiles? shared)
    {
        _shared = shared;
        Refresh();
        _shared?.Write(ToShare());
    }

    private static (DateTime At, string Title) Same(Play p) =>
        (p.StartedAt == 0 ? p.At : DateTimeOffset.FromUnixTimeMilliseconds(p.StartedAt).LocalDateTime, p.Song.Title);

    /// <summary>A play put back from a backup is left to the device it came from, while that device's file has it.</summary>
    private IReadOnlyList<Play> ToShare()
    {
        if (!_plays.Any(p => p.Restored))
            return _plays;
        var theirs = _shared!.Others.Select(Same).ToHashSet();
        return _plays.Where(p => !p.Restored || !theirs.Contains(Same(p))).ToList();
    }

    /// <summary>Picks up what other devices have written since last time.</summary>
    public void Refresh() => _shared?.Read();

    /// <summary>Waits for the shared file to be written, for closing the app.</summary>
    public void Flush() => _shared?.Flush();

    // a play is counted once, whichever files it is in: a restored backup repeats what the old device shared
    private IEnumerable<Play> All => _shared is null ? _plays : _plays.Concat(_shared.Others).DistinctBy(Same);

    /// <summary>Every play since then, here and on the devices that share with this one.</summary>
    public IReadOnlyList<Play> Since(DateTime since) => All.Where(p => p.At >= since).ToList();

    /// <summary>Records a play; the returned start time (made unique) names it for <see cref="Update"/>.</summary>
    public long Add(Track t, string? server, DateTimeOffset startedAt, TimeSpan played)
    {
        var start = FreeStart(startedAt.ToUnixTimeMilliseconds());
        Store(new Play(startedAt.LocalDateTime, t.Source == TrackSource.Server ? server : null, QueueStore.Entry.From(t), start,
            (long)played.TotalMilliseconds));
        return start;
    }

    public long Add(Track t, string? server, DateTime at) => Add(t, server, new DateTimeOffset(at), t.Duration);

    /// <summary>How long the play turned out to last, once it pauses or ends.</summary>
    public void Update(long startedAt, TimeSpan played)
    {
        if (_byStart.TryGetValue(startedAt, out var i) && _plays[i].PlayedMs != (long)played.TotalMilliseconds)
            Store(_plays[i] with { PlayedMs = (long)played.TotalMilliseconds });
    }

    private void Store(Play play)
    {
        Put(play);
        try
        {
            // one line added, not the whole file rewritten: this happens mid-song
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.AppendAllText(_path, JsonSerializer.Serialize(play) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        _shared?.Write(ToShare());
    }

    /// <summary>Whether a song was played, on any device, since a moment.</summary>
    public Func<Track, bool> HeardSince(DateTime since)
    {
        var heard = Groups();
        foreach (var p in All.Where(p => p.At >= since))
            heard.Add(p.Song);
        return t => heard.Has(QueueStore.Entry.From(t));
    }

    /// <summary>How often and when last each song was played, on any device.</summary>
    public Func<Track, (int Plays, DateTime? Last)> Heard()
    {
        var songs = Groups();
        var found = new List<(int Plays, DateTime? Last)>(); // by song number
        foreach (var p in All.OrderBy(p => p.At))
        {
            var n = songs.Add(p.Song);
            if (n == found.Count)
                found.Add((1, p.At));
            else
                found[n] = (found[n].Plays + 1, p.At);
        }
        return t =>
        {
            var e = QueueStore.Entry.From(t);
            return songs.Has(e) ? found[songs.Add(e)] : (0, null);
        };
    }

    private static readonly TimeSpan SittingGap = TimeSpan.FromMinutes(30);

    /// <summary>0 to 1: in how many sittings a song was played along with one of these (three or more counts as 1). A
    /// sitting ends after half an hour without a play.</summary>
    public Func<Track, double> PlayedWith(IReadOnlyList<Track> seeds)
    {
        var wanted = Groups();
        foreach (var t in seeds)
            wanted.Add(QueueStore.Entry.From(t));

        var songs = Groups();
        var sittings = new Dictionary<int, int>(); // song number -> sittings shared with a seed
        var sitting = new List<Play>();
        void Close()
        {
            if (sitting.Any(p => wanted.Has(p.Song)))
                foreach (var song in sitting.Where(p => !wanted.Has(p.Song)).Select(p => songs.Add(p.Song)).Distinct())
                    sittings[song] = sittings.GetValueOrDefault(song) + 1;
            sitting.Clear();
        }
        foreach (var p in All.OrderBy(p => p.At))
        {
            if (sitting.Count > 0 && p.At - sitting[^1].At > SittingGap)
                Close();
            sitting.Add(p);
        }
        Close();

        var found = new Dictionary<string, double>();
        return t =>
        {
            var key = Key(t);
            if (found.TryGetValue(key, out var known))
                return known;
            var e = QueueStore.Entry.From(t);
            var count = songs.Has(e) ? sittings.GetValueOrDefault(songs.Add(e)) : 0;
            return found[key] = Math.Min(count / 3.0, 1);
        };
    }

    public Summary Summarize(DateTime since, int top = 10)
    {
        var plays = All.Where(p => p.At >= since).ToList();
        return new Summary(plays.Count, TimeSpan.FromMilliseconds(plays.Sum(p => p.PlayedMs)),
            Ranked(plays).Take(top).ToList(),
            plays.Where(p => !string.IsNullOrWhiteSpace(p.Song.Artist))
                .GroupBy(p => UnifiedLibrary.Normalize(p.Song.Artist))
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Take(top).Select(g => (g.Last().Song.Artist!, g.Count())).ToList());
    }

    /// <summary>Normalized artist|album key for matching played albums on the shelf.</summary>
    public static string AlbumKey(string? artist, string? album)
    {
        var normArtist = UnifiedLibrary.Fold(UnifiedLibrary.Known(artist));
        var normAlbum = UnifiedLibrary.Fold(UnifiedLibrary.Known(album));
        return normAlbum.Length > 0 ? $"{normArtist}|{normAlbum}" : "";
    }

    /// <summary>How many songs of each album were played, by <see cref="AlbumKey"/>.</summary>
    public Dictionary<string, int> AlbumPlays() => All.Where(p => !string.IsNullOrWhiteSpace(p.Song.Album))
        .GroupBy(p => AlbumKey(p.Song.AlbumArtist ?? p.Song.Artist, p.Song.Album), StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

    /// <summary>Normalized artist|album keys for albums played since <paramref name="since"/>.</summary>
    public HashSet<string> RecentAlbumKeys(DateTime since)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in All)
        {
            if (p.At < since || string.IsNullOrWhiteSpace(p.Song.Album))
                continue;
            var key = AlbumKey(p.Song.AlbumArtist ?? p.Song.Artist, p.Song.Album);
            if (key.Length > 0)
                keys.Add(key);
        }
        return keys;
    }

    /// <summary>The most played songs that can be played now. A server song of this PC's own plays only on the server it came
    /// from. A song heard only on another device is found in the local folder, or asked for by its id and taken only if
    /// the title matches.</summary>
    public async Task<IReadOnlyList<Track>> MostPlayedAsync(DateTime since, string? server, IReadOnlyList<Track> local,
        Func<string, Task<Track?>> song, int top = 50, bool latestFirst = false)
    {
        var found = new List<Track>();
        SongGroups? mine = null;
        var lookups = 100; // one request each: enough for a full mix, without asking about a whole history
        var ranked = Ranked(All.Where(p => p.At >= since));
        foreach (var group in latestFirst ? ranked.OrderByDescending(g => g.All.Max(p => p.At)) : ranked)
        {
            if (found.Count >= top)
                break;
            var own = group.All.Where(p => p.StartedAt != 0 && (p.Song.Local ? File.Exists(p.Song.Id) : server is not null && p.Server == server))
                .MaxBy(p => p.At);
            var track = own?.Song.ToTrack();
            if (track is null)
            {
                if (mine is null)
                {
                    mine = Groups();
                    foreach (var t in local)
                        mine.Add(QueueStore.Entry.From(t), t);
                }
                track = group.All.Select(p => mine.Find(p.Song)).FirstOrDefault(t => t is not null);
            }
            if (track is null && server is not null && lookups > 0 && group.All.FirstOrDefault(p => !p.Song.Local && p.Song.Id.Length > 0) is { } other)
            {
                lookups--;
                try
                {
                    if (await song(other.Song.Id) is { } fetched && SongGroups.SameText(fetched.Title, other.Song.Title))
                        track = fetched;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    lookups = 0; // the server is away: do not wait out a timeout for every song
                }
            }
            if (track is not null)
                found.Add(track);
        }
        return found;
    }

    /// <summary>Set by the app: a file joined with a server song counts as that song.</summary>
    public Func<QueueStore.Entry, QueueStore.Entry>? OneSong { get; set; }

    private SongGroups Groups() => new() { OneSong = OneSong };

    private IEnumerable<Count> Ranked(IEnumerable<Play> plays)
    {
        var groups = Groups();
        return plays.GroupBy(p => groups.Add(p.Song))
            .Select(g => g.OrderBy(p => p.At).ToList())
            .Select(all => new Count(all[^1], all.Count, all))
            .OrderByDescending(c => c.Plays).ThenByDescending(c => c.Last.At);
    }
}

/// <summary>Decides which plays are of the same song, by the rule shared with the phone app: the server's song id when the
/// title matches too, then the MusicBrainz id, then title, artist and album with a length within 3 seconds.</summary>
internal sealed class SongGroups
{
    private sealed record Group(int Number, Track? Track);

    private readonly Dictionary<(string, string), Group> _ids = [];
    private readonly Dictionary<string, Group> _mbids = [];
    private readonly Dictionary<(string, string, string), List<(double Seconds, Group Group)>> _texts = [];
    private int _count;

    private static string Clean(string? s) => (s ?? "").Trim().ToUpperInvariant();

    public static bool SameText(string? a, string? b) => Clean(a) == Clean(b);

    // a server writes "[Unknown Album]" where the file has nothing
    private static string Tag(string? s) => Clean(UnifiedLibrary.Known(s));

    /// <summary>Gives a file that is joined with a server song that song (<see cref="LibraryService.OneSong"/>).</summary>
    public Func<QueueStore.Entry, QueueStore.Entry>? OneSong { get; init; }

    private Group? Lookup(QueueStore.Entry e)
    {
        e = OneSong?.Invoke(e) ?? e;
        if (!e.Local && e.Id.Length > 0 && _ids.TryGetValue((e.Id, Clean(e.Title)), out var byId))
            return byId;
        if (!string.IsNullOrEmpty(e.Mbid) && _mbids.TryGetValue(e.Mbid, out var byMbid))
            return byMbid;
        return _texts.TryGetValue((Clean(e.Title), Tag(e.Artist), Tag(e.Album)), out var list)
            ? list.FirstOrDefault(x => Math.Abs(x.Seconds - e.Seconds) <= 3).Group
            : null;
    }

    /// <summary>The number of the song's group, a new one if it matches nothing seen.</summary>
    public int Add(QueueStore.Entry e, Track? track = null)
    {
        var group = Lookup(e) ?? new Group(_count++, track);
        e = OneSong?.Invoke(e) ?? e;
        if (!e.Local && e.Id.Length > 0)
            _ids.TryAdd((e.Id, Clean(e.Title)), group);
        if (!string.IsNullOrEmpty(e.Mbid))
            _mbids.TryAdd(e.Mbid, group);
        var key = (Clean(e.Title), Tag(e.Artist), Tag(e.Album));
        if (!_texts.TryGetValue(key, out var list))
            _texts[key] = list = [];
        if (!list.Any(x => x.Seconds == e.Seconds))
            list.Add((e.Seconds, group));
        return group.Number;
    }

    public Track? Find(QueueStore.Entry e) => Lookup(e)?.Track;

    public int? Number(QueueStore.Entry e) => Lookup(e)?.Number;

    public bool Has(QueueStore.Entry e) => Lookup(e) is not null;
}
