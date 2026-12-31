using System.Diagnostics;
using System.Text.Json.Nodes;
using DiscusDesktop.App;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;
using NAudio.Wave;
using Cue = DiscusDesktop.Core.Cue;
using PlaybackState = NAudio.Wave.PlaybackState;

namespace DiscusDesktop.Tests;

/// <summary>Playing in several rooms. The songs are files whose samples say which frame they are, and the outputs are pretend
/// ones, so it can be checked to the frame when a moment of a song is heard. Nothing here makes a sound.</summary>
public sealed class RoomTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    private const int Rate = TrackSlot.Rate;
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-rooms-").FullName;

    public void Dispose()
    {
        for (var tries = 0; ; tries++)
            try
            {
                Directory.Delete(_dir, true);
                return;
            }
            catch (IOException) when (tries < 20)
            {
                Thread.Sleep(50); // the engine closes songs on a worker thread
            }
    }

    private string Song(string name, int seconds)
    {
        var path = Path.Combine(_dir, name + ".wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(Rate, 16, 2));
        var samples = new short[seconds * Rate * 2];
        for (var i = 0; i < samples.Length / 2; i++)
            (samples[i * 2], samples[i * 2 + 1]) = ((short)(i & 0x3fff), (short)(i >> 14));
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    /// <summary>An output with a buffer: what it was given is heard 200 ms later, and only when the test says so.</summary>
    private sealed class Pretend : IWavePlayer, IWavePosition
    {
        private const int Buffer = Rate / 5;
        private readonly List<float> _given = [];
        private IWaveProvider? _source;
        public int Heard; // frames
        public PlaybackState PlaybackState { get; private set; }
        public float Volume { get; set; }
        public WaveFormat OutputWaveFormat => _source!.WaveFormat;
        public event EventHandler<StoppedEventArgs>? PlaybackStopped { add { } remove { } }
        public void Init(IWaveProvider source) => _source = source;
        public void Play() => PlaybackState = PlaybackState.Playing;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public void Stop() => PlaybackState = PlaybackState.Stopped;
        public void Dispose() => Stop();
        public long GetPosition() => (long)Heard * OutputWaveFormat.BlockAlign;

        public void Run(double seconds)
        {
            for (var left = (int)(seconds * Rate); left > 0; left -= Rate / 100)
            {
                while (_given.Count / 2 < Heard + Buffer)
                {
                    var bytes = new byte[Rate / 100 * OutputWaveFormat.BlockAlign];
                    _source!.Read(bytes, 0, bytes.Length);
                    var floats = new float[bytes.Length / 4];
                    System.Buffer.BlockCopy(bytes, 0, floats, 0, bytes.Length);
                    _given.AddRange(floats);
                }
                Heard += Rate / 100;
            }
        }

        /// <summary>The song frame coming out right now.</summary>
        public int SongFrame => (int)Math.Round(_given[Heard * 2] * 32768) + ((int)Math.Round(_given[Heard * 2 + 1] * 32768) << 14);
    }

    private static (NAudioPlayer Player, List<Pretend> Opened) Make()
    {
        var opened = new List<Pretend>();
        var player = new NAudioPlayer();
        player.OpenOutput = _ =>
        {
            opened.Add(new Pretend());
            return new SoundOutput(opened[^1], _ => { });
        };
        return (player, opened);
    }

    /// <summary>What the rooms would be told against what is really heard.</summary>
    private static void Agrees(NAudioPlayer player, Pretend output, string song)
    {
        var before = Stopwatch.GetTimestamp();
        var zero = player.ZeroAt();
        var after = Stopwatch.GetTimestamp();
        Assert.NotNull(zero);
        Assert.Equal(song, zero.Value.Uri);
        var truth = output.SongFrame / (double)Rate;
        Assert.InRange(truth, Stopwatch.GetElapsedTime(zero.Value.At, before).TotalSeconds - 0.0002, Stopwatch.GetElapsedTime(zero.Value.At, after).TotalSeconds + 0.0002);
    }

    /// <summary>Plays on until a seek has landed.</summary>
    private static async Task Settle(NAudioPlayer player, Pretend output)
    {
        await Task.Delay(20);
        for (var waited = Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromSeconds(60) && player.ZeroAt() is null;) // long on a busy machine
        {
            output.Run(0.01);
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task WhatTheRoomsAreTold_IsWhatIsHeard()
    {
        string one = Song("one", 40), two = Song("two", 5);
        var (player, opened) = Make();
        using var _ = player;
        await player.PlayAsync(one);
        opened[0].Run(1);
        Assert.Null(player.ZeroAt()); // not asked to be exact

        player.SetExact(true); // a new output, so the count starts with it
        Assert.Equal(2, opened.Count);
        opened[1].Run(1);
        Agrees(player, opened[1], one);

        player.Seek(TimeSpan.FromSeconds(33));
        await Settle(player, opened[1]);
        opened[1].Run(0.5);
        Agrees(player, opened[1], one);
        Assert.InRange(opened[1].SongFrame / (double)Rate, 33.0, 34);

        player.Pause();
        Assert.Null(player.ZeroAt());
        player.Resume();
        opened[1].Run(0.3);
        Agrees(player, opened[1], one);

        player.UseDevice("other", 1);
        opened[2].Run(0.3);
        Agrees(player, opened[2], one);

        await player.PreloadAsync(two, 1, TimeSpan.Zero);
        opened[2].Run(40 - 0.1 - opened[2].SongFrame / (double)Rate);
        Assert.Equal(two, player.ZeroAt()!.Value.Uri); // told before it is heard
        var start = player.ZeroAt()!.Value.At;
        Assert.InRange(Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), start).TotalSeconds, 0.07, 0.11);
        opened[2].Run(1);
        Agrees(player, opened[2], two);
    }

    [Fact]
    public async Task ASongThatWasJumpedIn_IsPutRight_WhenTheRoomsStart()
    {
        var song = Song("one", 40);
        var (player, opened) = Make();
        using var _ = player;
        await player.PlayAsync(song);
        player.Seek(TimeSpan.FromSeconds(30));
        await Task.Delay(300);
        opened[0].Run(0.3);
        player.SetExact(true);
        await Settle(player, opened[1]);
        opened[1].Run(0.5);
        Agrees(player, opened[1], song);
        Assert.InRange(opened[1].SongFrame / (double)Rate, 30, 31.5);
    }

    [Fact]
    public async Task ASongFromAServer_IsRightAfterALateJump()
    {
        var bytes = File.ReadAllBytes(Song("served", 240));
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var url = $"http://localhost:{((System.Net.IPEndPoint)probe.LocalEndpoint).Port}/";
        probe.Stop();
        using var server = new System.Net.HttpListener();
        server.Prefixes.Add(url);
        server.Start();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
                try
                {
                    var ctx = await server.GetContextAsync();
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            ctx.Response.ContentType = "audio/wav";
                            ctx.Response.ContentLength64 = bytes.Length;
                            await ctx.Response.OutputStream.WriteAsync(bytes);
                            ctx.Response.Close();
                        }
                        catch (Exception) { } // the reader hung up
                    });
                }
                catch (Exception) { } // stopped
        });
        var (player, opened) = Make();
        using var _p = player;
        await player.PlayAsync(url + "served.wav");
        player.SetExact(true);
        opened[^1].Run(0.5);
        var asked = Stopwatch.StartNew();
        player.Seek(TimeSpan.FromSeconds(220));
        await Settle(player, opened[^1]);
        output.WriteLine($"jump to 220 s took {asked.ElapsedMilliseconds} ms");
        opened[^1].Run(0.5);
        Agrees(player, opened[^1], url + "served.wav");
        Assert.InRange(opened[^1].SongFrame / (double)Rate, 220, 230);
        server.Stop();
    }

    [Fact]
    public async Task SeekingPastTheEnd_DoesNotStartOver()
    {
        var song = Song("one", 5);
        var (player, opened) = Make();
        using var _ = player;
        await player.PlayAsync(song);
        player.SetExact(true);
        player.Seek(TimeSpan.FromSeconds(60));
        await Task.Delay(500);
        Assert.InRange(player.Position.TotalSeconds, 4.8, 5);
    }

    [Fact]
    public void TheRoomsHear_WhenSomethingChanges_AndNowAndThen()
    {
        var pacer = new RoomPacer();
        Assert.Equal((true, 1000.0), pacer.Look("a", 1000, 0));
        Assert.False(pacer.Look("a", 1003, 100).Tell);
        Assert.False(pacer.Look("a", 1300, 200).Tell); // one odd reading
        Assert.False(pacer.Look("a", 1002, 300).Tell);
        Assert.True(pacer.Look("a", 1002, 5000).Tell); // every five seconds anyway
        Assert.Equal((true, 1500.0), pacer.Look("b", 1500, 5100)); // another song
        Assert.Equal((true, (double?)null), pacer.Look("b", null, 5200)); // paused
        Assert.False(pacer.Look("b", null, 5300).Tell);
        Assert.Equal((true, 1700.0), pacer.Look("b", 1700, 5400)); // on again
        Assert.False(pacer.Look("b", 1730, 5500).Tell);
        Assert.Equal((true, 1730.0), pacer.Look("b", 1730, 5700)); // it stays moved
        pacer.Again();
        Assert.True(pacer.Look("b", 1730, 5800).Tell);
    }

    [Fact]
    public void Messages_HaveTheAgreedShape()
    {
        var song = new FlickSong("s1", null, "One", "A", "B", 200);
        var playing = Rooms.Play("r", 3, new RoomScene(song, 1000, TimeSpan.Zero, song with { Title = "Two" }, 201000), -40);
        Assert.Equal("""{"type":"room-play","v":1,"id":"r","seq":3,"playing":true,"song":{"title":"One","artist":"A","album":"B","durationSec":200,"trackId":"s1"},"zeroAtMs":960,"next":{"title":"Two","artist":"A","album":"B","durationSec":200,"trackId":"s1"},"nextZeroAtMs":200960}""",
            playing.ToJsonString());
        var paused = Rooms.Play("r", 4, new RoomScene(song, null, TimeSpan.FromSeconds(12)), 0);
        Assert.Equal((false, 12000L, null), ((bool)paused["playing"]!, (long)paused["positionMs"]!, paused["zeroAtMs"]));
        Assert.Null(Rooms.ReadRequest(new JsonObject { ["action"] = "seek" }));
        Assert.Equal(new RoomRequest("seek", TimeSpan.FromSeconds(3)), Rooms.ReadRequest(new JsonObject { ["action"] = "seek", ["positionMs"] = 3000.0 }));
        Assert.Null(Rooms.ReadState(new JsonObject { ["state"] = "dancing" }));
    }

    [Fact]
    public async Task Plain_LeavesOutTheCrossfade()
    {
        var player = new Fades();
        var playback = new PlaybackController(player) { CrossfadeSeconds = 5 };
        Track Make(string id) => new() { Id = id, Title = id, Artist = id, Album = id, Source = TrackSource.Local, PlaybackUri = id, Duration = TimeSpan.FromMinutes(3) };
        await playback.PlayFromAsync([Make("a"), Make("b")], 0);
        Assert.Equal(TimeSpan.FromSeconds(5), player.Fade);
        playback.Plain = true;
        Assert.Equal(("a", TimeSpan.Zero), (playback.PlayingUri, player.Fade));
        playback.NotifyAdvanced("b");
        Assert.Equal("b", playback.PlayingUri);
        playback.Plain = false;
        Assert.Equal(5, playback.CrossfadeSeconds);
    }

    private sealed class Fades : IAudioPlayer
    {
        public TimeSpan Fade;
        public Task<bool> PlayAsync(string uri, float gain = 1) => Task.FromResult(true);
        public Task PreloadAsync(string? uri, float gain, TimeSpan fade, Cue? cue = null)
        {
            Fade = fade;
            return Task.CompletedTask;
        }
        public void SetCurrentGain(float gain) { }
        public event Action<string>? Advanced { add { } remove { } }
        public event Action? Ended { add { } remove { } }
        public float FadeLevel { get; set; }
        public void Pause() { }
        public void Resume() { }
        public void Stop() { }
        public void Seek(TimeSpan position) { }
        public TimeSpan Position => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.Zero;
        public float Volume { get; set; }
        public void Dispose() { }
    }
}
