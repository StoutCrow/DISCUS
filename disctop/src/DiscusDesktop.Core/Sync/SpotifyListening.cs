using System.Text.Json;

namespace DiscusDesktop.Core.Sync;

// What the person has been listening to. Read when asked and never written anywhere: Spotify's terms limit storing its data.
public sealed partial class SpotifyPlaylists
{
    /// <summary>The person's most played songs, at most 50. <paramref name="range"/> is short_term (about 4 weeks),
    /// medium_term (about 6 months) or long_term (about a year).</summary>
    public async Task<IReadOnlyList<SyncSong>> TopSongsAsync(string range, CancellationToken ct = default) =>
        (await SendAsync(HttpMethod.Get, $"me/top/tracks?limit=50&time_range={range}", null, ct))
            .GetProperty("items").EnumerateArray().Select(Song).OfType<SyncSong>().DistinctBy(s => s.Id).ToList();

    /// <summary>The last 50 plays, newest first, each song once.</summary>
    public async Task<IReadOnlyList<SyncSong>> RecentSongsAsync(CancellationToken ct = default) =>
        (await SendAsync(HttpMethod.Get, "me/player/recently-played?limit=50", null, ct))
            .GetProperty("items").EnumerateArray()
            .Select(e => Song(e.TryGetProperty("track", out var t) ? t : default))
            .OfType<SyncSong>().DistinctBy(s => s.Id).ToList();
}
