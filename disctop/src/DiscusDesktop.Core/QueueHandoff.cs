using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core;

/// <summary>The play queue as the server holds it: which client saved it last, and when (the server's own text).</summary>
public sealed record ServerQueue(IReadOnlyList<Track> Tracks, int Index, TimeSpan Position, string ChangedBy, string Changed);

/// <summary>Moves the queue between devices through the server. Only songs the server has can travel; a local file goes
/// as the server's copy of it (same artist, album and title).</summary>
public sealed class QueueHandoff(SubsonicClient client)
{
    private readonly Dictionary<string, string?> _serverIds = []; // local path to server id; null: the server has no copy

    /// <summary>Saves the queue. Returns how many songs were left out because they are only on this PC. A queue with no
    /// song the server has is not saved, so it never empties the queue another device left there.</summary>
    public async Task<int> SaveAsync(IReadOnlyList<Track> queue, int index, TimeSpan position, CancellationToken ct = default)
    {
        var songs = queue.ToList(); // the queue can change while local songs are looked up
        var ids = new List<string>(songs.Count);
        var current = -1;
        var at = TimeSpan.Zero;
        for (var i = 0; i < songs.Count; i++)
        {
            if (await ServerIdAsync(songs[i], ct) is not { } id)
                continue;
            ids.Add(id);
            if (current < 0 && i >= index)
            {
                current = ids.Count - 1; // the song that is on, or the next one the other device can play
                at = i == index ? position : TimeSpan.Zero;
            }
        }
        if (ids.Count > 0)
            await client.SavePlayQueueAsync(ids, current < 0 ? ids.Count - 1 : current, at, ct);
        return songs.Count - ids.Count;
    }

    private async Task<string?> ServerIdAsync(Track t, CancellationToken ct)
    {
        if (t.Source == TrackSource.Server)
            return t.Id;
        if (_serverIds.TryGetValue(t.Id, out var known))
            return known;
        // shortcut: one search per local song, once each; a queue of thousands of local files would want an index instead
        var key = UnifiedLibrary.DedupeKey(t);
        // with the artist, so a common title is not crowded out of the results (as playlist sync searches)
        var found = (await client.SearchSongsAsync($"{t.Title} {t.Artist}".Trim(), 0, 100, ct)).FirstOrDefault(s => UnifiedLibrary.DedupeKey(s) == key);
        return _serverIds[t.Id] = found?.Id;
    }

    /// <summary>Whether a queue on the server is worth offering here: another client saved it, it has not been offered and
    /// turned down, and it is not what is loaded already.</summary>
    public static bool ShouldOffer(ServerQueue? saved, string? seen, Track? current, TimeSpan position) =>
        saved is not null
        && saved.ChangedBy != SubsonicClient.ClientName
        && saved.Changed != seen
        && !(current is { Source: TrackSource.Server } && current.Id == saved.Tracks[saved.Index].Id
             && (position - saved.Position).Duration() < TimeSpan.FromSeconds(5));
}
