using System.Diagnostics;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

/// <summary>Starts the real app with something on every shelf and opens each one. A fault in a row's template only shows
/// when a row is built, so an empty shelf proves nothing. The hook is in Debug builds only.</summary>
public class ShelfSmokeTests
{
#if DEBUG
    [Fact]
    public async Task EveryShelfOpens()
    {
        var folder = Directory.CreateTempSubdirectory("disctop-smoke-").FullName;
        try
        {
            var titles = new OwnedTitles(folder);
            foreach (var kind in ShelfKind.All)
                titles.Add(new OwnedTitle(kind.Word, kind.Formats.Count > 0 ? kind.Formats[0].Word : "Test", $"A {kind.One}", 2000));

            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "src", "DiscusDesktop.App")))
                root = root.Parent!;
            var exe = Path.Combine(root.FullName, "src", "DiscusDesktop.App", "bin", "Debug", "net10.0-windows10.0.19041.0", "DiscusDesktop.App.exe");

            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            start.Environment["DISCUS_SMOKE_SHELVES"] = "1";
            start.Environment["DISCUS_SETTINGS_DIR"] = folder; // never the real settings, sign-in or shortcuts
            start.Environment["DISCUS_CRED_PREFIX"] = "DiscusSmoke:";
            start.Environment["DISCUS_SHORTCUT_DIR"] = Path.Combine(folder, "shortcuts");
            start.Environment["DISCUS_UPDATE_DIR"] = Path.Combine(folder, "updates");

            using var app = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                await app.WaitForExitAsync(timeout.Token);
            }
            finally
            {
                if (!app.HasExited)
                    app.Kill();
            }

            var log = CrashLog.PathIn(folder);
            Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
            Assert.Equal(0, app.ExitCode);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
#endif

    [Fact]
    public void TheCrashLogKeepsNoSignIn() =>
        Assert.Equal("GET http://host/rest/ping?... failed",
            CrashLog.Clean("GET http://host/rest/ping?u=me&t=0a1b&s=salt failed"));
}
