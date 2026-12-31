using DiscusDesktop.App;
using DiscusDesktop.Core;
using Xunit.Abstractions;

namespace DiscusDesktop.Tests;

/// <summary>Three minutes of a synthetic loud song through the real tap and analyser: kicks twice a second over a steady bass,
/// handed over in the 150 ms blocks the sound card asks for, analysed 30 times a second.</summary>
public class BeatTests(ITestOutputHelper output)
{
    private const int Rate = 44100, Block = 6615, Seconds = 180;

    private static double Sample(long n, Random noise, bool kicks)
    {
        var t = n / (double)Rate;
        var sinceKick = t % 0.5;
        var kick = (kicks ? 0.45 : 0) * Math.Exp(-sinceKick * 22) * Math.Sin(2 * Math.PI * 60 * sinceKick);
        return 0.45 * Math.Sin(2 * Math.PI * 55 * t) + 0.15 * Math.Sin(2 * Math.PI * 440 * t) + kick + 0.05 * (noise.NextDouble() - 0.5);
    }

    private int[] CountBeats(bool kicks = true, double volume = 1)
    {
        var time = 0.0;
        var clock = AudioLevels.Clock;
        AudioLevels.Clock = () => time;
        var analyzer = new SpectrumAnalyzer();
        var noise = new Random(1);
        var buffer = new float[Block * 2];
        var beats = new int[Seconds / 10];
        long fed = 0;
        var last = 0f;
        for (var frame = 0; frame < Seconds * 30; frame++)
        {
            var now = frame / 30.0;
            while (fed / (double)Rate <= now)
            {
                for (var i = 0; i < Block; i++)
                    buffer[i * 2] = buffer[i * 2 + 1] = (float)(volume * Sample(fed + i, noise, kicks));
                time = fed / (double)Rate;
                AudioLevels.Feed(buffer, 0, buffer.Length);
                fed += Block;
            }
            time = now;
            analyzer.Update(1 / 30.0, true);
            if (analyzer.Beat > last)
                beats[(int)(now / 10)]++;
            last = analyzer.Beat;
        }
        AudioLevels.Clock = clock;
        output.WriteLine("beats per 10 s: " + string.Join(" ", beats));
        return beats;
    }

    [Fact]
    public void EveryKickKeepsBumping_ForTheWholeSong()
    {
        var beats = CountBeats();
        Assert.All(beats.Skip(1), n => Assert.InRange(n, 18, 22));
    }

    [Fact]
    public void SteadyBassWithNoKick_DoesNotBump()
    {
        Assert.All(CountBeats(false).Skip(1), n => Assert.InRange(n, 0, 1));
        Assert.All(CountBeats(false, 0.08).Skip(1), n => Assert.InRange(n, 0, 1)); // turned up by the automatic gain
    }

    /// <summary>Plays twenty seconds of the same music at <paramref name="volume"/> and returns the bass level's and the tallest
    /// band's average over the last ten, and the beats counted then.</summary>
    private static (double Bass, double Tallest, int Beats) Loudness(double volume)
    {
        var time = 0.0;
        var clock = AudioLevels.Clock;
        AudioLevels.Clock = () => time;
        var analyzer = new SpectrumAnalyzer();
        var noise = new Random(1);
        var buffer = new float[Block * 2];
        long fed = 0;
        double bass = 0, tallest = 0;
        var beats = 0;
        var last = 0f;
        for (var frame = 0; frame < 20 * 30; frame++)
        {
            var now = frame / 30.0;
            while (fed / (double)Rate <= now)
            {
                for (var i = 0; i < Block; i++)
                    buffer[i * 2] = buffer[i * 2 + 1] = (float)(volume * Sample(fed + i, noise, true));
                time = fed / (double)Rate;
                AudioLevels.Feed(buffer, 0, buffer.Length);
                fed += Block;
            }
            time = now;
            analyzer.Update(1 / 30.0, true);
            if (frame >= 300)
            {
                bass += analyzer.Bass / 300;
                tallest += analyzer.Levels.Max() / 300;
                if (analyzer.Beat > last)
                    beats++;
            }
            last = analyzer.Beat;
        }
        AudioLevels.Clock = clock;
        return (bass, tallest, beats);
    }

    [Fact]
    public void AQuietSong_MovesTheVisualsAboutAsMuchAsALoudOne()
    {
        var loud = Loudness(1);
        var quiet = Loudness(0.08); // 22 dB down
        Assert.InRange(quiet.Bass, loud.Bass * 0.85, loud.Bass * 1.15);
        Assert.InRange(quiet.Tallest, loud.Tallest * 0.85, loud.Tallest * 1.15);
        Assert.InRange(quiet.Beats, 18, 22);
        var silence = Loudness(0);
        Assert.Equal(0, silence.Tallest, 3);
        Assert.Equal(0, silence.Beats);
    }

    [Fact]
    public void SongClock_FillsTheGapsWhilePlaying_AndJumpsWithASeekOrAPause()
    {
        var clock = new SongClock();
        Assert.Equal(10, clock.Read(100, 10, true));
        // the player has not moved on yet: the disc still does, then is pulled a little back
        Assert.InRange(clock.Read(100.05, 10, true), 10.001, 10.05);
        Assert.Equal(90, clock.Read(100.1, 90, true)); // seek forward
        Assert.Equal(5, clock.Read(100.2, 5, true)); // and back
        Assert.Equal(5.3, clock.Read(101, 5.3, false)); // paused: exactly the position
        Assert.Equal(5.3, clock.Read(200, 5.3, false));
        Assert.Equal(20, SongClock.Angle(19, SongClock.CoverDegreesPerSecond), 6);
    }
}