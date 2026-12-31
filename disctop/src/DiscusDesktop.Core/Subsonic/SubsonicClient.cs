using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core.Subsonic;

/// <param name="code">The number the server gave with its error; null when the error is not the server's own.</param>
public sealed class SubsonicException(string message, int? code = null) : Exception(message)
{
    /// <summary>The server answered that it does not have what was asked for.</summary>
    public bool NotFound => code == 70;
}

public sealed class SubsonicCredentials
{
    public required string ServerUrl { get; init; }
    public required string Username { get; init; }
    public required string Password { get; init; }
}

/// <summary>Minimal Subsonic / OpenSubsonic REST API client: ping, browse, stream URLs.</summary>
public sealed class SubsonicClient
{
    public const string ClientName = "DiscusDesktop";
    private const string ApiVersion = "1.16.1";

    private readonly HttpClient _http;
    private readonly SubsonicCredentials _credentials;

    public const string NoApiMessage = "No Subsonic API found. Does your server use a base path such as /music?";

    private readonly string _baseUrl;

    public string Username => _credentials.Username;

    public SubsonicClient(HttpClient http, SubsonicCredentials credentials)
    {
        _http = http;
        _credentials = credentials;
        _baseUrl = NormalizeUrl(credentials.ServerUrl);
    }

    /// <summary>Trims spaces and trailing slashes and adds https:// when no scheme is given ("host:4533/music" too).</summary>
    public static string NormalizeUrl(string url)
    {
        var u = url.Trim().TrimEnd('/');
        return u.Length == 0 || u.Contains("://", StringComparison.Ordinal) ? u : "https://" + u;
    }

