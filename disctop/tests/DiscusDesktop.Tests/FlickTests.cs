using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>"Flick to send" against a fake phone. Everything listens on 127.0.0.1 only.</summary>
public sealed partial class FlickTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-flick-").FullName;
    private readonly List<string> _keys = [];
    private readonly List<IDisposable> _open = [];
    private readonly List<FlickHandoff> _got = [];
    private Func<FlickHandoff, CancellationToken, Task<FlickResult>> _play = (_, _) => Task.FromResult(new FlickResult(true));
    private Func<string, Task<bool>> _ask = _ => Task.FromResult(true);

    public void Dispose()
    {
        foreach (var d in _open)
            d.Dispose();
        foreach (var key in _keys)
            FlickStore.DeleteKey(key);
        Directory.Delete(_dir, recursive: true);
    }

    private FlickStore Store(string name = "pc")
    {
        var store = new FlickStore(Path.Combine(_dir, name));
        _keys.Add(store.KeyName);
        return store;
    }

    private (FlickServer Server, FlickStore Store) Start(TimeSpan? pause = null, TimeSpan? invite = null, TimeSpan? send = null)
    {
        var store = Store();
        var server = new FlickServer(store, "Test PC", IPAddress.Loopback)
        {
            ConfirmPair = name => _ask(name),
            Received = (_, handoff, ct) =>
            {
                lock (_got)
                    _got.Add(handoff);
                return _play(handoff, ct);
            },
            Pause = pause ?? TimeSpan.FromMinutes(1),
            InviteLife = invite ?? TimeSpan.FromMinutes(2),
            SendTimeout = send ?? TimeSpan.FromSeconds(15),
        };
        server.Start();
        _open.Add(server);
        return (server, store);
    }

    /// <summary>The fake phone: connects only to the certificate whose fingerprint it was given.</summary>
    private sealed class Phone(ClientWebSocket socket) : IDisposable
    {
        public WebSocketCloseStatus? Closed => socket.CloseStatus;

        public static async Task<Phone> ConnectAsync(int port, string fingerprint)
        {
            var socket = new ClientWebSocket();
            socket.Options.Proxy = null;
            socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && FlickStore.Base64Url(SHA256.HashData(certificate.GetRawCertData())) == fingerprint;
            using var limit = new CancellationTokenSource(5000);
            await socket.ConnectAsync(new Uri($"wss://127.0.0.1:{port}/"), limit.Token);
            return new Phone(socket);
        }

        public Task SendAsync(JsonObject message) => SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()));

        public async Task SendAsync(byte[] bytes, bool end = true)
        {
            using var limit = new CancellationTokenSource(5000);
            await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, end, limit.Token);
        }

        /// <summary>The next message; null when the PC closed or dropped the connection.</summary>
        public async Task<JsonObject?> ReadAsync(int milliseconds = 5000)
        {
            var buffer = new byte[1 << 21];
            var length = 0;
            using var limit = new CancellationTokenSource(milliseconds);
            try
            {
                while (true)
                {
                    var part = await socket.ReceiveAsync(buffer.AsMemory(length), limit.Token);
                    if (part.MessageType == WebSocketMessageType.Close)
                        return null;
                    length += part.Count;
                    if (part.EndOfMessage)
                        return (JsonObject)JsonNode.Parse(buffer.AsSpan(0, length))!;
                }
            }
            catch (WebSocketException)
            {
                return null;
            }
        }

        public async Task CloseAsync()
        {
            using var limit = new CancellationTokenSource(5000);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, limit.Token);
        }

        public void Dispose() => socket.Dispose();
    }

    private async Task<Phone> Connect(FlickServer server, FlickStore store)
    {
        var phone = await Phone.ConnectAsync(server.Port, store.Fingerprint);
        _open.Add(phone);
        return phone;
    }

    private static Dictionary<string, string> Query(string link) =>
        new Uri(link).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

    private static JsonObject PairMessage(string secret, string device = "phone-1") =>
        new() { ["type"] = "pair", ["v"] = 1, ["device"] = device, ["name"] = "Pixel", ["secret"] = secret };

    private static JsonObject Hello(string token, string device = "phone-1") =>
        new() { ["type"] = "hello", ["v"] = 1, ["device"] = device, ["token"] = token };

    private static FlickHandoff Handoff(string id, params string[] titles) => new(id, 0, 1000, true, RepeatMode.All,
        [.. titles.Select(t => new FlickSong(null, null, t, "A", "B", 200))]);

    private async Task<(Phone Phone, string Token)> PairAsync(FlickServer server, FlickStore store)
    {
        var phone = await Connect(server, store);
        await phone.SendAsync(PairMessage(Query(server.Invite("192.168.1.2"))["secret"]));
        var paired = await phone.ReadAsync();
        Assert.Equal("paired", (string?)paired!["type"]);
        return (phone, (string)paired["token"]!);
    }

    [Fact]
    public async Task Invite_HasTheAgreedShape()
    {
        var (server, store) = Start();
        var link = server.Invite("192.168.1.2");
        Assert.StartsWith("discus://pair?v=1&", link);
        var q = Query(link);
        Assert.Equal((store.Id, "Test PC", "192.168.1.2", server.Port.ToString(), store.Fingerprint), (q["id"], q["name"], q["host"], q["port"], q["fp"]));
        Assert.Equal(22, q["secret"].Length); // 128 bits, no padding
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Pair_ThenTheSameConnectionWorks_AndANewOneSaysHello()
    {
        var (server, store) = Start();
        var (phone, token) = await PairAsync(server, store);
        Assert.DoesNotContain(token, File.ReadAllText(Path.Combine(_dir, "pc", "flick.json")));
        await phone.SendAsync(FlickMessages.Handoff(Handoff("h1", "One")));
        Assert.True((bool)(await phone.ReadAsync())!["ok"]!);

        await phone.CloseAsync(); // Android closes right after "paired"
        var again = await Connect(server, store);
        await again.SendAsync(Hello(token));
        var welcome = await again.ReadAsync();
        Assert.Equal(("welcome", "Test PC"), ((string?)welcome!["type"], (string?)welcome["name"]));
        Assert.Equal("phone-1", Assert.Single(server.ConnectedPhones).Device);
    }

    /// <summary>What docs/rooms.md asks of a follower: work out the PC's clock, then where in the song it should be.</summary>
    [Fact]
    public async Task AFollower_WorksOutWhereTheSongIs_OnItsOwnClock()
    {
        var (server, store) = Start();
        var said = new List<(FlickPhone Phone, JsonObject Message)>();
        server.RoomSaid += (phone, message) => said.Add((phone, message));
        var (old, token) = await PairAsync(server, store);
        await old.CloseAsync();
        var device = await Connect(server, store);
        var hello = Hello(token);
        hello["rooms"] = 1;
        await device.SendAsync(hello);
        Assert.Equal(1, (int)(await device.ReadAsync())!["rooms"]!);
        Assert.True(Assert.Single(server.ConnectedPhones).Rooms);

        double Mine() => Rooms.Now * 1 + 987654.321; // the device's clock has another zero
        var best = (Trip: double.MaxValue, Ahead: 0.0);
        for (var i = 0; i < 8; i++)
        {
            await device.SendAsync(new JsonObject { ["type"] = "clock", ["v"] = 1, ["id"] = "c", ["t0"] = Mine() });
            var answer = (await device.ReadAsync())!;
            double t3 = Mine(), t0 = (double)answer["t0"]!, t1 = (double)answer["t1"]!, t2 = (double)answer["t2"]!;
            var trip = t3 - t0 - (t2 - t1);
            if (trip < best.Trip)
                best = (trip, (t1 - t0 + (t2 - t3)) / 2);
        }
        var zero = Rooms.Now - 61_000; // the song started 61 s ago
        server.SendRoom("phone-1", Rooms.Play("r", 1, new RoomScene(new FlickSong(null, null, "One", "A", "B", 200), zero, TimeSpan.Zero), 0));
        var play = (await device.ReadAsync())!;
        var position = Mine() + best.Ahead - (double)play["zeroAtMs"]!;
        Assert.InRange(position - (Rooms.Now - zero), -5, 5);

        await device.SendAsync(new JsonObject { ["type"] = "room-state", ["v"] = 1, ["id"] = "r", ["state"] = "playing", ["offMs"] = 3 });
        for (var i = 0; i < 100 && said.Count == 0; i++)
            await Task.Delay(20);
        Assert.Equal(new RoomState("playing", 3), Rooms.ReadState(said[0].Message));
    }

    [Fact]
    public async Task APhoneThatDoesNotKnowRooms_IsNotOffered()
    {
        var (server, store) = Start();
        var (old, token) = await PairAsync(server, store);
        await old.CloseAsync();
        var phone = await Connect(server, store);
        await phone.SendAsync(Hello(token));
        await phone.ReadAsync();
        Assert.False(Assert.Single(server.ConnectedPhones).Rooms);
    }

    [Fact]
    public async Task WrongFingerprint_IsRefusedByThePhone()
    {
        var (server, _) = Start();
        await Assert.ThrowsAnyAsync<WebSocketException>(() => Phone.ConnectAsync(server.Port, "nope"));
    }

    [Fact]
    public async Task WrongToken_ClosesWith4001_AndAfterFiveNothingIsAccepted()
    {
        var (server, store) = Start();
        for (var i = 0; i < 5; i++)
        {
            var phone = await Connect(server, store);
            await phone.SendAsync(Hello("wrong"));
            Assert.Null(await phone.ReadAsync());
            Assert.Equal((WebSocketCloseStatus)4001, phone.Closed);
        }
        await Assert.ThrowsAnyAsync<WebSocketException>(() => Connect(server, store));
    }

    [Fact]
    public async Task ThePauseEnds()
    {
        var (server, store) = Start(pause: TimeSpan.FromMilliseconds(300));
        for (var i = 0; i < 5; i++)
        {
            var phone = await Connect(server, store);
            await phone.SendAsync(Hello("wrong"));
            await phone.ReadAsync();
        }
        await Task.Delay(500);
        await PairAsync(server, store);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("used")]
    [InlineData("wrong")]
    public async Task ASecretThatIsNotGood_IsRefused(string how)
    {
        var (server, store) = Start(invite: how == "expired" ? TimeSpan.Zero : null);
        var secret = Query(server.Invite("192.168.1.2"))["secret"];
        if (how == "used")
        {
            var first = await Connect(server, store);
            await first.SendAsync(PairMessage(secret));
            Assert.Equal("paired", (string?)(await first.ReadAsync())!["type"]);
        }
        var phone = await Connect(server, store);
        await phone.SendAsync(PairMessage(how == "wrong" ? "AAAAAAAAAAAAAAAAAAAAAA" : secret, "phone-2"));
        var answer = await phone.ReadAsync();
        Assert.Equal(("pair-refused", "expired"), ((string?)answer!["type"], (string?)answer["reason"]));
        Assert.Null(await phone.ReadAsync());
        Assert.DoesNotContain(store.Phones, p => p.Device == "phone-2");
    }

    [Fact]
    public async Task Declined_StoresNothing()
    {
        _ask = _ => Task.FromResult(false);
        var (server, store) = Start();
        var phone = await Connect(server, store);
        await phone.SendAsync(PairMessage(Query(server.Invite("192.168.1.2"))["secret"]));
        Assert.Equal("declined", (string?)(await phone.ReadAsync())!["reason"]);
        Assert.Empty(store.Phones);
    }

    [Fact]
    public async Task NothingIsAcceptedBeforeHello()
    {
        var (server, store) = Start();
        var phone = await Connect(server, store);
        await phone.SendAsync(FlickMessages.Handoff(Handoff("h1", "One")));
        Assert.Null(await phone.ReadAsync());
        Assert.Empty(_got);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOversizedMessage_DropsTheConnection(bool inPieces)
    {
        var (server, store) = Start();
        var (phone, _) = await PairAsync(server, store);
        try
        {
            if (inPieces)
                for (var i = 0; i < 40; i++)
                    await phone.SendAsync(Enumerable.Repeat((byte)' ', 32 * 1024).ToArray(), end: false);
            else
                await phone.SendAsync(Enumerable.Repeat((byte)' ', FlickMessages.MaxBytes + 1).ToArray());
        }
        catch (WebSocketException)
        {
            // already dropped while sending
        }
        Assert.Null(await phone.ReadAsync());
    }

    [Fact]
    public async Task TooManySongs_IsAnError()
    {
        var (server, store) = Start();
        var (phone, _) = await PairAsync(server, store);
        await phone.SendAsync(FlickMessages.Handoff(Handoff("h1", [.. Enumerable.Repeat("x", FlickMessages.MaxSongs + 1)])));
        Assert.Equal("error", (string?)(await phone.ReadAsync())!["reason"]);
        Assert.Empty(_got);
    }

    [Fact]
    public async Task ARepeatedId_GetsTheSameAnswer_AndPlaysOnce()
    {
        _play = (_, _) => Task.FromResult(new FlickResult(true, 2));
        var (server, store) = Start();
        var (phone, _) = await PairAsync(server, store);
        for (var i = 0; i < 2; i++)
        {
            await phone.SendAsync(FlickMessages.Handoff(Handoff("h1", "One")));
            Assert.Equal(2, (int)(await phone.ReadAsync())!["skipped"]!);
        }
        Assert.Single(_got);
    }

    [Fact]
    public async Task ASecondHandoffWhileOnePlays_IsBusy_AndCancelGetsNoAnswer()
    {
        var started = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        _play = async (_, ct) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(10000, ct);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }
            return new FlickResult(true);
        };
        var (server, store) = Start();
        var (phone, _) = await PairAsync(server, store);
        await phone.SendAsync(FlickMessages.Handoff(Handoff("h1", "One")));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await phone.SendAsync(FlickMessages.Handoff(Handoff("h2", "Two")));
        Assert.Equal("busy", (string?)(await phone.ReadAsync())!["reason"]);
        await phone.SendAsync(new JsonObject { ["type"] = "handoff-cancel", ["v"] = 1, ["id"] = "h1" });
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => phone.ReadAsync(500)); // no answer at all
    }

    [Fact]
    public async Task APlaybackFailure_IsAnErrorThatSaysNothingElse()
    {
        _play = (_, _) => throw new IOException(@"C:\Users\someone\Music\x.mp3");
        var (server, store) = Start();
        var (phone, _) = await PairAsync(server, store);
        await phone.SendAsync(FlickMessages.Handoff(Handoff("h1", "One")));
        var answer = await phone.ReadAsync();
        Assert.Equal("""{"type":"handoff-result","id":"h1","ok":false,"reason":"error"}""", answer!.ToJsonString());
    }

    [Fact]
    public async Task SendingToThePhone_WaitsForItsAnswer_OrCancels_AndHearsALateOk()
    {
        var (server, store) = Start(send: TimeSpan.FromSeconds(1));
        var (phone, _) = await PairAsync(server, store);
        var late = new TaskCompletionSource<string>();
        server.LateResult += (id, result) => late.TrySetResult($"{id} {result.Ok}");

        var sending = server.SendAsync("phone-1", Handoff("s1", "One"));
        var message = await phone.ReadAsync();
        Assert.Equal(("handoff", "s1", "all"), ((string?)message!["type"], (string?)message["id"], (string?)message["repeat"]));
        await phone.SendAsync(FlickMessages.Result("s1", new FlickResult(true, 1)));
        Assert.Equal(new FlickResult(true, 1), await sending);

        sending = server.SendAsync("phone-1", Handoff("s2", "One"));
        await phone.ReadAsync();
        Assert.Null(await sending);
        Assert.Equal("handoff-cancel", (string?)(await phone.ReadAsync())!["type"]);
        await phone.SendAsync(FlickMessages.Result("s2", new FlickResult(true)));
        Assert.Equal("s2 True", await late.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Unpairing_ClosesAndForgets()
    {
        var (server, store) = Start();
        var (phone, token) = await PairAsync(server, store);
        server.Unpair("phone-1");
        Assert.Null(await phone.ReadAsync());
        var again = await Connect(server, store);
        await again.SendAsync(Hello(token));
        Assert.Null(await again.ReadAsync());
        Assert.Equal((WebSocketCloseStatus)4001, again.Closed);
    }

    [Fact]
    public async Task TheCertificateAndPairing_SurviveARestart()
    {
        var (server, store) = Start();
        var (_, token) = await PairAsync(server, store);
        server.Dispose();
        var (restarted, again) = Start();
        Assert.Equal((store.Id, store.Fingerprint), (again.Id, again.Fingerprint));
        var phone = await Connect(restarted, again);
        await phone.SendAsync(Hello(token));
        Assert.Equal("welcome", (string?)(await phone.ReadAsync())!["type"]);
    }

    [Fact]
    public async Task ThePort_IsKeptOverARestart_EvenAfterAPhoneWasConnected()
    {
        var (server, store) = Start();
        var port = server.Port;
        var (_, token) = await PairAsync(server, store);
        server.Dispose(); // with the phone still connected
        var (restarted, again) = Start();
        Assert.Equal(port, restarted.Port);
        var phone = await Connect(restarted, again);
        await phone.SendAsync(Hello(token));
        Assert.Equal("welcome", (string?)(await phone.ReadAsync())!["type"]);
    }

    [Fact]
    public void ATakenPort_IsReplaced_AndTheNewOneKept()
    {
        var (server, _) = Start();
        var port = server.Port;
        server.Dispose();
        var other = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
        other.Start();
        try
        {
            var (moved, store) = Start();
            Assert.NotEqual(port, moved.Port);
            Assert.Equal(moved.Port, store.Port);
        }
        finally
        {
            other.Stop();
        }
    }

    [Theory]
    [InlineData("192.168.1.5", true)]
    [InlineData("10.0.0.2", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.100.1.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("::ffff:192.168.0.3", true)]
    public void OnlyPrivateAddresses(string address, bool ok) => Assert.Equal(ok, FlickServer.IsPrivate(IPAddress.Parse(address)));

    // ---- which connections are taken ----

    private static readonly FlickLan Shared = new(IPAddress.Parse("100.70.40.10"), 19, true);
    private static readonly FlickLan PublicHome = new(IPAddress.Parse("192.168.1.10"), 24, true);
    private static readonly FlickLan PrivateHome = new(IPAddress.Parse("10.0.0.10"), 24, false);

    [Theory]
    [InlineData("100.70.40.99", "100.70.40.10", true)]
    [InlineData("100.70.63.254", "100.70.40.10", true)] // the far end of the same /19
    [InlineData("100.70.64.1", "100.70.40.10", false)] // the next one
    [InlineData("100.70.31.254", "100.70.40.10", false)]
    [InlineData("192.168.1.20", "100.70.40.10", false)]
    [InlineData("8.8.8.8", "100.70.40.10", false)]
    [InlineData("::ffff:100.70.40.99", "100.70.40.10", true)]
    [InlineData("192.168.1.20", "192.168.1.10", true)]
    [InlineData("192.168.2.20", "192.168.1.10", false)] // private, but another subnet of a public network
    [InlineData("192.168.2.20", "10.0.0.10", true)] // a network marked private takes any private address
    [InlineData("100.70.40.99", "10.0.0.10", false)]
    [InlineData("10.0.0.20", "10.9.9.9", false)] // not one of this PC's offered addresses
    [InlineData("127.0.0.1", "127.0.0.1", true)]
    [InlineData("192.168.1.20", "127.0.0.1", false)]
    public void OnlyTheSameSubnet_OnASharedNetwork(string from, string to, bool ok) =>
        Assert.Equal(ok, FlickNetwork.Accepts([Shared, PublicHome, PrivateHome], IPAddress.Parse(from), IPAddress.Parse(to)));

    [Fact]
    public void WhatANetworkAllows_GoesByWhatWindowsCallsIt()
    {
        var id = Guid.NewGuid();
        var (home, shared) = (IPAddress.Parse("192.168.1.10"), IPAddress.Parse("100.70.40.10"));
        Assert.Equal(FlickUse.AnyPrivate, FlickNetwork.Judge((id, false), home, []));
        Assert.Equal(FlickUse.SubnetOnly, FlickNetwork.Judge((id, false), shared, []));
        Assert.Equal(FlickUse.Blocked, FlickNetwork.Judge((id, true), home, []));
        Assert.Equal(FlickUse.Blocked, FlickNetwork.Judge((id, true), home, [Guid.NewGuid()]));
        Assert.Equal(FlickUse.SubnetOnly, FlickNetwork.Judge((id, true), home, [id]));
        Assert.Equal(FlickUse.Unknown, FlickNetwork.Judge(null, home, [id]));
    }

    [Fact]
    public void WithNothingOffered_OrNoBelievableSubnet_NothingIsTaken()
    {
        var (from, to) = (IPAddress.Parse("100.70.40.99"), Shared.Address);
        Assert.False(FlickNetwork.Accepts([], from, to));
        Assert.False(FlickNetwork.Accepts([Shared with { Prefix = 0 }], from, to));
    }

    [Fact]
    public async Task AConnectionThatIsNotAdmitted_IsDroppedBeforeAnything()
    {
        var store = Store();
        var server = new FlickServer(store, "Test PC", IPAddress.Loopback)
        {
            ConfirmPair = _ => Task.FromResult(true),
            Received = (_, _, _) => Task.FromResult(new FlickResult(true)),
            Admits = (_, _) => false,
        };
        server.Start();
        _open.Add(server);
        await Assert.ThrowsAnyAsync<WebSocketException>(() => Connect(server, store));
    }

    [Fact]
    public async Task AnUnpairedDevice_IsRefused_EvenWhenAdmitted()
    {
        var (server, store) = Start();
        var (_, token) = await PairAsync(server, store);
        var stranger = await Connect(server, store);
        await stranger.SendAsync(Hello(token, "someone-else"));
        Assert.Null(await stranger.ReadAsync());
        Assert.Equal((WebSocketCloseStatus)4001, stranger.Closed);
    }

    // ---- finding the songs ----

    private static Track Local(string title, int seconds = 200, string? mbid = null) => new()
    {
        Id = @"C:\Music\" + title + ".mp3", Title = title, Artist = "A", Album = "B", Duration = TimeSpan.FromSeconds(seconds),
        Source = TrackSource.Local, PlaybackUri = @"C:\Music\" + title + ".mp3", Mbid = mbid,
    };

    [Fact]
    public async Task SongsAreFoundByWhatTheyAre_AndTheRestAreCounted()
    {
        var local = new[] { Local("One"), Local("Two", 202), Local("Renamed", mbid: "m-3") };
        var handoff = new FlickHandoff("h", 2, 0, true, RepeatMode.Off,
        [
            new FlickSong(null, null, "Gone", "A", "B", 200),
            new FlickSong(local[0].Id, null, "one", "a", "b", 200), // an id is never read as a path here
            new FlickSong("x", null, "Two", "A", "B", 200),
            new FlickSong(null, "m-3", "Three", "A", "B", 200),
            new FlickSong(null, null, "Two", "A", "B", 210), // too long to be the same song
        ]);
        var found = await FlickSongs.FindAsync(handoff, local, null, TimeSpan.FromSeconds(5));
        Assert.Equal(["One", "Two", "Renamed"], found!.Value.Tracks.Select(t => t.Title));
        Assert.Equal((1, 2), (found.Value.Index, found.Value.Skipped));
        Assert.Null(await FlickSongs.FindAsync(handoff with { Index = 0 }, local, null, TimeSpan.FromSeconds(5)));
    }

    /// <summary>A server a long way off: every answer takes a while.</summary>
    private sealed class SlowServer(int delay, int size) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(delay, ct);
            var query = request.RequestUri!.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[^1]);
            var song = (int i) => new JsonObject { ["id"] = $"{i}", ["title"] = $"T{i}" };
            var body = new JsonObject { ["status"] = "ok" };
            if (request.RequestUri.AbsolutePath.Contains("getSong"))
                body["song"] = song(int.Parse(query["id"]));
            else
            {
                var (from, count) = (int.Parse(query["songOffset"]), int.Parse(query["songCount"]));
                body["searchResult3"] = new JsonObject
                {
                    ["song"] = new JsonArray([.. Enumerable.Range(from, Math.Max(0, Math.Min(count, size - from))).Select(i => (JsonNode)song(i))]),
                };
            }
            return new HttpResponseMessage { Content = new StringContent(new JsonObject { ["subsonic-response"] = body }.ToJsonString()) };
        }
    }

    private static SubsonicClient Slow(int delay, int size) => new(new HttpClient(new SlowServer(delay, size)),
        new SubsonicCredentials { ServerUrl = "http://slow", Username = "u", Password = "p" });

    private static FlickHandoff Long(int count) => new("h", 0, 0, true, RepeatMode.Off,
        [.. Enumerable.Range(0, count).Select(i => new FlickSong($"{i}", null, $"T{i}", "", "", 0))]);

    [Fact]
    public async Task ALongQueue_OnASlowServer_IsFoundInTime_AndOnlyTheMissingAreMissing()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = await FlickSongs.FindAsync(Long(1000), [], Slow(200, 997), TimeSpan.FromSeconds(10));
        Assert.Equal((997, 3, 0), (found!.Value.Tracks.Count, found.Value.Skipped, found.Value.Unchecked));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(6), $"{clock.Elapsed}");
    }

    [Fact]
    public async Task SongsThereWasNoTimeToCheck_AreCountedApart()
    {
        var found = await FlickSongs.FindAsync(Long(40), [], Slow(1000, 40), TimeSpan.FromMilliseconds(2500)); // wide margins: the machine may be busy
        Assert.Equal((found!.Value.Skipped, true), (found.Value.Unchecked, found.Value.Unchecked > 0));
    }

    [Fact]
    public async Task WhatIsSent_NamesNoPathOrLink()
    {
        var server = new Track
        {
            Id = "s1", Title = "S", Source = TrackSource.Server, Duration = TimeSpan.FromSeconds(100),
            PlaybackUri = "http://user:secret@host/stream",
        };
        var sent = FlickSongs.FromQueue("h", [Local("Before"), Local("Now"), server], 1, TimeSpan.FromSeconds(3), true, RepeatMode.One);
        var text = FlickMessages.Handoff(sent).ToJsonString();
        Assert.DoesNotContain("Music", text);
        Assert.DoesNotContain("host", text);
        Assert.DoesNotContain("secret", text);
        Assert.Equal((0, 3000L, 2), (sent.Index, sent.PositionMs, sent.Songs.Count));
        Assert.Equal([null, "s1"], sent.Songs.Select(s => s.TrackId));
        var read = FlickMessages.ReadHandoff(FlickMessages.Parse(Encoding.UTF8.GetBytes(text))!)!;
        Assert.Equal((sent.Index, sent.PositionMs, sent.Playing, sent.Repeat), (read.Index, read.PositionMs, read.Playing, read.Repeat));
        Assert.Equal(sent.Songs, read.Songs);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task TheServerIdIsUsed_OnlyWhenTheTitleMatches()
    {
        // needs the mock server on :5216, like the other server tests
        var client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });
        var some = (await client.GetRandomSongsAsync(2)).ToList();
        FlickSong As(Track t, string? title = null) => new(t.Id, null, title ?? t.Title, t.Artist ?? "", t.Album ?? "", t.Duration.TotalSeconds);
        var found = await FlickSongs.FindAsync(new FlickHandoff("h", 0, 0, true, RepeatMode.Off, [As(some[0]), As(some[1], "Not this one at all")]),
            [], client, TimeSpan.FromSeconds(10));
        Assert.Equal(some[0].Id, Assert.Single(found!.Value.Tracks).Id);
        Assert.Equal(1, found.Value.Skipped);
    }
}
