using System.Text.Json.Nodes;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.Tests;

/// <summary>The phone as a remote (docs/remote.md).</summary>
public sealed partial class FlickTests
{
    private static readonly RemoteScene Scene = new("song", new FlickSong("s1", null, "One", "A", "B", 200), true, false, false,
        TimeSpan.FromSeconds(200), 1, 65, false, RepeatMode.All, 3, "run-17", 42, "run-9");

    [Fact]
    public async Task ARemote_AsksAndIsAnswered_OverTheSameConnection()
    {
        var (server, store) = Start();
        var said = new List<(FlickPhone Phone, JsonObject Message)>();
        server.RemoteSaid += (phone, message) =>
        {
            said.Add((phone, message));
            server.Send(phone.Device, Remote.State((string)message["id"]!, 1, Scene, TimeSpan.FromSeconds(61)));
        };
        var (paired, token) = await PairAsync(server, store);
        await paired.CloseAsync();
        var phone = await Connect(server, store);
        await phone.SendAsync(Hello(token));
        Assert.Equal(1, (int)(await phone.ReadAsync())!["remote"]!);
        await phone.SendAsync(new JsonObject { ["type"] = "remote-open", ["v"] = 1, ["id"] = "o1" });
        var state = (await phone.ReadAsync())!;
        Assert.Equal(("remote-state", "o1", 61000L), ((string?)state["type"], (string?)state["id"], (long)state["positionMs"]!));
        Assert.Equal("phone-1", Assert.Single(said).Phone.Device);
    }

    [Fact]
    public async Task AStranger_CannotUseTheRemote()
    {
        var (server, store) = Start();
        var said = 0;
        server.RemoteSaid += (_, _) => said++;
        var stranger = await Connect(server, store);
        await stranger.SendAsync(new JsonObject { ["type"] = "remote-do", ["v"] = 1, ["id"] = "x", ["device"] = "phone-1", ["action"] = "play" });
        Assert.Null(await stranger.ReadAsync()); // dropped
        Assert.Equal(0, said);
    }

    [Fact]
    public void RemoteMessages_HaveTheAgreedShape()
    {
        Assert.Equal("""{"type":"remote-state","v":1,"id":"o","seq":41,"kind":"song","song":{"title":"One","artist":"A","album":"B","durationSec":200,"trackId":"s1"},"playing":true,"opening":false,"positionMs":61000,"durationMs":200000,"speed":1,"volume":65,"shuffle":false,"repeat":"all","index":3,"queue":"run-17","total":42,"cover":"run-9"}""",
            Remote.State("o", 41, Scene, TimeSpan.FromSeconds(61)).ToJsonString());
        Assert.Equal("""{"type":"remote-done","v":1,"id":"a","ok":true}""", Remote.Done("a", null).ToJsonString());
        Assert.Equal("""{"type":"remote-done","v":1,"id":"a","ok":false,"reason":"queue-changed"}""", Remote.Done("a", "queue-changed").ToJsonString());
        Assert.Equal("""{"type":"remote-off","v":1,"id":"a"}""", Remote.Off("a").ToJsonString());
        Assert.Null(Remote.Picture("a", "old", null)["data"]);
    }

    [Theory]
    [InlineData("""{"action":"play"}""", true)]
    [InlineData("""{"action":"stop"}""", false)]
    [InlineData("""{"action":7}""", false)]
    [InlineData("""{}""", false)]
    [InlineData("""{"action":"volume","level":100}""", true)]
    [InlineData("""{"action":"volume","level":101}""", false)]
    [InlineData("""{"action":"volume","level":-1}""", false)]
    [InlineData("""{"action":"volume"}""", false)]
    [InlineData("""{"action":"seek","positionMs":"9"}""", false)]
    [InlineData("""{"action":"seek","positionMs":1e300}""", false)]
    [InlineData("""{"action":"shuffle"}""", false)]
    [InlineData("""{"action":"shuffle","on":false}""", true)]
    [InlineData("""{"action":"repeat","mode":"twice"}""", false)]
    [InlineData("""{"action":"jump","queue":"q","index":2}""", true)]
    [InlineData("""{"action":"jump","index":2}""", false)]
    [InlineData("""{"action":"jump","queue":"q","index":-1}""", false)]
    [InlineData("""{"action":"jump","queue":"q","index":1.5}""", false)]
    [InlineData("""{"action":"remove","queue":"q","index":99999999999}""", false)]
    [InlineData("""{"action":"move","queue":"q","index":2}""", false)]
    [InlineData("""{"action":"move","queue":"q","index":2,"to":0}""", true)]
    public void OnlyWhatARemoteMayDo_IsRead(string json, bool good) =>
        Assert.Equal(good, Remote.ReadRequest((JsonObject)JsonNode.Parse(json)!) is not null);

