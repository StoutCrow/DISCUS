using System.IO;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>Shows second copies, missing tags and weak files in the music folder. Only ticked copies are removed, to the
/// Recycle Bin; missing info is filled in by the Song info and Album info windows.</summary>
public partial class CleanupWindow : Window
{
    private sealed class CopyRow(SongFile file, string details, string note, string path)
    {
        public SongFile File => file;
        public string Details => details;
        public string Note => note;
        public string Path => path;
        public string Spoken => $"Remove {path}, {details}";
        public bool Include { get; set; }
    }

    // ToString is what a screen reader says for the list row
    private sealed record CopyItem(string Header, IReadOnlyList<CopyRow> Rows)
    {
        public override string ToString() => Header;
    }

    private sealed record FileItem(SongFile File, string Note, string Path, string Action = "")
    {
        public override string ToString() => $"{Path}. {Note}";
    }

    private readonly MainWindow _main;
    private readonly string _root;
    private readonly LocalStars _stars = new(App.StarsPath);
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource? _loudnessScanCts;
    private IReadOnlyList<SongFile> _files = [];
    private IReadOnlyList<CopyGroup> _groups = [];
    private IReadOnlyList<CopyItem> _items = [];
    private ILookup<string, string>? _playlists;
    private string _done = "";
    private bool _busy;

    internal CleanupWindow(MainWindow main, string root)
    {
        InitializeComponent();
        _main = main;
        _root = root;
        Owner = main;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closed += (_, _) => _closed.Cancel();
        Loaded += async (_, _) => await CheckAsync();
    }

    private string Short(string path) => System.IO.Path.GetRelativePath(_root, path);

    private static string Details(SongFile f) =>
        $"{f.Codec} \u00b7 {(f.Rough ? "about " : "")}{f.Kbps} kbps \u00b7 {(int)f.Length.TotalMinutes}:{f.Length.Seconds:00} \u00b7 {f.Size / 1048576.0:0.0} MB";

    private async Task CheckAsync()
    {
        if (_busy)
            return;
        _busy = true;
        CheckButton.IsEnabled = AcrossCheck.IsEnabled = RemoveButton.IsEnabled = false;
        StatusText.Text = "Checking your music folder...";
        try
        {
            var ct = _closed.Token;
            var across = AcrossCheck.IsChecked == true;
            (_files, _playlists, _groups) = await Task.Run(() =>
            {
                var files = LibraryCleanup.Scan(_root, ct);
                return (files, LibraryCleanup.PlaylistsOf(_root), LibraryCleanup.Copies(files, across));
            }, ct);
            Show_();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not read the music folder: {ex.Message}";
        }
        _busy = false;
        CheckButton.IsEnabled = AcrossCheck.IsEnabled = true;
        CountTicked();
    }

    private void Show_()
    {
        _items = _groups.Select(g =>
        {
            var best = g.Files[0];
            var header = string.Join(" \u00b7 ", new[] { best.Title, best.Artist, best.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var rows = g.Files.Select((f, i) =>
            {
                var notes = new List<string>
                {
                    i == 0 ? "Suggested to keep" : $"{g.Why[i - 1]}. {LibraryCleanup.Compare(best, f)}",
                };
                if (_stars.Contains(f.Path))
                    notes.Add("Favorite on this PC");
                if (_playlists![f.Path].Any())
                    notes.Add($"In playlist {string.Join(", ", _playlists[f.Path])}");
                return new CopyRow(f, Details(f), string.Join(". ", notes) + ".", Short(f.Path));
            }).ToList();
            return new CopyItem(header.Length > 0 ? header : Short(best.Path), rows);
        }).ToList();
        CopyList.ItemsSource = _items;

        MissingList.ItemsSource = _files.Where(f => f.Missing.Count > 0).Select(f => new FileItem(f,
            $"Missing {string.Join(", ", f.Missing)}", Short(f.Path), UsesAlbumInfo(f) ? "Album info..." : "Song info...")).ToList();
        LowList.ItemsSource = _files.Where(LibraryCleanup.IsLowQuality)
            .Select(f => new FileItem(f, Details(f), Short(f.Path))).ToList();

        CopiesTab.Content = $"Copies ({_items.Count})";
        MissingTab.Content = $"Missing info ({MissingList.Items.Count})";
        LowTab.Content = $"Low quality ({LowList.Items.Count})";
        var checkedText = $"Checked {_files.Count} {(_files.Count == 1 ? "song" : "songs")} in {_root}.";
        StatusText.Text = _done.Length > 0 ? $"{_done} {checkedText}" : checkedText;
        ShowTab();
    }

    /// <summary>Album info sets a cover for a whole album; it cannot set a title or artist.</summary>
    private static bool UsesAlbumInfo(SongFile f) => f.Missing is ["cover"];

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && LowList is not null)
            ShowTab();
    }