    /// <summary>Checks the address and login; throws <see cref="SubsonicException"/> with the server's own message on a wrong login,
    /// or <see cref="NoApiMessage"/> when the address answers but is not a Subsonic API.</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        await GetBodyAsync("ping", ct);
        return true;
    }

    public async Task StarAsync(string id, CancellationToken ct = default) => await GetBodyAsync("star", ct, ("id", id));

    public async Task UnstarAsync(string id, CancellationToken ct = default) => await GetBodyAsync("unstar", ct, ("id", id));

    /// <summary>One page of all albums, sorted by name.</summary>
    public async Task<IReadOnlyList<Album>> GetAlbumsAsync(int offset, int size, CancellationToken ct = default, AlbumOrder order = AlbumOrder.Name) =>
        ((await GetBodyAsync("getAlbumList2", ct, ("type", order switch
        {
            AlbumOrder.Newest => "newest",
            AlbumOrder.RecentlyPlayed => "recent",
            AlbumOrder.MostPlayed => "frequent",
            AlbumOrder.Random => "random",
            AlbumOrder.Starred => "starred",
            _ => "alphabeticalByName",
        }), ("size", size.ToString()), ("offset", offset.ToString())))
            .AlbumList2?.Album ?? [])
            .Select(a => new Album { Id = a.Id, Name = a.Name, Artist = a.Artist, Source = TrackSource.Server, Starred = a.Starred is not null, CoverArtId = a.CoverArt, Year = a.Year ?? 0, Genre = a.Genre,
                ReleaseType = a.TypeText, SongCount = a.SongCount ?? 0, DurationSeconds = a.Duration ?? 0 })
            .ToList();

    public async Task<IReadOnlyList<Artist>> GetArtistsAsync(CancellationToken ct = default)
    {
        var response = await GetAsync<SubsonicEnvelope>("getArtists", ct);
        var index = response.SubsonicResponse.Artists?.Index ?? [];
        return index
            .SelectMany(i => i.Artist ?? [])
            .Select(a => new Artist { Id = a.Id, Name = a.Name, Source = TrackSource.Server, Starred = a.Starred is not null })
            .ToList();
    }

    /// <summary>A public link to a song, album or playlist: whoever has it can play it without signing in. The server makes the
    /// address, so it names the server; it must not carry this login, and one that does is refused.</summary>
    public async Task<string> CreateShareAsync(string id, CancellationToken ct = default)
    {
        string? url;
        try
        {
            url = (await GetBodyAsync("createShare", ct, ("id", id))).Shares?.Share?.FirstOrDefault()?.Url;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotImplemented)
        {
            throw new SubsonicException("Sharing links are turned off on this server.");
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var link) || link.Scheme is not ("http" or "https"))
            throw new SubsonicException("The server did not give back a link.");
        if (link.UserInfo.Length > 0 || link.Query.TrimStart('?').Split('&').Any(p => p.Split('=')[0] is "u" or "p" or "t" or "s" or "apiKey"))
            throw new SubsonicException("The server's link contains your sign-in details, so it was not copied.");
        return url!;
    }

    public async Task<IReadOnlyList<Album>> GetArtistAlbumsAsync(string artistId, CancellationToken ct = default)
    {
        var response = await GetAsync<SubsonicEnvelope>("getArtist", ct, ("id", artistId));
        var albums = response.SubsonicResponse.Artist?.Album ?? [];
        return albums
            .Select(a => new Album { Id = a.Id, Name = a.Name, Artist = a.Artist, Source = TrackSource.Server })
            .ToList();
    }

    public async Task<IReadOnlyList<Track>> GetAlbumTracksAsync(string albumId, CancellationToken ct = default)
    {
        var response = await GetAsync<SubsonicEnvelope>("getAlbum", ct, ("id", albumId));
        var songs = response.SubsonicResponse.Album?.Song ?? [];
        return songs.Select(ToTrack).ToList();
    }

    /// <summary>The songs of an album or playlist. Unlike <see cref="GetAlbumTracksAsync"/>, an album the server does not have is an
    /// error (<see cref="SubsonicException.NotFound"/>), not an empty one.</summary>
    public async Task<IReadOnlyList<Track>> GetTruckTracksAsync(string kind, string id, CancellationToken ct = default) =>
        kind == "album" ? MapSongs((await GetBodyAsync("getAlbum", ct, ("id", id))).Album?.Song) : await GetPlaylistTracksAsync(id, ct);

    /// <summary>One song by its id; null when the server has none.</summary>
    public async Task<Track?> GetSongAsync(string id, CancellationToken ct = default) =>
        (await GetBodyAsync("getSong", ct, ("id", id))).Song is { } s ? ToTrack(s) : null;

    /// <summary>When the server last counted a play of the song; null when never or not told.</summary>
    public async Task<DateTimeOffset?> GetLastPlayedAsync(string id, CancellationToken ct = default) =>
        DateTimeOffset.TryParse((await GetBodyAsync("getSong", ct, ("id", id))).Song?.Played,
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) ? at : null;

    public async Task<IReadOnlyList<Track>> GetRandomSongsAsync(int size, CancellationToken ct = default) =>
        (await GetBodyAsync("getRandomSongs", ct, ("size", size.ToString()))).RandomSongs?.Song is { } l ? MapSongs(l) : [];

    public async Task<IReadOnlyList<Track>> SearchSongsAsync(string query, int offset, int count, CancellationToken ct = default) =>
        (await GetBodyAsync("search3", ct, ("query", query), ("artistCount", "0"), ("albumCount", "0"),
            ("songCount", count.ToString()), ("songOffset", offset.ToString()))).SearchResult3?.Song is { } l ? MapSongs(l) : [];

    public async Task<IReadOnlyList<Track>> GetSongsByGenreAsync(string genre, int offset, int count, CancellationToken ct = default) =>
        (await GetBodyAsync("getSongsByGenre", ct, ("genre", genre), ("count", count.ToString()), ("offset", offset.ToString())))
            .SongsByGenre?.Song is { } l ? MapSongs(l) : [];

    public async Task<IReadOnlyList<Track>> GetStarredSongsAsync(CancellationToken ct = default) =>
        (await GetBodyAsync("getStarred2", ct)).Starred2?.Song is { } l ? MapSongs(l) : [];

    /// <summary>Server genres with their song counts.</summary>
    public async Task<IReadOnlyList<(string Name, int Count)>> GetGenresAsync(CancellationToken ct = default) =>
        ((await GetBodyAsync("getGenres", ct)).Genres?.Genre ?? [])
            .Where(g => !string.IsNullOrEmpty(g.Value)).Select(g => (g.Value!, g.SongCount)).ToList();

    // ---- lyrics ----

    /// <summary>OpenSubsonic getLyricsBySongId: the synced version when the song has one, else its first unsynced one; null when none
    /// (or the server does not know the call).</summary>
    public async Task<Lyrics?> GetLyricsBySongIdAsync(string songId, CancellationToken ct = default)
    {
        var all = (await GetBodyAsync("getLyricsBySongId", ct, ("id", songId), ("enhanced", "true"))).LyricsList?.StructuredLyrics ?? [];
        all = all.Where(l => l.Kind is null or "main").ToList(); // never a translation in place of the words
        var pick = all.FirstOrDefault(l => l.Synced && l.Line is { Count: > 0 }) ?? all.FirstOrDefault(l => l.Line is { Count: > 0 });
        if (pick?.Line is null)
            return null;
        if (!pick.Synced)
            return Lyrics.FromPlain(string.Join("\n", pick.Line.Select(l => l.Value)));
        var shift = TimeSpan.FromMilliseconds(pick.Offset);
        TimeSpan At(double ms) => Max0(TimeSpan.FromMilliseconds(ms) - shift);
        // word times, where the server has them; a line with several singers lists the main one first
        var cues = (pick.CueLine ?? []).GroupBy(c => c.Index).ToDictionary(g => g.Key, g => g.First());
        var lines = pick.Line
            .Select((l, i) => new LyricLine(At(l.Start ?? 0), l.Value ?? "", cues.TryGetValue(i, out var cue) ? Words(cue, l.Value ?? "", At) : null))
            .OrderBy(l => l.Time).ToList();
        return new Lyrics(lines, true);
    }

    /// <summary>A singer's word times placed in the whole line, which may also hold what others sing. Null when they cannot be placed.</summary>
    private static IReadOnlyList<LyricWord>? Words(CueLineDto line, string text, Func<double, TimeSpan> at)
    {
        var from = line.Value is { } own ? text.IndexOf(own, StringComparison.Ordinal) : -1;
        if (from < 0 || line.Cue is not { Count: > 0 } cues)
            return null;
        var bytes = System.Text.Encoding.UTF8.GetBytes(line.Value!);
        var words = cues.Select(c => new LyricWord(from + System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Clamp(c.ByteStart, 0, bytes.Length)).Length,
            at(c.Start), c.End is { } end ? at(end) : null)).ToList();
        // what others sing after this part lights up when it ends, not during its last word
        if (words[^1].End is { } last && from + line.Value!.Length < text.Length)
            words.Add(new LyricWord(from + line.Value.Length, last, last));
        return words;
    }

    private static TimeSpan Max0(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

    /// <summary>Legacy getLyrics (artist and title); the text may itself be LRC.</summary>
    public async Task<Lyrics?> GetLyricsAsync(string? artist, string title, CancellationToken ct = default)
    {
        var body = await GetBodyAsync("getLyrics", ct, ("artist", artist ?? ""), ("title", title));
        return LrcParser.Parse(body.Lyrics?.Value);
    }

    /// <summary>1 to 5, or 0 to take the rating off.</summary>
    public async Task SetRatingAsync(string id, int rating, CancellationToken ct = default) =>
        await GetBodyAsync("setRating", ct, ("id", id), ("rating", rating.ToString()));

    /// <summary>Stars a whole album or artist: the server takes these under their own names.</summary>
    public async Task StarGroupAsync(GroupKind kind, string id, bool on, CancellationToken ct = default) =>
        await GetBodyAsync(on ? "star" : "unstar", ct, (kind == GroupKind.Album ? "albumId" : "artistId", id));

    // ---- playlists ----

    public async Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken ct = default) =>
        ((await GetBodyAsync("getPlaylists", ct)).Playlists?.Playlist ?? [])
            .Select(p => new PlaylistInfo(p.Id, p.Name, p.SongCount, TrackSource.Server, ReadOnly: p.ReadOnly, CoverArtId: p.CoverArt, Owner: p.Owner)).ToList();

    public async Task<IReadOnlyList<Track>> GetPlaylistTracksAsync(string id, CancellationToken ct = default) =>
        MapSongs((await GetBodyAsync("getPlaylist", ct, ("id", id))).Playlist?.Entry);

    public Task<string?> CreatePlaylistAsync(string name, IEnumerable<string> songIds, CancellationToken ct = default) =>
        WritePlaylistAsync(("name", name), songIds, null, ct);

    /// <summary>createPlaylist with the id of a playlist gives it these songs in place of the ones it had.</summary>
    /// <paramref name="perRequest"/> limits each piece of a long list, not the whole of it.
    public Task ReplacePlaylistAsync(string id, IEnumerable<string> songIds, TimeSpan? perRequest = null, CancellationToken ct = default) =>
        WritePlaylistAsync(("playlistId", id), songIds, perRequest, ct);

    private async Task<string?> WritePlaylistAsync((string Key, string Value) which, IEnumerable<string> songIds, TimeSpan? perRequest, CancellationToken ct)
    {
        async Task<SubsonicResponseBody> Send(string endpoint, (string, string)[] args)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (perRequest is { } time)
                limit.CancelAfter(time);
            return await GetBodyAsync(endpoint, limit.Token, args);
        }

        // ids travel in the address, which servers limit: a long list goes in pieces
        var pieces = songIds.Chunk(100).ToList();
        var first = pieces.Count > 0 ? pieces[0] : [];
        var id = (await Send("createPlaylist", [which, .. first.Select(i => ("songId", i))])).Playlist?.Id
            ?? (which.Key == "playlistId" ? which.Value : null); // older servers answer a replace with nothing
        foreach (var piece in pieces.Skip(1))
        {
            if (id is null)
                throw new SubsonicException("The server only saved the first 100 songs.");
            await Send("updatePlaylist", [("playlistId", id), .. piece.Select(i => ("songIdToAdd", i))]);
        }
        return id;
    }

    public Task RenamePlaylistAsync(string id, string name, CancellationToken ct = default) =>
        GetBodyAsync("updatePlaylist", ct, ("playlistId", id), ("name", name));

    public Task AddToPlaylistAsync(string id, string songId, CancellationToken ct = default) =>
        GetBodyAsync("updatePlaylist", ct, ("playlistId", id), ("songIdToAdd", songId));

    public Task RemoveFromPlaylistAsync(string id, int index, CancellationToken ct = default) =>
        GetBodyAsync("updatePlaylist", ct, ("playlistId", id), ("songIndexToRemove", index.ToString()));

    /// <summary>Takes out the songs at these places, then adds these at the end, without rewriting the rest.</summary>
    public async Task EditPlaylistAsync(string id, IReadOnlyList<int> removeAt, IReadOnlyList<string> add, CancellationToken ct = default)
    {
        // highest places first, so the places still to go stay where they were
        foreach (var piece in removeAt.OrderDescending().Chunk(100))
            await GetBodyAsync("updatePlaylist", ct, [("playlistId", id), .. piece.Select(i => ("songIndexToRemove", i.ToString()))]);
        foreach (var piece in add.Chunk(100))
            await GetBodyAsync("updatePlaylist", ct, [("playlistId", id), .. piece.Select(i => ("songIdToAdd", i))]);
    }

    public Task DeletePlaylistAsync(string id, CancellationToken ct = default) =>
        GetBodyAsync("deletePlaylist", ct, ("id", id));

    // ---- the queue shared between devices ----

    private bool? _queueByIndex;

    /// <summary>OpenSubsonic indexBasedQueue: the current song as a place in the queue, so a song queued twice resumes at
    /// the right copy. The queue is the same one the plain calls read and write.</summary>
    private async Task<bool> QueueByIndexAsync(CancellationToken ct)
    {
        if (_queueByIndex is { } known)
            return known;
        try
        {
            var extensions = (await GetBodyAsync("getOpenSubsonicExtensions", ct)).OpenSubsonicExtensions;
            return (_queueByIndex = extensions?.Any(e => e.Name == "indexBasedQueue") == true).Value;
        }
        catch (SubsonicException)
        {
            return (_queueByIndex = false).Value;
        }
    }

    /// <summary>The one play queue the server keeps for this user; null when nothing is in it.</summary>
    public async Task<ServerQueue?> GetPlayQueueAsync(CancellationToken ct = default)
    {
        var byIndex = await QueueByIndexAsync(ct);
        var body = await GetBodyAsync(byIndex ? "getPlayQueueByIndex" : "getPlayQueue", ct);
        var queue = byIndex ? body.PlayQueueByIndex : body.PlayQueue;
        if (queue?.Entry is not { Count: > 0 } entries)
            return null;
        var index = byIndex ? Math.Clamp(queue.CurrentIndex, 0, entries.Count - 1) : Math.Max(0, entries.FindIndex(s => s.Id == queue.Current));
        return new ServerQueue(MapSongs(entries), index, TimeSpan.FromMilliseconds(queue.Position), queue.ChangedBy ?? "", queue.Changed ?? "");
    }

    /// <summary>Replaces the server's play queue. Sent as a form: a long queue does not fit in an address.</summary>
    public async Task SavePlayQueueAsync(IReadOnlyList<string> songIds, int currentIndex, TimeSpan position, CancellationToken ct = default)
    {
        var byIndex = await QueueByIndexAsync(ct);
        var (salt, token) = ComputeAuth();
        List<KeyValuePair<string, string>> form =
        [
            new("u", _credentials.Username), new("t", token), new("s", salt), new("v", ApiVersion), new("c", ClientName), new("f", "json"),
            .. songIds.Select(id => new KeyValuePair<string, string>("id", id)),
            byIndex ? new("currentIndex", currentIndex.ToString()) : new("current", songIds[currentIndex]),
            new("position", ((long)position.TotalMilliseconds).ToString()),
        ];
        using var content = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync($"{_baseUrl}/rest/{(byIndex ? "savePlayQueueByIndex" : "savePlayQueue")}.view", content, ct);
        var body = (await ReadAsync<SubsonicEnvelope>(response, ct)).SubsonicResponse;
        if (body.Status != "ok")
            throw new SubsonicException(body.Error?.Message ?? "The server reported an error.");
    }

    // ---- scrobbling and radio ----

    /// <summary>Tells the server what is playing (submission=false) or that a play counted (submission=true, at <paramref name="unixMs"/>).</summary>
    public Task ScrobbleAsync(string id, bool submission, long? unixMs = null, CancellationToken ct = default) =>
        unixMs is { } ms
            ? GetBodyAsync("scrobble", ct, ("id", id), ("submission", submission ? "true" : "false"), ("time", ms.ToString()))
            : GetBodyAsync("scrobble", ct, ("id", id), ("submission", submission ? "true" : "false"));

    public async Task<IReadOnlyList<Track>> GetSimilarSongsAsync(string artistId, int count, CancellationToken ct = default) =>
        MapSongs((await GetBodyAsync("getSimilarSongs2", ct, ("id", artistId), ("count", count.ToString()))).SimilarSongs2?.Song);

    public async Task<IReadOnlyList<Track>> GetTopSongsAsync(string artistName, int count, CancellationToken ct = default) =>
        MapSongs((await GetBodyAsync("getTopSongs", ct, ("artist", artistName), ("count", count.ToString()))).TopSongs?.Song);

    /// <summary>URL that downloads the original file (for offline copies).</summary>
    public string BuildDownloadUrl(string trackId)
    {
        var (salt, token) = ComputeAuth();
        return $"{_baseUrl}/rest/download.view?id={Uri.EscapeDataString(trackId)}&{AuthQuery(salt, token)}";
    }

    private Track ToTrack(SongDto s) => new()
    {
        Id = s.Id,
        Title = s.Title,
        Artist = s.Artist,
        Album = s.Album,
        Genre = s.Genre,
        Year = s.Year,
        Mbid = s.MusicBrainzId,
        Isrc = s.Isrc?.FirstOrDefault(),
        Starred = !string.IsNullOrEmpty(s.Starred),
        Rating = s.UserRating ?? 0,
        PlayCount = s.PlayCount ?? 0,
        Played = DateTimeOffset.TryParse(s.Played, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var played) ? played.LocalDateTime : null,
        Added = DateTimeOffset.TryParse(s.Created, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var added) ? added.LocalDateTime : null,
        Size = s.Size,
        Advisory = s.ExplicitStatus is "explicit" or "clean" ? s.ExplicitStatus : null,
        CoverArtId = s.CoverArt,
        ArtistId = s.ArtistId,
        AlbumId = s.AlbumId,
        Gain = s.ReplayGain is { } g ? new ReplayGainInfo(g.TrackGain, g.AlbumGain, g.TrackPeak, g.AlbumPeak) : null,
        Duration = TimeSpan.FromSeconds(s.Duration),
        Source = TrackSource.Server,
        PlaybackUri = BuildStreamUrl(s.Id, TrackFormat.Badge(s.Suffix, s.BitDepth, s.SamplingRate, s.BitRate)),
        Format = TrackFormat.Badge(s.Suffix, s.BitDepth, s.SamplingRate, s.BitRate),
    };

    internal IReadOnlyList<Track> MapSongs(List<SongDto>? songs) => songs?.Select(ToTrack).ToList() ?? [];

    /// <summary>Like GetAsync, but a "failed" reply (wrong login, unknown id...) throws <see cref="SubsonicException"/>.</summary>
    private async Task<SubsonicResponseBody> GetBodyAsync(string endpoint, CancellationToken ct, params (string key, string value)[] extraParams)
    {
        var body = (await GetAsync<SubsonicEnvelope>(endpoint, ct, extraParams)).SubsonicResponse;
        if (body.Status != "ok")
            throw new SubsonicException(body.Error?.Message ?? "The server reported an error.", body.Error?.Code);
        return body;
    }
    /// <summary>Windows cannot open Ogg (Opus or Vorbis) from a server, so for those the server is asked to send MP3.</summary>
    public string BuildStreamUrl(string trackId, string? format = null)
    {
        var (salt, token) = ComputeAuth();
        var mp3 = format is not null && (format.StartsWith("OPUS") || format.StartsWith("OGG")) ? "&format=mp3&maxBitRate=320&estimateContentLength=true" : "";
        return $"{_baseUrl}/rest/stream.view?id={Uri.EscapeDataString(trackId)}&{AuthQuery(salt, token)}{mp3}";
    }

    /// <summary>URL of the server cover image scaled to about <paramref name="size"/> px.</summary>
    public string BuildCoverArtUrl(string coverArtId, int size)
    {
        var (salt, token) = ComputeAuth();
        return $"{_baseUrl}/rest/getCoverArt.view?id={Uri.EscapeDataString(coverArtId)}&size={size}&{AuthQuery(salt, token)}";
    }

    /// <summary>A 404, an HTML page or a reply that is not JSON means the address is not a Subsonic API (often a missing base path).</summary>
    private async Task<T> GetAsync<T>(string endpoint, CancellationToken ct, params (string key, string value)[] extraParams)
    {
        var (salt, token) = ComputeAuth();
        var query = new StringBuilder($"{_baseUrl}/rest/{endpoint}.view?{AuthQuery(salt, token)}&f=json");
        foreach (var (key, value) in extraParams)
            query.Append($"&{key}={Uri.EscapeDataString(value)}");

        using var response = await _http.GetAsync(query.ToString(), ct);
        return await ReadAsync<T>(response, ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound
            || response.Content.Headers.ContentType?.MediaType is "text/html")
            throw new SubsonicException(NoApiMessage);
        response.EnsureSuccessStatusCode();
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(ct)
                ?? throw new SubsonicException(NoApiMessage);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SubsonicException(NoApiMessage);
        }
    }

    private string AuthQuery(string salt, string token) =>
        $"u={Uri.EscapeDataString(_credentials.Username)}&t={token}&s={salt}&v={ApiVersion}&c={ClientName}";

    /// <summary>Subsonic token auth: t = md5(password + salt), avoiding plaintext password on the wire.</summary>
    private (string salt, string token) ComputeAuth()
    {
        var salt = Guid.NewGuid().ToString("N")[..12];
        var bytes = Encoding.UTF8.GetBytes(_credentials.Password + salt);
        var hash = MD5.HashData(bytes);
        var token = Convert.ToHexString(hash).ToLowerInvariant();
        return (salt, token);
    }
}

