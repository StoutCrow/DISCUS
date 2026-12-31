namespace DiscusDesktop.Core;

// Discus's own smart playlists: filled here from the whole library, the server never hears of them.
public sealed partial class LibraryService
{
    private const int EveryPage = 500;

    public SmartPlaylists? Smart { get; set; }

    /// <summary>Gives the lookup of how often and when a song was played; null counts only what the server says.</summary>
    public Func<Func<Track, (int Plays, DateTime? Last)>>? Listening { get; set; }

    private IEnumerable<LibraryGroup> SmartGroups() =>
        (Smart?.All ?? []).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(l => new LibraryGroup(GroupKind.Smart, "smart|" + l.Id, l.Name, 0, null, "Disctop rules"));

    private async Task<ListResult> SmartTracksAsync(LibraryGroup group, CancellationToken ct)
    {
        if (Smart?.Find(group.Key["smart|".Length..]) is not { } list)
            return new ListResult([], "That playlist is gone.");
        var (songs, problem) = await EverySongAsync(ct);
        var history = Listening?.Invoke() ?? (_ => (0, null));
        var tracks = list.Fill(songs, history, DateTime.Now, System.Random.Shared);
        // an empty list says why first: a note about the server alone would read as the reason
        return new ListResult(tracks, tracks.Count > 0 ? problem : problem is null ? "No songs meet these rules yet." : $"No songs meet these rules yet. {problem}");
    }

    /// <summary>Every song once: all the server's, then the ones only on this PC. Rules are applied after this, so a server
    /// song that fails them does not come back as its local copy.</summary>
    private async Task<(List<Track> Songs, string? Problem)> EverySongAsync(CancellationToken ct)
    {
        var server = new List<Track>();
        string? problem = null;
        if (Client is { } client)
        {
            var ids = new HashSet<string>();
            try
            {
                while (true)
                {
                    var page = await WithTimeout(c => client.SearchSongsAsync("", server.Count, EveryPage, c), ct);
                    var fresh = page.Where(t => ids.Add(t.Id)).ToList();
                    server.AddRange(fresh);
                    if (page.Count < EveryPage || fresh.Count == 0)
                        break;
                }
                _down = false;
                ArriveAll(server);
            }
            catch (Exception ex) when (IsServerFailure(ex, ct))
            {
                _down = server.Count == 0;
                problem = Describe(ex, server.Count == 0 ? "Showing local music only." : "This list may be missing songs.");
            }
        }
        else
        {
            _down = true;
            problem = "Not connected to a server. Showing local music only.";
        }
        if (problem is not null)
            Arrive(server);
        MarkOffline(server);
        var seen = new HashSet<string>();
        var songs = server.Where(t => seen.Add(UnifiedLibrary.DedupeKey(t))).ToList();
        songs.AddRange(Pool().Select(Listed).Where(t => seen.Add(UnifiedLibrary.DedupeKey(t))).ToList());
        return (songs, problem);
    }
}
