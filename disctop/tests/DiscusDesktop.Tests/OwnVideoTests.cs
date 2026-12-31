using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class OwnVideoTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("own-video-").FullName;

    public OwnVideoTests() => Directory.CreateDirectory(Synced);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Synced => Path.Combine(_dir, "synced");

    private WatchList Device(string name) => new(Path.Combine(_dir, name), Synced);

    private static OwnedTitle Movie(string title, int? year = null, string format = "dvd") => new(OwnedTitle.Movie, format, title, year);

    // docs/own-video.md, "Episodes"
    [Theory]
    [InlineData("Fargo.S01E03.mkv", "s1e3")]
    [InlineData("fargo s1_e103 1080p.mkv", "s1e103")]
    [InlineData("Fargo S01E03E04.mkv", "s1e3")]
    [InlineData("Fargo 1x03.mp4", "s1e3")]
    [InlineData("Heroes3e4 1x03.mp4", "s1e3")]
    [InlineData("Pilot.mkv", "pilot")]
    [InlineData("Pilot DD5.1x264.mkv", "pilotdd51x264")]
    [InlineData("Pilot 1920x1080.mkv", "pilot1920x1080")]
    [InlineData("!!!.mkv", "!!!")]
    public void AnEpisodeIsKnownByItsFileName(string file, string id) => Assert.Equal(id, OwnVideo.Episode(file));

    [Fact]
    public void EpisodesAreInTheOrderTheyAreWatched()
    {
        var found = OwnVideo.Episodes([@"T:\F\S2E1.mkv", @"T:\F\S1E10.mkv", @"T:\F\S1E2.mkv", @"T:\F\notes.txt", @"T:\F\Making of 10.mkv", @"T:\F\Making of 9.mkv", @"T:\F\x\S1E2.mp4"]);
        Assert.Equal(["s1e2", "s1e10", "s2e1", "makingof9", "makingof10"], found.Select(f => f.Episode));
        Assert.Equal((@"T:\F\S1E2.mkv", "S1 E2"), (found[0].Path, found[0].Label));

        found = OwnVideo.Episodes([@"T:\F\Season 2\Episode 1.mkv", @"T:\F\Season 1\Episode 1.mkv", @"T:\F\Season 1\Episode 2.mkv"]);
        Assert.Equal(["season1episode1", "episode2", "season2episode1"], found.Select(f => f.Episode));
    }

    [Theory]
    [InlineData(5699, 6000, false)]
    [InlineData(5700, 6000, true)]
    [InlineData(1139, 1200, false)]
    [InlineData(1140, 1200, true)]
    [InlineData(10, 0, false)]
    public void TheEndIsTheCredits(double at, double length, bool end) => Assert.Equal(end, OwnVideo.AtEnd(at, length));

    [Fact]
    public void APlaceIsForTheSameCut()
    {
        Assert.True(OwnVideo.SameCut(7020, 7080));
        Assert.False(OwnVideo.SameCut(7020, 7100));
        Assert.True(OwnVideo.SameCut(10000, 10100));
        Assert.Equal(("0:05", "45:10", "1:02:10"), (OwnVideo.Clock(5), OwnVideo.Clock(2710), OwnVideo.Clock(3730)));
    }

    [Fact]
    public void APlaceGoesToTheOtherDeviceAndTheEndTakesItAway()
    {
        var blade = Movie("Blade Runner", 1982);
        var pc = Device("pc");
        Watching Now(WatchList list) => new WatchBook([blade], list).Of(blade);

        pc.Leave(Now(pc), null, 59, 7020);
        Assert.Null(Now(pc).At(null));
        pc.Leave(Now(pc), null, 2710.6, 7020.4);
        var phone = Device("phone");
        Assert.Equal((2710, 7020, null), (Now(phone).At(null)!.Seconds, Now(phone).At(null)!.Of, Now(phone).At(null)!.Watched));

        phone.Leave(Now(phone), null, 6900, 7020);
        pc.Read();
        Assert.Equal((null, true), (Now(pc).At(null)!.Seconds, Now(pc).At(null)!.Watched));
        pc.Leave(Now(pc), null, 30, 7020); // a wrong click
        Assert.Null(Now(pc).At(null)!.Seconds);
        pc.Leave(Now(pc), null, 300, 7020); // watched again
        Assert.Equal((300, true), (Now(pc).At(null)!.Seconds, Now(pc).At(null)!.Watched));
        Assert.DoesNotContain("path", File.ReadAllText(Directory.GetFiles(Path.Combine(Synced, "DiscusEdits", "discs"), "watch-*.jsonl")[0]), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheSampleOfTheFormatIsRead()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Synced, "DiscusEdits", "discs")).FullName;
        var sample = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "watch-sample.jsonl");
        File.Copy(sample, Path.Combine(folder, "watch-sample.jsonl"));
        var blade = Movie("Blade Runner", 1982);
        Assert.NotNull(new WatchBook([blade], Device("pc")).Of(blade).At(null)?.Of);
    }

    [Fact]
    public void ThePlaceSurvivesBeingCutOff()
    {
        var blade = Movie("Blade Runner");
        var pc = Device("pc");
        pc.Keep(new WatchBook([blade], pc).Of(blade), null, 500, 7020);
        Assert.Null(new WatchBook([blade], pc).Of(blade).At(null));
        pc = Device("pc");
        Assert.Equal(500, new WatchBook([blade], pc).Of(blade).At(null)?.Seconds);
        Assert.False(File.Exists(Path.Combine(_dir, "pc", "watching.json")));

        pc.Keep(new WatchBook([blade], pc).Of(blade), null, 600, 7020);
        pc.Leave(new WatchBook([blade], pc).Of(blade), null, 700, 7020);
        Assert.Equal(700, new WatchBook([blade], Device("pc")).Of(blade).At(null)?.Seconds);

        File.WriteAllText(Path.Combine(_dir, "pc", "watching.json"), "{\"kind\":\"mov");
        Assert.Equal(700, new WatchBook([blade], Device("pc")).Of(blade).At(null)?.Seconds);
    }

    [Fact]
    public void PlayGoesOnWithTheRightEpisode()
    {
        var fargo = Movie("Fargo") with { Tv = true };
        var pc = Device("pc");
        Watching Now() => new WatchBook([fargo], pc).Of(fargo);
        var files = OwnVideo.Episodes(["S1E1.mkv", "S1E2.mkv", "S1E3.mkv"]);
        string? Next() => Now().Next(files)?.Episode;

        Assert.Equal("s1e1", Next());
        pc.Leave(Now(), "s1e1", 600, 3000);
        Assert.Equal("s1e1", Next());
        pc.Mark(Now(), "s1e2", true); // begun the first, then marked the second
        Assert.Equal("s1e3", Next());
        pc.Leave(Now(), "s1e3", 3000, 3000);
        Assert.Equal("s1e1", Next());
        pc.Leave(Now(), "s1e1", 3000, 3000);
        Assert.Equal((3, "s1e1"), (Now().EpisodesWatched, Next())); // all seen: from the start
        pc.Mark(Now(), "s1e2", false);
        Assert.Equal((2, "s1e2"), (Now().EpisodesWatched, Next()));
        Assert.Null(Now().Next([]));
    }

    [Fact]
    public void ACorrectedTitleKeepsItsPlaceAndItsFile()
    {
        var (wrong, right, bluray) = (Movie("Blad Runner"), Movie("Blade Runner", 1982), Movie("Blad Runner", format: "bluray"));
        var pc = Device("pc");
        var links = new VideoLinks(Path.Combine(_dir, "pc"));
        var before = new WatchBook([wrong], pc).Of(wrong);
        pc.Leave(before, null, 500, 7020);
        links.Set(before, @"V:\blade.mkv");

        // the Blu-ray still has the old name, so both keep theirs
        var shelf = new WatchBook([right, bluray], pc);
        before = new WatchBook([wrong, bluray], pc).Of(wrong);
        links.Move(before, shelf.Of(right), shelf);
        pc.Move(before, shelf.Of(right), shelf);
        shelf = new WatchBook([right, bluray], pc);
        Assert.Equal((500, 500), (shelf.Of(right).At(null)?.Seconds, shelf.Of(bluray).At(null)?.Seconds));

        shelf = new WatchBook([right], pc);
        before = new WatchBook([bluray, right], pc).Of(bluray);
        links.Move(before, shelf.Of(right), shelf);
        pc.Move(before, shelf.Of(right), shelf);
        links = new VideoLinks(Path.Combine(_dir, "pc"));
        shelf = new WatchBook([right, bluray], Device("pc"));
        Assert.Equal((500, null), (shelf.Of(right).At(null)?.Seconds, shelf.Of(bluray).At(null)?.Seconds));
        Assert.Equal((@"V:\blade.mkv", null), (links.Of(shelf.Of(right)), links.Of(shelf.Of(bluray))));
    }

    [Fact]
    public void ARemakeHasItsOwnFileAndPlace()
    {
        var (old, remake) = (Movie("Dune", 1984), Movie("Dune", 2021));
        var pc = Device("pc");
        var links = new VideoLinks(Path.Combine(_dir, "pc"));
        var shelf = new WatchBook([old, remake], pc);
        links.Set(shelf.Of(old), @"V:\old.mkv");
        pc.Leave(shelf.Of(old), null, 500, 7020);
        shelf = new WatchBook([old, remake], pc);
        Assert.Null(links.Of(shelf.Of(remake)));
        Assert.Null(shelf.Of(remake).At(null));
        links.Set(shelf.Of(remake), @"V:\new.mkv");
        links.Set(shelf.Of(old), null);
        Assert.Equal((null, @"V:\new.mkv"), (links.Of(shelf.Of(old)), links.Of(shelf.Of(remake))));
    }

    [Fact]
    public void AFolderThatIsNotThereIsNotAnEmptyOne()
    {
        Assert.Null(OwnVideo.Look(Path.Combine(_dir, "gone")));
        Assert.Empty(OwnVideo.Look(Synced)!);
        File.WriteAllText(Path.Combine(Synced, "Alien.mkv"), "");
        Assert.Null(Assert.Single(OwnVideo.Look(Path.Combine(Synced, "Alien.mkv"))!).Episode);
    }
}