    private void ShowTab()
    {
        var copies = CopiesTab.IsChecked == true;
        var missing = MissingTab.IsChecked == true;
        CopyList.Visibility = copies ? Visibility.Visible : Visibility.Collapsed;
        MissingList.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
        var health = HealthTab.IsChecked == true;
        LowList.Visibility = !copies && !missing && !health ? Visibility.Visible : Visibility.Collapsed;
        HealthList.Visibility = HealthButton.Visibility = health ? Visibility.Visible : Visibility.Collapsed;
        AcrossCheck.Visibility = RemoveButton.Visibility = copies ? Visibility.Visible : Visibility.Collapsed;
        var count = copies ? CopyList.Items.Count : missing ? MissingList.Items.Count : LowList.Items.Count;
        if (health)
        {
            NoteText.Text = _healthSaid;
            CountTicked();
            return;
        }
        NoteText.Text = count == 0
            ? (copies ? "No copies found." : missing ? "Every song has a title, artist, album and cover." : "No low quality songs found.")
            : copies ? "Tick what to remove. Ticked files go to this PC's Recycle Bin, and your sync removes the server's copy too. The server may lose that file's stars, play count and playlist entries."
            : missing ? "Each button opens that window, where you see what was found before anything is saved."
            : "Lossy files with a low bitrate for their format. Nothing here is changed or removed.";
        CountTicked();
    }

    private string _healthSaid = "Reads every file to find ones that went bad on disk. The first check remembers them; later checks compare. It can take a while, and closing this window stops it.";

