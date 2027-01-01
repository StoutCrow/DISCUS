using System.IO;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Folder for settings.json and local-stars.json.</summary>
    public static string SettingsDir { get; private set; } = Path.GetDirectoryName(AppSettings.DefaultPath)!;

    public static string SettingsPath => Path.Combine(SettingsDir, "settings.json");
    public static string StarsPath => Path.Combine(SettingsDir, "local-stars.json");
    public static string LocalCachePath => Path.Combine(SettingsDir, "local-library.json");

    /// <summary>The argument that says which process to wait for: the one this was opened by, on its way out.</summary>
    internal const string WaitFor = "--wait-for";

    /// <summary>How a restore from a backup went, to be told once the window is there; null when there was none.</summary>
    internal static string? RestoreMessage { get; private set; }

    /// <summary>Time since the process started, for the start-up timing hook.</summary>
    public static TimeSpan SinceStart => DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime;

    protected override void OnStartup(StartupEventArgs e)
    {
#if DEBUG
        // Automated checks run against a throwaway folder so they never touch the real settings.
        if (Environment.GetEnvironmentVariable("DISCUS_SETTINGS_DIR") is { Length: > 0 } dir)
            SettingsDir = dir;
#endif
        CatchErrors(); // once the folder for the log is known
        FinishRestore(e.Args); // before anything has read a file of the settings folder
        Settings = AppSettings.Load(SettingsPath);
        DiscusDesktop.Core.Metadata.SongInfoClient.Answers = new(Path.Combine(SettingsDir, "musicbrainz-answers"));
        ThemeManager.Apply(Settings.Mode); // before the window exists, so every DynamicResource resolves
        ThemeManager.Watch();
        AppIcons.Watch();
        WheelScroll.Register();
        base.OnStartup(e);
    }

    private static void FinishRestore(string[] args)
    {
        if (args is [WaitFor, var id] && int.TryParse(id, out var process))
            try
            {
                using var old = System.Diagnostics.Process.GetProcessById(process);
                old.WaitForExit(20_000);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // gone already
            }
        // another copy that is open would write its own over what is put back: it waits for the next start
        if (BackupRestore.HasPending(SettingsDir) && !Updater.OtherCopyOpen())
            RestoreMessage = BackupRestore.RunPending(SettingsDir, LocalLibraryCache.Load(LocalCachePath));
        if (BackupRestore.TakeMessage(SettingsDir) is { } server)
            RestoreMessage = RestoreMessage is null ? server : $"{server}\n\n{RestoreMessage}";
    }

    /// <summary>Saves the settings; returns null, or a message when the file could not be written.</summary>
    public static string? SaveSettings()
    {
        try
        {
            Settings.Save(SettingsPath);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not save settings: {ex.Message}";
        }
    }
}
