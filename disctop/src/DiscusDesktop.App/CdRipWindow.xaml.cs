using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

/// <summary>Reads an Audio CD TOC, looks up metadata by MusicBrainz DiscID, previews tracks, and rips to WAV.</summary>
public partial class CdRipWindow : Window
{
    private sealed class DriveItem(DriveInfo drive)
    {
        public DriveInfo Drive => drive;
        public char DriveLetter => char.ToUpperInvariant(drive.Name[0]);
        public string Label
        {
            get
            {
                var letter = drive.Name.TrimEnd('\\');
                try
                {
                    return drive.IsReady && !string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? $"{letter} — {drive.VolumeLabel}"
                        : letter;
                }
                catch
                {
                    return letter;
                }
            }
        }
    }

    private sealed class TrackRow : INotifyPropertyChanged
    {
        private bool _isSelected = true;
        private string _title;

        public TrackRow(CdTrackEntry entry)
        {
            Entry = entry;
            _title = $"Track {entry.Number}";
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public CdTrackEntry Entry { get; }
        public string? TrackArtist { get; set; }
        public string NumberText => $"{Entry.Number}.";
        public string DurationText => FormatDuration(Entry.Duration);
        public string CheckLabel => $"Select track {Entry.Number}";
        public string TitleLabel => $"Title for track {Entry.Number}";

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
            }
        }

        public string Title
        {
            get => _title;
            set
            {
                if (_title == value)
                    return;
                _title = value;
                PropertyChanged?.Invoke(this, new(nameof(Title)));
            }
        }