// --- DTOs mirroring the Subsonic API JSON envelope (subset actually used) ---

internal sealed class SubsonicEnvelope
{
    [JsonPropertyName("subsonic-response")]
    public required SubsonicResponseBody SubsonicResponse { get; init; }
}

internal sealed class SubsonicResponseBody
{
    [JsonPropertyName("status")]
    public required string Status { get; init; }

    [JsonPropertyName("artists")]
    public ArtistsDto? Artists { get; init; }

    [JsonPropertyName("artist")]
    public ArtistDetailDto? Artist { get; init; }

    [JsonPropertyName("album")]
    public AlbumDetailDto? Album { get; init; }

    [JsonPropertyName("error")]
    public ErrorDto? Error { get; init; }

    [JsonPropertyName("song")]
    public SongDto? Song { get; init; }

    [JsonPropertyName("randomSongs")]
    public SongListDto? RandomSongs { get; init; }

    [JsonPropertyName("searchResult3")]
    public SongListDto? SearchResult3 { get; init; }

    [JsonPropertyName("songsByGenre")]
    public SongListDto? SongsByGenre { get; init; }

    [JsonPropertyName("starred2")]
    public SongListDto? Starred2 { get; init; }

    [JsonPropertyName("genres")]
    public GenresDto? Genres { get; init; }

