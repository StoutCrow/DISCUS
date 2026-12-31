using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class OwnedTitlesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("titles-").FullName;

    public OwnedTitlesTests() => Directory.CreateDirectory(Path.Combine(_dir, "synced"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Settings(string device) => Path.Combine(_dir, device);

    private string Synced => Path.Combine(_dir, "synced");

    private OwnedTitles Device(string name) => new(Settings(name), Synced);

    private static OwnedTitle Movie(string title, int? year = null, string format = "dvd") => new(OwnedTitle.Movie, format, title, year);

    private string Theirs(string file, params string[] lines)
    {
        var folder = HistoryFiles.FolderIn(Synced, "discs");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file);
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
        return path;
    }

    private const string Head = """{"type":"discus-titles","version":1,"device":"phone-1","name":"Phone"}""";

    [Fact]
    public void TwoDevicesAgreeAndRemovalsStay()
    {
        var pc = Device("pc");
        pc.Add(Movie("Dune", 1984));
        var phone = Device("phone");
        Assert.Equal(1984, Assert.Single(phone.All()).Year);

        phone.Remove(Movie("dune", 1984)); // another spelling of the same one
        pc.Read();
        Assert.Empty(pc.All());
        Assert.Empty(Device("pc").All());

        pc.Add(Movie("Dune", 1984));
        phone.Read();
        Assert.Single(phone.All());
    }

    [Fact]
    public void RemakesFormatsAndKindsStandApart()
    {
        var pc = Device("pc");
        pc.Add(Movie("Dune", 1984));
        pc.Add(Movie("Dune", 2021));
        pc.Add(Movie("Dune", 2021, "4k"));
        pc.Add(new OwnedTitle(OwnedTitle.Game, "Game Boy", "Dune", 2021));
        pc.Add(Movie("Dune", 2021)); // again
        Assert.Equal(4, pc.All().Count);
        Assert.Equal("4K Blu-ray", pc.All().Single(t => t.Format == "4k").FormatName);
        Assert.Equal("hddvd", (Movie("x") with { Format = "hddvd" }).FormatName);
    }

    [Fact]
    public void CorrectingReplacesTheOldOneAndClearsFields()
    {
        var pc = Device("pc");
        pc.Add(Movie("Doon", 1984) with { Wikidata = "Q1", Barcode = "1234567890123" });
        var was = Assert.Single(pc.All());
        pc.Correct(was, Movie("Dune", 1984));
        var now = Assert.Single(Device("pc").All());
        Assert.Equal(("Dune", null, null, was.AddedAt), (now.Title, now.Wikidata, now.Barcode, now.AddedAt));
        Assert.False(pc.Has(was));
    }

    [Fact]
    public void SavingATitleUnchangedLeavesTheOtherDevicesChangeStanding()
    {
        OwnedTitles pc = Device("pc"), phone = Device("phone");
        phone.Add(Movie("Dune", 1984));
        pc.Read();
        var open = Assert.Single(pc.All()); // on the page, where only its rating is changed
        phone.Remove(open);
        pc.Correct(open, Movie("Dune", 1984));
        pc.Read();
        phone.Read();
        Assert.Empty(pc.All());
        Assert.Empty(phone.All());
    }

    [Fact]
    public void WhatANewerVersionWroteSurvivesASave()
    {
        var pc = Device("pc");
        pc.Add(Movie("Alien", 1979));
        var own = Path.Combine(Settings("pc"), "owned-titles.jsonl");
        File.AppendAllText(own, """{"kind":"puzzle","format":"box","title":"Risk"}""" + "\n"
            + """{"kind":"movie","format":"dvd","title":"Heat","year":1995,"shelf":"top","addedAt":5,"changedAt":5}""" + "\n");
        pc = Device("pc");
        pc.Add(Movie("Jaws", 1975));
        pc.Correct(pc.All().Single(t => t.Title == "Heat"), Movie("Heat", 1996));
        var text = File.ReadAllText(own);
        Assert.Contains("puzzle", text);
        Assert.Contains("\"shelf\":\"top\"", text.Split('\n').Single(l => l.Contains("1996")));
        Assert.Equal(3, pc.All().Count);
    }

    [Fact]
    public void ANewerFileHereIsNeverWrittenOver()
    {
        Directory.CreateDirectory(Settings("pc"));
        var own = Path.Combine(Settings("pc"), "owned-titles.jsonl");
        File.WriteAllText(own, Head.Replace("\"version\":1", "\"version\":2") + "\n");
        var before = File.ReadAllText(own);
        Assert.Throws<IOException>(() => Device("pc").Add(Movie("Alien")));
        Assert.Equal(before, File.ReadAllText(own));
    }

    [Fact]
    public void OtherFilesAreReadCarefully()
    {
        var pc = Device("pc");
        pc.Add(Movie("Alien", 1979));
        Theirs("titles-phone-1.jsonl", Head, """{"kind":"movie","format":"vhs","title":"Heat","addedAt":1,"changedAt":1}""", "not json", """{"kind":"movie","title":"No format"}""");
        Theirs("titles-phone-1.sync-conflict-20260101-000000-AAAAAAA.jsonl", Head, """{"kind":"movie","format":"vhs","title":"Conflict"}""");
        Theirs("titles-phone-2.jsonl", Head.Replace("\"version\":1", "\"version\":9"), """{"kind":"movie","format":"vhs","title":"Later"}""");
        pc.Read();
        Assert.Equal(["Alien", "Heat"], pc.All().Select(t => t.Title));
    }

    [Fact]
    public void OnATieTheOneThatKeepsItWins()
    {
        var pc = Device("pc");
        pc.Add(Movie("Alien", 1979));
        var at = pc.All()[0].ChangedAt;
        Theirs("titles-zz.jsonl", Head, $$"""{"kind":"movie","format":"dvd","title":"Alien","year":1979,"changedAt":{{at}},"removed":true}""");
        pc.Read();
        Assert.Single(pc.All());
        Theirs("titles-zz.jsonl", Head, $$"""{"kind":"movie","format":"dvd","title":"Alien","year":1979,"changedAt":{{at + 1}},"removed":true}""");
        pc.Read();
        Assert.Empty(pc.All());
    }

    [Fact]
    public void TheMusicShelfDoesNotTakeThemForDiscs()
    {
        Device("pc").Add(Movie("Alien", 1979));
        new SteamList(Settings("pc"), Synced, share: true).Keep([new SteamGame(620, "Portal 2")], share: true);
        Assert.Empty(new OwnedDiscs(Settings("other"), Synced).All());
    }

    [Fact]
    public void AShowStaysAShowWhenAddedAgainOrCorrected()
    {
        var pc = Device("pc");
        Theirs("titles-phone-1.jsonl", Head, """{"kind":"movie","tv":true,"format":"dvd","title":"Fargo","year":2014,"addedAt":1,"changedAt":1}""");
        pc.Read();
        pc.Add(Movie("Fargo", 2014));
        Assert.Equal("TV show", Assert.Single(pc.All()).KindName);
        pc.Correct(Assert.Single(pc.All()), Movie("Fargo, season 1", 2014) with { Tv = true });
        Assert.Contains("\"tv\":true", File.ReadAllLines(Path.Combine(Settings("pc"), "owned-titles.jsonl")).Single(l => l.Contains("season 1")));
    }

    [Fact]
    public void TheSampleInTheDocsIsRead()
    {
        var sample = File.ReadAllLines(Path.Combine(Root(), "docs", "owned-titles-sample.jsonl"));
        var pc = Device("pc");
        pc.Add(Movie("Only here"));
        Theirs("titles-sample.jsonl", sample);
        pc.Read();
        Assert.Contains(pc.All(), t => t.Kind == OwnedTitle.Movie && t.Title != "Only here");
        Assert.Contains(pc.All(), t => t.Kind == OwnedTitle.Game);
    }

    [Fact]
    public void LookUpKeepsOnlyWhatWasAskedFor()
    {
        const string answer = """
            {"search":[
              {"id":"Q1","label":"Dune","description":"1984 film directed by David Lynch"},
              {"id":"Q2","label":"Dune","description":"1965 science fiction novel by Frank Herbert"},
              {"id":"Q3","label":"Dune","description":"film series"},
              {"id":"Q4","label":"Dune","description":"1992 video game"},
              {"id":"Q5","label":"Dune","description":"video game series"},
              {"id":"Q6","label":"Dune"},
              {"id":"Q7","description":"2021 film"}]}
            """;
        Assert.Equal(("Q1", (int?)1984), Assert.Single(TitleLookup.Parse(answer, OwnedTitle.Movie).Select(m => (m.Id, m.Year))));
        Assert.Equal(("Q4", (int?)1992), Assert.Single(TitleLookup.Parse(answer, OwnedTitle.Game).Select(m => (m.Id, m.Year))));
        Assert.Empty(TitleLookup.Parse("{}", OwnedTitle.Game));
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir!.FullName, "docs")))
            dir = dir.Parent;
        return dir.FullName;
    }
}