        private static string FormatDuration(TimeSpan d) =>
            d > TimeSpan.Zero ? $"{(int)d.TotalMinutes}:{d.Seconds:00}" : "0:00";
    }

    private readonly MainWindow _main;
    private readonly SongInfoClient _songInfo;
    private readonly ObservableCollection<TrackRow> _tracks = [];
    private CancellationTokenSource? _lookupCts;
    private CancellationTokenSource? _opCts;
    private string? _releaseId;
    private bool _busy;
    private bool _refreshing;
    private bool _syncingSelectAll;

    public CdRipWindow(MainWindow main, HttpClient http)
    {
        InitializeComponent();
        _main = main;
        Owner = main is { IsLoaded: true } ? main : null;
        _songInfo = new SongInfoClient(http);
        TrackList.ItemsSource = _tracks;
        UpdateButtons();
        _ = RefreshDrivesAsync();
    }

    private DriveItem? SelectedDrive => DriveBox.SelectedItem as DriveItem;

    private async Task RefreshDrivesAsync()
    {
        if (_refreshing || _busy)
            return;

        _refreshing = true;
        RefreshButton.IsEnabled = false;
        var previous = SelectedDrive?.DriveLetter;

        try
        {
            var drives = await Task.Run(CdDriveReader.GetOpticalDrives);
            var items = drives.Select(d => new DriveItem(d)).ToList();
            DriveBox.ItemsSource = items;

            if (items.Count > 0)
            {
                var match = previous is not null
                    ? items.FirstOrDefault(i => i.DriveLetter == previous)
                    : null;
                DriveBox.SelectedItem = match ?? items[0];
            }
            else
            {
                DriveBox.SelectedItem = null;
                ClearDisc();
                DiscStatusText.Text = "No CD drives found.";
            }
        }
        catch (Exception ex)
        {
            DiscStatusText.Text = $"Could not list CD drives: {ex.Message}";
        }
        finally
        {
            _refreshing = false;
            RefreshButton.IsEnabled = !_busy;
            UpdateButtons();
        }
    }

    private void ClearDisc()
    {
        _tracks.Clear();
        _releaseId = null;
        AlbumBox.Text = "";
        ArtistBox.Text = "";
        YearBox.Text = "";
    }

    private async void DriveBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedDrive is { } drive)
            await LoadDiscAsync(drive.DriveLetter);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var current = SelectedDrive?.DriveLetter;
        await RefreshDrivesAsync();
        if (current is not null && SelectedDrive?.DriveLetter == current)
            await LoadDiscAsync(current.Value);
    }

    private async Task LoadDiscAsync(char driveLetter)
    {
        _lookupCts?.Cancel();
        _lookupCts?.Dispose();
        _lookupCts = new CancellationTokenSource();
        var ct = _lookupCts.Token;

        ClearDisc();
        DiscStatusText.Text = $"Reading table of contents from {driveLetter}:...";
        UpdateButtons();

        CdToc toc;
        try
        {
            toc = await Task.Run(() => CdDriveReader.ReadToc(driveLetter), ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            DiscStatusText.Text = $"Could not read disc in {driveLetter}:: {ex.Message}";
            UpdateButtons();
            return;
        }

        if (ct.IsCancellationRequested)
            return;

        if (toc.Tracks.Count == 0)
        {
            DiscStatusText.Text = $"No audio tracks found in {driveLetter}:.";
            UpdateButtons();
            return;
        }

        foreach (var entry in toc.Tracks)
        {
            var row = new TrackRow(entry);
            row.PropertyChanged += TrackRow_PropertyChanged;
            _tracks.Add(row);
        }

        SyncSelectAllCheck();
        DiscStatusText.Text = $"{_tracks.Count} track{(_tracks.Count == 1 ? "" : "s")} found. Looking up disc info...";
        UpdateButtons();

        try
        {
            var discId = DiscReader.ComputeMusicBrainzDiscId(toc);
            var info = await _songInfo.LookupByDiscIdAsync(discId, ct);
            if (ct.IsCancellationRequested)
                return;

            if (info is not null)
            {
                AlbumBox.Text = info.Title ?? "";
                ArtistBox.Text = info.Artist ?? "";
                YearBox.Text = info.Year is > 0 ? info.Year.Value.ToString() : "";
                _releaseId = string.IsNullOrWhiteSpace(info.ReleaseId) ? null : info.ReleaseId;

                var byNumber = info.Tracks.ToDictionary(t => t.Number);
                foreach (var row in _tracks)
                {
                    if (byNumber.TryGetValue(row.Entry.Number, out var match))
                    {
                        if (!string.IsNullOrWhiteSpace(match.Title))
                            row.Title = match.Title;
                        if (!string.IsNullOrWhiteSpace(match.Artist))
                            row.TrackArtist = match.Artist;
                    }
                }

                DiscStatusText.Text = $"Matched MusicBrainz DiscID ({_tracks.Count} tracks).";
            }
            else
            {
                DiscStatusText.Text = $"{_tracks.Count} tracks read. No MusicBrainz match; edit fields below.";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            DiscStatusText.Text = $"{_tracks.Count} tracks read. Lookup failed: {ex.Message}";
        }
    }

    private void TrackRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrackRow.IsSelected))
        {
            SyncSelectAllCheck();
            UpdateButtons();
        }
    }

    private void SyncSelectAllCheck()
    {
        if (_syncingSelectAll)
            return;
        _syncingSelectAll = true;
        try
        {
            if (_tracks.Count == 0)
                SelectAllCheck.IsChecked = false;
            else if (_tracks.All(t => t.IsSelected))
                SelectAllCheck.IsChecked = true;
            else if (_tracks.All(t => !t.IsSelected))
                SelectAllCheck.IsChecked = false;
            else
                SelectAllCheck.IsChecked = null;
        }
        finally
        {
            _syncingSelectAll = false;
        }
    }

    private void SelectAll_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingSelectAll)
            return;
        _syncingSelectAll = true;
        try
        {
            var check = SelectAllCheck.IsChecked == true;
            foreach (var row in _tracks)
                row.IsSelected = check;
        }
        finally
        {
            _syncingSelectAll = false;
        }
        UpdateButtons();
    }

    private void TrackList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var hasDrive = SelectedDrive is not null;
        var hasTracks = _tracks.Count > 0;
        var anyChecked = _tracks.Any(t => t.IsSelected);
        var playTarget = TrackList.SelectedItem as TrackRow ?? _tracks.FirstOrDefault(t => t.IsSelected);

        DriveBox.IsEnabled = !_busy;
        RefreshButton.IsEnabled = !_busy && !_refreshing;
        AlbumBox.IsEnabled = !_busy;
        ArtistBox.IsEnabled = !_busy;
        YearBox.IsEnabled = !_busy;
        SelectAllCheck.IsEnabled = !_busy && hasTracks;
        TrackList.IsEnabled = !_busy;
        RecordDiscCheck.IsEnabled = !_busy;

        PlayButton.IsEnabled = !_busy && hasDrive && playTarget is not null;
        RipButton.IsEnabled = !_busy && hasDrive && anyChecked;
        CancelButton.Content = _busy ? "Cancel" : "Close";
    }

    private uint ParseYear() =>
        uint.TryParse(YearBox.Text.Trim(), out var y) ? y : 0;

    private void SetBusy(bool busy, string status = "")
    {
        _busy = busy;
        RipProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (!busy)
            RipProgressBar.Value = 0;
        StatusText.Text = status;
        UpdateButtons();
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || SelectedDrive is not { } drive)
            return;
        var row = TrackList.SelectedItem as TrackRow ?? _tracks.FirstOrDefault(t => t.IsSelected);
        if (row is null)
            return;

        var title = string.IsNullOrWhiteSpace(row.Title) ? $"Track {row.Entry.Number}" : row.Title.Trim();
        var albumArtist = string.IsNullOrWhiteSpace(ArtistBox.Text) ? null : ArtistBox.Text.Trim();
        var trackArtist = row.TrackArtist ?? albumArtist;
        var album = string.IsNullOrWhiteSpace(AlbumBox.Text) ? null : AlbumBox.Text.Trim();
        var year = ParseYear();

        var previewDir = Path.Combine(Path.GetTempPath(), "DiscusDesktop", "cd-rip-preview");
        Directory.CreateDirectory(previewDir);
        var wavPath = Path.Combine(previewDir, $"{drive.DriveLetter}_{row.Entry.Number:00}.wav");

        _opCts?.Cancel();
        _opCts?.Dispose();
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;

        SetBusy(true, $"Preparing preview for {title}...");
        var progress = new Progress<double>(p => RipProgressBar.Value = Math.Clamp(p, 0, 1));
        var meta = new CdTrackMetadata(title, trackArtist, album, albumArtist, year);

        try
        {
            await CdDriveReader.ExtractTrackToWavAsync(
                drive.DriveLetter, row.Entry, wavPath, meta, progress, ct);

            var track = new Track
            {
                Id = $"cdrip:{drive.DriveLetter}:{row.Entry.Number}",
                Title = title,
                Artist = trackArtist,
                Album = album,
                AlbumArtist = albumArtist,
                Year = year > 0 ? (int)year : 0,
                Duration = row.Entry.Duration,
                Source = TrackSource.Local,
                PlaybackUri = wavPath,
            };

            _main.PlaySongs([track]);
            SetBusy(false, $"Playing {title}.");
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "Preview cancelled.");
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Could not play track: {ex.Message}");
        }
    }

    private async void Rip_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || SelectedDrive is not { } drive)
            return;

        var musicFolder = App.Settings.MusicFolder;
        if (string.IsNullOrWhiteSpace(musicFolder) || !Directory.Exists(musicFolder))
        {
            MessageBox.Show(this,
                "Set your Music folder in Settings before ripping tracks to your library.",
                "Read / Rip CD", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var selected = _tracks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
            return;

        var albumArtist = ArtistBox.Text.Trim();
        var album = AlbumBox.Text.Trim();
        var year = ParseYear();
        var safeArtist = SanitizeSegment(albumArtist, "Unknown Artist");
        var safeAlbum = SanitizeSegment(album, "Unknown Album");
        var targetDir = Path.Combine(musicFolder, safeArtist, safeAlbum);
        Directory.CreateDirectory(targetDir);

        _opCts?.Cancel();
        _opCts?.Dispose();
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;

        SetBusy(true, $"Ripping {selected.Count} track{(selected.Count == 1 ? "" : "s")}...");
        RipVisualPanel.Visibility = Visibility.Visible;
        Motion.Enter(RipVisualPanel, 0, 8, 180);
        UpdateRipVisual(BurnPhase.Verifying, 0.02);
        var completed = 0;

        try
        {
            for (var i = 0; i < selected.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var row = selected[i];
                var title = string.IsNullOrWhiteSpace(row.Title) ? $"Track {row.Entry.Number}" : row.Title.Trim();
                var safeTitle = SanitizeSegment(title, $"Track {row.Entry.Number:00}");
                var outPath = Path.Combine(targetDir, $"{row.Entry.Number:00} - {safeTitle}.wav");

                StatusText.Text = $"Ripping {i + 1} of {selected.Count}: {title}";
                var index = i;
                var total = selected.Count;
                var progress = new Progress<double>(p =>
                {
                    var overall = Math.Clamp((index + Math.Clamp(p, 0, 1)) / total, 0, 1);
                    RipProgressBar.Value = overall;
                    UpdateRipVisual(BurnPhase.Writing, overall * 0.92);
                });

                var trackArtist = row.TrackArtist ?? (string.IsNullOrWhiteSpace(albumArtist) ? null : albumArtist);
                var meta = new CdTrackMetadata(
                    title,
                    trackArtist,
                    string.IsNullOrWhiteSpace(album) ? null : album,
                    string.IsNullOrWhiteSpace(albumArtist) ? null : albumArtist,
                    year);

                await CdDriveReader.ExtractTrackToWavAsync(
                    drive.DriveLetter,
                    row.Entry,
                    outPath,
                    meta,
                    progress,
                    ct);
                completed++;
            }

            if (RecordDiscCheck.IsChecked == true && !string.IsNullOrWhiteSpace(album))
            {
                var yearInt = year > 0 ? (int?)year : null;
                if (_main.Discs.Find("CD", albumArtist, album) is null)
                {
                    _main.Discs.Add(new OwnedDisc("CD", albumArtist, album, yearInt, ReleaseId: _releaseId));
                    _main.DiscsChanged();
                }
            }

            StatusText.Text = "Scanning library...";
            UpdateRipVisual(BurnPhase.Finalizing, 0.95);
            await _main.RescanLocalAsync();
            UpdateRipVisual(BurnPhase.Complete, 1.0);
            SetBusy(false, $"Ripped {completed} track{(completed == 1 ? "" : "s")} to {targetDir}.");
        }
        catch (OperationCanceledException)
        {
            if (completed > 0)
                await _main.RescanLocalAsync();
            UpdateRipVisual(BurnPhase.Failed, RipProgressBar.Value);
            SetBusy(false, $"Rip cancelled ({completed} of {selected.Count} completed).");
        }
        catch (Exception ex)
        {
            if (completed > 0)
                await _main.RescanLocalAsync();
            UpdateRipVisual(BurnPhase.Failed, RipProgressBar.Value);
            SetBusy(false, $"Rip failed: {ex.Message}");
        }
    }

    private void UpdateRipVisual(BurnPhase phase, double fraction)
    {
        RipDiscRing.SetState(phase, fraction);
        RipPercentText.Text = $"{Math.Round(Math.Clamp(fraction, 0, 1) * 100):0}%";
        RipPhaseText.Text = phase switch
        {
            BurnPhase.Verifying => "Reading CD table of contents",
            BurnPhase.Writing => "Extracting audio tracks",
            BurnPhase.Finalizing => "Scanning library",
            BurnPhase.Complete => "CD Rip Complete",
            BurnPhase.Failed => "Rip interrupted",
            _ => "Ready",
        };
        RipPhaseSteps.Text = phase switch
        {
            BurnPhase.Verifying => "● Reading  →  Extracting  →  Library scan",
            BurnPhase.Writing => "✓ Reading  →  ● Extracting  →  Library scan",
            BurnPhase.Finalizing => "✓ Reading  →  ✓ Extracting  →  ● Library scan",
            BurnPhase.Complete => "✓ Reading  →  ✓ Extracting  →  ✓ Added to library",
            _ => "Reading  →  Extracting  →  Library scan",
        };
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            _opCts?.Cancel();
            StatusText.Text = "Cancelling...";
            CancelButton.IsEnabled = false;
        }
        else
        {
            Close();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _lookupCts?.Cancel();
        _lookupCts?.Dispose();
        _opCts?.Cancel();
        _opCts?.Dispose();
        base.OnClosing(e);
    }

    private static string SanitizeSegment(string value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }
}