    [JsonPropertyName("lyricsList")]
    public LyricsListDto? LyricsList { get; init; }

    [JsonPropertyName("lyrics")]
    public LegacyLyricsDto? Lyrics { get; init; }

    [JsonPropertyName("playlists")]
    public PlaylistsDto? Playlists { get; init; }

    [JsonPropertyName("playlist")]
    public PlaylistDetailDto? Playlist { get; init; }

    [JsonPropertyName("similarSongs2")]
    public SongListDto? SimilarSongs2 { get; init; }

    [JsonPropertyName("topSongs")]
    public SongListDto? TopSongs { get; init; }

    [JsonPropertyName("playQueue")]
    public PlayQueueDto? PlayQueue { get; init; }

    [JsonPropertyName("playQueueByIndex")]
    public PlayQueueDto? PlayQueueByIndex { get; init; }

    [JsonPropertyName("openSubsonicExtensions")]
    public List<ExtensionDto>? OpenSubsonicExtensions { get; init; }

    [JsonPropertyName("albumList2")]
    public ArtistDetailDto? AlbumList2 { get; init; }

    [JsonPropertyName("shares")]
    public SharesDto? Shares { get; init; }
}

internal sealed class SharesDto
{
    [JsonPropertyName("share")]
    public List<ShareDto>? Share { get; init; }
}

