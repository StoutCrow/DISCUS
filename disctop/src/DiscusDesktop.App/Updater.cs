using System.Diagnostics;
using System.IO;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Updates from one local folder, where package.ps1 puts new builds. Only the installed app updates itself.</summary>
internal static class Updater
{
    private static readonly string InstallDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private static readonly string UpdateApp = Path.Combine(UpdateDir(), "app");
    private static string? _verified; // the commit whose files were last found whole

    /// <summary>The folder a newer build waits in. GitHub downloads are put here too, so "Update ready" treats them alike.</summary>
    internal static string UpdateAppFolder => UpdateApp;

    private static string SkippedPath => Path.Combine(App.SettingsDir, "skipped-build.txt");
    private static string ErrorPath => Path.Combine(App.SettingsDir, "update-error.txt");

    private static string UpdateDir()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("DISCUS_UPDATE_DIR") is { Length: > 0 } dir)
            return dir;
#endif
        // install.ps1 notes which folder it installed from, which is where package.ps1 puts the next build
        if (ReadText(Path.Combine(InstallDir, "update-folder.txt")) is { } noted && Directory.Exists(noted.Trim()))
            return noted.Trim();
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Apps", "Dev", "DiscusDesktop-update");
    }

    /// <summary>The running build, or null when this copy was not made by the installer.</summary>
    public static BuildInfo? Current { get; } =
        File.Exists(Path.Combine(InstallDir, "installed-by-discus.txt")) ? Updates.Read(InstallDir) : null;

    public static bool HasPrevious =>
        Current is not null && File.Exists(Path.Combine(InstallDir + ".previous", "installed-by-discus.txt"))
        && File.Exists(Path.Combine(InstallDir + ".previous", "DiscusDesktop.App.exe"));

    public static BuildInfo? Previous => Updates.Read(InstallDir + ".previous");

    /// <summary>Why the last update failed, or null. Read once and removed, so it is told once.</summary>
    public static string? LastError { get; } = TakeError();

    private static string? TakeError()
    {
        var error = ReadText(ErrorPath);
        try
        {
            File.Delete(ErrorPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return error;
    }

    /// <summary>Another copy of this app is open, which would stop the installer from replacing it.</summary>
    public static bool OtherCopyOpen() =>
        Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).Any(p =>
        {
            try
            {
                return p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return false; // gone, or not ours to look at
            }
        });

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A newer build whose files are all there, or null. Reads files: call it off the UI thread.</summary>
    public static BuildInfo? Find(bool recheck = false)
    {
        if (Current is null || Updates.Newer(UpdateApp, Current, ReadText(SkippedPath)) is not { } build)
            return null;
        if (!recheck && build.Commit == _verified)
            return build;
        _verified = Updates.IsComplete(UpdateApp, build) ? build.Commit : null;
        return _verified is null ? null : build;
    }

    /// <summary>Starts the helper that waits for this process to end, installs, and opens the app again.
    /// Returns null when it started (the caller then closes the app), or why it did not.</summary>
    public static string? Start(bool goBack)
    {
        try
        {
            // run from outside the install folder, which is about to be moved
            var temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "discus-update")).FullName;
            foreach (var script in new[] { "apply-update.ps1", "undo.ps1" })
                File.Copy(Path.Combine(InstallDir, script), Path.Combine(temp, script), overwrite: true);
            if (goBack)
            {
                Directory.CreateDirectory(App.SettingsDir);
                File.WriteAllText(SkippedPath, Current!.Commit); // or "Update ready" would offer it straight back
            }
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = temp,
            };
            foreach (var arg in new[]
            {
                "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(temp, "apply-update.ps1"),
                "-WaitFor", Environment.ProcessId.ToString(), "-Action", goBack ? "Back" : "Update",
                "-Target", InstallDir, "-Source", UpdateApp, "-ErrorFile", ErrorPath,
            })
                start.ArgumentList.Add(arg);
#if DEBUG
            if (Environment.GetEnvironmentVariable("DISCUS_SHORTCUT_DIR") is { Length: > 0 } shortcuts)
            {
                start.ArgumentList.Add("-ShortcutFolder");
                start.ArgumentList.Add(shortcuts);
            }
#endif
            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return $"Could not start the update: {ex.Message}";
        }
    }
}
