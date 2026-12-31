using System.Net;
using System.Text;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public class ArtistPageTests
{
    private sealed class Web(Func<string, string?> reply) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        public HashSet<string> Headers { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = Uri.UnescapeDataString(request.RequestUri!.ToString());
            Asked.Add(url);
            foreach (var h in request.Headers)
                Headers.Add($"{h.Key}: {string.Join(" ", h.Value)}");
            return Task.FromResult(reply(url) is { } json
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task AnAlbumAskedForByName_IsFoundUnderItsAlbumArtist()
    {
        var service = new LibraryService();
        service.SetLocal([new Track { Id = "one", Title = "One", Artist = "Ann feat. Ben", Album = "Nights", AlbumArtist = "Ann", Source = TrackSource.Local, PlaybackUri = "one" }]);
        var listed = Assert.Single((await service.AlbumsAsync()).Groups);
        var found = (await service.FindAlbumAsync(listed.Artist!, listed.Name)).Album;
        Assert.Equal((listed.Key, "Ann"), (found?.Key, found?.Artist));
    }

    [Fact]
    public async Task AlbumsBy_ListsOneArtistsAlbumsOnly_OldestFirst()
    {
        var service = new LibraryService();
        Track Song(string id, string artist, string album, int year) =>
            new() { Id = id, Title = id, Artist = artist, Album = album, Year = year, Source = TrackSource.Local, PlaybackUri = id };
        service.SetLocal([Song("a", "Ann", "Later", 2020), Song("b", "Ann", "First", 1999), Song("c", "Bo", "Other", 2000)]);
        Assert.Equal(["First", "Later"], (await service.AlbumsByAsync("ann")).Select(g => g.Name));
    }

    private static SongInfoClient Client(Web web) => new(new HttpClient(web)) { MusicBrainzGap = TimeSpan.Zero };

    private const string TwoBands = """
        {"artists":[
          {"id":"us","name":"Nirvana","disambiguation":"90s grunge band","area":{"name":"United States"},"life-span":{"begin":"1987","end":"1994-04-05"}},
          {"id":"other","name":"Nirvana Tribute"},
          {"id":"uk","name":"Nirvana","area":{"name":"United Kingdom"}}]}
        """;

    private static string? Albums(string url) =>
        url.Contains("/artist?") ? TwoBands
        : url.Contains("artist=us") ? """
            {"release-groups":[
              {"title":"Nevermind","first-release-date":"1991-09-24","secondary-types":[]},
              {"title":"MTV Unplugged","first-release-date":"1994","secondary-types":["Live"]},
              {"title":"Score","first-release-date":"1993","secondary-types":["Soundtrack"]}]}
            """
        : url.Contains("artist=uk") ? """{"release-groups":[{"title":"All of Us","first-release-date":"1968"}]}"""
        : null;

    [Fact]
    public async Task TheArtistWithAnAlbumInTheLibraryIsPicked_AndOnlyTheNameAndIdsAreSent()
    {
        var web = new Web(Albums);
        var first = await Client(web).ArtistAsync("Nirvana", []);
        Assert.Equal(new ArtistMatch("us", "Nirvana", "90s grunge band · United States · 1987 to 1994"), first!.Artist);
        Assert.Equal(["Nevermind", "Score"], first.Albums.Select(a => a.Title));

        var british = await Client(web).ArtistAsync("nirvana", ["All Of Us (2003 Remastered Edition)"]);
        Assert.Equal("uk", british!.Artist.Id);
        Assert.Equal("us", (await Client(web).ArtistAsync("Nirvana", ["My demo tape"]))!.Artist.Id); // none fits: the best known
        Assert.Equal(["User-Agent: " + SongInfoClient.Agent], web.Headers);
        Assert.DoesNotContain(web.Asked, u => u.Contains("demo", StringComparison.OrdinalIgnoreCase) || u.Contains("All Of Us"));
    }

    [Fact]
    public async Task AGuestInTheTag_FallsBackToTheFirstArtist_AndAnUnknownNameIsNull()
    {
        var web = new Web(u => u.Contains("/artist?") && u.Contains("feat.") ? """{"artists":[]}""" : Albums(u));
        Assert.Equal("us", (await Client(web).ArtistAsync("Nirvana feat. Someone", []))!.Artist.Id);
        Assert.Null(await Client(web).ArtistAsync("Nobody At All", []));
    }

    [Fact]
    public async Task BioComesFromWikipedia_AndSimilarFromListenBrainz()
    {
        var web = new Web(u =>
            u.Contains("/metadata/artist/") ? """[{"rels":{"lyrics":"x","wikidata":"https://www.wikidata.org/wiki/Q11649"}}]"""
            : u.Contains("wikidata.org") ? """{"entities":{"Q11649":{"sitelinks":{"enwiki":{"title":"Nirvana (band)"}}}}}"""
            : u.Contains("wikipedia.org") && u.Contains("titles=Nirvana (band)") ? """{"query":{"pages":[{"extract":"One.\nTwo.\nThree."}]}}"""
            : u.Contains("listenbrainz") ? """[{"name":"Pixies"},{"name":"Hole"},{"name":"Pixies"}]"""
            : null);
        var bio = await Client(web).BioAsync("us");
        Assert.Equal("One.\n\nTwo.", bio!.Text);
        Assert.Equal("https://en.wikipedia.org/wiki/Nirvana_%28band%29", bio.Url);
        Assert.Equal(["Pixies", "Hole"], await Client(web).SimilarArtistsAsync("us"));

        var bare = new Web(u => u.Contains("/metadata/artist/") ? """[{"rels":{}}]""" : null);
        Assert.Null(await Client(bare).BioAsync("us"));
        Assert.Empty(await Client(bare).SimilarArtistsAsync("us"));
    }

    [Fact]
    public void MissingAlbums_SkipOwnedEditions_AndWhatIsNotOutYet()
    {
        ArtistAlbum[] all =
        [
            new("Homework", "1997-01-20"), new("Discovery", "2001-02-26"), new("Human After All", "2005"), new("Rarities", ""),
            new("Next One", "2027-03-01"), new("Homework", "1997"),
        ];
        var missing = ArtistAlbums.Missing(all, ["discovery [Deluxe Edition]", "Human After All (Remixes)"], new DateTime(2026, 12, 23));
        Assert.Equal(["Human After All", "Homework", "Rarities"], missing.Select(a => a.Title));
    }

    [Fact]
    public void MissingAlbums_ListSelfTitledAlbumsOneByOne()
    {
        ArtistAlbum[] all = [new("Weezer", "1994-05-10"), new("Weezer", "2001-05-15"), new("Weezer (Deluxe Edition)", "1994")];
        Assert.Equal(["2001", "1994"], ArtistAlbums.Missing(all, [], new DateTime(2026, 12, 23)).Select(a => a.Year));
    }

    [Theory]
    [InlineData("Abbey Road - 2019 Remastered", "abbeyroad")]
    [InlineData("(What's the Story) Morning Glory?", "whatsthestorymorningglory")]
    [InlineData("Alive 2007 (Live)", "alive2007live")]
    [InlineData("÷ (Deluxe)", "÷")]
    [InlineData("Version", "version")]
    public void TitleKeys(string title, string key) => Assert.Equal(key, ArtistAlbums.TitleKey(title));

    [Fact]
    public async Task LibraryAlbums_CountLocalSongs_AndSayWhetherTheServerWasRead()
    {
        var service = new LibraryService();
        service.SetLocal([
            new Track { Id = "a", Title = "a", Artist = "Daft Punk", Album = "Discovery", Source = TrackSource.Local, PlaybackUri = "a" },
            new Track { Id = "b", Title = "b", Artist = "Daft Punk; Julian Casablancas", Album = "Random Access Memories", Source = TrackSource.Local, PlaybackUri = "b" },
            new Track { Id = "c", Title = "c", Artist = "Gorillaz", Album = "Demon Days", Source = TrackSource.Local, PlaybackUri = "c" },
        ]);
        var (names, serverRead) = await service.AlbumNamesAsync("Daft Punk", null);
        Assert.Equal(["Discovery", "Random Access Memories"], names);
        Assert.False(serverRead);
    }

    [Fact]
    public async Task AnAlbumIsFoundByName_OrNotAtAll()
    {
        var service = new LibraryService();
        service.SetLocal([new Track { Id = "a", Title = "a", Artist = "Daft Punk", Album = "Discovery", Source = TrackSource.Local, PlaybackUri = "a" }]);

        Assert.Equal("Discovery", (await service.FindAlbumAsync("daft punk", "DISCOVERY")).Album?.Name);
        Assert.Null((await service.FindAlbumAsync("Daft Punk", "Homework")).Album);
    }
}