internal sealed class ShareDto
{
    [JsonPropertyName("url")]
    public string? Url { get; init; }
}

internal sealed class ErrorDto
{
    [JsonPropertyName("code")]
    public int? Code { get; init; }

    [JsonPropertyName("message")]
    public string? Message { get; init; }
}

internal sealed class SongListDto
{
    [JsonPropertyName("song")]
    public List<SongDto>? Song { get; init; }
}

internal sealed class GenresDto
{
    [JsonPropertyName("genre")]
    public List<GenreDto>? Genre { get; init; }
}

internal sealed class GenreDto
{
    [JsonPropertyName("value")]
    public string? Value { get; init; }

    [JsonPropertyName("songCount")]
    public int SongCount { get; init; }
}

internal sealed class ArtistsDto
{
    [JsonPropertyName("index")]
    public List<ArtistIndexDto>? Index { get; init; }
}

internal sealed class ArtistIndexDto
{
    [JsonPropertyName("artist")]
    public List<ArtistDto>? Artist { get; init; }
}

internal sealed class ArtistDto
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("starred")]
    public string? Starred { get; init; }
}

internal sealed class ArtistDetailDto
{
    [JsonPropertyName("album")]
    public List<AlbumDto>? Album { get; init; }
}

internal sealed class AlbumDto
{
    // OpenSubsonic: what the files' tags say, such as ["Album", "Live"]
    [JsonPropertyName("releaseTypes")]
    public List<string>? ReleaseTypes { get; init; }

