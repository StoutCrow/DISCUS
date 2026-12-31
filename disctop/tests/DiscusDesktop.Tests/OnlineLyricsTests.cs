using System.Net;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class OnlineLyricsTests
{
    /// <summary>Answers by the start of the address; everything else is not found.</summary>
    private sealed class Sites(params (string Start, string Body, HttpStatusCode Code)[] answers) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            lock (Asked)
                Asked.Add(url);
            var (_, body, code) = answers.FirstOrDefault(a => url.StartsWith("https://" + a.Start));
            return Task.FromResult(new HttpResponseMessage(body is null ? HttpStatusCode.NotFound : code) { Content = new StringContent(body ?? "") });
        }
    }

    private static readonly Track Song = new()
    {
        Id = "1", Title = "Tune (Official Video)", Artist = "Band", Album = "Album",
        Duration = TimeSpan.FromSeconds(100), Source = TrackSource.Local, PlaybackUri = "",
    };

    private const string Match = """{"hits":[{"isrc":"AB2","title":"Tune (Video Version)","artist":"Band","album":"Album","duration":100},{"isrc":"AB1","title":"Tune - Remastered 2011","artist":"Band & Friend","album":"Album (Deluxe)","duration":101.4}]}""";
    private const string Words = """
        {"lyrics":{"sync":"word","lines":[{"begin":50.0,"end":52.0,"text":"la fan ta","words":[[{"begin":50.0,"end":50.5,"text":"la"}],[{"begin":51.0,"end":51.4,"text":"fan"},{"begin":51.4,"end":52.0,"text":"ta"}]]}]}}
        """;
    private const string LineTimes = """[{"duration":200,"syncedLyrics":"[00:01.00]wrong edit"},{"duration":101,"syncedLyrics":"[00:50.00]right"}]""";

    private static string Folder() => Path.Combine(Path.GetTempPath(), "discus-lyrics-" + Guid.NewGuid().ToString("N"));

    private static (string, string, HttpStatusCode) Ok(string start, string body) => (start, body, HttpStatusCode.OK);

    [Fact]
    public async Task WordTimesWin_AreKept_AndAskedForOnce()
    {
        var sites = new Sites(Ok("lrc.red/match", Match), Ok("lrc.red/s/AB1.song.json", Words), Ok("lrclib.net", LineTimes));
        var folder = Folder();
        var first = await new OnlineLyrics(folder, new HttpClient(sites)).FindAsync(Song);
        var online = new OnlineLyrics(folder, new HttpClient(sites));
        var again = await online.FindAsync(Song);

        Assert.Equal(2, sites.Asked.Count);
        Assert.Equal("https://lrc.red/match.json?track=Tune&artist=Band&album=Album&duration=100", sites.Asked[0]);
        Assert.Equal((true, false, "lrc.red"), (again!.HasWords, again.Unsure, again.Credit));
        var line = Assert.Single(first!.Lines);
        Assert.Equal("la fanta", line.Text);
        // the note of "la" stops half a second before the next word
        Assert.Equal<LyricPiece>([new(0, 2, 50000, 50500, true), new(2, 3, 50500, 51000, true), new(3, 6, 51000, 51400, true), new(6, 8, 51400, 52000, true)],
            LyricPieces.Cut(line, null));
        Assert.Equal((true, true), online.Look(Song));
    }

    [Fact]
    public async Task FilesWithWordTimes_AreCopiedForThePhone()
    {
        var sites = new Sites(Ok("lrc.red/match", Match), Ok("lrc.red/s/AB1.song.json", Words));
        var folder = Folder();
        var share = Folder();
        await new OnlineLyrics(folder, new HttpClient(sites)) { ShareFolder = share }.FindAsync(Song);
        var kept = Assert.Single(Directory.GetFiles(folder));
        Assert.Equal(File.ReadAllText(kept), File.ReadAllText(Path.Combine(share, Path.GetFileName(kept))));

        // found before there was a shared folder; a file without word times stays behind
        File.WriteAllText(Path.Combine(folder, "LINES.lrc"), "[source:LRCLIB]\n[00:01.000]line");
        var later = Folder();
        new OnlineLyrics(folder, new HttpClient(sites)) { ShareFolder = later }.ShareKept();
        Assert.Equal(Path.GetFileName(kept), Path.GetFileName(Assert.Single(Directory.GetFiles(later))));
    }

    [Theory]
    [InlineData("""{"hits":[{"isrc":"AB1","title":"Tune (Live)","artist":"Band","album":"Album","duration":100}]}""")]
    [InlineData("""{"hits":[{"isrc":"AB1","title":"Tune","artist":"Bandits","album":"Album","duration":100}]}""")]
    [InlineData("""{"hits":[{"isrc":"AB1","title":"Tune","artist":"Band","album":"Album","duration":104}]}""")]
    [InlineData("""{"hits":[]}""")]
    public async Task AnotherSong_IsNotTaken_AndTheLineTimesAre(string match)
    {
        var sites = new Sites(Ok("lrc.red/match", match), Ok("lrc.red/s/", Words), Ok("lrclib.net", LineTimes));
        var found = await new OnlineLyrics(Folder(), new HttpClient(sites)).FindAsync(Song);
        Assert.Equal(("right", "LRCLIB", false), (Assert.Single(found!.Lines).Text, found.Credit, found.HasWords));
        Assert.DoesNotContain(sites.Asked, a => a.Contains("/s/"));
    }

    [Fact]
    public async Task NoneFoundIsKeptForAMonth_ButAFailureIsNot()
    {
        var folder = Folder();
        var down = new Sites(("lrc.red", "", HttpStatusCode.InternalServerError), ("lrclib.net", "", HttpStatusCode.InternalServerError));
        await Assert.ThrowsAsync<HttpRequestException>(() => new OnlineLyrics(folder, new HttpClient(down)).FindAsync(Song));

        var none = new Sites(Ok("lrc.red", """{"hits":[]}"""), Ok("lrclib.net", "[]"));
        var time = DateTime.UtcNow;
        var lyrics = new OnlineLyrics(folder, new HttpClient(none), () => time);
        Assert.Null(await lyrics.FindAsync(Song));
        var asked = none.Asked.Count;
        Assert.Null(await lyrics.FindAsync(Song));
        Assert.Equal(asked, none.Asked.Count);
        time += TimeSpan.FromDays(31);
        Assert.Null(await lyrics.FindAsync(Song));
        Assert.True(none.Asked.Count > asked);
    }

    [Fact]
    public async Task ABusySite_IsLeftAlone()
    {
        var sites = new Sites(("lrc.red", "", HttpStatusCode.TooManyRequests), Ok("lrclib.net", LineTimes));
        var lyrics = new OnlineLyrics(Folder(), new HttpClient(sites));
        Assert.True((await lyrics.FindAsync(Song))!.Synced);
        Assert.True((await lyrics.FindAsync(Song))!.Synced); // not kept, for want of the busy site
        Assert.Single(sites.Asked, a => a.StartsWith("https://lrc.red"));
        Assert.InRange(lyrics.Busy, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Unison_IsCredited_AndUnsure()
    {
        const string ttml = """<tt xmlns:ttm='m'><body><div><p begin='0:50.0' end='0:52'><span begin='0:50.0' end='0:50.5'>Hey</span> <span begin='0:50.5' end='0:51.0'>you</span><span ttm:role='x-bg'><span begin='0:51' end='0:52'>(ooh)</span></span></p></div></body></tt>""";
        var sites = new Sites(Ok("lrc.red", """{"hits":[]}"""), Ok("lrclib.net", "[]"),
            Ok("unison.boidu.dev", $$"""{"success":true,"data":{"song":"Tune","artist":"Band","format":"ttml","lyrics":"{{ttml}}","submitter":{"displayName":"Ann [x]"} } }"""));
        var found = await new OnlineLyrics(Folder(), new HttpClient(sites)).FindAsync(Song);
        Assert.Equal(("Hey you", "Unison, by Ann x", true, true), (Assert.Single(found!.Lines).Text, found.Credit, found.HasWords, found.Unsure));
    }

    [Fact]
    public async Task LyricsPlus_LeavesOutTheTitleAndWriters()
    {
        var sites = new Sites(Ok("lrc.red", """{"hits":[]}"""), Ok("lrclib.net", "[]"), Ok("lyricsplus.binimum.org",
            """{"type":"Word","lyrics":[{"time":0,"duration":90,"text":"Tune - Band"},{"time":50000,"duration":900,"text":"oh no","syllabus":[{"time":50000,"duration":400,"text":"oh "},{"time":50400,"duration":500,"text":"no"}]}]}"""));
        var found = await new OnlineLyrics(Folder(), new HttpClient(sites)).FindAsync(Song);
        Assert.Equal(("oh no", true), (Assert.Single(found!.Lines).Text, found.HasWords));
    }

    [Fact]
    public async Task TheLibraryRun_SkipsWhatIsSettled_WaitsWhenTold_AndGoesOnLater()
    {
        var sites = new Sites(Ok("lrc.red/match", Match), Ok("lrc.red/s/AB1.song.json", Words));
        var online = new OnlineLyrics(Folder(), new HttpClient(sites));
        var timed = new Track { Id = "2", Title = "Timed already", Artist = "Band", Duration = Song.Duration, Source = TrackSource.Local, PlaybackUri = "" };
        var own = new Lyrics([new LyricLine(TimeSpan.Zero, "a", [new(0, TimeSpan.Zero)])], true);
        var waits = 0;
        var pauses = new List<double>();
        LyricsRun Run() => new(online, (t, _) => Task.FromResult(t.Title == timed.Title ? own : null), () => ++waits > 2, (t, _) =>
        {
            pauses.Add(t.TotalSeconds);
            return Task.CompletedTask;
        });

        var run = Run();
        await run.RunAsync([Song, timed], default);
        Assert.Equal((2, 2, true), (run.Done, run.Words, run.Finished));
        Assert.Equal([10, 10, 4], pauses);
        var asked = sites.Asked.Count;

        var later = Run();
        await later.RunAsync([Song, timed], default);
        Assert.Equal((2, asked), (later.Words, sites.Asked.Count));
        Assert.Equal(3, pauses.Count);
    }
}
