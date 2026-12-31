using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public class MusicBrainzQueueTests
{
    private sealed class Web(Func<string, (int Code, string? Zone, int? RetryAfter, string Json)> reply) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = Uri.UnescapeDataString(request.RequestUri!.ToString());
            lock (Asked)
                Asked.Add(url);
            var (code, zone, retry, json) = reply(url);
            var response = new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (zone is not null) response.Headers.Add("X-RateLimit-Zone", zone);
            if (retry is { } s) response.Headers.Add("Retry-After", s.ToString());
            return Task.FromResult(response);
        }

        public int Count(string part) => Asked.Count(a => a.Contains(part));
    }

    private static SongInfoClient Client(Web web, List<string>? said = null)
    {
        var client = new SongInfoClient(new HttpClient(web)) { MusicBrainzGap = TimeSpan.Zero };
        client.Busy = (n, of) => said?.Add(client.Waiting(n, of));
        return client;
    }

    private const string Overloaded = "{\"error\":\"The MusicBrainz web server is currently busy.\"}";
    private const string Song = """{"results":[{"trackId":7,"trackName":"Yesterday","artistName":"The Beatles","collectionName":"Help!","releaseDate":"1965-08-06T12:00:00Z","trackTimeMillis":125667,"artworkUrl100":"https://x/100x100bb.jpg"},{"trackId":8,"trackName":"Yesterday","artistName":"Someone Else"}]}""";

    [Fact]
    public async Task WhatIsLookedAtGoesFirst_AndTurnsAreSpaced()
    {
        var queue = new MusicBrainzQueue(TimeSpan.FromMilliseconds(120));
        var order = new List<string>();
        async Task Ask(string name, bool background)
        {
            await queue.TurnAsync(background, default);
            lock (order) order.Add(name);
        }
        var clock = Stopwatch.StartNew();
        await Ask("first", false);
        var back = new[] { Ask("back 1", true), Ask("back 2", true) };
        await Task.Delay(20);
        var front = Ask("front", false);
        await Task.WhenAll([.. back, front]);
        Assert.Equal(["first", "front", "back 1", "back 2"], order);
        Assert.True(clock.ElapsedMilliseconds >= 340, $"{clock.ElapsedMilliseconds} ms for three gaps");
    }

    [Fact]
    public async Task SomeoneWhoGaveUp_TakesNoTurn()
    {
        var queue = new MusicBrainzQueue(TimeSpan.FromMilliseconds(1500));
        await queue.TurnAsync(false, default);
        using var stop = new CancellationTokenSource();
        var gone = queue.TurnAsync(false, stop.Token);
        var next = queue.TurnAsync(false, default);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone);
        var clock = Stopwatch.StartNew();
        await next;
        Assert.True(clock.ElapsedMilliseconds < 2900);
    }

    [Fact]
    public async Task TheWordsSayWhoseFaultItIs()
    {
        var said = new List<string>();
        var ex = await Assert.ThrowsAsync<MusicBrainzBusyException>(() =>
            Client(new Web(_ => (503, "global", 0, Overloaded)), said).MatchesAsync("Song", "Band", TimeSpan.Zero));
        Assert.Equal(MusicBrainzTrouble.Overloaded, ex.Trouble);
        Assert.Equal("MusicBrainz's servers are overloaded. Try 2 of 8...", said[0]);

        ex = await Assert.ThrowsAsync<MusicBrainzBusyException>(() =>
            Client(new Web(_ => (503, "ip", 0, Overloaded))).MatchesAsync("Song", "Band", TimeSpan.Zero));
        Assert.Equal("MusicBrainz asked Disctop to slow down.", SongInfoClient.Explain(ex));

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => Client(new Web(_ => (403, null, null, ""))).MatchesAsync("Song", "Band", TimeSpan.Zero));
        Assert.Equal("MusicBrainz answered with an error (403).", SongInfoClient.Explain(refused));
        Assert.Equal("MusicBrainz could not be reached. Check your internet connection.", SongInfoClient.Explain(new HttpRequestException("no such host")));
    }

    [Fact]
    public async Task ITunesStandsIn_AndIsNamed_WhenMusicBrainzIsOverloaded()
    {
        var web = new Web(url => url.Contains("musicbrainz") ? (503, "search", 0, Overloaded) : url.Contains("itunes") ? (200, null, null, Song) : (500, null, null, ""));
        var client = Client(web);
        var (found, source, note) = await client.FindSongAsync("Yesterday (Official Video)", "The Beatles", TimeSpan.FromSeconds(126));
        var match = Assert.Single(found); // the other artist's song is left out
        Assert.Equal(("iTunes", "iTunes", "1965-08-06", "Help!"), (source, match.Source, match.FirstReleased, match.Album));
        Assert.Equal("MusicBrainz's servers are overloaded right now. This is from iTunes.", note);
        Assert.EndsWith("from iTunes", match.Label);
        Assert.Equal(4, web.Count("musicbrainz")); // half as many tries when someone else can answer
        var details = await client.DetailsAsync(match);
        Assert.Equal(("1965-08-06", 0, "https://x/1200x1200bb.jpg"), (details.FirstReleased, details.Credits.Count, Assert.Single(details.Covers).ImageUrl));
    }

    [Fact]
    public async Task MusicBrainzIsEnough_WhenItAnswers_AndItsErrorStands_WhenNobodyDoes()
    {
        var web = new Web(_ => (200, null, null, """{"recordings":[{"id":"r","title":"Song","score":100,"artist-credit":[{"name":"Band"}]}]}"""));
        var (found, source, _) = await Client(web).FindSongAsync("Song", "Band", TimeSpan.Zero);
        Assert.Equal(("r", "", 1), (Assert.Single(found).Id, source, web.Asked.Count));
        await Assert.ThrowsAsync<MusicBrainzBusyException>(() => Client(new Web(_ => (503, "global", 0, Overloaded))).FindSongAsync("Song", "Band", TimeSpan.Zero));
    }

    [Fact]
    public async Task DeezerStandsIn_ForABarcodeAnArtistAndLinerNotes()
    {
        const string album = """{"id":3,"title":"Records","label":"Good Label","release_date":"1989-02-03","artist":{"name":"The Band"}}""";
        var web = new Web(url => url.Contains("musicbrainz") ? (503, "global", 0, Overloaded)
            : url.Contains("album/upc:602445790999") ? (200, null, null, album)
            : url.EndsWith("/album/3") ? (200, null, null, album)
            : url.Contains("search/album") ? (200, null, null, """{"data":[{"id":3,"title":"Records","nb_tracks":10,"artist":{"name":"The Band"}},{"id":4,"title":"Records","nb_tracks":10,"artist":{"name":"Other"}}]}""")
            : url.Contains("search/artist") ? (200, null, null, """{"data":[{"id":1,"name":"The Band","nb_fan":2},{"id":2,"name":"The Band","nb_fan":900}]}""")
            : url.Contains("artist/2/albums") ? (200, null, null, """{"data":[{"title":"Records (Deluxe Edition)","release_date":"2009-01-01","record_type":"album"},{"title":"Records","release_date":"1989-02-03","record_type":"album"},{"title":"One","record_type":"single"}]}""")
            : url.Contains("artist/2/related") ? (200, null, null, """{"data":[{"name":"Friends"}]}""")
            : (404, null, null, ""));
        var client = Client(web);

        var barcode = Assert.Single((await client.FindBarcodeAsync("0602445790999")).Found);
        Assert.Equal(("The Band", "Records", "", null), (barcode.Artist, barcode.Album, barcode.ReleaseId, barcode.Format));
        Assert.Contains("1989 \u00b7 Good Label \u00b7 from Deezer", barcode.About);

        var artist = await client.FindArtistAsync("The Band", []);
        Assert.Equal(new ArtistAlbum("Records", "1989-02-03"), Assert.Single(artist.Found!.Albums));
        Assert.Equal(["Friends"], await client.SimilarArtistsAsync(artist.Found.Artist.Id));

        var folder = Path.Combine(Path.GetTempPath(), "discus-mb-" + Guid.NewGuid().ToString("N"));
        var store = new LinerStore(folder);
        var notes = await store.LookUpAsync(client, "The Band", "Records", 10, 0, default);
        Assert.Equal(("Deezer", "Good Label", "1989-02-03"), (notes.Source, Assert.Single(notes.Found.Labels), notes.Found.Edition));
        Assert.Null(store.Kept("The Band", "Records")); // MusicBrainz is asked again next time
    }

    [Fact]
    public async Task AnAnswerIsKept_AndAskedAgainOnRequest()
    {
        var folder = Path.Combine(Path.GetTempPath(), "discus-mb-" + Guid.NewGuid().ToString("N"));
        var web = new Web(_ => (200, null, null, """{"first-release-date":"1989-01-01"}"""));
        try
        {
            SongInfoClient.Answers = new MusicBrainzAnswers(folder);
            var id = "kept-" + Guid.NewGuid();
            Assert.Equal(1989, await Client(web).FirstYearAsync(id));
            Assert.Equal(1989, await Client(web).FirstYearAsync(id));
            Assert.Equal(1, web.Count(id));
            var fresh = Client(web);
            fresh.Fresh = true;
            await fresh.FirstYearAsync(id);
            Assert.Equal(2, web.Count(id));
            foreach (var file in Directory.GetFiles(folder))
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-31));
            await Client(web).FirstYearAsync(id);
            Assert.Equal(3, web.Count(id));
        }
        finally
        {
            SongInfoClient.Answers = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