    [JsonPropertyName("isCompilation")]
    public bool? IsCompilation { get; init; }

    [JsonPropertyName("songCount")]
    public int? SongCount { get; init; }

    [JsonPropertyName("duration")]
    public int? Duration { get; init; }

    [JsonIgnore]
    public string? TypeText => ReleaseTypes is { Count: > 0 } types ? string.Join(", ", types) : IsCompilation == true ? "Compilation" : null;

    [JsonPropertyName("year")]
    public int? Year { get; init; }

    [JsonPropertyName("genre")]
    public string? Genre { get; init; }

    [JsonPropertyName("coverArt")]
    public string? CoverArt { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("artist")]
    public string? Artist { get; init; }

    [JsonPropertyName("starred")]
    public string? Starred { get; init; }
}

internal sealed class AlbumDetailDto
{
    [JsonPropertyName("song")]
    public List<SongDto>? Song { get; init; }
}

internal sealed class SongDto
{
    [JsonPropertyName("year")]
    public int Year { get; init; }

    [JsonPropertyName("musicBrainzId")]
    public string? MusicBrainzId { get; init; }

    [JsonPropertyName("played")]
    public string? Played { get; init; }

    [JsonPropertyName("created")]
    public string? Created { get; init; }

    [JsonPropertyName("playCount")]
    public int? PlayCount { get; init; }

