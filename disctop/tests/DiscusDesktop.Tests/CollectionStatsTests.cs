using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class CollectionStatsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-stats-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private OwnedTitles Titles() => new(_dir);
    private TitleNotes Notes() => new(_dir);

    private static IReadOnlyList<CollectionStats.Entry> Shelf(OwnedTitles titles, TitleNotes notes, params SteamGame[] steam) =>
        CollectionStats.Shelf(titles.All(), steam, new TitleBook(titles.All(), steam, notes));

    private static void Say(TitleNotes notes, OwnedTitles titles, string title, TitleNote fact, int? year = null)
    {
        var book = new TitleBook(titles.All(), [], notes);
        notes.Set(book.Of(titles.All().First(t => t.Title == title && (year is null || t.Year == year))), [fact]);
    }

    [Fact]
    public void Lists_CountATitleOnce_AndGoByMonth()
    {
        var (titles, notes) = (Titles(), Notes());
        titles.Add(new OwnedTitle("movie", "dvd", "Alien", 1979));
        titles.Add(new OwnedTitle("movie", "bluray", "Alien", 1979));
        titles.Add(new OwnedTitle("movie", "dvd", "Fargo", Tv: true));
        titles.Add(new OwnedTitle("movie", "dvd", "Heat"));
        titles.Add(new OwnedTitle("game", "Switch", "Zelda"));
        Say(notes, titles, "Alien", TitleNote.Rating(9));
        Say(notes, titles, "Fargo", TitleNote.Rating(9));
        Say(notes, titles, "Alien", TitleNote.Status("finished", new DateOnly(2026, 3, 2)));
        Say(notes, titles, "Zelda", TitleNote.Status("finished", new DateOnly(2026, 3, 9)));
        Say(notes, titles, "Fargo", TitleNote.Status("finished", null));
        Say(notes, titles, "Heat", TitleNote.Status("started", new DateOnly(2026, 4, 1)));

        var shelf = Shelf(titles, notes, new SteamGame(1, "Portal", 90), new SteamGame(2, "Unplayed"));

        Assert.Equal(new[] { "Alien", "Fargo" }, CollectionStats.BestRatedMovies(shelf).Select(e => e.Name));
        Assert.True(CollectionStats.BestRatedMovies(shelf)[1].Tv);
        Assert.Equal("Portal", Assert.Single(CollectionStats.MostPlayed(shelf)).Name);
        var done = CollectionStats.Finished(shelf);
        Assert.Equal(new DateOnly?[] { new DateOnly(2026, 3, 1), null }, done.Select(m => m.Month));
        Assert.Equal(new[] { "Zelda", "Alien" }, done[0].Titles.Select(e => e.Name));
    }

    [Fact]
    public void Hours_AreCountedFromTheFirstTotal_PerYear()
    {
        var titles = Titles();
        var months = new PlayMonths(_dir, null);
        void Seen(int minutes, DateOnly day) => months.Record(Shelf(titles, Notes(), new SteamGame(1, "Portal", minutes)), day, true);

        Seen(600, new DateOnly(2026, 12, 26));
        Assert.Equal(0, months.In(Shelf(titles, Notes(), new SteamGame(1, "Portal", 600))[0].Work, [], 2026));
        Seen(660, new DateOnly(2026, 12, 30));
        Seen(700, new DateOnly(2027, 1, 5));
        Seen(900, new DateOnly(2027, 6, 5));

        var again = new PlayMonths(_dir, null); // as read back from the file
        var shelf = Shelf(titles, Notes(), new SteamGame(1, "Portal", 900));
        Assert.Equal(60, again.In(shelf[0].Work, shelf, 2026));
        Assert.Equal(240, again.In(shelf[0].Work, shelf, 2027));
        Assert.Equal(0, again.In(shelf[0].Work, shelf, 2025));
        Assert.Equal(0, again.In(shelf[0].Work, shelf, 2028));
        Assert.Equal(new[] { 2027, 2026 }, CollectionStats.GameYears(shelf, again));
        Assert.Equal(240, Assert.Single(CollectionStats.Games(shelf, again, 2027)).Minutes);
    }

    [Fact]
    public void ANewSourceOfTime_IsNotPlay()
    {
        var (titles, notes) = (Titles(), Notes());
        titles.Add(new OwnedTitle("game", "PC", "Portal"));
        titles.Add(new OwnedTitle("game", "PC", "Fresh"));
        Say(notes, titles, "Portal", TitleNote.Time("Switch", 600));
        var months = new PlayMonths(_dir, null);
        var day = new DateOnly(2027, 1, 1);
        int Seen(string name, params SteamGame[] steam)
        {
            var shelf = Shelf(titles, notes, steam);
            months.Record(shelf, day = day.AddDays(1), true);
            return months.In(shelf.First(e => e.Name == name).Work, shelf, 2027);
        }

        Assert.Equal(0, Seen("Portal"));
        Assert.Equal(0, Seen("Portal", new SteamGame(1, "Portal", 12000), new SteamGame(2, "Fresh")));
        Assert.Equal(60, Seen("Portal", new SteamGame(1, "Portal", 12060), new SteamGame(2, "Fresh")));
        Assert.Equal(300, Seen("Fresh", new SteamGame(1, "Portal", 12060), new SteamGame(2, "Fresh", 300)));
        Assert.Equal(60, Seen("Portal")); // unlinked
        Assert.Equal(60, Seen("Portal", new SteamGame(1, "Portal", 12060))); // and linked again
    }

    [Fact]
    public void Games_WithOnlyADatedStatus_AreInThatYear()
    {
        var (titles, notes) = (Titles(), Notes());
        titles.Add(new OwnedTitle("game", "Switch", "Zelda"));
        titles.Add(new OwnedTitle("game", "Switch", "Later"));
        Say(notes, titles, "Zelda", TitleNote.Status("finished", new DateOnly(2026, 3, 9)));
        Say(notes, titles, "Later", TitleNote.Status("planned", new DateOnly(2026, 3, 9)));

        var shelf = Shelf(titles, notes);
        var months = new PlayMonths(_dir, null);

        var game = Assert.Single(CollectionStats.Games(shelf, months, 2026));
        Assert.Equal(("Zelda", 0, "finished"), (game.Title.Name, game.Minutes, game.Status));
        Assert.Equal(new[] { 2026 }, CollectionStats.GameYears(shelf, months));
    }

    [Fact]
    public void SharedHours_FollowTheSteamSwitch()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "sync")).FullName;
        var titles = Titles();
        var shelf = Shelf(titles, Notes(), new SteamGame(1, "Portal", 90));
        var months = new PlayMonths(_dir, root);
        var folder = Path.Combine(root, "DiscusEdits", "discs");

        months.Record(shelf, new DateOnly(2026, 12, 26), shareSteam: true);
        var lines = File.ReadAllLines(Assert.Single(Directory.GetFiles(folder, "play-months-*.jsonl")));
        Assert.Contains("\"discus-play-months\"", lines[0]);
        Assert.Equal("""{"kind":"game","title":"Portal","since":"2026-12-26","start":90,"months":{}}""", lines[1]);

        months.Record(shelf, new DateOnly(2026, 12, 26), shareSteam: false);
        Assert.Empty(Directory.GetFiles(folder, "play-months-*.jsonl"));
    }
}
