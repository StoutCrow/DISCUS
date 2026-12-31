using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;
using Xunit.Abstractions;

namespace DiscusDesktop.Tests;

/// <summary>Even volume, measured in memory: files are decoded, levelled and read through the player's own chain. No sound device.</summary>
public sealed class LevellingTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-level-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); }
        catch (IOException) { } // a slot is still being closed on a worker thread
    }

    private string Tone(string name, double peak, double seconds = 6)
    {
        var path = Path.Combine(_dir, name + ".wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(TrackSlot.Rate, 16, 2));
        for (var i = 0; i < (int)(seconds * TrackSlot.Rate); i++)
        {
            var s = (float)(peak * Math.Sin(2 * Math.PI * 1000 * i / TrackSlot.Rate));
            writer.WriteSample(s);
            writer.WriteSample(s);
        }
        return path;
    }

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static Track Song(string path, string album, ReplayGainInfo? gain = null) => new()
    {
        Id = Path.GetFileNameWithoutExtension(path), Title = "t", Artist = "x", Album = album, Source = TrackSource.Local, PlaybackUri = path, Gain = gain,
    };

    /// <summary>What comes out of engine, speed and equalizer when the song plays at <paramref name="gain"/>.</summary>
    private static Loudness Played(string path, float gain, float speed = 1, double seconds = 3)
    {
        var engine = new GaplessEngine();
        engine.SetCurrent(TrackSlot.Open(path, gain));
        return Out(engine, speed, seconds);
    }

    private static Loudness Out(GaplessEngine engine, float speed = 1, double seconds = 3)
    {
        var chain = new Equalizer(new TempoStretch(engine) { Speed = speed });
        var meter = new LoudnessMeter(TrackSlot.Rate);
        var block = new float[TrackSlot.Rate / 5];
        for (var i = 0; i < (int)(seconds * 10); i++)
            meter.Add(block, chain.Read(block, 0, block.Length));
        return meter.Result()!;
    }

    private static async Task<Dictionary<string, Loudness>> Measure(params string[] paths)
    {
        var all = new Dictionary<string, Loudness>();
        foreach (var p in paths)
        {
            all[p] = (await LoudnessReader.MeasureAsync(p, default)).Loudness!;
        }
        return all;
    }

    private static (PlaybackController, PlaybackTests.FakePlayer) Controller(Dictionary<string, Loudness> known)
    {
        var player = new PlaybackTests.FakePlayer();
        var c = new PlaybackController(player)
        {
            Measured = t => known.GetValueOrDefault(t.PlaybackUri), TypicalGain = () => -6, GainMode = ReplayGainMode.Auto,
        };
        return (c, player);
    }

    [Fact]
    public void Meter_ReadsAStereoSineAtItsKnownLoudness()
    {
        // EBU Tech 3341 case 1: a stereo 1 kHz sine at -23 dBFS is -23 LUFS
        var r = Played(Tone("ref", Math.Pow(10, -23 / 20.0)), 1);
        Assert.InRange(r.Lufs, -23.15, -22.85);
    }

    [Fact]
    public async Task LoudAndQuietSongs_ComeOutAlike_WithoutClipping()
    {
        var (loud, quiet) = (Tone("loud", 0.9), Tone("quiet", 0.05));
        var (c, player) = Controller(await Measure(loud, quiet));
        foreach (var path in new[] { loud, quiet })
        {
            await c.PlayFromAsync([Song(path, path)], 0);
            foreach (var speed in new[] { 1f, 1.5f })
            {
                var before = Played(path, 1, speed);
                var after = Played(path, player.Gain, speed);
                output.WriteLine($"{Path.GetFileName(path)} {speed}x: {before.Lufs:0.0} -> {after.Lufs:0.0} LUFS, peak {before.Peak:0.00} -> {after.Peak:0.00}");
                Assert.InRange(after.Lufs, -18.5, -17.5);
                Assert.True(after.Peak < 1);
            }
        }
    }

    [Fact]
    public async Task AQuietSongWithAHighPeak_IsNotBoostedPastFullScale()
    {
        var path = Path.Combine(_dir, "spike.wav");
        using (var w = new WaveFileWriter(path, new WaveFormat(TrackSlot.Rate, 16, 2)))
            for (var i = 0; i < TrackSlot.Rate * 4 * 2; i++)
                w.WriteSample(i == 1000 ? 0.9f : 0.02f * (float)Math.Sin(i / 2 * 2 * Math.PI * 1000 / TrackSlot.Rate));
        var (c, player) = Controller(await Measure(path));
        await c.PlayFromAsync([Song(path, "A")], 0);
        Assert.InRange(player.Gain, 1.05f, 1.12f);
        Assert.True(Played(path, player.Gain).Peak <= 1);
    }

    [Fact]
    public async Task AnAlbumInOrder_KeepsItsDifferences_EvenWhenMeasuresArriveLate()
    {
        var (a, b) = (Tone("one", 0.5), Tone("two", 0.125));
        var all = await Measure(a, b);
        var known = new Dictionary<string, Loudness>(); // nothing measured when it starts
        var (c, player) = Controller(known);
        await c.PlayFromAsync([Song(a, "LP"), Song(b, "LP")], 0);
        var first = player.Gain;
        foreach (var (k, v) in all)
            known[k] = v;
        c.GainsChanged();
        Assert.Equal(first, player.Preloads[^1].Gain); // the second song takes over the first one's gain
        await c.NextAsync();
        Assert.Equal(first, player.Gain);

        await c.PlayFromAsync([Song(a, "LP"), Song(b, "LP")], 0); // next time, both are measured
        var (ga, gb) = (player.Gain, player.Preloads[^1].Gain);
        Assert.Equal(ga, gb);
        var (beforeA, beforeB, afterA, afterB) = (Played(a, 1).Lufs, Played(b, 1).Lufs, Played(a, ga).Lufs, Played(b, gb).Lufs);
        output.WriteLine($"album: {beforeA:0.0} / {beforeB:0.0} -> {afterA:0.0} / {afterB:0.0} LUFS");
        Assert.Equal(beforeA - beforeB, afterA - afterB, 1);

        c.Shuffle = true; // shuffled, each is levelled alone
        await c.PlayFromAsync([Song(a, "LP"), Song(b, "LP")], 0);
        Assert.NotEqual(player.Gain, player.Preloads[^1].Gain);
    }

    [Fact]
    public async Task SettingsAppliedAgain_LeaveTheSongPlayingAlone_AndOffIsUntouched()
    {
        var a = Tone("a", 0.5);
        var known = new Dictionary<string, Loudness>();
        var (c, player) = Controller(known);
        await c.PlayFromAsync([Song(a, "A")], 0);
        known[a] = (await Measure(a))[a];
        c.GainMode = ReplayGainMode.Auto;
        c.CrossfadeSeconds = 4;
        Assert.Empty(player.LiveGains);
        c.GainMode = ReplayGainMode.Off;
        Assert.Equal(1f, player.LiveGains[^1]);
        Assert.Equal(Played(a, 1), Played(a, player.LiveGains[^1]));
    }

    [Fact]
    public void Tags_WinOverTheMeasure_AndAnUnknownSongIsTurnedDown()
    {
        var tagged = Song("x", "A", new ReplayGainInfo(-7, -5, 0.9, 0.95));
        Assert.Equal(Math.Pow(10, -7 / 20.0), Levelling.Track(tagged, new Loudness(-30, 0.1, 1), -6), 5);
        Assert.Equal(Math.Pow(10, -5 / 20.0), Levelling.Album([tagged, Song("y", "A")], _ => null, -6), 5);
        Assert.Equal(Math.Pow(10, -6 / 20.0), Levelling.Track(Song("z", "A"), null, -6), 5);
        Assert.Equal(1f, Levelling.Track(Song("z", "A"), null, 4)); // never a guess upwards
    }

    [Fact]
    public async Task ACrossfadeAndACut_StayLevelled_AndTheWaitingSongsGainCanChange()
    {
        var (loud, quiet) = (Tone("loud", 0.9), Tone("quiet", 0.05));
        var known = await Measure(loud, quiet);
        float G(string p) => Levelling.Track(Song(p, p), known[p], -6);
        foreach (var (fade, outAt, speed) in new[] { (2.0, (TimeSpan?)null, 1.0), (2.0, TimeSpan.FromSeconds(3), 1.0), (2.0, TimeSpan.FromSeconds(3), 1.04), (0.0, TimeSpan.FromSeconds(3), 1.0) }) // 1.04: an Auto DJ blend
        {
            var engine = new GaplessEngine();
            engine.SetCurrent(TrackSlot.Open(loud, G(loud)));
            engine.SetNext(TrackSlot.Open(quiet, 1), TimeSpan.FromSeconds(fade), outAt, speed);
            engine.SetNextGain(G(quiet)); // its measure came in while it waited
            var r = Out(engine, 1, 9);
            output.WriteLine($"fade {fade} s, out {outAt?.TotalSeconds}, speed {speed}: {r.Lufs:0.0} LUFS, peak {r.Peak:0.00}");
            Assert.InRange(r.Lufs, -18.8, -16.5); // equal-power overlap of two alike tones adds a little
            Assert.True(r.Peak < 1);
        }
    }

    [Fact]
    public async Task AServerStream_IsMeasured_AndABrokenOneIsNotTakenAsWhole()
    {
        var bytes = File.ReadAllBytes(Tone("served", 0.5));
        var listener = new System.Net.HttpListener();
        var url = $"http://localhost:{FreePort()}/";
        listener.Prefixes.Add(url);
        listener.Start();
        var first = listener; // not the variable: the next server takes it over, and this loop must not serve that one too
        _ = Task.Run(async () =>
        {
            while (first.IsListening)
            {
                try
                {
                    var ctx = await first.GetContextAsync();
                    ctx.Response.ContentType = "audio/wav";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes);
                    ctx.Response.Close();
                }
                catch (Exception) { }
            }
        });
        var (complete, result) = await LoudnessReader.MeasureAsync(url + "stream.wav", default).WaitAsync(TimeSpan.FromSeconds(30));
        listener.Stop();
        Assert.True(complete);
        Assert.InRange(result!.Lufs, -6.4, -5.7);

        listener = new System.Net.HttpListener();
        listener.Prefixes.Add(url);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                    var ctx = await listener.GetContextAsync();
                    ctx.Response.ContentType = "audio/wav";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes.AsMemory(0, bytes.Length / 2));
                    ctx.Response.Abort();
                }
                catch (Exception) { }
            }
        });
        // it ends short, or Media Foundation waits for the rest for good: the app gives up on it after StreamLimit
        var dropping = LoudnessReader.MeasureAsync(url + "dropped.wav", default, TimeSpan.FromSeconds(6));
        await Task.WhenAny(dropping, Task.Delay(8000));
        output.WriteLine($"dropped stream: {(dropping.IsCompleted ? "ended" : "still waiting")}");
        listener.Stop();
        Assert.False(dropping.IsCompleted && (await dropping).Complete);

        var cut = Path.Combine(_dir, "cut.wav");
        File.WriteAllBytes(cut, bytes[..(bytes.Length / 2)]);
        var broken = await LoudnessReader.MeasureAsync(cut, default);
        Assert.True(broken.Complete); // a short file is its own length; files are kept either way
    }

    [Fact]
    public void Cache_RemembersUntilTheFileChanges_AndKnowsItsMiddle()
    {
        var song = Path.Combine(_dir, "a.mp3");
        File.WriteAllText(song, "one");
        var file = Path.Combine(_dir, "loudness.json");
        var cache = new LoudnessCache(file);
        Assert.Equal(Levelling.UnknownDb, cache.TypicalGain());
        cache.Put(song, new Loudness(-10, 0.9, 100));
        cache.Put(LoudnessCache.ServerKey("s", "1"), null);
        cache.Save();
        var again = new LoudnessCache(file);
        Assert.Equal(-10, again.Get(song)!.Lufs);
        Assert.True(again.Has(LoudnessCache.ServerKey("s", "1")));
        Assert.Equal(-8, again.TypicalGain());
        File.WriteAllText(song, "changed");
        Assert.False(again.Has(song));
    }
}