    [JsonPropertyName("isrc")]
    public List<string>? Isrc { get; init; }

    [JsonPropertyName("size")]
    public long Size { get; init; }

    [JsonPropertyName("explicitStatus")]
    public string? ExplicitStatus { get; init; }

    [JsonPropertyName("suffix")]
    public string? Suffix { get; init; }

    [JsonPropertyName("bitDepth")]
    public int BitDepth { get; init; }

    [JsonPropertyName("samplingRate")]
    public int SamplingRate { get; init; }

    [JsonPropertyName("bitRate")]
    public int BitRate { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("artist")]
    public string? Artist { get; init; }

    [JsonPropertyName("album")]
    public string? Album { get; init; }

    [JsonPropertyName("duration")]
    public int Duration { get; init; }

    [JsonPropertyName("genre")]
    public string? Genre { get; init; }

    [JsonPropertyName("coverArt")]
    public string? CoverArt { get; init; }

    [JsonPropertyName("starred")]
    public string? Starred { get; init; }

    [JsonPropertyName("userRating")]
    public int? UserRating { get; init; } // some servers send null for unrated

    [JsonPropertyName("artistId")]
    public string? ArtistId { get; init; }

    [JsonPropertyName("albumId")]
    public string? AlbumId { get; init; }

    [JsonPropertyName("replayGain")]
    public ReplayGainDto? ReplayGain { get; init; }
}

