using System.Net;
using System.Text;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

/// <summary>The rules of docs/real-discs.md, with a clock the test moves.</summary>
public sealed class RealDiscTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "discus-realdisc-" + Guid.NewGuid().ToString("N"));
    private readonly List<(string Title, DateTimeOffset At)> _counted = [];
    private readonly Dictionary<ScrobbleTracker, double> _played = [];
    private DateTimeOffset _now = new(2026, 1, 1, 20, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private static Track Song(string title, double seconds) => new()
    {
        Id = title, PlaybackUri = title, Source = TrackSource.Server, Title = title, Artist = "The Band", Album = "Records", Duration = TimeSpan.FromSeconds(seconds),
    };

    /// <summary>Songs of 100 seconds named a, b, c...; one number for each song: its side.</summary>
    private DiscSession Disc(params int[] sides) => Follow(sides.Select((s, i) => new DiscSong(Song($"{(char)('a' + i)}", 100), s)).ToList());

    private DiscSession Follow(IReadOnlyList<DiscSong> songs)
    {
        var disc = new DiscSession(songs);
        disc.Counted += play => _counted.Add((play.Track.Title, play.StartedAt));
        disc.Rested += play => _played[play] = play.Played.TotalSeconds;
        return disc;
    }

    private void Pass(DiscSession disc, double seconds)
    {
        for (; seconds > 0; seconds -= 1)
        {
            var step = TimeSpan.FromSeconds(Math.Min(1, seconds));
            _now += step;
            Assert.True(disc.Tick(step, _now));
        }
    }

    private string Counted => string.Concat(_counted.Select(c => c.Title));

    private double Played(string title) => _played.Where(p => p.Key.Track.Title == title).Sum(p => p.Value);

    [Fact]
    public void ASideCountsItsSongsOnce_ThenWaitsForTheNextSide()
    {
        var disc = Disc(0, 0, 1);
        var start = _now;
        disc.Start(0, _now);
        Pass(disc, 200);

        Assert.Equal("ab", Counted);
        Assert.Equal([start, start.AddSeconds(100)], _counted.Select(c => c.At));
        Assert.Equal((100, 100), (Played("a"), Played("b")));
        Assert.Equal((true, false, 2, false), (disc.Waiting, disc.Running, disc.Index, disc.Finished));

        Pass(disc, 500); // nobody turned it over
        Assert.Equal("ab", Counted);

        disc.Start(2, _now);
        Pass(disc, 100);
        Assert.Equal("abc", Counted);
        Assert.Equal((true, true, 0), (disc.Finished, disc.Waiting, disc.Index));
    }

    [Fact]
    public void StartingAtALaterSong_DoesNotCountTheOnesBefore()
    {
        var disc = Disc(0, 0, 0);
        disc.Start(2, _now);
        Pass(disc, 60);
        Assert.Equal("c", Counted);
    }

    [Fact]
    public void APauseIsNotPlayedTime()
    {
        var disc = Disc(0);
        disc.Start(0, _now);
        Pass(disc, 40);
        disc.Hold();
        Pass(disc, 300);
        Assert.Equal("", Counted);
        Assert.Equal((40, 40), (Played("a"), disc.Position.TotalSeconds));
        disc.Resume();
        Pass(disc, 9);
        Assert.Equal("", Counted);
        Pass(disc, 2);
        Assert.Equal("a", Counted);
    }

    [Fact]
    public void MovingThePlace_NeverMakesPlayedTime_AndNeverCountsASongTwice()
    {
        var disc = Disc(0, 0, 1);
        disc.Start(0, _now);
        disc.Shift(TimeSpan.FromSeconds(95), _now);
        Pass(disc, 4);
        Assert.Equal("", Counted);
        Pass(disc, 2); // into b
        Assert.Equal((1, 1), (disc.Index, disc.Position.TotalSeconds));
        disc.Shift(TimeSpan.FromSeconds(-3), _now); // and back over the edge
        Assert.Equal((0, 98), (disc.Index, disc.Position.TotalSeconds));
        Pass(disc, 60);
        Assert.Equal("b", Counted);
        disc.Shift(TimeSpan.FromSeconds(-50), _now);
        Pass(disc, 80);
        Assert.Equal("b", Counted);
        Assert.Equal(7, Played("a"));

        disc.Shift(TimeSpan.FromHours(1), _now); // never off this side
        Assert.Equal((1, 100), (disc.Index, disc.Position.TotalSeconds));
        disc.Shift(TimeSpan.FromHours(-1), _now);
        Assert.Equal((0, 0), (disc.Index, disc.Position.TotalSeconds));
    }

    [Fact]
    public void AWrongPickTakenBackAtOnce_GoesOnWithTheSamePlay_ButALaterOneIsANewPlay()
    {
        var disc = Disc(0, 0);
        disc.Start(0, _now);
        Pass(disc, 60);
        disc.Start(1, _now);
        Pass(disc, 5);
        disc.Start(0, _now);
        Pass(disc, 60);
        Assert.Equal("a", Counted);

        disc.Start(1, _now);
        Pass(disc, 20);
        disc.Start(0, _now);
        Pass(disc, 60);
        Assert.Equal("aa", Counted);
    }

    [Fact]
    public void TheSongAlreadyRunning_StartedAgain_IsTheSamePlay()
    {
        var disc = Disc(0);
        disc.Start(0, _now);
        Pass(disc, 60);
        disc.Start(0, _now);
        Assert.Equal(0, disc.Position.TotalSeconds);
        Pass(disc, 60);
        Assert.Equal("a", Counted);
    }

    [Fact]
    public void TheSameSidePlayedAgain_IsANewPlay()
    {
        var disc = Disc(0);
        disc.Start(0, _now);
        Pass(disc, 100);
        disc.Start(0, _now);
        Pass(disc, 100);
        Assert.Equal("aa", Counted);
    }

    [Fact]
    public void ASleepingPc_PausesTheDisc_AndTheGapCountsForNothing()
    {
        var disc = Disc(0, 0);
        disc.Start(0, _now);
        Pass(disc, 20);
        Assert.False(disc.Tick(TimeSpan.FromHours(1), _now.AddHours(1)));
        Assert.Equal((false, 0, 20, ""), (disc.Running, disc.Index, disc.Position.TotalSeconds, Counted));
        Assert.Equal(20, Played("a"));
    }

    [Fact]
    public void ASongOfUnknownLength_RunsUntilTheUserSaysTheNextOneStarts()
    {
        var disc = Follow([new(Song("a", 0), 0), new(Song("b", 100), 0)]);
        disc.Start(0, _now);
        Pass(disc, 239);
        Assert.Equal("", Counted);
        Pass(disc, 61);
        Assert.Equal(("a", 0), (Counted, disc.Index));
        disc.Next(_now);
        Assert.Equal((1, 0), (disc.Index, disc.Position.TotalSeconds));
        Assert.False(disc.HasNext);
    }

    [Theory]
    [InlineData(100, 1)] // the last song just ended by the clock too
    [InlineData(103, 1)] // the clock ran a little into the next song
    [InlineData(95, 1)] // the clock was a little behind
    public void TheUserMarksTheEndOfASide(double after, int first)
    {
        var disc = Disc(0, 0, 0);
        disc.Start(0, _now);
        Pass(disc, after);
        Assert.True(disc.EndSide());
        Assert.Equal((true, first), (disc.Waiting, disc.Index));
        Assert.Equal([0, 1, 1], disc.Songs.Select(s => s.Side));
        Assert.False(disc.EndSide());
    }

    [Fact]
    public void APlayIsOneLineInTheHistory_WithTheTimeReallyPlayed()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "plays.jsonl");
        var history = new PlayHistory(file);
        var disc = Disc(0, 0);
        disc.Counted += p => p.HistoryStart = history.Add(p.Track, null, p.StartedAt, p.Played);
        disc.Rested += p => { if (p.HistoryStart is { } start) history.Update(start, p.Played); };
        disc.Start(0, _now);
        Pass(disc, 70);
        disc.Hold();
        disc.Resume();
        Pass(disc, 50);
        disc.Hold();
        history.Flush();

        var line = Assert.Single(Assert.Single(new PlayHistory(file).Summarize(DateTime.MinValue).Songs).All);
        Assert.Equal(100_000L, line.PlayedMs);
    }

    // ---- the songs of a disc ----

    private static Pressing Pressed(bool sides, params (string Title, int Side)[] songs) =>
        new("r", songs.Select(s => new PressedSong(s.Title, "", 200, "m-" + s.Title, s.Side)).ToList(), sides);

    [Fact]
    public void LibrarySongsAreUsed_InTheOrderOfTheDisc()
    {
        var songs = DiscSongs.Of("The Band", "Records", [Song("One", 100), Song("Two", 100)], Pressed(true, ("Two (Remastered)", 0), ("One", 0), ("Extra", 1)));
        Assert.Equal([("Two", 0, true), ("One", 0, true), ("Extra", 1, false)], songs.Select(s => (s.Track.Title, s.Side, DiscSongs.InLibrary(s.Track))));
        Assert.Equal(("The Band", "m-Extra", 200d), (songs[2].Track.Artist, songs[2].Track.Mbid, songs[2].Track.Duration.TotalSeconds));
    }

    [Fact]
    public void AnotherAlbumsPressingIsNotTaken_AndWithNoneTheLibraryIsOneSide()
    {
        Track[] library = [Song("One", 100), Song("Two", 100)];
        Assert.Equal(["One", "Two"], DiscSongs.Of("The Band", "Records", library, Pressed(true, ("X", 0), ("Y", 1), ("Z", 1))).Select(s => s.Track.Title));
        Assert.Equal([0, 0], DiscSongs.Of("The Band", "Records", library, null).Select(s => s.Side));
        Assert.Equal([0, 1], DiscSongs.Of("The Band", "Records", library, null, [1]).Select(s => s.Side));
        Assert.Empty(DiscSongs.Of("The Band", "Records", [], null));
    }

    [Fact]
    public void ADiscIsAskedAboutOnce_AndItsMarkedSidesAreKept()
    {
        var disc = new OwnedDisc("record", "The Band", "Records", null);
        var now = new DateTime(2026, 1, 1);
        Directory.CreateDirectory(_folder);
        var store = new DiscStore(_folder);
        Assert.True(store.ShouldAsk(disc, now));
        store.Keep(disc, null, now);
        store.KeepSides(disc, [new(Song("a", 1), 0), new(Song("b", 1), 1), new(Song("c", 1), 1)]);

        store = new DiscStore(_folder);
        Assert.False(store.ShouldAsk(disc, now.AddDays(1)));
        Assert.True(store.ShouldAsk(disc, now.AddDays(31)));
        Assert.True(store.ShouldAsk(disc with { ReleaseId = "exact" }, now));
        Assert.Equal([1], store.SideStarts(disc, 3));
        Assert.Null(store.SideStarts(disc, 4));
        store.Keep(disc, Pressed(false, ("a", 0)), now);
        Assert.False(store.ShouldAsk(disc, now.AddYears(1)));
        Assert.Equal([1], store.SideStarts(disc, 3));
        store.KeepSides(disc, null);
        Assert.Null(new DiscStore(_folder).SideStarts(disc, 3));
    }

    // ---- MusicBrainz ----

    private sealed class Web(Func<string, string?> reply) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = Uri.UnescapeDataString(request.RequestUri!.ToString());
            Asked.Add(url);
            return Task.FromResult(reply(url) is { } body
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static Task<Pressing?> LookUp(Web web, OwnedDisc disc, int songs = 0) =>
        new SongInfoClient(new HttpClient(web)) { MusicBrainzGap = TimeSpan.Zero }.PressingAsync(disc, songs);

    private static string? Answers(string url) =>
        url.Contains("release?query=") ? """
            {"releases":[
              {"id":"other","title":"Records","track-count":3,"status":"Official","artist-credit":[{"name":"Somebody Else"}],"media":[{"format":"12\" Vinyl"}]},
              {"id":"cd","title":"Records","track-count":3,"status":"Official","artist-credit":[{"name":"The Band"}],"media":[{"format":"CD"}]},
              {"id":"long","title":"Records","track-count":9,"status":"Official","artist-credit":[{"name":"The Band"}],"media":[{"format":"12\" Vinyl"}]},
              {"id":"lp","title":"Records","track-count":3,"status":"Official","artist-credit":[{"name":"The Band"}],"media":[{"format":"12\" Vinyl"}]}]}
            """
        : url.Contains("release/lp?") ? """
            {"media":[{"format":"12\" Vinyl","tracks":[
              {"number":"A1","title":"One","length":100000,"recording":{"id":"r1"}},
              {"number":"A2","title":"Two","length":null,"recording":{"id":"r2","length":90000}},
              {"number":"B1","title":"Three","artist-credit":[{"name":"The Band"}]}]},
              {"format":"CD","tracks":[{"number":"1","title":"One"}]}]}
            """
        : url.Contains("release/cd?") ? """
            {"media":[{"format":"CD","tracks":[{"number":"1","title":"One"},{"number":"2","title":"Two"}]},{"format":"CD","tracks":[{"number":"1","title":"Three"}]}]}
            """
        : url.Contains("release/plain?") ? """{"media":[{"format":"12\" Vinyl","tracks":[{"number":"1","title":"One"},{"number":"2","title":"Two"}]}]}"""
        : null;

    [Fact]
    public async Task TheRecordOfThisArtistIsFound_WithItsSides()
    {
        var web = new Web(Answers);
        var found = await LookUp(web, new OwnedDisc("record", "The Band", "Records", null), 3);
        Assert.Equal(("lp", true), (found!.ReleaseId, found.SidesKnown));
        Assert.Equal([("One", 100d, 0, "r1"), ("Two", 90d, 0, "r2"), ("Three", 0d, 1, null)], found.Songs.Select(s => (s.Title, s.Seconds, s.Side, s.Mbid)));
        Assert.Equal(2, web.Asked.Count);
    }

    [Fact]
    public async Task TheExactReleaseIsAskedForFirst_AndACdHasASideForEachDisc()
    {
        var web = new Web(Answers);
        var found = await LookUp(web, new OwnedDisc("cd", "The Band", "Records", null) { ReleaseId = "cd" });
        Assert.Equal([0, 0, 1], found!.Songs.Select(s => s.Side));
        Assert.Contains("release/cd?", Assert.Single(web.Asked));
    }

    [Fact]
    public async Task ARecordWithPlainNumbers_DoesNotGuessItsSides_AndATapeNobodyListedIsNull()
    {
        var plain = await LookUp(new Web(Answers), new OwnedDisc("record", "The Band", "Records", null) { ReleaseId = "plain" });
        Assert.False(plain!.SidesKnown);
        Assert.Equal([0, 0], plain.Songs.Select(s => s.Side));
        Assert.Null(await LookUp(new Web(Answers), new OwnedDisc("tape", "The Band", "Records", null)));
    }
}
