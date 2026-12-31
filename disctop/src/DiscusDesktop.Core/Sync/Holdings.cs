namespace DiscusDesktop.Core.Sync;

/// <summary>Whether the library already has a song another service names.</summary>
public static class Holdings
{
    /// <summary><see cref="SyncMatch.Add"/> (it is there), <see cref="SyncMatch.Unsure"/> (something like it is) or
    /// <see cref="SyncMatch.Missing"/>. Null when it was not on this PC and the server could not be asked: that is never
    /// "missing". <paramref name="local"/> are the songs on this PC.</summary>
    public static async Task<SyncMatch?> CheckAsync(SyncSong song, IReadOnlyList<SyncSong> local, IPlaylistTarget? server,
        CancellationToken ct = default)
    {
        var here = PlaylistSync.Choose(song, local).Match;
        if (here == SyncMatch.Add)
            return here;
        if (server is null)
            return here == SyncMatch.Unsure ? here : null;
        var there = await PlaylistSync.SearchAsync(song, server, ct);
        return there.Match == SyncMatch.Missing ? here : there.Match;
    }
}
