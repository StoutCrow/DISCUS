namespace DiscusDesktop.Core;

// Playlists made on this PC (OwnPlaylists). They show and change like server ones; their group ids start with "own:".
public sealed partial class LibraryService
{
    /// <summary>Set by the app; without it there are no playlists of this PC.</summary>
    public OwnPlaylists? Own { get; set; }

    private const string NotSaved = "The playlist could not be saved.";

    private IEnumerable<LibraryGroup> OwnGroups() => (Own?.All ?? [])
        .Select(l => new LibraryGroup(GroupKind.Playlist, OwnPlaylists.Prefix + l.Id, l.Name, OwnRows(l).Count, OwnPlaylists.Prefix + l.Id));

    private ListResult OwnTracks(LibraryGroup group)
    {
        var tracks = Own?.Find(group.ServerId) is { } list ? OwnRows(list).Select(r => r.Track).ToList() : [];
        MarkOffline(tracks);
        return new ListResult(tracks, tracks.Count == 0 ? "This playlist is empty. Add songs from any list." : null);
    }

    /// <summary>The rows of a list and the entries behind each: edits go by row. Every entry has its row, also one whose file
    /// is away, but a song put in from the server and from this PC has one row for both.</summary>
    private List<(Track Track, List<int> Entries)> OwnRows(OwnPlaylist list)
    {
        var here = _local.DistinctBy(t => t.Id).ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
        var rows = new List<(Track Track, List<int> Entries)>();
        var first = new Dictionary<string, (Track Track, List<int> Entries)>();
        for (var i = 0; i < list.Songs.Count; i++)
        {
            var e = list.Songs[i];
            var track = e.Local && here.TryGetValue(e.Id, out var file) ? file : e.ToTrack();
            Dress(track);
            if (track.Copy is not null && first.TryGetValue(UnifiedLibrary.DedupeKey(track), out var twin) && twin.Track.Source != track.Source)
            {
                twin.Entries.Add(i);
                continue;
            }
            rows.Add((track, [i]));
            first.TryAdd(UnifiedLibrary.DedupeKey(track), rows[^1]);
        }
        return rows;
    }

    private string? CreateOwn(string name, IEnumerable<Track> tracks) =>
        Own!.Put(new OwnPlaylist(Guid.NewGuid().ToString("N"), name.Trim(), 0, tracks.Select(QueueStore.Entry.From).ToList()))
            ? null : NotSaved;

    private string? ChangeOwn(LibraryGroup g, Func<OwnPlaylist, OwnPlaylist> change) =>
        Own?.Find(g.ServerId) is { } list && Own.Put(change(list)) ? null : NotSaved;

    // entries the editor has seen, so that undo can bring back a song that is no longer in the list
    private readonly Dictionary<string, QueueStore.Entry> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The ids as the rows show them.</summary>
    private (List<string> Ids, string? Error) OwnIds(LibraryGroup g)
    {
        if (Own?.Find(g.ServerId) is not { } list)
            return ([], "The playlist could not be read.");
        foreach (var e in list.Songs)
            _seen[e.Id] = e;
        return (OwnTracks(g).Tracks.Select(t => t.Id).ToList(), null);
    }

    private string? RemoveOwn(LibraryGroup g, int index) =>
        ChangeOwn(g, list =>
        {
            var gone = OwnRows(list).ElementAtOrDefault(index).Entries ?? [];
            return list with { Songs = list.Songs.Where((_, i) => !gone.Contains(i)).ToList() };
        });

    /// <summary>The songs under these ids, in this order: what the list holds or held, else a scanned song.</summary>
    private string? ReplaceOwn(LibraryGroup g, IReadOnlyList<string> ids) => ChangeOwn(g, list => list with
    {
        Songs = ids.Select(id => list.Songs.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? _seen.GetValueOrDefault(id)
            ?? (_local.FirstOrDefault(t => t.Id == id) is { } t ? QueueStore.Entry.From(t) : null)).OfType<QueueStore.Entry>().ToList(),
    });
}
