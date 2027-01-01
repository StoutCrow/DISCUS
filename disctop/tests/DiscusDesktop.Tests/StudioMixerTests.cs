using DiscusDesktop.App;
using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public class StudioMixerTests
{
    private static readonly QueueStore.Entry Song = new("a.flac", "A", null, null, null, 10, true, null, null, null, null, null);

    private static SongAudio Level()
    {
        var samples = new short[TrackSlot.Rate * 10 * 2];
        Array.Fill(samples, (short)8000);
        return new SongAudio { Samples = samples, Peaks = [0.25f] };
    }

    private static TrackSettings[] Plain() => Enumerable.Range(0, Clip.Lanes).Select(_ => new TrackSettings()).ToArray();

    private static float[] Read(StudioMixer mixer, double seconds)
    {
        var buffer = new float[(int)(seconds * TrackSlot.Rate) * 2];
        var read = mixer.Read(buffer, 0, buffer.Length);
        return buffer[..read];
    }

    [Fact]
    public void MuteAndSoloChooseTheTracks()
    {
        var audio = Level();
        var tracks = Plain();
        var mixer = new StudioMixer();
        tracks[0] = new(Mute: true);
        mixer.Set([new Clip(Song, 0, 0, 0, 2)], _ => audio, tracks, 120);
        Assert.All(Read(mixer, 1), v => Assert.Equal(0, v));
        tracks[0] = new(Solo: true);
        mixer.Set([new Clip(Song, 0, 0, 0, 2), new Clip(Song, 1, 0, 0, 2)], _ => audio, tracks, 120);
        mixer.Position = 0;
        Assert.Equal(8000 / 32768f, Read(mixer, 1)[100], 3); // one track, not two
    }

    [Fact]
    public void ALoopFillsTheWholeRead()
    {
        var audio = Level();
        var mixer = new StudioMixer { Loop = (0.5, 0.75) };
        mixer.Set([new Clip(Song, 0, 0, 0, 2)], _ => audio, Plain(), 120);
        mixer.Restart(0.5);
        var heard = Read(mixer, 1);
        Assert.Equal(TrackSlot.Rate * 2, heard.Length);
        Assert.Equal(8000 / 32768f, heard[^1], 3);
    }

    [Fact]
    public void AClipMovedToAnEmptyTrackPlaysInTime()
    {
        var audio = Level();
        var mixer = new StudioMixer();
        mixer.Set([new Clip(Song, 0, 0, 0, 4)], _ => audio, Plain(), 120);
        mixer.Restart(0);
        Read(mixer, 2);
        // on another track, starting at 2.5 s: half a second of silence, then sound
        mixer.Set([new Clip(Song, 1, 2.5, 0, 2)], _ => audio, Plain(), 120);
        var heard = Read(mixer, 1);
        Assert.Equal(0, heard[TrackSlot.Rate / 2]); // 0.25 s on
        Assert.Equal(8000 / 32768f, heard[TrackSlot.Rate * 3 / 2], 3); // 0.75 s on
    }

    [Fact]
    public void EchoRingsOutPastTheLastClip()
    {
        var audio = Level();
        var tracks = Plain();
        tracks[0] = new(Echo: 0.5);
        var mixer = new StudioMixer();
        mixer.Set([new Clip(Song, 0, 0, 0, 1)], _ => audio, tracks, 120);
        Assert.Equal(TrackSlot.Rate * 4 * 2, Read(mixer, 10).Length);
    }
}
