using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

public class MixerTests
{
    private static Clip At(double start, double length, int lane = 0) =>
        new(new QueueStore.Entry("id", "Song", null, null, null, 200, true, null, null, null, null, null), lane, start, 0, length);

    [Fact]
    public void Overlapping_clips_on_a_lane_fade_into_each_other_and_part_again()
    {
        List<Clip> apart = [At(0, 10), At(20, 10)];
        var joined = Clip.Joined(apart, 1, At(6, 10));
        Assert.Equal((4, 4), (joined[0].FadeOut, joined[1].FadeIn));

        var parted = Clip.Joined(joined, 1, joined[1] with { Start = 20 });
        Assert.Equal((0, 0), (parted[0].FadeOut, parted[1].FadeIn));
    }

    [Fact]
    public void The_overlap_fade_follows_the_drag_from_either_side()
    {
        var joined = Clip.Joined([At(10, 10), At(30, 10)], 1, At(2, 10)); // dragged in from the left
        Assert.Equal((2, 2), (joined[1].FadeOut, joined[0].FadeIn));
    }

    [Fact]
    public void Another_lane_a_clip_inside_another_and_fades_set_by_hand_are_left_alone()
    {
        List<Clip> clips = [At(0, 10) with { FadeOut = 3 }, At(20, 10)];
        Assert.Equal(3, Clip.Joined(clips, 1, At(6, 10, lane: 1))[0].FadeOut);
        Assert.Equal(3, Clip.Joined(clips, 1, At(2, 4))[0].FadeOut);
        Assert.Equal(3, Clip.Joined(clips, 1, At(25, 10))[0].FadeOut);
    }

    [Fact]
    public void Dragging_the_second_song_changes_the_overlap_and_keeps_the_first_end()
    {
        var splice = new Splice(100, 5, 8);
        Assert.Equal(new Splice(96, 5, 12), splice.Dragged(SplicePart.Second, -4, 200, 200));
        Assert.Equal(new Splice(120, 5, 0), splice.Dragged(SplicePart.Second, 20, 200, 200));
        Assert.Equal(30, splice.Dragged(SplicePart.Second, -90, 200, 200).Length);
    }

    [Fact]
    public void Handles_trim_and_set_the_overlap_within_the_songs()
    {
        var splice = new Splice(100, 5, 8);
        Assert.Equal(new Splice(102, 7, 6), splice.Dragged(SplicePart.SecondStart, 2, 200, 200));
        Assert.Equal(new Splice(95, 0, 13), splice.Dragged(SplicePart.SecondStart, -50, 200, 200));
        Assert.Equal(new Splice(100, 5, 0), splice.Dragged(SplicePart.FirstEnd, -50, 200, 200));
        Assert.Equal(30, splice.Dragged(SplicePart.FirstEnd, 99, 200, 200).Length);
        Assert.Equal(4, splice.Dragged(SplicePart.FirstEnd, 99, 104, 200).Length);
    }

    [Theory]
    [InlineData(1.0, 0.25, 0.5)]
    [InlineData(1.5, 0.0, 3.0)] // longer than the first song has left
    [InlineData(1.0, 0.5, 0.0)] // a cut
    public void The_preview_sounds_as_the_player_mixes(double outAt, double inAt, double length)
    {
        var folder = Directory.CreateTempSubdirectory("disctop-mixer").FullName;
        try
        {
            string Wav(string name, double hertz)
            {
                var path = Path.Combine(folder, name);
                using var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 2));
                for (var i = 0; i < 44100 * 2; i++)
                {
                    var s = (float)(0.4 * Math.Sin(2 * Math.PI * hertz * i / 44100));
                    writer.WriteSample(s);
                    writer.WriteSample(s);
                }
                return path;
            }
            var (a, b) = (Wav("a.wav", 220), Wav("b.wav", 330));

            var engine = new GaplessEngine();
            engine.SetCurrent(TrackSlot.Open(a, 1f));
            engine.SetNext(TrackSlot.Open(b, 1f, TimeSpan.FromSeconds(inAt)), TimeSpan.FromSeconds(length), TimeSpan.FromSeconds(outAt));
            var preview = new SplicePreview(SongAudio.Load(a), SongAudio.Load(b));
            preview.Set(new Splice(outAt, inAt, length), 0.4);

            var (want, got) = (new float[44100 * 6], new float[44100 * 6]);
            for (var at = 0; at < want.Length; at += 4410)
            {
                engine.Read(want, at, 4410);
                preview.Read(got, at, 4410);
            }
            var overlap = Math.Min(length, 2 - outAt);
            var compared = (int)((outAt + overlap + 0.35) * 44100) * 2;
            for (var i = 0; i < compared; i++)
                Assert.True(Math.Abs(want[i] - got[i]) < 0.002, $"frame {i / 2}: {want[i]} and {got[i]}");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
