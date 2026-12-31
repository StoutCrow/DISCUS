using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

/// <summary>Sing and practice mode's sound, measured: nothing is played aloud.</summary>
public sealed class PracticeTests : IDisposable
{
    private const int Rate = TrackSlot.Rate;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-practice-" + Guid.NewGuid().ToString("N"));

    public PracticeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); }
        catch (IOException) { } // a slot is still being closed on a worker thread
    }

    private sealed class Made(Func<long, (double Left, double Right)> at) : ISampleProvider
    {
        public long Frames;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            for (var i = 0; i < count; i += 2, Frames++)
                (buffer[offset + i], buffer[offset + i + 1]) = ((float)at(Frames).Left, (float)at(Frames).Right);
            return count;
        }
    }

    private static double Sine(double hz, long frame, double level = 0.4) => level * Math.Sin(2 * Math.PI * hz * frame / Rate);

    private static float[] Read(ISampleProvider from, double seconds, int block = 882)
    {
        var all = new float[(int)(seconds * Rate) * 2];
        for (var at = 0; at < all.Length;)
            at += from.Read(all, at, Math.Min(block, all.Length - at));
        return all;
    }

    /// <summary>How loud one pitch is in a channel (0 left, 1 right), as the height of its wave.</summary>
    private static double Level(float[] sound, double hz, int channel, double from, double to)
    {
        double re = 0, im = 0, sum = 0;
        var (first, last) = ((int)(from * Rate), (int)(to * Rate));
        for (var i = first; i < last; i++)
        {
            var w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i - first) / (last - first));
            re += w * sound[i * 2 + channel] * Math.Cos(2 * Math.PI * hz * i / Rate);
            im += w * sound[i * 2 + channel] * Math.Sin(2 * Math.PI * hz * i / Rate);
            sum += w;
        }
        return 2 * Math.Sqrt(re * re + im * im) / sum;
    }

    /// <summary>The largest jump between two frames that follow each other: a click is one.</summary>
    private static float Step(float[] sound, int from, int to)
    {
        var most = 0f;
        for (var i = Math.Max(1, from); i < to; i++)
            most = Math.Max(most, Math.Abs(sound[i * 2] - sound[i * 2 - 2]));
        return most;
    }

    private string Write(string name, double seconds, Func<long, (double Left, double Right)> at)
    {
        var path = Path.Combine(_dir, name + ".wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2));
        for (var i = 0L; i < (long)(seconds * Rate); i++)
        {
            writer.WriteSample((float)at(i).Left);
            writer.WriteSample((float)at(i).Right);
        }
        return path;
    }

    [Theory]
    [InlineData(1, 1f)]
    [InlineData(-1, 1f)]
    [InlineData(6, 1f)]
    [InlineData(-6, 1f)]
    [InlineData(6, 0.5f)]
    [InlineData(-6, 0.5f)]
    [InlineData(-6, 2f)]
    [InlineData(3, 1.25f)]
    public void TheKeyMoves_AndTheSpeedIsItsOwn(int key, float speed)
    {
        var tone = new Made(i => (Sine(440, i), Sine(440, i)));
        var shift = new KeyShift(new TempoStretch(tone)) { Key = key, Speed = speed };
        Read(shift, 0.5);
        var from = tone.Frames;
        var heard = Read(shift, 4);

        Assert.InRange((tone.Frames - from) / (4.0 * Rate), speed * 0.985, speed * 1.015);
        var rises = Enumerable.Range(1, 4 * Rate - 1).Count(i => heard[(i - 1) * 2] < 0 && heard[i * 2] >= 0) / 4.0;
        Assert.InRange(1200 * Math.Log2(rises / (440 * Math.Pow(2, key / 12.0))), -12, 12); // hundredths of a half tone
        Assert.InRange(heard.Max(), 0.36f, 0.44f);
    }

    [Fact]
    public void AHigherKey_DoesNotFoldHighSoundsBack()
    {
        var shift = new KeyShift(new TempoStretch(new Made(i => (Sine(18000, i), Sine(18000, i))))) { Key = 6 };
        Assert.True(Read(shift, 1).Skip(Rate).Max(Math.Abs) < 0.02); // 25 kHz cannot be played: silence, not a false tone
    }

    [Fact]
    public void TurningKeyAndSpeedOnAndOff_DoesNotClick()
    {
        var tempo = new TempoStretch(new Made(i => (Sine(300, i), Sine(300, i))));
        var shift = new KeyShift(tempo);
        var parts = new List<float>();
        foreach (var (key, speed) in new[] { (0, 1f), (4, 1f), (0, 1f), (0, 0.7f), (0, 1f), (-3, 0.8f), (-2, 0.8f), (0, 1f) })
        {
            (shift.Key, shift.Speed) = (key, speed);
            parts.AddRange(Read(shift, 0.4));
        }
        var most = 2 * Math.PI * 300 / Rate * 0.4 * Math.Pow(2, 4 / 12.0); // the steepest the tone gets
        Assert.InRange(Step([.. parts], 1, parts.Count / 2), 0, most * 1.5);
        Assert.Equal(0, tempo.Ahead + shift.Ahead); // back to plain, nothing is held any more
    }

    [Fact]
    public void WithEverythingOff_NothingIsChanged()
    {
        static Made Source() => new(i => (Sine(311, i) + Sine(5000, i, 0.2), Sine(97, i)));
        var chain = new CenterCut(new KeyShift(new TempoStretch(Source())));
        Assert.Equal(Read(Source(), 2), Read(chain, 2));
    }

    [Fact]
    public void VocalsDown_TakesTheMiddle_AndLeavesTheSidesAndTheBass()
    {
        // a voice in the middle, a guitar on the left, keys on the right, bass in the middle
        var cut = new CenterCut(new Made(i => (Sine(1000, i, 0.3) + Sine(660, i, 0.2) + Sine(60, i, 0.3),
            Sine(1000, i, 0.3) + Sine(1500, i, 0.2) + Sine(60, i, 0.3)))) { On = true, Amount = 1 };
        var heard = Read(cut, 3);
        for (var ch = 0; ch < 2; ch++)
        {
            Assert.InRange(Level(heard, 1000, ch, 1, 3), 0, 0.3 * 0.05);
            Assert.InRange(Level(heard, 60, ch, 1, 3), 0.27, 0.33);
        }
        Assert.InRange(Level(heard, 660, 0, 1, 3), 0.18, 0.22);
        Assert.InRange(Level(heard, 1500, 1, 1, 3), 0.18, 0.22);
        Assert.InRange(Level(heard, 660, 1, 1, 3), 0, 0.01); // the guitar stays on its side, so one speaker still has it
    }

    [Fact]
    public void VocalsDown_GoesByHowMuchIsAsked()
    {
        var cut = new CenterCut(new Made(i => (Sine(1000, i), Sine(1000, i)))) { On = true, Amount = 0.5f };
        Assert.InRange(Level(Read(cut, 2), 1000, 0, 1, 2), 0.19, 0.21);
    }

    [Fact]
    public void TheVocalStage_StartsAndStops_WithoutADipOrAClick()
    {
        static (double Left, double Right) At(long i) => (Sine(300, i), Sine(300, i + 40));
        var cut = new CenterCut(new Made(At));
        var heard = new List<float>(Read(cut, 0.3));
        cut.On = true;
        heard.AddRange(Read(cut, 0.5));
        cut.On = false;
        heard.AddRange(Read(cut, 0.5));
        Assert.Equal(0, cut.Ahead);
        // with nothing taken out it is the song itself, frame for frame, all the way through
        for (var i = 0; i < heard.Count / 2; i++)
            Assert.InRange(heard[i * 2] - At(i).Left, -0.001, 0.001);
    }

    private static float[] Play(GaplessEngine engine, double seconds) => Read(engine, seconds, 8820);

    [Theory]
    [InlineData(2.3, 3.7)]
    [InlineData(0, 1.5)]
    [InlineData(21.013, 22.5)]
    public void APartRepeats_ToTheFrame_WithoutAClick(double from, double to)
    {
        // no two places alike, and nothing that happens to fit the length of the part
        static (double Left, double Right) At(long i) => (Sine(220 + i / (double)Rate, i), Sine(333, i, 0.2));
        var path = Write("song", 26, At);
        var slot = TrackSlot.OpenLoop(path, 1f, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to))!;
        var engine = new GaplessEngine();
        engine.SetCurrent(slot);
        var first = (long)(TimeSpan.FromSeconds(from).TotalSeconds * Rate);
        var length = (int)((long)(TimeSpan.FromSeconds(to).TotalSeconds * Rate) - first);
        var heard = Play(engine, length * 4.5 / Rate);

        for (var round = 0; round < 4; round++)
            for (var i = 0; i < length - TrackSlot.Seam; i += 7)
                Assert.InRange(heard[(round * length + i) * 2] - At(first + i).Left, -0.001, 0.001);
        var inside = Step(heard, 1, length - TrackSlot.Seam);
        for (var round = 1; round <= 4; round++)
            Assert.InRange(Step(heard, round * length - TrackSlot.Seam - 5, round * length + 5), 0, inside * 1.35);
        Assert.NotNull(slot.Loop);
        engine.Clear();
    }

    [Fact]
    public void APart_TakesOverWhereTheSongIs_AndLetsGoAtItsEnd()
    {
        static (double Left, double Right) At(long i) => (Sine(220 + i / (double)Rate, i), 0);
        var path = Write("song", 12, At);
        var (plain, part) = (TrackSlot.Open(path, 1f), TrackSlot.OpenLoop(path, 1f, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4))!);
        var engine = new GaplessEngine();
        engine.SetCurrent(plain);
        Play(engine, 3);
        Assert.True(engine.Repeat(plain, part));
        var heard = Play(engine, 1.5); // 3 to 4, then 2 to 2.5
        for (var i = 0; i < Rate - TrackSlot.Seam; i += 5)
            Assert.InRange(heard[i * 2] - At(3 * Rate + i).Left, -0.001, 0.001);
        Assert.InRange(part.Elapsed.TotalSeconds, 2.49, 2.51);
        Assert.False(engine.Repeat(plain, part)); // that one is not on any more

        part.Release();
        Assert.Null(part.Loop);
        heard = Play(engine, 4);
        for (var i = 0; i < 4 * Rate; i += 5)
            Assert.InRange(heard[i * 2] - At(5 * Rate / 2 + i).Left, -0.001, 0.001);
        engine.Clear();
    }

    [Fact]
    public void GoingToTheVeryEndOfAPart_StillRepeats()
    {
        var path = Write("song", 5, i => (Sine(220, i), 0));
        using var slot = TrackSlot.OpenLoop(path, 0.5f, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2))!;
        Assert.True(slot.GoTo(2 * Rate - 10));
        Assert.False(slot.GoTo(2 * Rate));
        Assert.False(slot.GoTo(Rate - 1));
        var heard = new float[Rate];
        Assert.Equal(heard.Length, slot.Read(heard, 0, heard.Length));
        Assert.NotNull(slot.Loop);
        Assert.InRange(slot.Elapsed.TotalSeconds, 1.49, 1.51);
        Assert.InRange(heard.Max(), 0.19f, 0.21f); // even volume is applied once
    }

    [Fact]
    public void APartPastTheEnd_IsNoPart_AndOneOverTheEndIsShortened()
    {
        var path = Write("song", 5, i => (Sine(220, i), 0));
        Assert.Null(TrackSlot.OpenLoop(path, 1f, TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(9)));
        using var slot = TrackSlot.OpenLoop(path, 1f, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(9))!;
        Assert.InRange(slot.Loop!.Value.To.TotalSeconds, 4.99, 5.01);
    }

    [Fact]
    public void ARepeatedPart_SlowAndInAnotherKey_DoesNotClick()
    {
        var path = Write("song", 8, i => (Sine(300, i), Sine(300, i)));
        var engine = new GaplessEngine();
        engine.SetCurrent(TrackSlot.OpenLoop(path, 1f, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3.0017))!);
        var chain = new CenterCut(new KeyShift(new TempoStretch(engine)) { Key = -3, Speed = 0.6f }) { On = true };
        Assert.InRange(Step(Read(chain, 8), Rate / 5, 8 * Rate), 0, 2 * Math.PI * 300 / Rate * 0.4 * 1.4);
        engine.Clear();
    }

    [Theory]
    [InlineData(0, 1f)]
    [InlineData(0, 0.6f)]
    [InlineData(4, 1f)]
    [InlineData(-5, 0.75f)]
    public void WhatIsReadAhead_IsKnown_SoTheWordsStayWithTheVoice(int key, float speed)
    {
        // a burst every half second: when one comes out, the place in the song must be that of a burst
        var made = new Made(i => i % (Rate / 2) < 600 ? (Sine(900, i), Sine(900, i)) : (0, 0));
        var tempo = new TempoStretch(made);
        var shift = new KeyShift(tempo) { Key = key, Speed = speed };
        var cut = new CenterCut(shift) { On = true };
        var block = new float[128];
        var (last, off) = (0L, new List<double>());
        for (var i = 0L; i < 6 * Rate; i += 64)
        {
            cut.Read(block, 0, block.Length);
            if (block.Max() < 0.15 || i - last < Rate / 5)
                continue;
            last = i;
            var at = (made.Frames - tempo.Ahead - shift.Ahead * tempo.Speed - cut.Ahead * speed) / Rate;
            off.Add(at - Math.Round(at * 2) / 2);
        }
        Assert.True(off.Count >= 6, $"{off.Count} bursts");
        Assert.All(off, o => Assert.InRange(o, -0.03, 0.03));
    }

    /// <summary>An output that is read by hand.</summary>
    private sealed class Silent : IWavePlayer
    {
        private IWaveProvider? _source;
        public NAudio.Wave.PlaybackState PlaybackState { get; private set; }
        public float Volume { get; set; }
        public WaveFormat OutputWaveFormat => _source!.WaveFormat;
        public event EventHandler<StoppedEventArgs>? PlaybackStopped { add { } remove { } }
        public void Init(IWaveProvider source) => _source = source;
        public void Play() => PlaybackState = NAudio.Wave.PlaybackState.Playing;
        public void Pause() => PlaybackState = NAudio.Wave.PlaybackState.Paused;
        public void Stop() => PlaybackState = NAudio.Wave.PlaybackState.Stopped;
        public void Dispose() => Stop();

        public float[] Hear(double seconds)
        {
            var bytes = new byte[(int)(seconds * Rate) * 8];
            for (var at = 0; at < bytes.Length;)
                at += _source!.Read(bytes, at, Math.Min(7056, bytes.Length - at));
            var sound = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, sound, 0, bytes.Length);
            return sound;
        }
    }

    [Fact]
    public async Task MovingInsideAPart_KeepsIt_AndMovingOutEndsIt()
    {
        static (double Left, double Right) At(long i) => (Sine(220 + i / (double)Rate, i), Sine(333, i, 0.2));
        var output = new Silent();
        using var player = new NAudioPlayer { OpenOutput = _ => new SoundOutput(output, _ => { }) };
        async Task Go(double to)
        {
            player.Seek(TimeSpan.FromSeconds(to));
            await Task.Delay(400); // a worker thread does it
        }
        await player.PlayAsync(Write("song", 15, At));
        player.Practice = true;
        output.Hear(1);
        Assert.True(await player.RepeatAsync(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(6)));
        output.Hear(0.5);
        Assert.InRange(player.Position.TotalSeconds, 4.3, 4.6);

        await Go(5.5);
        output.Hear(0.3);
        Assert.NotNull(player.Loop);
        Assert.InRange(player.Position.TotalSeconds, 5.7, 5.9);
        output.Hear(0.4);
        Assert.InRange(player.Position.TotalSeconds, 4.1, 4.3); // over the end, and round again

        await Go(10);
        Assert.Null(player.Loop);
        output.Hear(1);
        Assert.InRange(player.Position.TotalSeconds, 10.8, 11.2);

        // all off again: the song itself, wherever it is now
        player.Practice = false;
        output.Hear(0.5);
        await Go(2);
        var heard = output.Hear(1);
        Assert.InRange(Enumerable.Range(0, Rate / 2).Max(i => Math.Abs(heard[i * 2])), 0.39f, 0.41f);
        Assert.InRange(player.Position.TotalSeconds, 2.8, 3.2);
    }

    [Fact]
    public async Task APartOfAStream_IsRepeatedFromMemory()
    {
        var bytes = await File.ReadAllBytesAsync(Write("song", 6, i => (Sine(220 + i / (double)Rate, i), 0)));
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var serving = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[4096].AsMemory());
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: audio/wav\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
            await stream.WriteAsync(bytes);
        });
        using var slot = TrackSlot.OpenLoop($"http://127.0.0.1:{((System.Net.IPEndPoint)listener.LocalEndpoint).Port}/song.wav", 1f, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3))!;
        await serving;
        listener.Stop(); // the server is gone: the part goes on
        var heard = new float[5 * Rate];
        Assert.Equal(heard.Length, slot.Read(heard, 0, heard.Length));
        for (var i = 0; i < Rate / 2; i += 5)
            Assert.InRange(heard[(2 * Rate + i) * 2] - Sine(220 + (2 * Rate + i) / (double)Rate, 2 * Rate + i), -0.001, 0.001);
    }

    [Fact]
    public void AMonoSong_IsToldFromAStereoOne()
    {
        var mono = Write("mono", 6, i => (Sine(300, i), Sine(300, i)));
        var late = Write("late", 6, i => (Sine(300, i), i < 4 * Rate ? Sine(300, i) : Sine(500, i)));
        Assert.False(StereoCheck.HasSides(mono, default));
        Assert.True(StereoCheck.HasSides(late, default));
    }

    private static Lyrics Sung(bool synced, params (double At, string Text)[] lines) =>
        new([.. lines.Select(l => new LyricLine(TimeSpan.FromSeconds(l.At), l.Text))], synced);

    [Theory]
    [InlineData(0, 9.85, 14.85)]
    [InlineData(12, 9.85, 14.85)]
    [InlineData(14.9, 14.85, 19.85)]
    [InlineData(25, 19.85, 30)]
    public void TheLineBeingSung_IsAPart(double at, double from, double to)
    {
        var line = Practice.LineAt(Sung(true, (10, "one"), (15, "two"), (15, "zwei"), (20, "three")), TimeSpan.FromSeconds(at), TimeSpan.FromSeconds(30))!.Value;
        Assert.Equal(from, line.From.TotalSeconds, 3);
        Assert.Equal(to, line.To.TotalSeconds, 3);
    }

    [Fact]
    public void AfterTheLastLine_OrWithoutTimes_ThereIsNoLine()
    {
        Assert.Null(Practice.LineAt(Sung(true, (10, "one")), TimeSpan.FromSeconds(31), TimeSpan.FromSeconds(30)));
        Assert.Null(Practice.LineAt(Sung(false, (10, "one")), default, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void APart_IsNeverTooShortOrTooLong()
    {
        static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
        Assert.Equal((S(5), S(6)), Practice.Fit(S(5), S(5.2), S(100)));
        Assert.Equal((S(0), S(3)), Practice.Fit(S(-1), S(3), S(100)));
        Assert.Equal((S(0), S(300)), Practice.Fit(S(0), S(900), S(1000)));
        Assert.Null(Practice.Fit(S(5), S(4), S(100)));
        Assert.Null(Practice.Fit(S(99.5), S(101), S(100)));
    }
}
