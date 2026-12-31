using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DiscusDesktop.Tests;

/// <summary>What the studio really hands to the sound output. An output gives the same bytes to fill again and again, seen as
/// floats, so a renderer that is right into a fresh float[] (as an export reads it) can still be wrong here.</summary>
public class RemixSoundTests
{
    private static readonly QueueStore.Entry Song = new("a.wav", "A", null, null, null, 10, true, null, null, null, null, null);

    private static SongAudio Tone(float level, double seconds, double hertz = 440)
    {
        var samples = new short[(int)(seconds * TrackSlot.Rate) * 2];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short)(level * short.MaxValue * (hertz == 0 ? 1 : Math.Sin(i / 2 * 2 * Math.PI * hertz / TrackSlot.Rate)));
        return new SongAudio { Samples = samples, Peaks = [level] };
    }

    private static RemixRenderer Playing(SongAudio audio, params Clip[] clips)
    {
        var renderer = new RemixRenderer();
        renderer.Set(clips, _ => audio);
        return renderer;
    }

    /// <summary>Plays the way WasapiOut does: one byte buffer, used again for every block. <paramref name="before"/> runs ahead of each block.</summary>
    private static float[] Play(ISampleProvider source, int frames = 1024, int blocks = int.MaxValue, Action<int>? before = null)
    {
        var output = new SampleToWaveProvider(source);
        var buffer = new byte[frames * 8];
        var heard = new List<float>();
        for (var b = 0; b < blocks; b++)
        {
            before?.Invoke(b);
            var n = output.Read(buffer, 0, buffer.Length);
            if (n == 0)
                break;
            for (var i = 0; i < n; i += 4)
                heard.Add(BitConverter.ToSingle(buffer, i));
        }
        return [.. heard];
    }

    private static float[] Exported(RemixRenderer renderer)
    {
        var all = new float[60 * TrackSlot.Rate * 2];
        return all[..renderer.Read(all, 0, all.Length)];
    }

    /// <summary>The largest step from one sample to the next on one side.</summary>
    private static float Step(float[] sound) => Enumerable.Range(0, sound.Length - 2).Max(i => Math.Abs(sound[i + 2] - sound[i]));

    [Fact]
    public void Playing_GivesTheSameSoundAsAnExport()
    {
        var audio = Tone(0.3f, 5);
        Clip[] clips = [new(Song, 0, 0, 0, 3), new(Song, 1, 1, 1.5, 2, 0.5, 0.5, 0.5)];

        Assert.Equal(Exported(Playing(audio, clips)), Play(Playing(audio, clips)));
    }

    [Fact]
    public void ThePlayer_IsSilentWhenNothingIsLeftToPlay()
    {
        var output = new SampleToWaveProvider(new GaplessEngine());
        var buffer = new byte[8192];
        Array.Fill(buffer, (byte)0x3E); // what the last block left there

        output.Read(buffer, 0, buffer.Length);

        Assert.All(buffer, b => Assert.Equal(0, b));
    }

    [Fact]
    public void ASplitClip_PlaysAsIfItWasWhole()
    {
        var audio = Tone(0.5f, 8);
        var whole = new Clip(Song, 0, 0.7123456, 1.2345678, 4);
        var random = new Random(1);
        for (var i = 0; i < 50; i++)
        {
            var (left, right) = whole.SplitAt(1.2 + random.NextDouble() * 3)!.Value;
            Assert.Equal(Exported(Playing(audio, whole)), Exported(Playing(audio, left, right)));
        }
    }

    [Fact]
    public void ACutInTheMiddleOfTheSound_DoesNotClick()
    {
        var sound = Play(Playing(Tone(0.5f, 10, 0), new Clip(Song, 0, 0.5, 2, 1), new Clip(Song, 0, 2, 5, 1)));

        Assert.Equal(0.5f, sound.Max(), 2);
        Assert.True(Step(sound) < 0.01, $"steps of {Step(sound)}");
    }

    [Fact]
    public void LoudSongsOnTopOfEachOther_AreTurnedDown_NotCutOff()
    {
        var audio = Tone(0.95f, 4);
        Clip[] clips = [new(Song, 0, 0, 0, 4), new(Song, 1, 1, 1, 3)]; // the same tone twice, in step
        var sound = Play(Playing(audio, clips));

        Assert.InRange(sound.Max(), 0.9f, 1f);
        var flat = Enumerable.Range(0, sound.Length - 2).Count(i => Math.Abs(sound[i]) > 0.98f && sound[i] == sound[i + 2]);
        Assert.Equal(0, flat); // cut-off tops would be flat
        for (var i = 0; i < TrackSlot.Rate; i++) // before the second song comes near, nothing is changed
            Assert.InRange(sound[i] - audio.Samples[i] / (float)short.MaxValue, -0.0001f, 0.0001f);
    }

    [Fact]
    public void AChangeWhilePlaying_DoesNotClick()
    {
        var audio = Tone(0.5f, 10, 0);
        var renderer = Playing(audio, new Clip(Song, 0, 0, 0, 8));
        var sound = Play(renderer, blocks: 60, before: b =>
        {
            if (b == 10) // the volume slider
                renderer.Set([new Clip(Song, 0, 0, 0, 8, 0.4)], _ => audio);
            if (b == 20) // the clip is dragged away from under the playhead
                renderer.Set([new Clip(Song, 0, 5, 0, 3)], _ => audio);
            if (b == 30) // a jump into it
                renderer.Position = 6;
        });

        Assert.Equal(0.5f, sound[1000], 2);
        Assert.Equal(0.2f, sound[15 * 2048], 2);
        Assert.Equal(0f, sound[25 * 2048], 2);
        Assert.Equal(0.5f, sound[35 * 2048], 2);
        Assert.True(Step(sound) < 0.01, $"steps of {Step(sound)}");
    }

    [Fact]
    public void MasterGain_ScalesRemixLoudness_ToMatchRegularPlayback()
    {
        var audio = Tone(0.8f, 2, 0);
        var clip = new Clip(Song, 0, 0, 0, 2);

        var unity = new RemixRenderer { MasterGain = 1f };
        unity.Set([clip], _ => audio);
        var leveled = new RemixRenderer { MasterGain = RemixRenderer.DefaultMasterGain };
        leveled.Set([clip], _ => audio);

        var fullSound = Play(unity);
        var leveledSound = Play(leveled);

        Assert.Equal(0.8f, fullSound.Max(), 2);
        Assert.Equal(0.8f * RemixRenderer.DefaultMasterGain, leveledSound.Max(), 2);
    }

    [Fact]
    public void FadeCurves_ShapeFadeInAndFadeOutAsExpected()
    {
        var linear = new Clip(Song, 0, 0, 0, 4, FadeIn: 2, FadeOut: 2, FadeCurve: FadeCurve.Linear);
        var smooth = new Clip(Song, 0, 0, 0, 4, FadeIn: 2, FadeOut: 2, FadeCurve: FadeCurve.Smooth);
        var sharp = new Clip(Song, 0, 0, 0, 4, FadeIn: 2, FadeOut: 2, FadeCurve: FadeCurve.Sharp);

        // Linear: proportional
        Assert.Equal(0.25, linear.GainAt(0.5), 3);
        Assert.Equal(0.5, linear.GainAt(1.0), 3);
        Assert.Equal(0.75, linear.GainAt(1.5), 3);

        // Smooth S-curve: gentler near 0 and 1, 0.5 at midpoint
        Assert.True(smooth.GainAt(0.5) < linear.GainAt(0.5));
        Assert.Equal(0.5, smooth.GainAt(1.0), 3);
        Assert.True(smooth.GainAt(1.5) > linear.GainAt(1.5));

        // Sharp: stays lower longer during fade-in, drops faster on fade-out
        Assert.True(sharp.GainAt(0.5) < smooth.GainAt(0.5));
        Assert.True(sharp.GainAt(1.0) < smooth.GainAt(1.0));
        Assert.True(sharp.GainAt(3.0) < smooth.GainAt(3.0));
    }

    [Theory]
    [InlineData(0.24, 120, 0.0)]
    [InlineData(0.26, 120, 0.5)]
    [InlineData(1.20, 120, 1.0)]
    [InlineData(1.30, 120, 1.5)]
    [InlineData(0.73, 0, 0.73)]
    [InlineData(-1.0, 120, 0.0)]
    public void SnapToBeat_SnapsToNearestBeat_WhenBpmIsPositive(double seconds, double bpm, double expected)
    {
        Assert.Equal(expected, Clip.SnapToBeat(seconds, bpm), 4);
    }

    [Fact]
    public void EstimateBpm_DetectsPulseTempo_AndReturnsZeroForSilence()
    {
        const int rate = TrackSlot.Rate;
        var silence = new float[rate * 4 * 2];
        Assert.Equal(0, Clip.EstimateBpm(silence, rate));

        // 120 BPM = beat every 0.5 s over 6 seconds
        var pulse = new float[rate * 6 * 2];
        var beatFrames = rate / 2;
        for (var f = 0; f < rate * 6; f++)
        {
            var inBeat = f % beatFrames;
            var amp = inBeat < rate / 20 ? 0.8f * (1f - inBeat / (rate / 20f)) : 0f;
            pulse[f * 2] = amp;
            pulse[f * 2 + 1] = amp;
        }
        var estimated = Clip.EstimateBpm(pulse, rate);
        Assert.InRange(estimated, 118, 122);
    }
}
