using System.IO.Compression;
using System.Net;
using System.Text;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.Tests;

/// <summary>Letterboxd exports and Spotify listening, against made-up files and a stand-in; no network, no account.</summary>
public class AccountsTests
{
    private static string Zip(params (string Name, string Text)[] files)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(true));
            writer.Write(text);
        }
        return path;
    }

    [Fact]
    public void ReadsWatchedAndRated_Once_WithQuotedCells_AndLeavesDeletedOnesOut()
    {
        var path = Zip(
            ("watched.csv", "Date,Name,Year,Letterboxd URI\r\n2026-01-01,\"Crouching Tiger, Hidden Dragon\",2000,u\r\n2026-01-02,\"The \"\"Burbs\",1989,u\r\n2026-01-03,Drive,2011,u\r\n"),
            ("ratings.csv", "Date,Name,Year,Letterboxd URI,Rating\n2026-01-03,Drive,2011,u,4.5\n"),
            ("deleted/watched.csv", "Date,Name,Year\n2026-01-01,Gone,2000\n"));
        try
        {
            var films = Letterboxd.Read(path).OrderBy(f => f.Title, StringComparer.Ordinal).ToList();
            Assert.Equal(["Crouching Tiger, Hidden Dragon", "Drive", "The \"Burbs"], films.Select(f => f.Title));
            Assert.Equal(4.5, films[1].Rating);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SaysSo_WhenItIsNotALetterboxdExport()
    {
        foreach (var path in new[] { Zip(("notes.txt", "hello")), Zip(("watched.csv", "Title,Seen\nDrive,yes\n")) })
        {
            Assert.Throws<InvalidDataException>(() => Letterboxd.Read(path));
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("Drive (Original Motion Picture Soundtrack)", "Drive")]
    [InlineData("Interstellar: Original Motion Picture Soundtrack (Expanded Edition)", "Interstellar")]
    [InlineData("Music From The Motion Picture Pulp Fiction", "Pulp Fiction")]
    [InlineData("Her (Original Score)", "Her")]
    [InlineData("Up - Original Score", "Up")]
    [InlineData("The Social Network Soundtrack", "The Social Network")]
    [InlineData("Romeo & Juliet: Music from the Motion Picture", "Romeo and Juliet")]
    [InlineData("Amélie (Soundtrack)", "Amelie")]
    public void FindsTheFilmInASoundtrackAlbumsName(string album, string film) =>
        Assert.Equal(Letterboxd.Key(film), Letterboxd.SoundtrackOf(album));

    [Theory]
    [InlineData("Heroes")]                                  // merely named like a film
    [InlineData("Straight Outta Compton (Deluxe Edition)")]
    [InlineData("Ghost Stories")]
    public void AnOrdinaryAlbumIsNoSoundtrack(string album) => Assert.Null(Letterboxd.SoundtrackOf(album));

    [Fact]
    public void AShortTitleDoesNotMatchInsideAnother() =>
        Assert.NotEqual(Letterboxd.Key("Up"), Letterboxd.SoundtrackOf("Step Up (Original Soundtrack)"));

    [Fact]
    public void ASoundtrackByManyArtists_OnTheServerAndOnThisPc_IsNotDoubled()
    {
        static Track T(string id, TrackSource source, string title, string artist) =>
            new() { Id = id, Title = title, Artist = artist, Album = "Drive (Soundtrack)", Source = source, PlaybackUri = id };
        var songs = Letterboxd.EachOnce([
            T("l1", TrackSource.Local, "One", "A"), T("s1", TrackSource.Server, "One", "A"),
            T("s2", TrackSource.Server, "Two", "B"), T("l2", TrackSource.Local, "Two", "B")]);
        Assert.Equal(["s1", "s2"], songs.Select(s => s.Id));
    }

    private sealed class Stub(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public readonly List<string> Calls = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var url = r.RequestUri!.ToString();
            Calls.Add(url);
            if (url.EndsWith("/api/token"))
                return Json("""{"access_token":"a"}""");
            const string track = """{"type":"track","uri":"spotify:track:1","name":"Song","artists":[{"name":"A"}],"duration_ms":1000}""";
            if (url.Contains("/me/top/tracks"))
                return Json($$"""{"items":[{{track}}],"next":"https://api.spotify.com/v1/me/top/tracks?offset=50"}""", status);
            return Json($$"""{"items":[{"track":{{track}},"played_at":"x"},{"track":{{track}},"played_at":"y"}]}""", status);
        }

        private static Task<HttpResponseMessage> Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    [Fact]
    public async Task ReadsTopAndRecentSongs_OnePageOnly_EachSongOnce()
    {
        var stub = new Stub();
        var spotify = new SpotifyPlaylists(new HttpClient(stub), "client", "r1", _ => { });
        Assert.Equal("Song", Assert.Single(await spotify.TopSongsAsync("short_term")).Title);
        Assert.Equal("Song", Assert.Single(await spotify.RecentSongsAsync()).Title);
        Assert.Equal(3, stub.Calls.Count); // a token and the two reads: "next" is not followed
    }

    [Fact]
    public async Task ARefusalIsAnError_NotAnEmptyList()
    {
        var spotify = new SpotifyPlaylists(new HttpClient(new Stub(HttpStatusCode.Forbidden)), "client", "r1", _ => { });
        await Assert.ThrowsAsync<SyncException>(() => spotify.TopSongsAsync("short_term"));
    }

    [Fact]
    public async Task WithoutTheServer_ASongThatIsNotOnThisPcIsNotCalledMissing()
    {
        var here = new SyncSong("l1", "Song", "A", null, TimeSpan.Zero);
        Assert.Equal(SyncMatch.Add, await Holdings.CheckAsync(new SyncSong("s", "Song", "A", null, TimeSpan.Zero), [here], null));
        Assert.Null(await Holdings.CheckAsync(new SyncSong("s", "Elsewhere", "A", null, TimeSpan.Zero), [here], null));
    }
}
