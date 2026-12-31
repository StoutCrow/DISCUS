using DiscusDesktop.App;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

/// <summary>The Ogg Opus decoder (OpusWaveStream, Concentus) and the player path that uses it: duration, samples, seeking, end of file,
/// dispose, gapless, crossfade, ReplayGain and the equaliser all see the same 44.1 kHz stereo float stream as for other formats.</summary>
public class OpusDecoderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-opusdec-" + Guid.NewGuid().ToString("N"));
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Assets", "tone.opus");
    // Optional: set DISCUS_REAL_OPUS to a real downloaded .opus file to run the real-file test; it is skipped otherwise.
    private static readonly string RealFile = Environment.GetEnvironmentVariable("DISCUS_REAL_OPUS") ?? "";

    public OpusDecoderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        // the engine disposes dropped tracks on a worker thread, so give it a moment before the folder goes
        for (var i = 0; i < 30; i++)
        {
            try
            {
                Directory.Delete(_dir, true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private string Copy(string name = "tone.opus")
    {
        var p = Path.Combine(_dir, name);
        File.Copy(Fixture, p, true);
        return p;
    }

    private static double Rms(byte[] pcm, int count)
    {
        double sum = 0;
        var n = count / 2;
        for (var i = 0; i < n; i++)
        {
            double s = BitConverter.ToInt16(pcm, i * 2);
            sum += s * s;
        }
        return n == 0 ? 0 : Math.Sqrt(sum / n);
    }

    private static int ReadAll(WaveStream s, out double rms)
    {
        var buf = new byte[48000 * 4];
        var total = 0;
        double sumSq = 0;
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            var r = Rms(buf, n);
            sumSq += r * r * (n / 2);
            total += n;
        }
        rms = total == 0 ? 0 : Math.Sqrt(sumSq / (total / 2));
        return total;
    }

    [Fact]
    public void Duration_IsAboutFourSeconds_AndFormatIs48kStereo16()
    {
        using var s = new OpusWaveStream(Copy());
        Assert.InRange(s.TotalTime.TotalSeconds, 3.9, 4.1);
        Assert.Equal(48000, s.WaveFormat.SampleRate);
        Assert.Equal(2, s.WaveFormat.Channels);
        Assert.Equal(16, s.WaveFormat.BitsPerSample);
        Assert.Equal(0, s.Position);
    }

    [Fact]
    public void Samples_AreNotSilent_AndMatchTheLength()
    {
        using var s = new OpusWaveStream(Copy());
        var total = ReadAll(s, out var rms);
        Assert.InRange(rms, 500, 20000);
        Assert.InRange((double)total / s.Length, 0.95, 1.05);
    }

    [Fact]
    public void EndOfFile_KeepsReturningZero()
    {
        using var s = new OpusWaveStream(Copy());
        ReadAll(s, out _);
        var buf = new byte[4096];
        Assert.Equal(0, s.Read(buf, 0, buf.Length));
        Assert.Equal(0, s.Read(buf, 0, buf.Length));
    }

    [Fact]
    public void Seeking_MovesThePosition_AndStillDecodes()
    {
        using var s = new OpusWaveStream(Copy());
        s.CurrentTime = TimeSpan.FromSeconds(2);
        Assert.InRange(s.CurrentTime.TotalSeconds, 1.99, 2.01);
        var buf = new byte[48000 * 4];
        var n = s.Read(buf, 0, buf.Length);
        Assert.True(n > 0);
        Assert.InRange(Rms(buf, n), 500, 20000);
        Assert.InRange(s.CurrentTime.TotalSeconds, 2.9, 3.1);
        s.CurrentTime = TimeSpan.FromSeconds(3.9);
        var rest = ReadAll(s, out _);
        Assert.InRange(rest, 1, 48000 * 4 / 2);
        s.CurrentTime = TimeSpan.Zero;
        var again = ReadAll(s, out _);
        Assert.True(again > s.Length * 0.9, $"read {again} of {s.Length} after seeking back to 0"); // back to the start plays it all again
        s.Position = long.MaxValue; // past the end clamps to the end
        Assert.Equal(0, s.Read(buf, 0, buf.Length));
    }

    [Fact]
    public void Dispose_ReleasesTheFile()
    {
        var p = Copy("release.opus");
        new OpusWaveStream(p).Dispose();
        File.Delete(p);
        Assert.False(File.Exists(p));
    }

    [Fact]
    public void NotAnOpusFile_Throws()
    {
        var p = Path.Combine(_dir, "bad.opus");
        File.WriteAllBytes(p, new byte[2000]);
        Assert.ThrowsAny<Exception>(() => new OpusWaveStream(p).Dispose());
    }

    [Fact]
    public void TrackSlot_GivesFloatStereo44k_WithReplayGainApplied()
    {
        using var full = TrackSlot.Open(Copy("a.opus"), 1f);
        using var half = TrackSlot.Open(Copy("b.opus"), 0.5f);
        Assert.InRange(full.Reader.TotalTime.TotalSeconds, 3.9, 4.1);
        var a = new float[44100 * 2];
        var b = new float[44100 * 2];
        Assert.Equal(a.Length, full.Read(a, 0, a.Length));
        Assert.Equal(b.Length, half.Read(b, 0, b.Length));
        var peakA = a.Skip(2000).Max(Math.Abs);
        var peakB = b.Skip(2000).Max(Math.Abs);
        Assert.InRange(peakA, 0.05, 1f);
        Assert.InRange(peakB / peakA, 0.45, 0.55);
    }

    private static (int Samples, bool Advanced, int LongestSilence) Run(GaplessEngine e, int maxSamples)
    {
        var advanced = false;
        e.Advanced += _ => advanced = true;
        var buf = new float[4096];
        var total = 0;
        var silence = 0;
        var longest = 0;
        var ended = false;
        e.Ended += () => ended = true;
        while (!ended && total < maxSamples)
        {
            e.Read(buf, 0, buf.Length);
            for (var i = 0; i < buf.Length && !ended; i += 2)
            {
                if (Math.Abs(buf[i]) < 1e-4f && Math.Abs(buf[i + 1]) < 1e-4f)
                    longest = Math.Max(longest, ++silence);
                else
                    silence = 0;
            }
            total += buf.Length;
        }
        return (total, advanced, longest);
    }

    [Fact]
    public void Gapless_PlaysTwoOpusTracksBackToBack()
    {
        var e = new GaplessEngine();
        e.SetCurrent(TrackSlot.Open(Copy("g1.opus"), 1f));
        e.SetNext(TrackSlot.Open(Copy("g2.opus"), 1f), TimeSpan.Zero);
        var (samples, advanced, longest) = Run(e, 44100 * 2 * 12);
        Assert.True(advanced);
        Assert.InRange(samples, 44100 * 2 * 7.8, 44100 * 2 * 9.5);
        Assert.True(longest < 2000, $"gap of {longest} silent frames"); // a sine has short zero crossings only
    }

    [Fact]
    public void Crossfade_OverlapsTheTracks()
    {
        var e = new GaplessEngine();
        e.SetCurrent(TrackSlot.Open(Copy("c1.opus"), 1f));
        e.SetNext(TrackSlot.Open(Copy("c2.opus"), 1f), TimeSpan.FromSeconds(1));
        var (samples, advanced, _) = Run(e, 44100 * 2 * 12);
        Assert.True(advanced);
        Assert.InRange(samples, 44100 * 2 * 6.8, 44100 * 2 * 8.6); // about 8 s minus the 1 s overlap, plus buffer padding
    }

    [Fact]
    public void Equalizer_PassesTheOpusStreamThrough_FlatAndShaped()
    {
        var e = new GaplessEngine();
        e.SetCurrent(TrackSlot.Open(Copy("e1.opus"), 1f));
        var eq = new Equalizer(e);
        var buf = new float[44100 * 2];
        Assert.Equal(buf.Length, eq.Read(buf, 0, buf.Length));
        var flatPeak = buf.Skip(2000).Max(Math.Abs);
        eq.Set(true, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Assert.Equal(buf.Length, eq.Read(buf, 0, buf.Length));
        eq.Set(true, [0, 0, 0, 0, 12, 0, 0, 0, 0, 0]);
        Assert.Equal(buf.Length, eq.Read(buf, 0, buf.Length));
        Assert.True(flatPeak > 0.05f);
        Assert.True(buf.Skip(2000).Max(Math.Abs) <= 1f);
    }

    [Fact]
    public void RealYouTubeOpus_Decodes_Seeks_AndEnds()
    {
        if (!File.Exists(RealFile))
            return; // only on the machine that downloaded it
        using var s = new OpusWaveStream(RealFile);
        Assert.InRange(s.TotalTime.TotalSeconds, 429.0, 430.0);
        var buf = new byte[48000 * 4];
        s.CurrentTime = TimeSpan.FromSeconds(s.TotalTime.TotalSeconds / 2);
        Assert.InRange(s.CurrentTime.TotalSeconds, 214.0, 215.5);
        var n = s.Read(buf, 0, buf.Length);
        Assert.Equal(buf.Length, n);
        Assert.True(Rms(buf, n) > 100);
        s.CurrentTime = s.TotalTime - TimeSpan.FromSeconds(1);
        var rest = ReadAll(s, out _);
        Assert.InRange(rest, 48000 * 4 * 0.5, 48000 * 4 * 1.5);
        Assert.Equal(0, s.Read(buf, 0, buf.Length));
    }
}



