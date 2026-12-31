using System.Net;
using System.Text;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public sealed class LinerNotesTests : IDisposable
{
    private sealed class Web(Func<string, string?> reply) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        public bool Down { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = Uri.UnescapeDataString(request.RequestUri!.ToString());
            Asked.Add(url);
            if (Down && url.Contains("coverartarchive"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            return Task.FromResult(reply(url) is { } body
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "discus-liner-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private static SongInfoClient Client(Web web) => new(new HttpClient(web)) { MusicBrainzGap = TimeSpan.Zero };

    private static string? Answers(string url) =>
        url.Contains("release?query=") ? """
            {"releases":[
              {"id":"wrong","title":"Records","track-count":2,"status":"Official","artist-credit":[{"name":"Somebody Else"}]},
              {"id":"right","title":"Records","track-count":2,"status":"Official","date":"1990","artist-credit":[{"name":"The Band"}],"release-group":{"primary-type":"Album"}}]}
            """
        : url.Contains("release/right?") ? """
            {"date":"1990","country":"GB","cover-art-archive":{"artwork":false,"back":false},
             "label-info":[{"catalog-number":"ABC 1","label":{"name":"Small Label"}}],
             "release-group":{"id":"group","first-release-date":"1989-05-01"},
             "relations":[{"type":"photography","artist":{"name":"Ann"}}],
             "media":[{"format":"CD","tracks":[
               {"recording":{"relations":[{"type":"producer","artist":{"name":"Pat"}},
                 {"type":"performance","work":{"relations":[{"type":"composer","artist":{"name":"Cy"}}]}}]}},
               {"recording":{"relations":[{"type":"producer","artist":{"name":"Pat"}}]}}]}]}
            """
        : url.Contains("release?release-group=group") ? """{"releases":[{"id":"later","date":"2001","country":"US","cover-art-archive":{"back":true}}]}"""
        : url.Contains("coverartarchive.org/release/later") ? """
            {"images":[{"types":["Front"],"thumbnails":{"500":"https://img/front.jpg"}},
                       {"types":["Booklet"],"thumbnails":{"500":"https://img/booklet.jpg"}},
                       {"types":["Back"],"thumbnails":{"500":"http://img/back.jpg"}}]}
            """
        : url.Contains("release-group/group?") ? """{"relations":[{"type":"wikidata","url":{"resource":"https://www.wikidata.org/wiki/Q5"}}]}"""
        : url.Contains("wikidata.org/w/api") ? """{"entities":{"Q5":{"sitelinks":{"enwiki":{"title":"Records (album)"}}}}}"""
        : url.Contains("wikipedia.org/w/api") ? """{"query":{"pages":[{"extract":"An album.\n== Recording ==\nIn a shed.\n== Charts ==\nNumber one."}]}}"""
        : url.StartsWith("https://img/") ? "not really a picture"
        : null;

    [Fact]
    public async Task OnlyArtistAndAlbumAreSent_CreditsAreGrouped_AndASecondOpenAsksNothing()
    {
        var web = new Web(Answers);
        var store = new LinerStore(_folder);
        var notes = (await store.LookUpAsync(Client(web), "The Band", "Records (Deluxe Edition)", 2, 1989, default)).Found;

        Assert.StartsWith("https://musicbrainz.org/ws/2/release?query=release:\"Records\" AND artist:\"The Band\"", web.Asked[0]);
        Assert.Equal(["Small Label ABC 1"], notes.Labels);
        Assert.Equal("1989-05-01", notes.FirstReleased);
        Assert.Equal(
            [new LinerCredit("Written by", "Cy", "1"), new LinerCredit("Produced by", "Pat", ""), new LinerCredit("Photography", "Ann", "")],
            notes.Credits);
        Assert.Equal(["Back cover (2001, US edition)"], notes.Images.Select(i => i.Caption));
        Assert.True(File.Exists(store.PathOf(notes.Images[0].File)));
        Assert.Equal([("", "An album."), ("Recording", "In a shed.")], notes.Story.Select(s => (s.Heading, s.Text)));

        var asked = web.Asked.Count;
        var again = new LinerStore(_folder).Kept("The Band", "Records");
        Assert.Equal(notes.Credits, again!.Credits);
        Assert.Equal(asked, web.Asked.Count);
    }

    [Fact]
    public async Task AnotherArtistsAlbumIsNotTaken()
    {
        var web = new Web(Answers);
        var notes = (await new LinerStore(_folder).LookUpAsync(Client(web), "Nobody", "Records", 2, 0, default)).Found;
        Assert.False(notes.Found);
        Assert.Equal(["musicbrainz.org", "api.discogs.com", "api.deezer.com"], web.Asked.Select(a => new Uri(a).Host)); // the others are asked too
        Assert.False(new LinerStore(_folder).Kept("Nobody", "Records")!.Found);
    }

    [Fact]
    public async Task AHalfAnswerIsNotKept()
    {
        var store = new LinerStore(_folder);
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            store.LookUpAsync(Client(new Web(Answers) { Down = true }), "The Band", "Records", 2, 0, default));
        Assert.Null(store.Kept("The Band", "Records"));
    }

    [Fact]
    public void TrackNumbersReadAsRanges() => Assert.Equal("1-3, 5",
        LinerCredits.Group([("Vocals", "A", 1), ("Vocals", "A", 2), ("Vocals", "A", 3), ("Vocals", "A", 5)], 6)[0].Tracks);
}
