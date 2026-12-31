using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiscusDesktop.Core.Sync;

/// <summary>Spotify sign-in: Authorization Code with PKCE, so there is no client secret anywhere.</summary>
public static class SpotifyAuth
{
    public const int Port = 43821;
    /// <summary>Has to be registered, exactly so, in the person's Spotify app.</summary>
    public static readonly string RedirectUri = $"http://127.0.0.1:{Port}/callback";
    private const string Scopes = "playlist-read-private playlist-read-collaborative playlist-modify-private playlist-modify-public user-top-read user-read-recently-played";

    /// <summary>Opens the sign-in page with <paramref name="open"/>, waits for Spotify to send the browser back and returns
    /// the refresh token to keep.</summary>
    public static async Task<string> SignInAsync(HttpClient http, string clientId, Action<string> open, CancellationToken ct)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var listener = new TcpListener(IPAddress.Loopback, Port);
        try
        {
            listener.Start();
        }
        catch (SocketException)
        {
            throw new SyncException($"Port {Port} on this PC is in use, so Spotify cannot answer. Close what is using it.");
        }
        try
        {
            open("https://accounts.spotify.com/authorize?" + Query(
                ("client_id", clientId), ("response_type", "code"), ("redirect_uri", RedirectUri), ("scope", Scopes),
                ("state", state), ("code_challenge_method", "S256"),
                ("code_challenge", Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))))));
            var code = await ReceiveCodeAsync(listener, state, ct);
            var (_, refresh) = await TokenAsync(http, ct, ("client_id", clientId), ("grant_type", "authorization_code"),
                ("code", code), ("redirect_uri", RedirectUri), ("code_verifier", verifier));
            return refresh ?? throw new SyncException("Spotify did not finish the sign-in. Try again.");
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string> ReceiveCodeAsync(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var caller = await listener.AcceptTcpClientAsync(ct);
            // browsers open spare connections that never say anything: none may hold up the real answer
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
            patience.CancelAfter(TimeSpan.FromSeconds(2));
            Dictionary<string, string> query;
            bool ours;
            try
            {
                await using var stream = caller.GetStream();
                var line = await new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true).ReadLineAsync(patience.Token) ?? "";
                var parts = line.Split(' ');
                query = parts.Length > 1 && parts[1].StartsWith("/callback?", StringComparison.Ordinal)
                    ? parts[1]["/callback?".Length..].Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                        .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]))
                    : [];
                // anything on this PC can call the port: only the answer to our own question counts
                ours = query.TryGetValue("state", out var s) && s == state;
                var body = ours ? "Done. You can close this tab and go back to Disctop." : "Not found.";
                await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\n" +
                    $"Content-Type: text/plain; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}"), patience.Token);
            }
            catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                continue;
            }
            if (ours)
                return query.TryGetValue("code", out var code) ? code : throw new SyncException("Spotify sign-in was not allowed.");
        }
    }

    internal static async Task<(string Access, string? Refresh)> TokenAsync(HttpClient http, CancellationToken ct, params (string, string)[] form)
    {
        using var response = await http.PostAsync("https://accounts.spotify.com/api/token",
            new FormUrlEncodedContent(form.Select(f => KeyValuePair.Create(f.Item1, f.Item2))), ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            throw new SyncException("Spotify did not accept the sign-in. Press Disconnect, check the client ID and try again.");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return (json.GetProperty("access_token").GetString()!, json.TryGetProperty("refresh_token", out var r) ? r.GetString() : null);
    }

    private static string Query(params (string Key, string Value)[] pairs) =>
        string.Join("&", pairs.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>The signed-in person's own playlists. Songs are only ever added: nothing is removed from Spotify.</summary>
public sealed partial class SpotifyPlaylists(HttpClient http, string clientId, string refreshToken, Action<string> keepRefreshToken) : IPlaylistTarget
{
    private const string Api = "https://api.spotify.com/v1/";
    private string _refresh = refreshToken;
    private string? _access, _me;

    public string ServiceName => "Spotify";
    public bool CanRemove => false;

    /// <summary>The person's own playlists only: Spotify's policy allows moving those, not other people's.</summary>
    public async Task<IReadOnlyList<SyncPlaylist>> PlaylistsAsync(CancellationToken ct = default)
    {
        _me ??= (await SendAsync(HttpMethod.Get, "me", null, ct)).GetProperty("id").GetString();
        var all = new List<SyncPlaylist>();
        await foreach (var p in PagesAsync("me/playlists?limit=50", ct))
            if (Text(p, "owner", "id") == _me)
                all.Add(new(Text(p, "id")!, Text(p, "name") ?? "", Number(p, "items", "total"), Editable: true));
        return all;
    }

    public async Task<IReadOnlyList<SyncSong>> SongsAsync(string playlistId, CancellationToken ct = default)
    {
        var songs = new List<SyncSong>();
        await foreach (var entry in PagesAsync($"playlists/{Uri.EscapeDataString(playlistId)}/items?limit=100", ct))
            if (Song(entry.TryGetProperty("item", out var item) ? item : default) is { } song)
                songs.Add(song);
        return songs;
    }

    public async Task<IReadOnlyList<SyncSong>> SearchAsync(SyncSong wanted, string title, string artist, CancellationToken ct = default)
    {
        if (wanted.Isrc is { Length: > 0 } isrc && await SearchAsync($"isrc:{isrc}", ct) is { Count: > 0 } exact)
            return exact;
        return await SearchAsync($"{title} {artist}".Trim(), ct);
    }

    private async Task<IReadOnlyList<SyncSong>> SearchAsync(string query, CancellationToken ct)
    {
        if (query.Length > 250)
            query = query[..250];
        var json = await SendAsync(HttpMethod.Get, $"search?type=track&limit=10&q={Uri.EscapeDataString(query)}", null, ct);
        return json.GetProperty("tracks").GetProperty("items").EnumerateArray().Select(Song).OfType<SyncSong>().ToList();
    }

    public async Task CreateAsync(string name, IReadOnlyList<string> songIds, CancellationToken ct = default)
    {
        var made = await SendAsync(HttpMethod.Post, "me/playlists", new { name, @public = false }, ct);
        await EditAsync(made.GetProperty("id").GetString()!, [], songIds, ct);
    }

    public async Task EditAsync(string playlistId, IReadOnlyList<int> removeAt, IReadOnlyList<string> addIds, CancellationToken ct = default)
    {
        if (removeAt.Count > 0)
            throw new SyncException("Disctop does not remove songs from Spotify.");
        foreach (var piece in addIds.Chunk(100))
            await SendAsync(HttpMethod.Post, $"playlists/{Uri.EscapeDataString(playlistId)}/items", new { uris = piece }, ct);
    }

    private static SyncSong? Song(JsonElement t)
    {
        if (t.ValueKind != JsonValueKind.Object || Text(t, "type") is not (null or "track") || Text(t, "uri") is not { } uri)
            return null;
        var artists = t.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array
            ? string.Join("; ", a.EnumerateArray().Select(x => Text(x, "name")).OfType<string>()) : null;
        return new(uri, Text(t, "name") ?? "", artists, Text(t, "album", "name"), TimeSpan.FromMilliseconds(Number(t, "duration_ms")),
            Text(t, "external_ids", "isrc"), Url: Text(t, "external_urls", "spotify"));
    }

    private static JsonElement Walk(JsonElement e, string[] path)
    {
        foreach (var name in path)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e))
                return default;
        return e;
    }

    private static string? Text(JsonElement e, params string[] path) =>
        Walk(e, path) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static int Number(JsonElement e, params string[] path) =>
        Walk(e, path) is { ValueKind: JsonValueKind.Number } v ? v.GetInt32() : 0;

    private async IAsyncEnumerable<JsonElement> PagesAsync(string path, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        for (string? next = Api + path; next is not null;)
        {
            // the token goes wherever "next" points, so it has to stay on Spotify
            if (!next.StartsWith(Api, StringComparison.Ordinal))
                throw new SyncException("Spotify answered with an address that is not its own.");
            var page = await SendAsync(HttpMethod.Get, next[Api.Length..], null, ct);
            foreach (var item in page.GetProperty("items").EnumerateArray())
                yield return item;
            next = Text(page, "next");
        }
    }

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (_access is null)
            {
                var (access, refresh) = await SpotifyAuth.TokenAsync(http, ct,
                    ("client_id", clientId), ("grant_type", "refresh_token"), ("refresh_token", _refresh));
                _access = access;
                if (refresh is not null && refresh != _refresh)
                    keepRefreshToken(_refresh = refresh);
            }
            using var request = new HttpRequestMessage(method, Api + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _access);
            if (body is not null)
                request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                _access = null;
                continue;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 3)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
                if (wait <= TimeSpan.FromSeconds(30))
                {
                    await Task.Delay(wait, ct);
                    continue;
                }
            }
            if (!response.IsSuccessStatusCode)
                throw new SyncException(response.StatusCode switch
                {
                    HttpStatusCode.Forbidden => "Spotify refused. The app's owner needs Premium, your account must be listed in the app's users, and Disconnect then sign in again if permissions changed.",
                    HttpStatusCode.TooManyRequests => "Spotify says there have been too many requests. Try again later.",
                    _ => $"Spotify answered {(int)response.StatusCode} {response.StatusCode}.",
                });
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
    }
}