    private async void HealthButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        HealthButton.IsEnabled = false;
        var ct = _closed.Token;
        var progress = new Progress<int>(n =>
        {
            if (!ct.IsCancellationRequested && HealthTab.IsChecked == true)
                NoteText.Text = _healthSaid = $"Checked {n} of {_files.Count}...";
        });
        try
        {
            var files = _files.Select(f => f.Path).ToList();
            var found = await Task.Run(() =>
            {
                var problems = new LibraryHealth(System.IO.Path.Combine(App.SettingsDir, "health.json"))
                    .Check(files, path => Plays(path, ct), progress, ct).ToList();
                var lossless = files.Where(f => f.EndsWith(".flac", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)).Except(problems.Select(p => p.Path)).ToList();
                Dispatcher.BeginInvoke(() => NoteText.Text = _healthSaid = "Looking for lossy copies in lossless files...");
                problems.AddRange(LossyTrace.Check(System.IO.Path.Combine(App.SettingsDir, "lossy.json"), lossless, path => Cutoff(path, ct), ct)
                    .Select(c => new LibraryHealth.Problem(c.Path, $"Probably made from an MP3: the sound stops at {c.Hz / 1000.0:0.#} kHz")));
                return problems;
            }, ct);
            HealthList.ItemsSource = found.Select(p => p with { Path = Short(p.Path) }).ToList();
            HealthTab.Content = $"Health ({found.Count})";
            _healthSaid = found.Count == 0 ? $"All {files.Count} files are fine." : $"{found.Count} of {files.Count} files need a look. Nothing was changed.";
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _healthSaid = $"The check could not be saved: {ex.Message}";
        }
        HealthButton.IsEnabled = true;
        ShowTab();
    }

    /// <summary>Decodes the whole file, without playing it.</summary>
    private static bool Plays(string path, CancellationToken stop)
    {
        try
        {
            using NAudio.Wave.WaveStream reader = path.EndsWith(".opus", StringComparison.OrdinalIgnoreCase)
                ? new OpusWaveStream(path)
                : new NAudio.Wave.MediaFoundationReader(path);
            var block = new byte[1 << 16];
            long total = 0;
            for (int read; (read = reader.Read(block, 0, block.Length)) > 0; total += read)
                stop.ThrowIfCancellationRequested();
            return total > 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false; // decoders fail in many ways on a damaged file
        }
    }

    private static int? Cutoff(string path, CancellationToken stop)
    {
        try
        {
            using var reader = new NAudio.Wave.MediaFoundationReader(path);
            var samples = reader.ToSampleProvider();
            var channels = samples.WaveFormat.Channels;
            var mixed = Array.Empty<float>();
            return LossyTrace.Cutoff(mono =>
            {
                stop.ThrowIfCancellationRequested();
                if (mixed.Length != mono.Length * channels)
                    mixed = new float[mono.Length * channels];
                var read = samples.Read(mixed, 0, mixed.Length) / channels;
                for (var i = 0; i < read; i++)
                    mono[i] = mixed[i * channels];
                return read;
            }, samples.WaveFormat.SampleRate);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null; // a file that does not decode is reported by the health check
        }
    }

    private void CountTicked() => RemoveButton.IsEnabled = !_busy && _items.Any(i => i.Rows.Any(r => r.Include));

    private void Row_Ticked(object sender, RoutedEventArgs e) => CountTicked();

    private async void Across_Changed(object sender, RoutedEventArgs e)
    {
        _done = "";
        await CheckAsync();
    }

    private async void CheckButton_Click(object sender, RoutedEventArgs e)
    {
        _done = "";
        await CheckAsync();
    }

    private void Fix_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FileItem item })
            return;
        if (LocalLibraryScanner.ReadTrack(item.File.Path) is not { } track)
        {
            StatusText.Text = "That file can no longer be read. Press Check again.";
            return;
        }
        var window = UsesAlbumInfo(item.File) ? _main.ShowAlbumInfo(track) : _main.ShowSongInfo(track);
        if (window is not null)
            window.Closed += async (_, _) =>
            {
                if (!_closed.IsCancellationRequested)
                    await CheckAsync();
            };
    }

    private async void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _items.SelectMany(i => i.Rows).Where(r => r.Include).Select(r => r.File.Path).ToHashSet();
        var list = string.Join("\n", chosen.Take(12).Select(Short)) + (chosen.Count > 12 ? $"\nand {chosen.Count - 12} more" : "");
        if (!PromptWindow.ConfirmRemoval(this, "Clean up library",
            $"Move {chosen.Count} {(chosen.Count == 1 ? "file" : "files")} to the Recycle Bin?\n\n{list}\n\n" +
            "Your sync removes the server's copy too. The server may lose stars, play counts and playlist entries for these files. " +
            "Lyric files are left in place.", "Move to Recycle Bin"))
            return;
        try
        {
            var results = LibraryCleanup.Remove(_root, _groups, chosen, RecycleBin.Send);
            var failed = results.Where(r => r.Error is not null).ToList();
            _done = $"Moved {results.Count - failed.Count} to the Recycle Bin."
                + (failed.Count > 0 ? $" Left {failed.Count}: {Short(failed[0].Path)}: {failed[0].Error}" : "");
        }
        catch (InvalidOperationException ex)
        {
            StatusText.Text = ex.Message;
            return;
        }
        await CheckAsync();
        await _main.RescanLocalAsync();
    }

    private void DuplicatesButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new DuplicatesWindow(_main, _root);
        window.ShowDialog();
    }

    private async void LoudnessScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loudnessScanCts is not null)
            return;

        var cache = new LoudnessCache(System.IO.Path.Combine(App.SettingsDir, "loudness.json"));
        var targets = _main.LocalSongs
            .Where(t => t.Gain?.TrackGain is null
                && !string.IsNullOrWhiteSpace(t.PlaybackUri)
                && File.Exists(t.PlaybackUri)
                && !cache.Has(t.PlaybackUri))
            .ToList();

        if (targets.Count == 0)
        {
            StatusText.Text = "All local songs already have loudness data.";
            return;
        }

        _loudnessScanCts = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        var ct = _loudnessScanCts.Token;
        LoudnessScanButton.IsEnabled = false;
        CancelLoudnessButton.Visibility = Visibility.Visible;
        LoudnessProgress.Minimum = 0;
        LoudnessProgress.Maximum = targets.Count;
        LoudnessProgress.Value = 0;
        LoudnessProgress.Visibility = Visibility.Visible;

        var scanned = 0;
        var unsaved = 0;
        try
        {
            foreach (var track in targets)
            {
                ct.ThrowIfCancellationRequested();
                StatusText.Text = $"Scanning loudness: {scanned + 1} / {targets.Count} ({track.Title})...";
                var (complete, result) = await LoudnessReader.MeasureAsync(track.PlaybackUri, ct, track.Duration);
                if (complete || File.Exists(track.PlaybackUri))
                {
                    cache.Put(track.PlaybackUri, result);
                    unsaved++;
                }
                scanned++;
                LoudnessProgress.Value = scanned;
                if (unsaved >= 10)
                {
                    cache.Save();
                    unsaved = 0;
                }
            }
            cache.Save();
            _main.Player.GainsChanged();
            StatusText.Text = $"Scanned loudness for {scanned} {(scanned == 1 ? "song" : "songs")}.";
        }
        catch (OperationCanceledException)
        {
            cache.Save();
            if (!_closed.IsCancellationRequested)
                StatusText.Text = $"Loudness scan cancelled after {scanned} of {targets.Count} songs.";
        }
        finally
        {
            _loudnessScanCts?.Dispose();
            _loudnessScanCts = null;
            if (!_closed.IsCancellationRequested)
            {
                LoudnessScanButton.IsEnabled = true;
                CancelLoudnessButton.Visibility = Visibility.Collapsed;
                LoudnessProgress.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void CancelLoudnessButton_Click(object sender, RoutedEventArgs e) => _loudnessScanCts?.Cancel();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
