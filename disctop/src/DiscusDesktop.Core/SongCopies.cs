using System.Text;

namespace DiscusDesktop.Core;

/// <summary>Which songs on the server and on this PC are the same song (docs/song-copies.md). Two copies are one song when
/// title, artist and album are the same and so is the length; anything doubtful stays apart. Worked out anew whenever either
/// side changes; it only reads.</summary>
public sealed class SongCopies
{
    /// <summary>How far two lengths of one recording may be apart. A server gives whole seconds, cut or rounded.</summary>
    public const double Slack = 1.5;

    public static SongCopies None { get; } = new([], [], null);

    private readonly Dictionary<string, string> _serverKeys = [], _localKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Track> _localOf = [], _serverOf = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="split">True for a server id and a local path the user said are different songs.</param>
    public SongCopies(IEnumerable<Track> server, IEnumerable<Track> local, Func<string, string, bool>? split)
    {
        bool Fits(List<Track> song, Track t) => SameRecording(song[0], t) && song.All(m =>
            m.Source == t.Source || split is null || !(m.Source == TrackSource.Server ? split(m.Id, t.Id) : split(t.Id, m.Id)));

        var songs = new List<(string Key, List<Track> Copies)>();
        foreach (var named in server.Concat(local).GroupBy(UnifiedLibrary.TagKey))
        {
            var here = new List<List<Track>>();
            foreach (var t in named)
                if (here.Find(s => Fits(s, t)) is { } same)
                    same.Add(t);
                else
                    here.Add([t]);
            var taken = new HashSet<string> { named.Key };
            for (var i = 0; i < here.Count; i++)
            {
                var key = named.Key; // the first keeps the plain key, so a list that never asked here agrees
                if (i > 0 && !taken.Add(key = $"{named.Key}|{(int)here[i][0].Duration.TotalSeconds}"))
                    taken.Add(key += "|" + here[i][0].Id);
                songs.Add((key, here[i]));
            }
        }

        // the same file or album song whose tags are read a little differently on the two sides
        var free = songs.Where(s => s.Copies.All(t => t.Source == TrackSource.Server)).ToLookup(s => UnifiedLibrary.Fold(s.Copies[0].Title));
        var claimed = new List<(string Key, List<Track> Copies, List<Track> Mine)>();
        foreach (var (_, mine) in songs.Where(s => s.Copies.All(t => t.Source == TrackSource.Local)))
        {
            var close = free[UnifiedLibrary.Fold(mine[0].Title)].Where(s => Fits(s.Copies, mine[0]) && ReadApart(s.Copies[0], mine[0])).Take(2).ToList();
            if (close.Count == 1)
                claimed.Add((close[0].Key, close[0].Copies, mine));
        }
        foreach (var twice in claimed.GroupBy(c => c.Key))
            if (twice.Count() == 1) // two songs here for one there: not sure which
            {
                var (key, copies, mine) = twice.First();
                songs.RemoveAll(s => ReferenceEquals(s.Copies, mine));
                copies.AddRange(mine);
            }

        foreach (var (key, copies) in songs)
        {
            var there = copies.Where(t => t.Source == TrackSource.Server).ToList();
            var mine = copies.Where(t => t.Source == TrackSource.Local).ToList();
            foreach (var t in copies)
            {
                var other = t.Source == TrackSource.Server ? mine : there;
                if (key != UnifiedLibrary.TagKey(t))
                    (t.Source == TrackSource.Server ? _serverKeys : _localKeys)[t.Id] = key;
                if (other.Count > 0)
                    (t.Source == TrackSource.Server ? _localOf : _serverOf)[t.Id] = other.Find(o => o.Size > 0 && o.Size == t.Size) ?? other[0];
            }
        }
    }

    /// <summary>The key of the song (<see cref="UnifiedLibrary.DedupeKey"/>), or null when its tags alone say it.</summary>
    public string? KeyOf(Track t) => (t.Source == TrackSource.Server ? _serverKeys : _localKeys).GetValueOrDefault(t.Id);

    /// <summary>The same song on the other side, or null.</summary>
    public Track? Other(Track t) => (t.Source == TrackSource.Server ? _localOf : _serverOf).GetValueOrDefault(t.Id);

    public Track? LocalFor(string serverId) => _localOf.GetValueOrDefault(serverId);

    public Track? ServerFor(string path) => _serverOf.GetValueOrDefault(path);

    /// <summary>Server id and local path of each pair.</summary>
    public IEnumerable<(string Server, string Local)> Pairs => _localOf.Select(p => (p.Key, p.Value.Id));

    public int Joined => _localOf.Count;

    /// <summary>For two copies with the same tags: is it the same recording too?</summary>
    public static bool SameRecording(Track a, Track b)
    {
        if (a.Advisory is { } x && b.Advisory is { } y && x != y)
            return false; // the clean edit often has the length of the full one
        var named = UnifiedLibrary.Known(a.Artist).Length > 0 && UnifiedLibrary.Known(b.Artist).Length > 0;
        if (!named && a.Size > 0 && b.Size > 0 && a.Size != b.Size)
            return false; // only a file name to go by: then it has to be the very same file
        if (a.Duration <= TimeSpan.Zero || b.Duration <= TimeSpan.Zero)
            return named && UnifiedLibrary.Known(a.Album).Length > 0 && UnifiedLibrary.Known(b.Album).Length > 0;
        return Math.Abs(Middle(a) - Middle(b)) <= Slack;
    }

    // a server's "75" stands for anything from 75 to 76
    private static double Middle(Track t) => t.Duration.TotalSeconds + (t.Source == TrackSource.Server ? 0.5 : 0);

    /// <summary>Same title and length already: the same bytes, or the same album with only the guests written differently.</summary>
    private static bool ReadApart(Track server, Track local)
    {
        if (server.Duration <= TimeSpan.Zero || local.Duration <= TimeSpan.Zero)
            return false;
        if (server.Size > 0 && server.Size == local.Size)
            return true;
        var album = UnifiedLibrary.Fold(UnifiedLibrary.Known(server.Album));
        return album.Length > 0 && album == UnifiedLibrary.Fold(UnifiedLibrary.Known(local.Album)) && FirstName(server) is { Length: > 0 } first && first == FirstName(local);
    }

    private static string FirstName(Track t) =>
        UnifiedLibrary.Fold(UnifiedLibrary.Known(t.Artist).Split([";", "/", " • ", ", ", " feat. ", " ft. "], StringSplitOptions.None)[0]);
}
