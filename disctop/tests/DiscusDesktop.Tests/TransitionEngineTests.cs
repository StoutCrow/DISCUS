using DiscusDesktop.App;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

/// <summary>The engine read by hand over constant-level files, so no sound device is needed.</summary>
public sealed class TransitionEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-mix-" + Guid.NewGuid().ToString("N"));

    public TransitionEngineTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); }
        catch (IOException) { } // a slot is still being closed on a worker thread
    }

    /// <summary>A file whose every sample is <paramref name="level"/>.</summary>
    private string Tone(string name, float level, double seconds)
    {
        var path = Path.Combine(_dir, name + ".wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(TrackSlot.Rate, 16, 2));
        for (var i = 0; i < (int)(seconds * TrackSlot.Rate) * 2; i++)
            writer.WriteSample(level);
        return path;
    }

    /// <summary>Reads <paramref name="seconds"/> in blocks of 0.1 s and returns the left channel.</summary>
    private static float[] Read(GaplessEngine engine, double seconds)
    {
        var all = new List<float>();
        var block = new float[TrackSlot.Rate / 5];
        for (var i = 0; i < (int)Math.Round(seconds * 10); i++)
        {
            engine.Read(block, 0, block.Length);
            for (var j = 0; j < block.Length; j += 2)
                all.Add(block[j]);
        }
        return all.ToArray();
    }

    private static float At(float[] samples, double seconds) => samples[(int)(seconds * TrackSlot.Rate)];

    [Fact]
    public void NextSongGivenDuringACrossfade_IsKept()
    {
        var engine = new GaplessEngine();
        var advanced = new List<string>();
        engine.Advanced += advanced.Add;
        var (a, b, c) = (Tone("a", 0.2f, 3), Tone("b", 0.4f, 3), Tone("c", 0.6f, 3));
        engine.SetCurrent(TrackSlot.Open(a, 1));
        engine.SetNext(TrackSlot.Open(b, 1), TimeSpan.FromSeconds(1));
        Read(engine, 2.5); // inside the fade from a to b
        engine.SetNext(TrackSlot.Open(c, 1), TimeSpan.FromSeconds(1));
        Read(engine, 3);

        Assert.Equal([b, c], advanced);
    }

    [Fact]
    public void Cue_LeavesAtTheOutPoint_AndEntersAtTheInPoint()
    {
        var engine = new GaplessEngine();
        var advanced = new List<string>();
        engine.Advanced += advanced.Add;
        var a = Tone("a", 0.2f, 10);
        // b is loud only from 4 s on: hearing it proves the in point was used
        var b = Path.Combine(_dir, "b.wav");
        using (var writer = new WaveFileWriter(b, new WaveFormat(TrackSlot.Rate, 16, 2)))
            for (var i = 0; i < 10 * TrackSlot.Rate * 2; i++)
                writer.WriteSample(i < 4 * TrackSlot.Rate * 2 ? 0f : 0.6f);
        engine.SetCurrent(TrackSlot.Open(a, 1));
        engine.SetNext(TrackSlot.Open(b, 1, TimeSpan.FromSeconds(4)), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));

        var heard = Read(engine, 4);

        Assert.Equal(0.2f, At(heard, 1.9), 2);
        Assert.Equal(0.6f, At(heard, 3.5), 2);
        Assert.Equal([b], advanced);
    }

    [Fact]
    public void Cue_WithNoOverlap_Cuts()
    {
        var engine = new GaplessEngine();
        var (a, b) = (Tone("a", 0.2f, 10), Tone("b", 0.6f, 10));
        engine.SetCurrent(TrackSlot.Open(a, 1));
        engine.SetNext(TrackSlot.Open(b, 1), TimeSpan.Zero, TimeSpan.FromSeconds(2));

        var heard = Read(engine, 3);

        Assert.Equal(0.2f, At(heard, 1.95), 2);
        Assert.Equal(0.6f, At(heard, 2.05), 2);
    }

    [Fact]
    public void Cue_AlreadyWellPassed_WaitsForTheEndOfTheSong()
    {
        var engine = new GaplessEngine();
        var advanced = new List<string>();
        engine.Advanced += advanced.Add;
        var (a, b) = (Tone("a", 0.2f, 6), Tone("b", 0.6f, 6));
        engine.SetCurrent(TrackSlot.Open(a, 1, TimeSpan.FromSeconds(4))); // as after a seek
        engine.SetNext(TrackSlot.Open(b, 1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        var heard = Read(engine, 1);
        Assert.Empty(advanced);
        Assert.Equal(0.2f, At(heard, 0.5), 2);
        Read(engine, 2);
        Assert.Equal([b], advanced);
    }
}
