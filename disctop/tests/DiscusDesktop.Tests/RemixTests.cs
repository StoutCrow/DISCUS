using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

public sealed class RemixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-remix-" + Guid.NewGuid().ToString("N"));

    public RemixTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static readonly QueueStore.Entry Song = new("a.wav", "A", null, null, null, 10, true, null, null, null, null, null);

    private static SongAudio Level(float level, double seconds)
    {
        var samples = new short[(int)(seconds * TrackSlot.Rate) * 2];
        Array.Fill(samples, (short)(level * short.MaxValue));
        return new SongAudio { Samples = samples, Peaks = [level] };
    }

    private static float At(RemixRenderer r, double seconds)
    {
        r.Restart(seconds);
        var buffer = new float[2];
        return r.Read(buffer, 0, 2) == 2 ? buffer[0] : float.NaN;
    }

    [Fact]
    public void SendToPhone_PutsATaggedSongOfTheSameLengthInTheSharedFolder()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "sync")).FullName;
        var made = new MadeFile(root, Path.Combine(_dir, "device-id.txt"));

        RemixRenderer.Send(made, "My mix", [new Clip(Song, 0, 0, 0, 3)], _ => Level(0.4f, 10));

        Assert.Single(Directory.GetFiles(made.Remixes)); // no leftovers
        using var song = TagLib.File.Create(made.RemixPath("My mix"));
        Assert.Equal(("My mix", "Remixes"), (song.Tag.Title, song.Tag.Album));
        Assert.InRange(song.Properties.Duration.TotalSeconds, 2.9, 3.2);
    }

    [Fact]
    public void Clips_AreAddedUp_WithVolumeAndFades_AndEndAfterTheLast()
    {
        var renderer = new RemixRenderer();
        var one = new Clip(Song, 0, 0, 0, 4, FadeOut: 2);
        var two = new Clip(Song, 1, 2, 0, 4, Volume: 0.5);
        renderer.Set([one, two], _ => Level(0.4f, 10));

        Assert.Equal(0.4f, At(renderer, 1), 3);
        Assert.Equal(0.4f * 0.5f + 0.2f, At(renderer, 3), 3); // one is half faded out
        Assert.Equal(0.2f, At(renderer, 5), 3);
        Assert.True(float.IsNaN(At(renderer, 6)));
    }

    [Fact]
    public void Trim_KeepsTheSoundInPlace_AndStaysInsideTheSong()
    {
        var clip = new Clip(Song, 0, 5, 2, 4);

        Assert.Equal((6, 3, 3), Of(clip.TrimmedStart(6)));
        Assert.Equal((3, 0, 6), Of(clip.TrimmedStart(0))); // only 2 s of song lie before
        Assert.Equal((5, 2, 8), Of(clip.TrimmedEnd(100))); // the song is 10 s long

        static (double, double, double) Of(Clip c) => (c.Start, c.In, c.Length);
    }

    [Fact]
    public void Trim_OfAClipAlreadyAtItsShortest_LeavesItAlone()
    {
        var tiny = new Clip(Song, 0, 0, 2, 0.1); // at the very start, so it cannot grow to the left either

        Assert.Equal(tiny, tiny.TrimmedStart(0.05));
    }

    [Fact]
    public void Drag_KeepsWhatWasGrabbedUnderThePointer()
    {
        var clip = new Clip(Song, 0, 5, 2, 4);
        static double Free(double t) => t;

        // grabbed 0.5 s inside an edge: nothing moves until the pointer does
        Assert.Equal(clip, ClipDrag.From(clip, ClipPart.Start, 5.5).To(5.5, 0, Free));
        Assert.Equal(clip, ClipDrag.From(clip, ClipPart.End, 8.5).To(8.5, 0, Free));
        Assert.Equal((6, 3), (ClipDrag.From(clip, ClipPart.Start, 5.5).To(6.5, 0, Free).Start, ClipDrag.From(clip, ClipPart.Start, 5.5).To(6.5, 0, Free).In));
        // the right end of a moved clip catches on a neighbour at 12
        var moved = ClipDrag.From(clip, ClipPart.Body, 6).To(8.8, 1, t => Math.Abs(t - 12) < 0.5 ? 12 : t);
        Assert.Equal((1, 8d), (moved.Lane, moved.Start));
    }

    [Fact]
    public void Split_GivesTwoHalvesThatPlayAsOne()
    {
        var (left, right) = new Clip(Song, 0, 1, 2, 4, FadeIn: 1, FadeOut: 1).SplitAt(3)!.Value;

        Assert.Equal((1d, 2d, 2d, 1d, 0d), (left.Start, left.In, left.Length, left.FadeIn, left.FadeOut));
        Assert.Equal((3d, 4d, 2d, 0d, 1d), (right.Start, right.In, right.Length, right.FadeIn, right.FadeOut));
        Assert.Null(left.SplitAt(1.05));
    }

    [Theory]
    [InlineData(0, "0:00.0")]
    [InlineData(59.96, "1:00.0")]
    [InlineData(62.54, "1:02.5")]
    public void Times_RoundIntoTheNextMinute(double seconds, string text) => Assert.Equal(text, Clip.Time(seconds));

    [Fact]
    public void ARemix_SavesAndOpens_AndExportsAsWav()
    {
        var file = Path.Combine(_dir, "x" + RemixFile.Extension);
        Clip[] clips = [new(Song, 2, 1, 0.5, 2, 0.8, 0.5, 0.5)];
        Assert.Null(RemixFile.Save(file, clips));
        Assert.Equal(clips, RemixFile.Load(file));
        File.WriteAllText(file, "nonsense");
        Assert.Null(RemixFile.Load(file));

        var wav = Path.Combine(_dir, "out.wav");
        RemixRenderer.Export(wav, clips, _ => Level(0.5f, 10));

        using (var reader = new WaveFileReader(wav))
            Assert.Equal(3, reader.TotalTime.TotalSeconds, 2);
        Assert.False(File.Exists(wav + ".part"));
    }
}
