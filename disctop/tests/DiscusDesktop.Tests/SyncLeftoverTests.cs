using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public class SyncLeftoverTests
{
    [Fact]
    public void ScansLeaveOutOldVersionsTemporaryFilesAndConflictCopies()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var tone = Path.Combine(AppContext.BaseDirectory, "Assets", "tone.opus");
            string[] songs = ["kept.opus", @".hidden\kept.opus"];
            string[] leftovers =
            [
                @".stversions\old.opus", @"Album\.stversions\old.opus", "a.sync-conflict-20261223-101500-ABCDEFG.opus",
                ".syncthing.b.opus", "~syncthing~c.opus",
            ];
            foreach (var name in songs.Concat(leftovers))
            {
                var path = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(tone, path);
            }
            File.WriteAllText(Path.Combine(root, "Mix.m3u"), "kept.opus");
            File.WriteAllText(Path.Combine(root, "Mix.sync-conflict-20261223-101500-ABCDEFG.m3u"), "kept.opus");

            var scanner = new LocalLibraryScanner();
            Assert.Equal(songs.Order(), scanner.Scan(root).Select(t => Path.GetRelativePath(root, t.PlaybackUri)).Order());
            Assert.Equal("Mix", Assert.Single(scanner.ScanPlaylists(root)).Name);
            // cleanup also passes over every dot folder
            Assert.Equal("kept.opus", Path.GetRelativePath(root, Assert.Single(LibraryCleanup.Scan(root)).Path));
        }
        finally { Directory.Delete(root, true); }
    }
}