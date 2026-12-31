using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public class CleanupFolderTests
{
    [Fact]
    public void AnAlbumStartingWithAnEllipsisIsChecked()
    {
        var root = Directory.CreateTempSubdirectory("discus-ellipsis").FullName;
        try
        {
            var frame = new byte[417]; // one silent MPEG frame, enough for TagLib
            (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
            foreach (var folder in new[] { "...baby one more time", ".stversions" })
            {
                Directory.CreateDirectory(Path.Combine(root, folder));
                File.WriteAllBytes(Path.Combine(root, folder, "song.mp3"), Enumerable.Range(0, 20).SelectMany(_ => frame).ToArray());
            }
            var found = Assert.Single(LibraryCleanup.Scan(root));
            Assert.Contains("baby", found.Path);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
