using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Xunit;

namespace DiscusDesktop.Tests;

/// <summary>Devices as one shelf, the details of discs, photos and looking up (docs/owned-discs.md).</summary>
public sealed class ShelfDetailsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("details-").FullName;

    public ShelfDetailsTests() => Directory.CreateDirectory(Synced);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Synced => Path.Combine(_dir, "synced");
    private string At(string device) => Path.Combine(_dir, device);

    [Fact]
    public void ConsolesAndTechShareAShelfAndKeepTheirKinds()
    {
        Assert.DoesNotContain(ShelfKind.Shelves, k => k.Word == OwnedTitle.Console);
        Assert.Equal(["tech", "tech", "game"], new[] { "console", "tech", "game" }.Select(ShelfKind.ShelfOf));
        Assert.Equal("Devices", ShelfKind.Of("console").Shelf);
        Assert.Equal(["console", "console", "tech", "tech"], new[] { "console", "accessory", "phone", "other" }.Select(f => ShelfKind.KindFor("tech", f)));
        // one of a type this version does not know stays what it is
        Assert.Equal("console", ShelfKind.KindFor("tech", "cabinet", new("console", "cabinet", "Pac-Man")));
        Assert.Equal((false, false, true), (ShelfKind.HasRating("console"), ShelfKind.HasRating("tech"), ShelfKind.HasRating("boardgame")));

        var titles = new OwnedTitles(At("pc"), Synced);
        titles.Add(new("console", "console", "PlayStation 2", 2000) { By = "Sony" });
        titles.Add(new("tech", "phone", "Gem", 2011));
        Assert.Equal(["console", "tech"], new OwnedTitles(At("phone"), Synced).All().Select(t => t.Kind).Order());
        var page = InsuranceList.Html([], titles.All(), new Belongings(At("pc"), Synced), new DateTime(2026, 12, 27));
        Assert.Equal(2, page.Split("Devices").Length); // one heading
    }

    [Fact]
    public void NewDetailsAreKeptWhenItIsAddedAgainAndCanBeCleared()
    {
        var titles = new OwnedTitles(At("pc"), Synced);
        titles.Add(new("console", "console", "PlayStation 2", 2000, Model: "SCPH-70012", Color: "Black", Platform: "PlayStation", Note: "From the attic", Condition: "Good", Storage: "8 MB card"));
        titles.Add(new("console", "console", "PlayStation 2", 2000, Players: "2"));
        var one = Assert.Single(new OwnedTitles(At("phone"), Synced).All());
        Assert.Equal(("SCPH-70012", "Black", "PlayStation", "From the attic", "2"), (one.Model, one.Color, one.Platform, one.Note, one.Players));
        Assert.True(one.Matches("attic scph"));
        titles.Correct(one, one with { Note = null });
        Assert.Null(Assert.Single(titles.All()).Note);
    }

    [Fact]
    public void AnOwnedDiscKeepsFieldsOfANewerVersion()
    {
        Directory.CreateDirectory(At("pc"));
        File.WriteAllLines(Path.Combine(At("pc"), "owned-discs.jsonl"),
            ["""{"type":"discus-discs","version":1,"device":"x","name":"PC"}""", """{"format":"cd","artist":"C418","album":"Beta","addedAt":5,"changedAt":5,"smell":"new"}"""]);
        var discs = new OwnedDiscs(At("pc"), Synced);
        var disc = Assert.Single(discs.All());
        discs.Correct(disc, new OwnedDisc("cd", "C418", "Beta", 2013));
        discs.Add(new OwnedDisc("cd", "C418", "Beta"));
        Assert.Contains("\"smell\":\"new\"", File.ReadAllText(Path.Combine(At("pc"), "owned-discs.jsonl")));
    }

    [Fact]
    public void DetailsOfADiscFollowItAndGoAway()
    {
        var (pc, disc) = (new DiscDetails(At("pc"), Synced), new OwnedDisc("cd", "C418", "Beta"));
        pc.Set(disc, disc, new("", "", "", Label: "Ghostly", Count: 2, Tracks: ["1. Ki (1:32)", "2. Alpha (10:03)"]));
        var phone = new DiscDetails(At("phone"), Synced);
        var there = phone.Of(disc)!;
        Assert.Equal(("Ghostly", 2, 2), (there.Label, there.Count, there.Tracks!.Count));
        Assert.True(there.Matches("ALPHA"));

        pc.Set(disc, disc, there); // nothing changed, so no newer line
        Assert.Equal(there.ChangedAt, pc.Of(disc)!.ChangedAt);
        var renamed = disc with { Album = "Volume Beta" };
        pc.Set(disc, renamed, there);
        phone.Read();
        Assert.Null(phone.Of(disc));
        Assert.Equal("Ghostly", phone.Of(renamed)!.Label);
        phone.Set(renamed, renamed, new("", "", ""));
        pc.Read();
        Assert.Empty(pc.All());
    }

    [Fact]
    public void APhotoIsSharedAndABadNameIsRefused()
    {
        var pc = new ShelfPhotos(At("pc"), Synced);
        var name = pc.Keep([1, 2, 3]);
        Assert.Equal(name, pc.Keep([1, 2, 3]));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(new ShelfPhotos(At("phone"), Synced).PathOf(name)!));
        Assert.Null(pc.PathOf("..\\..\\settings.json"));
        Assert.Null(pc.PathOf(new string('a', 32) + ".jpg"));
    }

    [Fact]
    public void DiscsStandByWhereTheyAreKept()
    {
        LibraryGroup A(string name) => new(GroupKind.Album, name, name, 0, Artist: "x");
        var shelves = DiscShelves.Arrange([A("a"), A("b"), A("c"), A("d")], ShelfSort.Place, 9, g => g.Name switch { "a" => "10", "b" => "2", "c" => "Attic", _ => null });
        Assert.Equal(["Kept in 2", "Kept in 10", "Kept in Attic", "Place not given"], shelves.Select(s => s.Heading));
    }

    private sealed class Answers(Func<string, string> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(answer(request.RequestUri!.AbsoluteUri)) });
    }

    [Fact]
    public async Task FactsOfAPickedThingComeFromWikidata()
    {
        const string claims = """
            {"entities":{"Q17427":{"claims":{
              "P178":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q1"}}}}],
              "P123":[{"rank":"deprecated","mainsnak":{"datavalue":{"value":{"id":"Q9"}}}},{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q2"}}}}],
              "P136":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"id":"Q3"}}}}],
              "P577":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"time":"+1997-00-00T00:00:00Z"}}}},{"rank":"normal","mainsnak":{"datavalue":{"value":{"time":"+1995-03-01T00:00:00Z"}}}}],
              "P1872":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"amount":"+3"}}}}],
              "P1873":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"amount":"+4"}}}}],
              "P2047":[{"rank":"normal","mainsnak":{"datavalue":{"value":{"amount":"+90","unit":"http://www.wikidata.org/entity/Q7727"}}}}],
              "P18":[{"rank":"normal","mainsnak":{"datavalue":{"value":"Catan.jpg"}}},{"rank":"normal","mainsnak":{"snaktype":"novalue"}}]}}}}
            """;
        const string names = """{"entities":{"Q2":{"labels":{"en":{"value":"Kosmos"}}},"Q3":{"labels":{"en":{"value":"strategy game"}}}}}""";
        using var http = new HttpClient(new Answers(url => url.Contains("props=labels") ? names : claims));
        Assert.Equal(new TitleFacts("Kosmos", 1995, "Strategy game", "3 to 4", "90 min", "Catan.jpg"), await TitleLookup.FactsAsync(http, "Q17427", OwnedTitle.BoardGame));
        using var none = new HttpClient(new Answers(_ => """{"entities":{"Q5":{"claims":[]}}}"""));
        Assert.Equal(new TitleFacts(), await TitleLookup.FactsAsync(none, "Q5", OwnedTitle.Tech));
    }

    [Fact]
    public void ADeviceIsToldFromACompanyOrAPerson()
    {
        const string answer = """
            {"search":[
              {"id":"Q1","label":"Samsung Gem","description":"2011 Android smartphone"},
              {"id":"Q2","label":"iPod Classic","description":"portable media player by Apple"},
              {"id":"Q3","label":"Gem","description":"American basketball player"},
              {"id":"Q4","label":"PlayStation 2","description":"home video game console by Sony"},
              {"id":"Q5","label":"iPhone","description":"line of smartphones by Apple"},
              {"id":"Q6","label":"Phone Company","description":"mobile phone manufacturer"},
              {"id":"Q7","label":"Computer Space","description":"1971 video game"}]}
            """;
        Assert.Equal(["Q1", "Q2", "Q4"], TitleLookup.Parse(answer, OwnedTitle.Tech).Select(m => m.Id));
    }

    [Fact]
    public async Task ACommonsPictureIsKeptWithItsCredit()
    {
        const string commons = """
            {"query":{"pages":{"12":{"imageinfo":[{"thumburl":"https://upload.wikimedia.org/x/500px-PS2.jpg","descriptionurl":"https://commons.wikimedia.org/wiki/File:PS2.jpg",
              "extmetadata":{"Artist":{"value":"<a href=\"x\">Evan&nbsp;Amos</a>"},"LicenseShortName":{"value":"Public domain"}}}]}}}}
            """;
        Assert.Equal("Picture: Evan Amos, Public domain, Wikimedia Commons", ShelfPictures.Commons(commons).Credit!.Replace('\u00a0', ' '));
        Assert.Null(ShelfPictures.Commons("""{"query":{"pages":{"-1":{"missing":""}}}}""").Url);

        const string claims = """{"entities":{"Q4":{"claims":{"P18":[{"rank":"normal","mainsnak":{"datavalue":{"value":"PS2.jpg"}}}]}}}}""";
        using var http = new HttpClient(new Answers(url => url.Contains("wikidata") ? claims : url.Contains("api.php") ? commons : "picture"));
        var pictures = new ShelfPictures(At("pc"));
        Assert.True(pictures.Needs("Q4"));
        Assert.False(pictures.Needs("../x"));
        Assert.True(await pictures.FindAsync(http, "Q4", File.ReadAllBytes));
        Assert.Contains("Evan", new ShelfPictures(At("pc")).Source("Q4")!.Credit);
        Assert.False(await pictures.FindAsync(http, "Q8", File.ReadAllBytes)); // Wikidata does not know it
        Assert.False(pictures.Needs("Q8")); // not asked for over and over
    }

    [Fact]
    public async Task AReleaseGivesItsLabelAndTracks()
    {
        const string release = """
            {"id":"r","date":"1973-03-01","country":"GB","barcode":"","label-info":[{"catalog-number":"SHVL 804","label":{"name":"Harvest"}},{"label":null}],
             "media":[{"format":"12\" Vinyl","tracks":[{"number":"A1","title":"Speak to Me","length":67000},{"number":"A2","title":"Breathe","length":null}]}]}
            """;
        using var http = new HttpClient(new Answers(_ => release));
        var found = await new SongInfoClient(http).ReleaseAsync("r");
        Assert.Equal(("Harvest", "SHVL 804", "1973, GB", null), (found!.Label, found.Catalog, found.Edition, found.Barcode));
        Assert.Equal(["A1. Speak to Me (1:07)", "A2. Breathe"], found.Tracks);
    }
}
