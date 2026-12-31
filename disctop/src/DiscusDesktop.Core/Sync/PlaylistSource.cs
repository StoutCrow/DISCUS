using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core.Sync;

/// <summary>A playlist on any service. <paramref name="Editable"/> is false for smart or read-only lists.</summary>
public sealed record SyncPlaylist(string Id, string Name, int Count, bool Editable);

/// <summary>A song as a service describes it; <paramref name="Id"/> only means something on that service.</summary>
public sealed record SyncSong(string Id, string Title, string? Artist, string? Album, TimeSpan Duration,
    string? Isrc = null, string? Mbid = null, string? Url = null)
{
    public static SyncSong From(Track t) => new(t.Id, t.Title, t.Artist, t.Album, t.Duration, t.Isrc, t.Mbid);

    public string DurationText => Duration > TimeSpan.Zero ? $"{(int)Duration.TotalMinutes}:{Duration.Seconds:00}" : "";
}

/// <summary>Somewhere playlists can be read from. Errors throw: a failed read never comes back as an empty list.</summary>
public interface IPlaylistSource
{
    string ServiceName { get; }
    Task<IReadOnlyList<SyncPlaylist>> PlaylistsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SyncSong>> SongsAsync(string playlistId, CancellationToken ct = default);
}

/// <summary>A sync that cannot go on; the message is for the person.</summary>
public sealed class SyncException(string message) : Exception(message);

/// <summary>Somewhere playlists can be written to as well.</summary>
public interface IPlaylistTarget : IPlaylistSource
{
    bool CanRemove { get; }

    /// <summary>Songs on this service that might be <paramref name="wanted"/>. <paramref name="artist"/> may be empty.</summary>
    Task<IReadOnlyList<SyncSong>> SearchAsync(SyncSong wanted, string title, string artist, CancellationToken ct = default);

    Task CreateAsync(string name, IReadOnlyList<string> songIds, CancellationToken ct = default);

    Task EditAsync(string playlistId, IReadOnlyList<int> removeAt, IReadOnlyList<string> addIds, CancellationToken ct = default);
}

public sealed class SubsonicPlaylists(SubsonicClient client) : IPlaylistTarget
{
    public bool CanRemove => true;

    public async Task<IReadOnlyList<SyncSong>> SearchAsync(SyncSong wanted, string title, string artist, CancellationToken ct = default) =>
        (await client.SearchSongsAsync($"{title} {artist}".Trim(), 0, artist.Length > 0 ? 50 : 100, ct)).Select(SyncSong.From).ToList();

    public Task CreateAsync(string name, IReadOnlyList<string> songIds, CancellationToken ct = default) =>
        client.CreatePlaylistAsync(name, songIds, ct);

    public Task EditAsync(string playlistId, IReadOnlyList<int> removeAt, IReadOnlyList<string> addIds, CancellationToken ct = default) =>
        client.EditPlaylistAsync(playlistId, removeAt, addIds, ct);

    public string ServiceName => "Subsonic";

    public async Task<IReadOnlyList<SyncPlaylist>> PlaylistsAsync(CancellationToken ct = default) =>
        (await client.GetPlaylistsAsync(ct)).Where(p => !LibraryService.IsMarkList(p.Name)).Select(p => new SyncPlaylist(p.Id, p.Name, p.Count, !p.ReadOnly)).ToList();

    public async Task<IReadOnlyList<SyncSong>> SongsAsync(string playlistId, CancellationToken ct = default) =>
        (await client.GetPlaylistTracksAsync(playlistId, ct)).Select(SyncSong.From).ToList();
}
