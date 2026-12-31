using DiscusDesktop.App;

namespace DiscusDesktop.Tests;

public class RecycleBinTests
{
    [Fact]
    public void ADeleteThatWouldNotRecycle_IsRefused()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(folder, "keep.mp3");
        File.WriteAllBytes(file, [1]);
        Exception? thrown = null;
        // the shell wants an STA thread, as the app's window has
        var thread = new Thread(() => thrown = Record.Exception(() => RecycleBin.Delete(file, 0x4 | 0x10 | 0x400)));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.IsType<IOException>(thrown);
        Assert.True(File.Exists(file));
        Directory.Delete(folder, true);
    }
}
