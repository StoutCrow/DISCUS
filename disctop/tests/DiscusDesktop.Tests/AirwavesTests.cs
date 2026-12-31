using System.Net;
using System.Net.Sockets;
using System.Text;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class AirwavesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("airwaves").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Feed = """
        <?xml version="1.0" encoding="utf-8"?>
        <rss version="2.0" xmlns:itunes="http://www.itunes.com/dtds/podcast-1.0.dtd"><channel>
          <title>The Show</title><itunes:author>A. Host</itunes:author><itunes:image href="https://x.example/art.jpg"/>
          <item><title>Older</title><guid>one</guid><pubDate>Mon, 01 Dec 2026 10:00:00 EST</pubDate>
            <itunes:duration>1:02:03</itunes:duration><enclosure url="https://x.example/1.mp3" type="audio/mpeg"/></item>
          <item><title>Newer</title><pubDate>Tue, 02 Dec 2026 10:00:00 GMT</pubDate>
            <itunes:duration>90</itunes:duration><enclosure url="http://x.example/2.mp3"/></item>
          <item><title>A file on this PC</title><enclosure url="file:///C:/secret.mp3"/></item>
          <item><title>Just words</title></item>
        </channel></rss>
        """;

    private static Show Parse(string xml) => Airwaves.ParseFeed(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "https://x.example/feed");

    [Fact]
    public void AFeedGivesItsAudioEpisodesNewestFirst()
    {
        var show = Parse(Feed);
        Assert.Equal("The Show", show.Title);
        Assert.Equal("A. Host", show.Author);
        Assert.Equal(["Newer", "Older"], show.Episodes.Select(e => e.Title));
        Assert.Equal("http://x.example/2.mp3", show.Episodes[0].Id); // no guid: the address names it
        Assert.Equal(3723, show.Episodes[1].Seconds);
        Assert.Equal(15, show.Episodes[1].Published!.Value.ToUniversalTime().Hour);
    }

    [Theory]
    [InlineData("<html><body>gone</body></html>")]
    [InlineData("not xml at all <")]
    public void SomethingElseIsNotAFeed(string text) => Assert.Throws<FormatException>(() => Parse(text));

    [Fact]
    public void AStationDirectoryAnswerKeepsOnlyWebAddresses()
    {
        var stations = Airwaves.ParseStations("""
            [{"name":" Jazz ","url_resolved":"http://a.example/s","favicon":"file:///x","codec":"MP3","bitrate":128,"country":"Here"},
             {"name":"Bad","url_resolved":"file:///c:/x.mp3"}, {"name":"","url":"http://b.example"}]
            """);
        var only = Assert.Single(stations);
        Assert.Equal(("Jazz", null, "Here \u00B7 MP3 \u00B7 128 kbps"), (only.Name, only.Art, only.About));
    }

    [Fact]
    public void ListsAndSongTitlesAreRead()
    {
        Assert.Equal("http://a.example/s", Airwaves.FirstInList("[playlist]\r\nFile1=http://a.example/s\r\nTitle1=x"));
        Assert.Equal("https://b.example/s", Airwaves.FirstInList("#EXTM3U\n#EXTINF:-1,x\nhttps://b.example/s\n"));
        Assert.Equal("Guns N' Roses - Paradise", Airwaves.StreamTitle(Encoding.UTF8.GetBytes("StreamTitle='Guns N' Roses - Paradise';\0\0")));
        Assert.Equal("Caf\u00E9", Airwaves.StreamTitle(Encoding.Latin1.GetBytes("StreamTitle='Caf\u00E9';")));
        Assert.Null(Airwaves.StreamTitle(Encoding.UTF8.GetBytes("StreamTitle='';")));
    }

    [Fact]
    public void SubscriptionsAndPlacesAreKept()
    {
        var store = new AirStore(_folder);
        var show = store.Subscribe(Parse(Feed));
        store.SetSpeed(show.Feed, 1.5);
        store.Subscribe(Parse(Feed)); // a refresh keeps the speed
        store.Remember(show.Feed, show.Episodes[0], 40.6, 3000);
        store.Remember(show.Feed, show.Episodes[1], 2990, 3000);
        store.Remember("short", show.Episodes[0], 40, 60); // two thirds of a minute is not heard yet
        Assert.Equal(new EpisodeProgress(40, false), store.Progress("short", show.Episodes[0]));
        store.Keep(new Station("Jazz", "http://a.example/s"), true);

        var again = new AirStore(_folder);
        Assert.Equal(1.5, again.Shows.Single().Speed);
        Assert.Equal(new EpisodeProgress(40, false), again.Progress(show.Feed, show.Episodes[0]));
        Assert.Equal(new EpisodeProgress(0, true), again.Progress(show.Feed, show.Episodes[1]));
        Assert.Equal("Jazz", again.Stations.Single().Name);
    }

    [Fact]
    public void AFileThatCannotBeReadIsNotWrittenOver()
    {
        var path = Path.Combine(_folder, "radio.json");
        File.WriteAllText(path, "[]");
        AirStore store;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            store = new AirStore(_folder);
        Assert.Throws<IOException>(() => store.Keep(new Station("x", "http://x.example"), true));
        Assert.Equal("[]", File.ReadAllText(path));
    }

    /// <summary>A real socket on this PC, since a live station is an answer that never ends.</summary>
    private static async Task<(string Url, TcpListener Server)> ServeAsync(Func<NetworkStream, Task> answer)
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        _ = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            var stream = client.GetStream();
            await stream.ReadAsync(new byte[4096]);
            await answer(stream);
            await Task.Delay(3000);
        });
        return ($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/live", server);
    }

    [Fact]
    public async Task TheSongIsReadFromTheStreamAndAnEndlessStationStillAdds()
    {
        var meta = new byte[33];
        meta[0] = 2;
        Encoding.UTF8.GetBytes("StreamTitle='A - B';").CopyTo(meta, 1);
        async Task Icy(NetworkStream s)
        {
            await s.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: audio/mpeg\r\nicy-name: Test FM\r\nicy-metaint: 16\r\n\r\n"u8.ToArray());
            await s.WriteAsync(new byte[16]);
            await s.WriteAsync(meta);
        }

        var (url, server) = await ServeAsync(Icy);
        using (server)
            Assert.Equal("A - B", await new Airwaves().SongAsync(url));
        var (second, other) = await ServeAsync(Icy);
        using (other)
            Assert.Equal("Test FM", (await new Airwaves().StationAtAsync(second)).Name);
    }

    [Fact]
    public async Task ASilentServerTimesOutAndOtherSchemesAreRefused()
    {
        var (url, server) = await ServeAsync(_ => Task.CompletedTask);
        using (server)
        {
            var air = new Airwaves(timeout: TimeSpan.FromMilliseconds(300));
            await Assert.ThrowsAsync<TimeoutException>(() => air.FeedAsync(url));
        }
        await Assert.ThrowsAsync<FormatException>(() => new Airwaves().FeedAsync("file:///c:/x"));
        await Assert.ThrowsAsync<FormatException>(() => new Airwaves().StationAtAsync("ftp://x.example/s"));
    }
}