    [Fact]
    public void ALongQueue_GoesInParts_WithoutFilePaths()
    {
        List<Track> Make(int letters) => Enumerable.Range(0, 1000).Select(i => new Track
        {
            Id = $@"C:\Secret\{i}.mp3", PlaybackUri = $@"C:\Secret\{i}.mp3", Title = new string('ü', letters) + i, Artist = new string('ü', letters), Album = new string('ü', letters),
            Source = TrackSource.Local, Duration = TimeSpan.FromSeconds(100),
        }).ToList();
        var queue = Make(400);
        JsonObject Ask(string json) => Remote.Songs((JsonObject)JsonNode.Parse(json)!, "a", queue, "q");
        var all = Ask("""{"count":5000}""");
        Assert.Equal((1000, 0), ((int)all["total"]!, (int)all["from"]!));
        Assert.InRange(((JsonArray)all["songs"]!).Count, 100, 199); // as many as fit
        Assert.InRange(all.ToJsonString().Length, 800_000, FlickMessages.MaxBytes);
        queue = Make(5);
        Assert.Equal(200, ((JsonArray)Ask("""{"count":5000}""")["songs"]!).Count);
        Assert.NotNull(Remote.Picture("a", "c", new byte[600_000])["data"]);
        Assert.Null(Remote.Picture("a", "c", new byte[800_000])["data"]);
        Assert.DoesNotContain("Secret", all.ToJsonString());
        var end = Ask("""{"from":990,"count":50}""");
        Assert.Equal((10, 990), (((JsonArray)end["songs"]!).Count, (int)end["from"]!));
        var past = Ask("""{"from":5000}""");
        Assert.Empty((JsonArray)past["songs"]!);
        Assert.Equal((1000, 1000), ((int)past["total"]!, (int)past["from"]!));
    }

    [Fact]
    public void RemotesHear_WhenSomethingChanges_WhenThePlaceJumps_AndNowAndThen()
    {
        static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
        var pacer = new RemotePacer();
        Assert.True(pacer.Look(Scene, S(10), S(100)));
        Assert.False(pacer.Look(Scene, S(12.1), S(102))); // it just plays on
        Assert.True(pacer.Look(Scene, S(60), S(102.25))); // moved on the PC
        Assert.False(pacer.Look(Scene, S(60.2), S(102.5)));
        Assert.True(pacer.Look(Scene with { Volume = 10 }, S(60.5), S(102.75)));
        var paused = Scene with { Volume = 10, Playing = false };
        Assert.True(pacer.Look(paused, S(61), S(103)));
        Assert.False(pacer.Look(paused, S(61), S(107)));
        Assert.True(pacer.Look(paused, S(61), S(108))); // every five seconds
        Assert.True(pacer.Look(paused, S(5), S(109))); // moved while paused
        Assert.True(pacer.Look(Scene with { Speed = 2 }, S(5), S(110)));
        Assert.False(pacer.Look(Scene with { Speed = 2 }, S(9), S(112)));
        var radio = Scene with { Kind = "radio", Length = TimeSpan.Zero };
        Assert.True(pacer.Look(radio, S(0), S(120)));
        Assert.False(pacer.Look(radio, S(0), S(123))); // a station has no place to jump from
        Assert.True(pacer.Look(radio, S(0), S(125)));
    }

    [Fact]
    public void TheRemoteIsOff_UntilTurnedOn() => Assert.False(new AppSettings().RemoteEnabled);
}
