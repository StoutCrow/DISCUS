using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core;

/// <summary>A CD that the web app asks this PC for. A web page cannot burn, so it leaves the songs on the server in a playlist whose
/// name starts with <see cref="Prefix"/>; Disctop takes the playlist away once it has been answered.</summary>
public sealed record BurnRequest(string PlaylistId, string Name, IReadOnlyList<Track> Songs)
{
    public const string Prefix = "Discus burn: ";

    /// <summary>What to burn, from the name of such a playlist; null for any other.</summary>
    public static string? NameIn(string playlist) =>
        playlist.StartsWith(Prefix, StringComparison.Ordinal) && playlist[Prefix.Length..].Trim() is { Length: > 0 } name ? name : null;

    /// <summary>The first one waiting that is this person's own.</summary>
    public static async Task<BurnRequest?> NextAsync(SubsonicClient client, CancellationToken ct = default)
    {
        foreach (var list in await client.GetPlaylistsAsync(ct))
        {
            if (NameIn(list.Name) is not { } name || (list.Owner is { } owner && !owner.Equals(client.Username, StringComparison.OrdinalIgnoreCase)))
                continue;
            var songs = await client.GetPlaylistTracksAsync(list.Id, ct);
            if (songs.Count > 0)
                return new(list.Id, name, songs);
        }
        return null;
    }
}
