using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class TitleNotesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("title-notes-").FullName;

    public TitleNotesTests() => Directory.CreateDirectory(Synced);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Synced => Path.Combine(_dir, "synced");

    private TitleNotes Device(string name) => new(Path.Combine(_dir, name), Synced);

    private static OwnedTitle Game(string title, int? year = null, string machine = "Switch") => new(OwnedTitle.Game, machine, title, year);

    private static TitleBook Book(TitleNotes notes, IEnumerable<OwnedTitle> owned, params SteamGame[] steam) => new(owned, steam, notes);

    // the table in docs/owned-discs.md, "Adding up play time"
    [Theory]
    [InlineData("Steam 754; Switch 100", 854)]
    [InlineData("Steam 754; Playnite 800 Steam", 800)]
    [InlineData("Steam 754; Playnite 700 Steam", 754)]
    [InlineData("Steam 754; Playnite 800 Steam; Galaxy 900 Steam", 946)]
    [InlineData("Steam 754; Galaxy 900 Steam; Playnite 1000 Galaxy Steam", 1000)]
    [InlineData("Steam 754; Galaxy 900 Steam; Playnite 1000 Galaxy", 1000)]
    [InlineData("A 50 B; B 80 A", 80)]
    [InlineData("A 50 B; B 80 A; C 100 A", 100)]
    [InlineData("A 50 A Gone", 50)]
    [InlineData("", 0)]
    public void TimeIsCountedOnce(string text, int total)
    {
        var sources = text.Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(' '))
            .Select(s => new PlaySource(s[0], int.Parse(s[1]), s[2..])).ToList();
        Assert.Equal(total, PlayTime.Total(sources));
        sources.Reverse();
        Assert.Equal(total, PlayTime.Total(sources));
    }

    [Fact]
    public void ARatingAndAStatusSetAtOnceOnTwoDevicesBothStay()
    {
        var alien = new OwnedTitle(OwnedTitle.Movie, "dvd", "Alien", 1979);
        var (pc, phone) = (Device("pc"), Device("phone"));
        pc.Set(Book(pc, [alien]).Of(alien), [TitleNote.Rating(9)]);
        phone.Set(Book(Device("empty"), [alien]).Of(alien), [TitleNote.Status("finished", new DateOnly(2026, 12, 20))]); // had not seen the rating
        pc.Read();
        var work = Book(pc, [alien]).Of(alien);
        Assert.Equal((9, "Watched", new DateOnly(2026, 12, 20)), (work.Rating, work.StatusName, work.Day));
        Assert.Equal("★★★★½", TitleWork.Stars(work.Rating));

        pc.Set(work, [TitleNote.Rating(0), TitleNote.Status(null, null)]);
        phone.Read();
        work = Book(phone, [alien]).Of(alien);
        Assert.Equal((0, null, null), (work.Rating, work.Status, work.Day));
    }

    [Fact]
    public void ADiscAndSteamAreOneGameUntilThereIsARemake()
    {
        var notes = Device("pc");
        var (disc, steam) = (Game("Resident Evil 4", 2005, "GameCube"), new SteamGame(1, "RESIDENT EVIL 4™", 600));
        notes.Set(Book(notes, [], steam).Of(steam), [TitleNote.Rating(8)]); // Steam knows no year
        notes.Set(Book(notes, [disc], steam).Of(disc), [TitleNote.Time("GameCube", 300)]);
        var work = Book(notes, [disc], steam).Of(steam);
        Assert.Equal((8, 900, 2005), (work.Rating, work.Minutes, work.Year));
        Assert.Equal(["Steam", "GameCube"], work.Times.Select(t => t.Name));

        var remake = Game("Resident Evil 4", 2023, "PlayStation 5");
        var book = Book(notes, [disc, remake], steam);
        Assert.Equal((0, 300), (book.Of(disc).Rating, book.Of(disc).Minutes));
        Assert.Equal((0, 0), (book.Of(remake).Rating, book.Of(remake).Minutes));
        Assert.Equal((8, 600), (book.Of(steam).Rating, book.Of(steam).Minutes));
    }

    [Fact]
    public void TypedSteamTimeGivesWayToWhatSteamSays()
    {
        var notes = Device("pc");
        var game = Game("Portal 2");
        notes.Set(Book(notes, [game]).Of(game), [TitleNote.Time("Steam", 60), TitleNote.Time("Playnite", 800, ["Steam"])]);
        Assert.Equal(800, Book(notes, [game]).Of(game).Minutes);
        var work = Book(notes, [game], new SteamGame(620, "Portal 2", 900)).Of(game);
        Assert.Equal((900, 2), (work.Minutes, work.Times.Count));
    }

    [Fact]
    public void CorrectingATitleTakesItsFactsAlong()
    {
        var notes = Device("pc");
        var (was, now) = (Game("Okamy", 2006), Game("Okami", 2006));
        notes.Set(Book(notes, [was]).Of(was), [TitleNote.Rating(10), TitleNote.Time("Switch", 90)]);
        var before = Book(notes, [was]).Of(was);
        var shelf = Book(notes, [now]);
        notes.Move(before, shelf.Of(now), shelf);
        Assert.Equal((10, 90), (Book(notes, [now]).Of(now).Rating, Book(notes, [now]).Of(now).Minutes));
        Assert.Equal(0, Book(notes, [was]).Of(was).Rating);

        // another copy of the old one is still there: it keeps its facts
        var other = Game("Okami", 2006, "Wii");
        var fixedYear = Game("Okami", 2018);
        before = Book(notes, [now, other]).Of(now);
        shelf = Book(notes, [fixedYear, other]);
        notes.Move(before, shelf.Of(fixedYear), shelf);
        shelf = Book(notes, [fixedYear, other]);
        Assert.Equal((10, 10), (shelf.Of(fixedYear).Rating, shelf.Of(other).Rating));

        // only the year was wrong
        before = Book(notes, [other]).Of(other);
        var right = Game("Okami", 2007, "Wii");
        shelf = Book(notes, [right]);
        notes.Move(before, shelf.Of(right), shelf);
        Assert.Equal((10, 90), (Book(notes, [right]).Of(right).Rating, Book(notes, [right]).Of(right).Minutes));
    }

    [Fact]
    public void TheSampleIsReadAndNewerFactsAreKept()
    {
        var folder = HistoryFiles.FolderIn(Synced, "discs");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(Root(), "docs", "title-notes-sample.jsonl"), Path.Combine(folder, "title-notes-sample.jsonl"));
        var notes = Device("pc");
        var portal = new SteamGame(620, "Portal 2", 754);
        var book = Book(notes, [new(OwnedTitle.Movie, "dvd", "Blade Runner", 1982), Game("Celeste", 2018)], portal);
        Assert.Equal((9, "finished"), (book.Of(new OwnedTitle(OwnedTitle.Movie, "4k", "Blade Runner", 1982)).Rating,
            book.Of(new OwnedTitle(OwnedTitle.Movie, "4k", "Blade Runner", 1982)).Status));
        Assert.Equal(("Playing", 750), (book.Of(Game("Celeste", 2018)).StatusName, book.Of(Game("Celeste", 2018)).Minutes));
        Assert.Equal(800, book.Of(portal).Minutes);
        Assert.Equal("13 h 20 min", PlayTime.Text(800));

        notes.Set(book.Of(portal), [TitleNote.Rating(7)]);
        var own = Path.Combine(_dir, "pc", "title-notes.jsonl");
        File.AppendAllText(own, """{"kind":"game","title":"Portal 2","what":"sameAs","value":"Portal Two","changedAt":5}""" + "\n"
            + """{"kind":"puzzle","title":"Risk","what":"rating","value":3}""" + "\n");
        notes = Device("pc");
        notes.Set(Book(notes, [], portal).Of(portal), [TitleNote.Rating(6)]);
        Assert.Contains("sameAs", File.ReadAllText(own));
        Assert.Contains("puzzle", File.ReadAllText(own));
        Assert.Empty(new OwnedTitles(Path.Combine(_dir, "other"), Synced).All()); // the titles reader leaves these files alone
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir!.FullName, "docs")))
            dir = dir.Parent;
        return dir.FullName;
    }
}
