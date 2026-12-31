using System.IO;
using System.Windows.Threading;

namespace DiscusDesktop.App;

public partial class MainWindow
{
    private static readonly HashSet<string> WatchedAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wav", ".wma"
    };

    private FileSystemWatcher? _folderWatcher;
    private DispatcherTimer? _folderDebounce;
    private string? _watchedFolder;

    private void InitFolderWatcher()
    {
        _folderDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _folderDebounce.Tick += (_, _) =>
        {
            _folderDebounce.Stop();
            RunAsync(() => RescanLocalAsync());
        };
        RestartFolderWatcher();
    }

    /// <summary>Rebuilds the file-system watcher for the current <see cref="AppSettings.MusicFolder"/>.</summary>
    public void RestartFolderWatcher()
    {
        var folder = App.Settings.MusicFolder;
        if (string.Equals(_watchedFolder, folder, StringComparison.OrdinalIgnoreCase) && _folderWatcher is not null)
            return;

        DisposeFolderWatcher();

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return;

        try
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName,
                EnableRaisingEvents = true
            };
            watcher.Created += OnFolderFileChanged;
            watcher.Changed += OnFolderFileChanged;
            watcher.Deleted += OnFolderFileChanged;
            watcher.Renamed += OnFolderFileRenamed;
            _folderWatcher = watcher;
            _watchedFolder = folder;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            DisposeFolderWatcher();
        }
    }

    private void DisposeFolderWatcher()
    {
        _folderDebounce?.Stop();
        if (_folderWatcher is { } watcher)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Created -= OnFolderFileChanged;
            watcher.Changed -= OnFolderFileChanged;
            watcher.Deleted -= OnFolderFileChanged;
            watcher.Renamed -= OnFolderFileRenamed;
            watcher.Dispose();
            _folderWatcher = null;
        }
        _watchedFolder = null;
    }

    private void OnFolderFileChanged(object sender, FileSystemEventArgs e)
    {
        if (IsWatchedAudioFile(e.FullPath))
            ScheduleFolderRescan();
    }

    private void OnFolderFileRenamed(object sender, RenamedEventArgs e)
    {
        if (IsWatchedAudioFile(e.FullPath) || IsWatchedAudioFile(e.OldFullPath))
            ScheduleFolderRescan();
    }

    private static bool IsWatchedAudioFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && WatchedAudioExtensions.Contains(ext);
    }

    private void ScheduleFolderRescan()
    {
        if (_folderDebounce is null)
            return;
        Dispatcher.BeginInvoke(() =>
        {
            _folderDebounce.Stop();
            _folderDebounce.Start();
        });
    }
}
