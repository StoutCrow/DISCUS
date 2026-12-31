using DiscusDesktop.Core.Local;

namespace DiscusDesktop.Tests;

public class LocalCoverTests
{
    [Fact]
    public void FolderArt_IsUsedInAlbumFolders_ButNotInTheLibraryTopFolder()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var album = Directory.CreateDirectory(Path.Combine(root, "Album")).FullName;
            File.WriteAllBytes(Path.Combine(root, "Folder.jpg"), [1]);
            File.WriteAllBytes(Path.Combine(album, "folder.jpg"), [2]);
            Assert.Null(LocalCover.Read(Path.Combine(root, "loose.wav"), root + Path.DirectorySeparatorChar));
            Assert.Equal([2], LocalCover.Read(Path.Combine(album, "a.wav"), root)!);
        }
        finally { Directory.Delete(root, true); }
    }
}
