using System.Net;
using System.Text;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class OwnedDiscsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discs-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Settings(string device) => Path.Combine(_dir, device);

    private string Synced
    {
        get
        {
            var folder = Path.Combine(_dir, "synced");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    private OwnedDiscs Device(string name) => new(Settings(name), Synced);

    private static LibraryGroup Album(string name, string artist = "a") =>
        new(GroupKind.Album, $"{UnifiedLibrary.Normalize(artist)}|{UnifiedLibrary.Normalize(name)}", name, 0, Artist: artist);

    private static OwnedDisc Cd(string album, string artist = "a") => new("cd", artist, album);

    [Fact]
    public void MarksArePerFormatAndSymbolNamesStayApart()
    {
        var discs = new OwnedDiscs(Settings("pc"));
        discs.Toggle(Album("one"), OwnedFormats.Record);
        discs.Toggle(Album("one"), OwnedFormats.Cd);
        discs.Toggle(Album("one"), OwnedFormats.Record);
        Assert.Equal(OwnedFormats.Cd, new OwnedDiscs(Settings("pc")).Of(Album("one")));
        discs.Toggle(Album("+"), OwnedFormats.Tape);
        Assert.Equal(OwnedFormats.None, discs.Of(Album("=")));
    }

    [Fact]
    public void TwoDevicesAgreeWhicheverWritesAndRemovalsStay()
    {
        var pc = Device("pc");
        pc.Add(Cd("Rumours") with { Barcode = "075992731324", Year = 1977 });
        var phone = Device("phone");
        Assert.Equal("075992731324", Assert.Single(phone.All()).Barcode);

        phone.Remove(Cd("rumours")); // another spelling of the same disc
        pc.Read();
        Assert.Empty(pc.All());
        Assert.Empty(Device("pc").All());

        pc.Add(Cd("Rumours"));
        phone.Read();
        var back = Assert.Single(phone.All());
        Assert.Equal((1977, "075992731324"), (back.Year, back.Barcode));
    }

    [Fact]
    public void AnEditBeatsALineFromAFastClock()
    {
        var folder = Path.Combine(Synced, "DiscusEdits", "discs");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "discs-other.jsonl"),
            "{\"type\":\"discus-discs\",\"version\":1,\"device\":\"other\"}\n" +
            "{\"format\":\"cd\",\"artist\":\"a\",\"album\":\"x\",\"addedAt\":1,\"changedAt\":99999999999999}\nnot json\n");
        File.WriteAllText(Path.Combine(folder, "discs-other.sync-conflict-1.jsonl"),
            "{\"type\":\"discus-discs\",\"version\":1,\"device\":\"other\"}\n" +
            "{\"format\":\"cd\",\"artist\":\"a\",\"album\":\"ghost\",\"addedAt\":1,\"changedAt\":1}\n");
        var pc = Device("pc");
        Assert.Equal("x", Assert.Single(pc.All()).Album);
        pc.Remove(Cd("x"));
        Assert.Empty(pc.All());
    }

    [Fact]
    public void CorrectingTheNameTakesTheOldOneAway()
    {
        var pc = Device("pc");
        pc.Add(Cd("Rumors"));
        pc.Correct(pc.Find("cd", "a", "Rumors")!, Cd("Rumours"));
        Assert.Equal("Rumours", Assert.Single(Device("phone").All()).Album);
    }

    [Fact]
    public void OldMarksStillCountAndGetTheRealNamesWhenTheAlbumIsSeen()
    {
        Directory.CreateDirectory(Settings("pc"));
        var old = Path.Combine(Settings("pc"), "owned-discs.json");
        const string marks = "{\"fleetwoodmac|rumours\":3,\"a|+\":4,\"gone|album\":1}";
        File.WriteAllText(old, marks);
        var rumours = Album("Rumours", "Fleetwood Mac");

        var pc = Device("pc");
        Assert.Equal(OwnedFormats.Record | OwnedFormats.Cd, pc.Of(rumours));
        Assert.Equal(OwnedFormats.Tape, pc.Of(Album("+")));
        pc.Adopt([rumours, Album("+")]);
        Assert.Equal(["a/+", "Fleetwood Mac/Rumours", "Fleetwood Mac/Rumours"], pc.All().Select(d => $"{d.Artist}/{d.Album}"));
        Assert.Equal(OwnedFormats.Record, pc.Of(Album("album", "gone"))); // not seen yet, kept
        pc.Toggle(rumours, OwnedFormats.Cd);
        Assert.Equal(OwnedFormats.Record, Device("pc").Of(rumours)); // the old mark does not come back
        Assert.Equal(marks, File.ReadAllText(old)); // an older build still reads it
    }

    [Fact]
    public void AFileThatCannotBeReadIsNotWrittenOverOrPublished()
    {
        Device("pc").Add(Cd("one"));
        var own = Path.Combine(Settings("pc"), "owned-discs.jsonl");
        var before = File.ReadAllText(own);
        OwnedDiscs busy;
        using (File.Open(own, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            busy = Device("pc");
        Assert.Throws<IOException>(() => busy.Add(Cd("two")));
        Assert.Equal(before, File.ReadAllText(own));
        Assert.Equal("one", Assert.Single(Device("phone").All()).Album);
    }

    [Fact]
    public void ACorrectionCanClearAFieldAndAddingAgainKeepsIt()
    {
        var pc = Device("pc");
        pc.Add(Cd("x") with { Year = 1999, Barcode = "123456", ReleaseId = "r" });
        pc.Add(Cd("x"));
        Assert.Equal(1999, pc.Find("cd", "a", "x")!.Year);
        pc.Correct(pc.Find("cd", "a", "x")!, Cd("x") with { Barcode = "654321" });
        var now = Device("phone").All().Single();
        Assert.Equal((null, "654321", null), (now.Year, now.Barcode, now.ReleaseId));
    }

    [Fact]
    public void ADamagedFileIsKeptBesideBeforeItIsWrittenAgain()
    {
        Device("pc").Add(Cd("one"));
        var own = Path.Combine(Settings("pc"), "owned-discs.jsonl");
        File.AppendAllText(own, "{half a li");
        var damaged = File.ReadAllText(own);
        Device("pc").Add(Cd("two"));
        Assert.Equal(damaged, File.ReadAllText(own + ".bad"));
        Assert.Equal(2, Device("pc").All().Count);
    }

    [Fact]
    public void AWishIsSharedAndEndsWhenTheDiscIsGot()
    {
        var pc = Device("pc");
        pc.Wish(Cd("Tusk"));
        var phone = Device("phone");
        Assert.Equal("Tusk", Assert.Single(phone.Wanted()).Album);
        Assert.Empty(phone.All()); // a wish is not a disc owned

        phone.Add(Cd("Tusk")); // a phone that only knows owned discs
        pc.Read();
        Assert.Empty(pc.Wanted());
        phone.Remove(Cd("Tusk")); // sold: the old wish does not come back
        pc.Read();
        Assert.Empty(pc.Wanted());

        pc.Wish(Cd("Tusk"));
        Assert.Single(Device("phone").Wanted());
        pc.Wish(Cd("Tusk"), wanted: false);
        Assert.Empty(Device("phone").Wanted());
    }

    [Fact]
    public void WishesStayOutOfTheOwnedFilesAndOldMarksEndThem()
    {
        Directory.CreateDirectory(Settings("pc"));
        File.WriteAllText(Path.Combine(Settings("pc"), "owned-discs.json"), "{\"a|x\":2}");
        var pc = Device("pc");
        pc.Wish(Cd("x"));
        pc.Wish(new OwnedDisc("record", "a", "x"));
        Assert.Equal("record", Assert.Single(pc.Wanted()).Format);
        Assert.False(Directory.Exists(Path.Combine(Synced, "DiscusEdits", "discs")));
    }

    [Fact]
    public void AScanIsRecognisedOfflineByAnyKnownBarcode()
    {
        var pc = Device("pc");
        pc.Add(Cd("Rumours"));
        pc.Wish(new OwnedDisc("record", "a", "Tusk", Barcode: "0081227964672"));
        Assert.Equal(2, pc.WithoutBarcodes().Count);
        pc.KeepBarcodes(Cd("Rumours"), [new AlbumCode("075992731324", "cd")]);
        pc.KeepBarcodes(Cd("Tusk"), []);
        Assert.Empty(pc.WithoutBarcodes());

        var phone = Device("phone");
        Assert.Equal("Rumours", Assert.Single(phone.ByBarcode("0075992731324")).Album); // EAN of the stored UPC
        Assert.Equal("Tusk", Assert.Single(phone.ByBarcode("81227964672")).Album);
        Assert.Empty(phone.ByBarcode("123456789012"));
        pc.KeepBarcodes(Cd("Tusk"), [new AlbumCode("75992731324")]);
        Assert.Equal(["Rumours", "Tusk"], Device("phone").ByBarcode("075992731324").Select(d => d.Album).Order());
    }

    [Fact]
    public async Task OnlyReleasesOfThatAlbumGiveItsBarcodes()
    {
        var handler = new Answer("""
            {"releases":[
              {"title":"Rumours","barcode":"075992731324","artist-credit":[{"name":"Fleetwood Mac"}],"media":[{"format":"CD"}]},
              {"title":"Rumours","barcode":"0075992731324","artist-credit":[{"name":"Fleetwood Mac"}],"media":[{"format":"CD"}]},
              {"title":"Rumours Live","barcode":"111111111111","artist-credit":[{"name":"Fleetwood Mac"}]},
              {"title":"Rumours","barcode":"222222222222","artist-credit":[{"name":"Someone Else"}]},
              {"title":"Rumours","barcode":"","artist-credit":[{"name":"Fleetwood Mac"}]}]}
            """);
        var codes = await new SongInfoClient(new HttpClient(handler)) { MusicBrainzGap = TimeSpan.Zero }.AlbumCodesAsync("Fleetwood Mac", "Rumours");
        Assert.Equal(new AlbumCode("075992731324", "cd"), Assert.Single(codes));
    }

    [Fact]
    public void AScanIsForTheFormatInHandAndABoughtWishIsStillKnown()
    {
        var pc = Device("pc");
        pc.Add(new OwnedDisc("record", "a", "Rumours", Barcode: "111111", ReleaseId: "vinyl"));
        pc.KeepBarcodes(Cd("Rumours"), [new AlbumCode("222222", "cd")]);
        var cd = Assert.Single(pc.ByBarcode("222222"));
        Assert.Equal(("cd", null), (cd.Format, cd.ReleaseId));
        Assert.Equal("vinyl", Assert.Single(pc.ByBarcode("111111")).ReleaseId);

        pc.Wish(Cd("Tusk") with { Barcode = "333333" });
        pc.Toggle(Album("Tusk"), OwnedFormats.Cd);
        Assert.Empty(pc.Wanted());
        Assert.Equal(("Tusk", "cd"), pc.ByBarcode("333333").Select(d => (d.Album, d.Format)).Single());
    }

    [Theory]   [InlineData(" 0 75992 73132 4 ", "075992731324")]
    [InlineData("12345", null)]
    [InlineData("abc075992731324", null)]
    public void BarcodesAreDigits(string typed, string? digits) => Assert.Equal(digits, SongInfoClient.BarcodeDigits(typed));

    private sealed class Answer(string json) : HttpMessageHandler
    {
        public Uri? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task ABarcodeGivesReleasesWithTheirFormat()
    {
        var handler = new Answer("""
            {"releases":[{"id":"r1","title":"Rumours","country":"CA","artist-credit":[{"name":"Fleetwood Mac"}],
              "media":[{"format":"12\" Vinyl"}],"release-group":{"id":"g1"}}]}
            """);
        var match = Assert.Single(await new SongInfoClient(new HttpClient(handler)) { MusicBrainzGap = TimeSpan.Zero }.BarcodeAsync("075992731324"));
        Assert.Equal(("Fleetwood Mac", "Rumours", "record", "g1"), (match.Artist, match.Album, match.Format, match.GroupId));
        Assert.Contains("barcode:0075992731324", Uri.UnescapeDataString(handler.Asked!.Query));
    }
}
