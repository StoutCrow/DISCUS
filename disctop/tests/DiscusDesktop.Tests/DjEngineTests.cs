using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;
using Cue = DiscusDesktop.Core.Cue;

namespace DiscusDesktop.Tests;

/// <summary>An Auto DJ blend as the real engine plays it, read by hand, so no sound device is needed.</summary>
public sealed class DjEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-dj-" + Guid.NewGuid().ToString("N"));

    public DjEngineTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); }
        catch (IOException) { } // a slot is still being closed on a worker thread
    }

    private string Write(string name, float[] mono)
    {
        var path = Path.Combine(_dir, name + ".wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(TrackSlot.Rate, 16, 2));
        foreach (var v in mono)
        {
            writer.WriteSample(v);
            writer.WriteSample(v);
        }
        return path;
    }

    /// <summary>A short burst on every beat.</summary>
    private static float[] Clicks(double bpm, double seconds, double lead)
    {
        var sound = new float[(int)(seconds * TrackSlot.Rate)];
        for (var at = lead; at < seconds - 0.1; at += 60 / bpm)
            for (var i = 0; i < 1500; i++)
                sound[(int)(at * TrackSlot.Rate) + i] = (float)(0.8 * Math.Exp(-i / 300.0) * Math.Sin(2 * Math.PI * 900 * i / TrackSlot.Rate));
        return sound;
    }

    private static List<double> Heard(float[] mono, double from, double to, float level)
    {
        var times = new List<double>();
        for (var i = (int)(from * TrackSlot.Rate); i < (int)(to * TrackSlot.Rate); i++)
            if (Math.Abs(mono[i]) > level)
            {
                times.Add((double)i / TrackSlot.Rate);
                i += TrackSlot.Rate / 5;
            }
        return times;
    }

    private static float[] Play(string a, float gainA, string b, float gainB, DjBlend blend, double seconds)
    {
        var engine = new GaplessEngine();
        engine.SetCurrent(TrackSlot.Open(a, gainA));
        engine.SetNext(TrackSlot.Open(b, gainB, blend.Cue.InAt), blend.Fade, blend.Cue.OutAt, blend.Cue.Speed);
        var all = new List<float>();
        var block = new float[TrackSlot.Rate / 5];
        while (all.Count < seconds * TrackSlot.Rate)
        {
            engine.Read(block, 0, block.Length);
            for (var j = 0; j < block.Length; j += 2)
                all.Add(block[j]);
        }
        return all.ToArray();
    }

    [Theory]
    [InlineData(120, 125)]
    [InlineData(126, 121.5)]
    [InlineData(140, 70)]
    public void TheBeatsOfBothSongs_LandTogether_ThroughTheOverlap(double bpmA, double bpmB)
    {
        var (soundA, soundB) = (Clicks(bpmA, 45, 0.31), Clicks(bpmB, 45, 0.77));
        var (a, b) = (Write("a", soundA), Write("b", soundB));
        var (heardA, heardB) = (DjSound.Of(soundA, TrackSlot.Rate), DjSound.Of(soundB, TrackSlot.Rate));
        var blend = DjBlend.Plan(heardA, heardB, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(45), 0);
        Assert.True(blend.Beats >= 8);

        // the same blend twice, each time with one song silent, to hear where the other one's beats fall
        var from = blend.Cue.OutAt.TotalSeconds;
        var (first, second) = (Play(a, 1, b, 0, blend, 46), Play(a, 0, b, 1, blend, 46));
        var beatsA = Heard(first, from + 0.3, from + blend.Fade.TotalSeconds * 0.8, 0.08f);
        var beatsB = Heard(second, from + 1.5, from + blend.Fade.TotalSeconds * 0.8, 0.08f);

        Assert.True(beatsB.Count >= 3, $"{beatsB.Count} beats heard");
        var apart = beatsB.Select(t => beatsA.Min(u => Math.Abs(u - t))).ToList();
        Assert.True(apart.Max() < 0.03, "ms apart: " + string.Join(", ", apart.Select(d => (d * 1000).ToString("0"))));
    }

    [Fact]
    public void TheFirstSong_DoesNotDip_WhenItsSpeedChanges()
    {
        var steady = Enumerable.Range(0, 20 * TrackSlot.Rate).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 441 * i / TrackSlot.Rate))).ToArray();
        var (a, b) = (Write("a", steady), Write("b", new float[20 * TrackSlot.Rate]));
        var blend = new DjBlend(new Cue(TimeSpan.FromSeconds(5), TimeSpan.Zero, 1.05), TimeSpan.FromSeconds(8), 16);
        var heard = Play(a, 1, b, 1, blend, 8);
        // the loudest sample of every 10 ms around the change
        for (var at = 4.95; at < 5.2; at += 0.01)
            Assert.InRange(heard.Skip((int)(at * TrackSlot.Rate)).Take(441).Max(), 0.44f, 0.52f);
    }

    [Fact]
    public async Task Playback_AsksForABlend_WhereThereIsNoTransition()
    {
        static Track T(string id) => new() { Id = id, Title = id, Artist = id, Source = TrackSource.Local, PlaybackUri = id, Duration = TimeSpan.FromSeconds(100) };
        var player = new Recorder();
        var blend = new Cue(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(1), 1.02);
        var playback = new PlaybackController(player) { Blend = (_, next) => next.Id == "b" ? (blend, TimeSpan.FromSeconds(8)) : null };

        await playback.PlayFromAsync([T("a"), T("b"), T("c")], 0);
        Assert.Equal(("b", TimeSpan.FromSeconds(8), (Cue?)blend), player.Next);

        await playback.NextAsync();
        Assert.Equal(("c", TimeSpan.Zero, (Cue?)null), player.Next);

        await playback.PlayAtAsync(0);
        player.Position = TimeSpan.FromSeconds(95); // the moment has passed
        playback.TransitionsChanged();
        Assert.Equal(("b", TimeSpan.Zero, (Cue?)null), player.Next);
    }

    private sealed class Recorder : IAudioPlayer
    {
        public (string? Uri, TimeSpan Fade, Cue? Cue) Next;
        public Task<bool> PlayAsync(string uri, float gain = 1f) => Task.FromResult(true);
        public Task PreloadAsync(string? uri, float gain, TimeSpan fade, Cue? cue = null)
        {
            Next = (uri, fade, cue);
            return Task.CompletedTask;
        }
        public void SetCurrentGain(float gain) { }
        public event Action<string>? Advanced { add { } remove { } }
        public event Action? Ended { add { } remove { } }
        public float FadeLevel { get; set; }
        public void Pause() { }
        public void Resume() { }
        public void Stop() { }
        public void Seek(TimeSpan position) => Position = position;
        public TimeSpan Position { get; set; }
        public TimeSpan Duration => TimeSpan.FromSeconds(100);
        public float Volume { get; set; }
        public void Dispose() { }
    }
}
