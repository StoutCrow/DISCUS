using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class StudioAndVideoTests
{
    [Fact]
    public void AClipKeepsItsStretchOfTheSongAtAnotherSpeed()
    {
        var song = new QueueStore.Entry("a.flac", "A", null, null, null, 100, true, null, null, null, null, null);
        var clip = new Clip(song, 0, 5, 20, 40).WithSpeed(1.25);

        Assert.Equal((16, 32), (clip.In, clip.Length));
        Assert.Equal(100 / 1.25 - 16, clip.TrimmedEnd(1000).Length); // no further than the song now reaches
        Assert.Equal((20, 40), (clip.WithSpeed(1).In, clip.WithSpeed(1).Length));
    }

    [Fact]
    public void AVideoNamedLikeTheSongIsFoundBesideIt()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var videos = Directory.CreateDirectory(Path.Combine(folder, "Videos")).FullName;
            var found = Path.Combine(videos, "Artist - Night Drive (Official Video).mp4");
            File.WriteAllText(found, "");
            File.WriteAllText(Path.Combine(folder, "Holiday.mp4"), "");
            var song = Path.Combine(folder, "03 night drive.flac");

            Assert.Equal(found, MusicVideosStore.FindFor(song, "Night Drive", "Artist"));
            Assert.Null(MusicVideosStore.FindFor(Path.Combine(folder, "x.flac"), "Night", "Artist"));
            Assert.Null(MusicVideosStore.FindFor(Path.Combine(folder, "y.flac"), "Drive", "Artist"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}

public class DspTests
{
    private static short[] Tone(double hertz, int frames = 44100 * 2)
    {
        var samples = new short[frames * 2];
        for (var f = 0; f < frames; f++)
            samples[f * 2] = samples[f * 2 + 1] = (short)(12000 * Math.Sin(2 * Math.PI * hertz * f / 44100));
        return samples;
    }

    // from the rising crossings of the middle second half
    private static double Hertz(short[] samples)
    {
        int from = samples.Length / 4, count = 44100 / 2, crossings = 0;
        for (var f = from / 2; f < from / 2 + count; f++)
            if (samples[f * 2] < 0 && samples[(f + 1) * 2] >= 0)
                crossings++;
        return crossings * 2;
    }

    [Theory]
    [InlineData(0.8, 0, true, 440)]
    [InlineData(1.25, 0, true, 440)]
    [InlineData(1, 12, true, 880)]
    [InlineData(1.25, 0, false, 550)]
    public void SpeedAndPitchChangeAsAsked(double speed, int semitones, bool keep, double expected)
    {
        var tone = Tone(440);
        var changed = Dsp.Change(tone, speed, semitones, keep);

        Assert.Equal((int)(tone.Length / 2 / speed), changed.Length / 2);
        Assert.InRange(Hertz(changed), expected * 0.97, expected * 1.03);
    }

    [Fact]
    public void AnUntouchedStripLeavesTheSoundAsItWas()
    {
        float[] sound = [0.5f, -0.25f, 0.9f, 0.1f], before = [.. sound];
        var strip = new TrackEffects(44100);
        strip.Set(new TrackSettings(), 0.375);
        strip.Process(sound, 0, 2);
        Assert.Equal(before, sound);
    }

    [Fact]
    public void EchoComesBackAfterItsTime()
    {
        var sound = new float[44100 * 2];
        sound[0] = 1;
        var strip = new TrackEffects(44100);
        strip.Set(new TrackSettings(Echo: 0.5), 0.25);
        strip.Process(sound, 0, 44100);
        Assert.Equal(0.5f, sound[44100 / 4 * 2]);
    }

    [Fact]
    public void AMixerIsSavedWithTheRemixAndKeptWhenOnlyClipsAreSaved()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"Version":1,"Clips":[]}""");
            Assert.Equal(new TrackSettings(), RemixFile.Tracks(path)[0]);
            Assert.Null(RemixFile.Save(path, [], [new TrackSettings(Pan: -1)]));
            Assert.Null(RemixFile.Save(path, []));
            Assert.Equal(-1, RemixFile.Tracks(path)[0].Pan);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class PhotoFxTests
{
    private static byte[] Picture() => Enumerable.Range(0, 8 * 8 * 4).Select(i => (byte)(i % 4 == 3 ? 255 : i * 7 % 251)).ToArray();

    [Fact]
    public void EveryFilterKeepsTheSizeAndChangesThePicture()
    {
        var picture = Picture();
        Assert.Equal(picture, new PhotoLook().Apply(picture, 8, 8));
        foreach (var (name, look) in PhotoLook.Filters.Skip(1))
        {
            var changed = look.Apply(picture, 8, 8);
            Assert.True(changed.Length == picture.Length && !changed.SequenceEqual(picture), name);
        }
        Assert.Equal(Picture(), picture); // the original is not written over
    }

    [Fact]
    public void BlackAndWhiteIsGreyAndStrengthZeroIsNothing()
    {
        var grey = new PhotoLook(Mono: 1).Apply(Picture(), 8, 8);
        Assert.Equal((grey[0], grey[0]), (grey[1], grey[2]));
        Assert.Equal(new PhotoLook(), new PhotoLook(Mono: 1, Contrast: 0.4).Over(new PhotoLook(), 0));
    }
}

public class PhotoEffectTests
{
    [Fact]
    public void EveryEffectChangesACopyAndNoStrengthChangesNothing()
    {
        const int w = 64, h = 48;
        var picture = Enumerable.Range(0, w * h * 4).Select(i => (byte)(i % 4 == 3 ? 255 : (i / 4 % w * 4 + i / 4 / w * 3 + i % 4 * 70) % 256)).ToArray();
        var before = (byte[])picture.Clone();
        foreach (var effect in PhotoEffect.All.Skip(1))
        {
            var changed = new PhotoEffect(effect.Name).Apply(picture, w, h);
            Assert.True(changed.Length == picture.Length && !changed.SequenceEqual(picture), effect.Name);
            Assert.True(Enumerable.Range(0, w * h).All(i => changed[i * 4 + 3] == 255), effect.Name);
            Assert.Equal(before, picture);
            Assert.Equal(picture, new PhotoEffect(effect.Name, Strength: 0).Apply(picture, w, h));
        }
    }
}
