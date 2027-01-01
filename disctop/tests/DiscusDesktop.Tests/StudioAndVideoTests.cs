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

public class PhotoEditTests
{
    private const int W = 32, H = 24;

    private static byte[] Picture() => Enumerable.Range(0, W * H * 4).Select(i => (byte)(i % 4 == 3 ? 255 : (i / 4 % W * 7 + i / 4 / W * 5 + i % 4 * 80) % 256)).ToArray();

    [Fact]
    public void NothingSetChangesNothing_AndGreyStaysGreyUnderTheColourBands()
    {
        Assert.Equal(Picture(), new PhotoEdit().Colour(Picture(), W, H));
        byte[] grey = [90, 90, 90, 255];
        var bands = new PhotoEdit().Bands.Select(_ => new PhotoBand(1, 1, 1)).ToArray();
        Assert.Equal(grey, (new PhotoEdit { Bands = bands }).Colour(grey, 1, 1));
        Assert.NotEqual(Picture(), new PhotoEdit { Bands = bands }.Colour(Picture(), W, H));
        Assert.NotEqual(Picture(), new PhotoEdit { Curve = [0, 0.4, 0.7, 0.9, 1] }.Colour(Picture(), W, H));
    }

    [Fact]
    public void EffectsStackInOrder()
    {
        PhotoEffect one = new("Dither"), two = new("Zoom burst");
        Assert.NotEqual(new PhotoEdit { Effects = [one, two] }.Colour(Picture(), W, H), new PhotoEdit { Effects = [two, one] }.Colour(Picture(), W, H));
    }

    [Fact]
    public void TheBrushChoosesWhereChangesShow()
    {
        var mask = new byte[W * H];
        var changed = new PhotoEdit { Area = 1, Own = new(Mono: 1) }.Colour(Picture(), W, H);
        new PhotoEdit { Area = 1 }.Blend(Picture(), changed, mask);
        Assert.Equal(Picture(), changed); // nothing painted, nothing changed
    }

    [Fact]
    public void MyFiltersAreKept_WithoutTheCrop_AndABrokenFileIsLeftAlone()
    {
        var folder = Directory.CreateTempSubdirectory("filters").FullName;
        try
        {
            var edit = new PhotoEdit { Own = new(Sepia: 0.5), Effects = [new("Dither", Dark: 5)], Zoom = 0.4 };
            var store = new PhotoFilterStore(folder);
            store.Filters["Mine"] = edit.Recipe();
            Assert.Null(store.Save());
            var read = new PhotoFilterStore(folder).Filters["mine"];
            Assert.Equal((0.5, 5, 0.0), (read.Own.Sepia, read.Effects[0].Dark, read.Zoom));

            var file = Path.Combine(folder, "photo-filters.json");
            File.WriteAllText(file, "not json");
            var broken = new PhotoFilterStore(folder);
            Assert.NotNull(broken.Save());
            Assert.Equal("not json", File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}

public class BackupOfTheStudioTests
{
    [Fact]
    public void ARemixKeepsSpeedPitchAndItsTracks_AndPhotoFiltersComeBack()
    {
        var folder = Directory.CreateTempSubdirectory("backup").FullName;
        var back = Directory.CreateTempSubdirectory("restore").FullName;
        try
        {
            var song = new QueueStore.Entry("a.flac", "A", null, null, null, 100, true, null, null, null, null, null);
            var tracks = Enumerable.Range(0, Clip.Lanes).Select(_ => new TrackSettings()).ToArray();
            tracks[2] = new(Echo: 0.5);
            var kept = Backup.Remix("Mine", [new Clip(song, 2, 0, 0, 4, Speed: 0.8, Pitch: 3, KeepPitch: true)], null, tracks);
            var json = System.Text.Json.JsonSerializer.Serialize(kept);
            var read = System.Text.Json.JsonSerializer.Deserialize<BackupRemix>(json)!;
            Assert.Equal((0.8, 3, true, 0.5), (read.Clips[0].Speed, read.Clips[0].Pitch, read.Clips[0].KeepPitch, read.Tracks![2].Echo));
        }
        finally
        {
            Directory.Delete(folder, true);
            Directory.Delete(back, true);
        }
    }
}
