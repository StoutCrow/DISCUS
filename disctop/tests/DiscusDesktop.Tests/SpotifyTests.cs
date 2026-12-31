using System.Net;
using System.Text;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.Tests;

/// <summary>Spotify against a stand-in handler shaped like the documented replies; no network, no account.</summary>
public class SpotifyTests
{
    private sealed class Stub : HttpMessageHandler
    {
        public readonly List<string> Calls = [];
        private bool _limited;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var url = r.RequestUri!.ToString();
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            Calls.Add($"{r.Method} {url} {body}");
            if (url.EndsWith("/api/token"))
                return Json("""{"access_token":"a","refresh_token":"r2"}""");
            if (url.EndsWith("/v1/me"))
                return Json("""{"id":"me"}""");
            if (url.Contains("/me/playlists?") && !url.Contains("offset"))
                return Json("""{"next":"https://api.spotify.com/v1/me/playlists?offset=50","items":[{"id":"p1","name":"Mine","owner":{"id":"me"},"items":{"total":2}},{"id":"p2","name":"Theirs","owner":{"id":"you"},"items":{"total":9}}]}""");
            if (url.Contains("offset=50"))
                return Json("""{"next":null,"items":[{"id":"p3","name":"Shared","owner":{"id":"you"},"collaborative":true,"items":{"total":0}}]}""");
            if (url.Contains("/playlists/p1/items") && r.Method == HttpMethod.Get)
                return Json("""{"next":null,"items":[{"item":{"type":"track","uri":"spotify:track:1","name":"Song","artists":[{"name":"A"},{"name":"B"}],"album":{"name":"Al"},"duration_ms":200000,"external_ids":{"isrc":"US1"}}},{"item":{"type":"episode","uri":"spotify:episode:9","name":"Talk"}},{"item":null}]}""");
            if (url.Contains("/search?"))
            {
                if (!_limited)
                {
                    _limited = true;
                    var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    busy.Headers.RetryAfter = new(TimeSpan.Zero);
                    return busy;
                }
                return Json("""{"tracks":{"items":[{"type":"track","uri":"spotify:track:5","name":"Other","artists":[{"name":"A"}],"duration_ms":1000}]}}""");
            }
            if (url.EndsWith("/me/playlists"))
                return Json("""{"id":"new"}""");
            if (url.EndsWith("/items"))
                return Json("""{"snapshot_id":"s"}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    [Fact]
    public async Task ReadsOnlyOwnPlaylists_SkipsWhatIsNotASong_AndKeepsTheNewToken()
    {
        string? kept = null;
        var spotify = new SpotifyPlaylists(new HttpClient(new Stub()), "client", "r1", t => kept = t);
        Assert.Equal(["Mine"], (await spotify.PlaylistsAsync()).Select(p => p.Name));
        var song = Assert.Single(await spotify.SongsAsync("p1"));
        Assert.Equal(("spotify:track:1", "A; B", "US1", 200.0), (song.Id, song.Artist, song.Isrc, song.Duration.TotalSeconds));
        Assert.Equal("r2", kept);
    }

    [Fact]
    public async Task CreatesAPrivatePlaylist_InHundreds_WaitsWhenAskedTo_AndNeverRemoves()
    {
        var stub = new Stub();
        var spotify = new SpotifyPlaylists(new HttpClient(stub), "client", "r1", _ => { });
        var found = await spotify.SearchAsync(new SyncSong("x", "Other", "A", null, TimeSpan.Zero), "Other", "A");
        Assert.Equal("spotify:track:5", Assert.Single(found).Id);
        await spotify.CreateAsync("New", Enumerable.Repeat("spotify:track:1", 120).ToList());
        Assert.Contains(stub.Calls, c => c.Contains("\"public\":false"));
        Assert.Equal(2, stub.Calls.Count(c => c.Contains("/playlists/new/items")));
        await Assert.ThrowsAsync<SyncException>(() => spotify.EditAsync("p1", [0], []));
        Assert.DoesNotContain(stub.Calls, c => c.StartsWith("DELETE"));
    }

    [Fact]
    public async Task SignIn_AcceptsOnlyTheAnswerToItsOwnQuestion()
    {
        using var browser = new HttpClient();
        Task<string>? calls = null;
        var refresh = await SpotifyAuth.SignInAsync(new HttpClient(new Stub()), "client", page =>
        {
            var state = page.Split("state=")[1].Split('&')[0];
            Assert.Contains("playlist-modify-public", page);
            Assert.Contains("playlist-modify-private", page);
            var idle = new System.Net.Sockets.TcpClient("127.0.0.1", SpotifyAuth.Port); // a browser's spare connection
            calls = Task.Run(async () =>
            {
                using var _ = idle;
                var forged = await browser.GetAsync($"{SpotifyAuth.RedirectUri}?code=bad&state=wrong");
                Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
                return await browser.GetStringAsync($"{SpotifyAuth.RedirectUri}?code=ok&state={state}");
            });
        }, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Equal("r2", refresh);
        Assert.Contains("close this tab", await calls!);
    }
}