internal sealed class LyricsListDto
{
    [JsonPropertyName("structuredLyrics")]
    public List<StructuredLyricsDto>? StructuredLyrics { get; init; }
}

internal sealed class StructuredLyricsDto
{
    [JsonPropertyName("synced")]
    public bool Synced { get; init; }

    [JsonPropertyName("offset")]
    public double Offset { get; init; }

    [JsonPropertyName("line")]
    public List<LyricLineDto>? Line { get; init; }

    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    [JsonPropertyName("cueLine")]
    public List<CueLineDto>? CueLine { get; init; }
}

internal sealed class CueLineDto
{
    [JsonPropertyName("index")]
    public int Index { get; init; }

    [JsonPropertyName("value")]
    public string? Value { get; init; }

    [JsonPropertyName("cue")]
    public List<CueDto>? Cue { get; init; }
}

internal sealed class CueDto
{
    [JsonPropertyName("start")]
    public double Start { get; init; }

    [JsonPropertyName("end")]
    public double? End { get; init; }

    [JsonPropertyName("byteStart")]
    public int ByteStart { get; init; }
}

internal sealed class LyricLineDto
{
    [JsonPropertyName("start")]
    public double? Start { get; init; }

    [JsonPropertyName("value")]
    public string? Value { get; init; }
}

internal sealed class LegacyLyricsDto
{
    [JsonPropertyName("value")]
    public string? Value { get; init; }
}

internal sealed class PlaylistsDto
{
    [JsonPropertyName("playlist")]
    public List<PlaylistDto>? Playlist { get; init; }
}

internal sealed class PlaylistDto
{
    [JsonPropertyName("owner")]
    public string? Owner { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("songCount")]
    public int SongCount { get; init; }

    [JsonPropertyName("readonly")]
    public bool ReadOnly { get; init; }

    [JsonPropertyName("coverArt")]
    public string? CoverArt { get; init; }
}

internal sealed class PlaylistDetailDto
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("entry")]
    public List<SongDto>? Entry { get; init; }
}

internal sealed class ExtensionDto
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}

internal sealed class PlayQueueDto
{
    [JsonPropertyName("entry")]
    public List<SongDto>? Entry { get; init; }

    [JsonPropertyName("current")]
    public string? Current { get; init; }

    [JsonPropertyName("currentIndex")]
    public int CurrentIndex { get; init; }

    [JsonPropertyName("position")]
    public long Position { get; init; }

    [JsonPropertyName("changed")]
    public string? Changed { get; init; }

    [JsonPropertyName("changedBy")]
    public string? ChangedBy { get; init; }
}

internal sealed class ReplayGainDto
{
    [JsonPropertyName("trackGain")]
    public double? TrackGain { get; init; }

    [JsonPropertyName("albumGain")]
    public double? AlbumGain { get; init; }

    [JsonPropertyName("trackPeak")]
    public double? TrackPeak { get; init; }

    [JsonPropertyName("albumPeak")]
    public double? AlbumPeak { get; init; }
}
