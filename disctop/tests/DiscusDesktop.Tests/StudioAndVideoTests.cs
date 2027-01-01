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
