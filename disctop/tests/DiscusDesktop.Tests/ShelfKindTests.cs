using System.Net;
using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

/// <summary>Books, audiobooks and the other shelves (docs/owned-discs.md, "Books and other shelves").</summary>
public sealed class ShelfKindTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("shelves-").FullName;

    public ShelfKindTests() => Directory.CreateDirectory(Synced);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Synced => Path.Combine(_dir, "synced");

    private OwnedTitles Titles(string device) => new(Path.Combine(_dir, device), Synced);

    private TitleNotes Notes(string device) => new(Path.Combine(_dir, device), Synced);

    private static OwnedTitle Book(string title, int? year = null, string format = "paperback") => new(OwnedTitle.Book, format, title, year);

    [Fact]
    public void TheSamplesInTheDocsAreRead()
    {
        var folder = HistoryFiles.FolderIn(Synced, "discs");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(Root(), "docs", "shelves-titles-sample.jsonl"), Path.Combine(folder, "titles-sample.jsonl"));
        File.Copy(Path.Combine(Root(), "docs", "shelves-notes-sample.jsonl"), Path.Combine(folder, "title-notes-sample.jsonl"));
        var all = Titles("pc").All();
        Assert.Equal(9, all.Count);
        var dune = all.Single(t => t is { Kind: OwnedTitle.Book, Format: "paperback", Title: "Dune" });
        Assert.Equal(("Frank Herbert", 535, 11481354, "9780441172719"), (dune.By, dune.Pages, dune.Cover, dune.Barcode));
        Assert.Equal("Comic", all.Single(t => t.Title.StartsWith("Saga")).KindName);
        Assert.Equal(2, all.Single(t => t.Kind == OwnedTitle.Console).Count);
        Assert.Equal("Pokémon", all.Single(t => t.Kind == OwnedTitle.Card).FormatName);
        var device = all.Single(t => t.Kind == OwnedTitle.Tech);
        Assert.Equal(("Phone", "Example", "8 GB", "83%", "Scratched back"), (device.FormatName, device.By, device.Storage, device.Battery, device.Condition));
        Assert.Equal(["8 GB", "battery 83%", "Scratched back"], device.DeviceFacts);

        var shelf = new TitleBook(all, [], Notes("pc"));
        var work = shelf.Of(all.Single(t => t is { Title: "Dune", Format: "audiobook" }));
        Assert.Equal((10, "Reading", 22, 9), (work.Rating, work.StatusName, work.Read!.Percent, work.Heard!.Percent));
        Assert.True(work.Reached!.Heard); // changed last
        Assert.Equal("Page 120 of 535", work.Read.Text);
        Assert.Equal("40%", shelf.Of(all.Single(t => t.Title.StartsWith("Saga"))).Reached!.Text);
        Assert.Equal("Played", shelf.Of(all.Single(t => t.Kind == OwnedTitle.BoardGame)).StatusName);
        Assert.Equal((8, 0), (shelf.Of(all.Single(t => t.Format == "Stamps")).Rating, shelf.Of(all.Single(t => t.Format == "Coins")).Rating));
    }

    [Fact]
    public void WhatIsKnownOfADeviceIsKeptAndCanBeCleared()
    {
        var titles = Titles("pc");
        OwnedTitle device = new(OwnedTitle.Tech, "player", "Model P1", 2006, Storage: "30 GB", Battery: "holds an hour");
        titles.Add(device);
        titles.Add(new(OwnedTitle.Tech, "player", "Model P1", 2006, Condition: "Like new"));
        var kept = Assert.Single(Titles("phone").All());
        Assert.Equal(("30 GB", "holds an hour", "Like new"), (kept.Storage, kept.Battery, kept.Condition));
        titles.Correct(kept, kept with { Battery = null });
        Assert.Equal(["30 GB", "Like new"], Assert.Single(titles.All()).DeviceFacts);
    }

    [Fact]
    public void ThingsOfTheSameNameInTwoCollectionsKeepTheirOwnRatings()
    {
        var (titles, notes) = (Titles("pc"), Notes("pc"));
        OwnedTitle stamp = new(OwnedTitle.Item, "Stamps", "1990"), coin = new(OwnedTitle.Item, "Coins", "1990");
        titles.Add(stamp);
        titles.Add(coin);
        TitleBook Shelf() => new(titles.All(), [], notes);
        notes.Set(Shelf().Of(stamp), [TitleNote.Rating(8)]);
        notes.Set(Shelf().Of(coin), [TitleNote.Rating(2)]);
        Assert.Equal((8, 2), (Shelf().Of(stamp).Rating, Shelf().Of(coin).Rating));

        // the collection gets another name
        var before = Shelf().Of(stamp);
        var renamed = stamp with { Format = "Postage" };
        titles.Correct(titles.All().Single(t => t.Format == "Stamps"), renamed);
        notes.Move(before, Shelf().Of(renamed), Shelf());
        Assert.Equal((8, 2, 0), (Shelf().Of(renamed).Rating, Shelf().Of(coin).Rating, Shelf().Of(stamp).Rating));
        Assert.Equal(8, new TitleBook(titles.All(), [], Notes("phone")).Of(renamed).Rating);
    }

    [Fact]
    public void PageAndListeningPlaceStandApartAndAreSharedByEditions()
    {
        var notes = Notes("pc");
        var (paper, audio) = (Book("Dune", 1965), new AudioBook("Dune.m4b", "Dune", null, [new("x", 3600)], [], null));
        TitleBook Shelf() => new([paper], [], notes, [audio]);
        var work = Shelf().Of(paper);
        notes.Set(work, [TitleNote.Page(120, 535), .. work.Starting(new DateOnly(2026, 12, 26))]);
        notes.Set(Shelf().Of(audio), [TitleNote.Listened(900, 3600)]);
        work = Shelf().Of(audio);
        Assert.Equal((120, 900, "Reading", 1965), (work.Read!.Value, work.Heard!.Value, work.StatusName, work.Year));
        Assert.Empty(work.Starting(default)); // started already
        notes.Set(work, [TitleNote.Percent(0)]);
        Assert.Null(Shelf().Of(paper).Read);
        Assert.Equal(25, Shelf().Of(paper).Reached!.Percent);
    }

    [Fact]
    public void AddingABookAgainKeepsWhatWasKnown()
    {
        var pc = Titles("pc");
        pc.Add(Book("Saga, volume 1", 2012) with { By = "Brian K. Vaughan", Comic = true, Pages = 160, Cover = 7, Count = 2 });
        pc.Add(Book("SAGA volume 1", 2012));
        var one = Assert.Single(pc.All());
        Assert.Equal(("Brian K. Vaughan", true, 160, 7, 2), (one.By, one.Comic, one.Pages, one.Cover, one.Count));
        pc.Correct(one, one with { By = null, Count = null });
        Assert.Equal((null, null), (Assert.Single(pc.All()).By, Assert.Single(pc.All()).Count));
    }

    [Theory]
    [InlineData("978-0-441-17271-9", "9780441172719")]
    [InlineData("0441172717", "9780441172719")]
    [InlineData("0-8044-2957-X", "9780804429573")]
    [InlineData("978044117271950799", "9780441172719")] // with its price
    [InlineData("9780441172718", null)] // a wrong digit
    [InlineData("9790060115615", null)] // printed music
    [InlineData("075992731324", null)] // a record
    [InlineData("Dune", null)]
    public void AnIsbnIsRecognised(string typed, string? isbn) => Assert.Equal(isbn, BookLookup.Isbn(typed));

    private sealed class Answers(Func<string, string?> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request.RequestUri.AbsolutePath) is { } text ? new HttpResponseMessage { Content = new StringContent(text) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task ABookIsLookedUpByItsIsbn()
    {
        const string found = """{"docs":[{"title":"Dune","author_name":["Frank Herbert"],"first_publish_year":1965,"cover_i":11481354,"number_of_pages_median":600},{"author_name":["no title"]},{"title":"Bare","author_name":null}]}""";
        var site = new Answers(path => path == "/search.json" ? found : path == "/isbn/9780441172719.json" ? """{"number_of_pages":535}""" : null);
        using var http = new HttpClient(site);
        var books = await BookLookup.FindAsync(http, "0441172717");
        Assert.Equal(new BookMatch("Dune", "Frank Herbert", 1965, 11481354, 535), books[0]);
        Assert.Equal(new BookMatch("Bare", "", null, null, 535), books[1]);
        Assert.Contains("q=isbn%3A9780441172719", site.Asked[0]);
        Assert.Equal(600, (await BookLookup.FindAsync(http, "dune"))[0].Pages);

        var covers = new BookCovers(Path.Combine(_dir, "covers"));
        Assert.True(covers.Needs(5));
        Assert.False(await covers.GetAsync(http, 5));
        Assert.False(covers.Needs(5)); // not asked for over and over
    }

    [Fact]
    public void LookUpTellsBoardGamesAndConsolesApart()
    {
        const string answer = """
            {"search":[
              {"id":"Q1","label":"Catan","description":"2008 video game"},
              {"id":"Q2","label":"The Settlers of Catan","description":"board game (1995)"},
              {"id":"Q3","label":"Game Boy Color","description":"handheld Nintendo video game console introduced in 1998"},
              {"id":"Q4","label":"Nintendo Switch","description":"series of video game consoles developed by Nintendo"},
              {"id":"Q5","label":"Nintendo Switch system software","description":"proprietary operating system of the Nintendo Switch 1 and 2"},
              {"id":"Q6","label":"Nintendo Switch","description":"hybrid video game console"}]}
            """;
        Assert.Equal(("Q2", (int?)1995), Assert.Single(TitleLookup.Parse(answer, OwnedTitle.BoardGame).Select(m => (m.Id, m.Year))));
        Assert.Equal(["Q3", "Q6"], TitleLookup.Parse(answer, OwnedTitle.Console).Select(m => m.Id));
    }

    // ---- audiobooks ----

    private static void Wav(string file, int seconds)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var writer = new NAudio.Wave.WaveFileWriter(file, new NAudio.Wave.WaveFormat(8000, 8, 1));
        writer.Write(new byte[8000 * seconds], 0, 8000 * seconds);
    }

    [Fact]
    public void AFolderIsOneBookWithItsDiscsInOrder()
    {
        var root = Path.Combine(_dir, "audio");
        foreach (var (file, seconds) in new[] { (@"Moby Dick\CD 1\1.wav", 3), (@"Moby Dick\CD 1\2.wav", 4), (@"Moby Dick\CD 1\10.wav", 5), (@"Moby Dick\CD 2\1.wav", 6),
            (@"Verne\Nemo\a.wav", 2), ("Loose.wav", 1) })
            Wav(Path.Combine(root, file), seconds);
        File.WriteAllText(Path.Combine(root, "broken.mp3"), "no sound");
        var books = AudioBooks.Find(root);
        Assert.Equal(["Loose", "Moby Dick", "Nemo"], books.Select(b => b.Title));
        var moby = books[1];
        Assert.Equal([3.0, 4, 5, 6], moby.Parts.Select(p => Math.Round(p.Seconds)));
        Assert.Equal("Moby Dick", moby.Id);
        Assert.Equal((2, 1.0), (moby.Find(8).Part, Math.Round(moby.Find(8).At, 3)));
        Assert.Equal((3, 6.0), (moby.Find(999).Part, Math.Round(moby.Find(999).At, 3)));
        Assert.Equal((0, 0.0), moby.Find(-5));
        Assert.Equal((4, 2), (moby.Chapters.Count, moby.ChapterAt(8)));
        Assert.Throws<DirectoryNotFoundException>(() => AudioBooks.Find(Path.Combine(_dir, "gone")));
    }

    [Fact]
    public void ChaptersOfAnM4bAreRead()
    {
        static byte[] Atom(string name, byte[] inside) =>
            [.. BitConverter.GetBytes(inside.Length + 8).Reverse(), .. System.Text.Encoding.ASCII.GetBytes(name), .. inside];
        static byte[] Chapter(double at, string name) =>
            [.. BitConverter.GetBytes((long)(at * 1e7)).Reverse(), (byte)System.Text.Encoding.UTF8.GetByteCount(name), .. System.Text.Encoding.UTF8.GetBytes(name)];
        var list = Atom("chpl", [1, 0, 0, 0, 0, 0, 0, 0, 3, .. Chapter(0, "Début"), .. Chapter(60, ""), .. Chapter(150.5, "End")]);
        var file = Path.Combine(_dir, "a.m4b");
        byte[] whole = [.. Atom("ftyp", [1, 2, 3, 4]), .. Atom("moov", [.. Atom("mvhd", new byte[20]), .. Atom("udta", list)])];
        File.WriteAllBytes(file, whole);
        Assert.Equal([new("Début", 0), new("Chapter 2", 60), new("End", 150.5)], AudioBooks.Chapters(file));
        File.WriteAllBytes(file, whole[..^12]); // cut short
        Assert.Empty(AudioBooks.Chapters(file));
    }

    [Fact]
    public void ListeningGoesOnWhereItWasLeftLast()
    {
        var book = new AudioBook("b", "B", null, [new("x", 36000)], [], null);
        var places = new AudioPlaces(_dir);
        Assert.Equal(0, places.Resume(book, null));
        places.Keep(book, 100.7, 1.2);
        places = new AudioPlaces(_dir);
        Assert.Equal((100, 1.2), (places.Of(book)!.Seconds, places.Of(book)!.Speed));
        var later = places.Of(book)!.At + 1;
        Assert.Equal(500, places.Resume(book, new BookPlace(500, 36200, false, true, later))); // left later on the phone
        Assert.Equal(100, places.Resume(book, new BookPlace(500, 36200, false, true, later - 2)));
        Assert.Equal(100, places.Resume(book, new BookPlace(500, 50000, false, true, later))); // another reading
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir!.FullName, "docs")))
            dir = dir.Parent;
        return dir.FullName;
    }
}