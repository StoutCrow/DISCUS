using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Burns a list of tracks to an Audio CD or Data CD via Windows IMAPI2.</summary>
public partial class BurnWindow : Window
{
    private static readonly Brush WarningBrush = CreateFrozenBrush(0xE0, 0x5A, 0x47);

    private sealed class DriveItem(BurnDrive drive)
    {
        public BurnDrive Drive => drive;
        public string Label => string.IsNullOrWhiteSpace(drive.DriveLetter)
            ? drive.Name
            : $"{drive.DriveLetter} — {drive.Name}";
    }

    private sealed class TrackRow
    {
        public TrackRow(int number, BurnTrack burnTrack, bool isDataMode)
        {
            BurnTrack = burnTrack;
            NumberText = $"{number}.";
            Title = burnTrack.Track.Title;
            Artist = burnTrack.Track.Artist ?? "";
            IsMissing = string.IsNullOrEmpty(burnTrack.LocalPath);
            if (IsMissing)
            {
                MetaText = "Needs offline download";
                MetaBrush = WarningBrush;
            }
            else if (isDataMode)
            {
                MetaText = $"{burnTrack.FileBytes / (1024.0 * 1024.0):0.#} MB";
                MetaBrush = Application.Current.TryFindResource("SubtleFg") as Brush ?? Brushes.Gray;
            }
            else
            {
                MetaText = burnTrack.Track.DurationText;
                MetaBrush = Application.Current.TryFindResource("SubtleFg") as Brush ?? Brushes.Gray;
            }
        }

        public BurnTrack BurnTrack { get; }
        public string NumberText { get; }
        public string Title { get; }
        public string Artist { get; }
        public bool IsMissing { get; }
        public string MetaText { get; }
        public Brush MetaBrush { get; }
    }

    private readonly ObservableCollection<BurnTrack> _tracks = [];
    private readonly Action<BurnMode, IReadOnlyList<BurnTrack>>? _onBurnSucceeded;
    private CancellationTokenSource? _burnCts;
    private bool _burning;
    private bool _refreshing;

    public BurnWindow(
        Window owner,
        IReadOnlyList<Track> songs,
        Func<IReadOnlyList<Track>, IReadOnlyList<BurnTrack>> resolveLocalPaths,
        Action<BurnMode, IReadOnlyList<BurnTrack>>? onBurnSucceeded = null)
    {
        InitializeComponent();
        Owner = owner is { IsLoaded: true } ? owner : null;
        _onBurnSucceeded = onBurnSucceeded;

        foreach (var bt in resolveLocalPaths(songs))
            _tracks.Add(bt);

        RefreshTrackList();
        UpdateCapacityAndState();
        _ = RefreshDrivesAsync();
    }

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private BurnMode CurrentMode => DataCdRadio.IsChecked == true ? BurnMode.DataCd : BurnMode.AudioCd;

    private BurnDrive? SelectedDrive => (DriveBox.SelectedItem as DriveItem)?.Drive;

    private async Task RefreshDrivesAsync()
    {
        if (_refreshing || _burning)
            return;

        _refreshing = true;
        RefreshButton.IsEnabled = false;
        var previousId = SelectedDrive?.UniqueId;

        try
        {
            var drives = await Task.Run(DiscBurner.ListDrives);
            var items = drives.Select(d => new DriveItem(d)).ToList();
            DriveBox.ItemsSource = items;

            if (items.Count > 0)
            {
                var match = previousId is not null
                    ? items.FirstOrDefault(i => i.Drive.UniqueId == previousId)
                    : null;
                DriveBox.SelectedItem = match ?? items[0];
            }
            else
            {
                DriveBox.SelectedItem = null;
            }
        }
        catch (Exception ex)
        {
            DriveBox.ItemsSource = Array.Empty<DriveItem>();
            DriveBox.SelectedItem = null;
            MediaStatusText.Text = $"Could not query optical drives: {ex.Message}";
            MediaStatusText.Foreground = WarningBrush;
        }
        finally
        {
            _refreshing = false;
            RefreshButton.IsEnabled = !_burning;
            UpdateMediaStatus();
            UpdateCapacityAndState();
        }
    }

    private void UpdateMediaStatus()
    {
        var drive = SelectedDrive;
        if (drive is null)
        {
            MediaStatusText.Text = "No CD/DVD burner detected — plug in a drive and click Refresh";
            MediaStatusText.Foreground = WarningBrush;
            return;
        }

        MediaStatusText.Text = drive.MediaDescription;
        MediaStatusText.Foreground = drive.HasMedia && drive.IsBlankOrWritable
            ? TryFindResource("SubtleFg") as Brush ?? Brushes.Gray
            : WarningBrush;
    }

    private void RefreshTrackList()
    {
        var selectedIndex = TrackList.SelectedIndex;
        var isData = CurrentMode == BurnMode.DataCd;
        TrackList.ItemsSource = _tracks.Select((t, i) => new TrackRow(i + 1, t, isData)).ToList();

        if (_tracks.Count > 0 && selectedIndex >= 0)
            TrackList.SelectedIndex = Math.Min(selectedIndex, _tracks.Count - 1);

        UpdateTrackButtons();
    }

    private void UpdateTrackButtons()
    {
        var idx = TrackList.SelectedIndex;
        var canEdit = !_burning && idx >= 0 && idx < _tracks.Count;
        UpButton.IsEnabled = canEdit && idx > 0;
        DownButton.IsEnabled = canEdit && idx < _tracks.Count - 1;
        RemoveButton.IsEnabled = canEdit;
    }

    private void UpdateCapacityAndState()
    {
        var mode = CurrentMode;
        var drive = SelectedDrive;
        var missingCount = _tracks.Count(t => string.IsNullOrEmpty(t.LocalPath));

        double used;
        double total;
        string usedText;
        string totalText;

        if (mode == BurnMode.AudioCd)
        {
            used = DiscBurnPlan.AudioSeconds(_tracks);
            total = drive is { HasMedia: true, FreeAudioSeconds: > 0 }
                ? drive.FreeAudioSeconds
                : DiscBurnPlan.Cd80Seconds;
            usedText = FormatMinutesSeconds(used);
            totalText = FormatMinutesSeconds(total);
        }
        else
        {
            used = DiscBurnPlan.DataBytes(_tracks);
            total = drive is { HasMedia: true, FreeDataBytes: > 0 }
                ? drive.FreeDataBytes
                : DiscBurnPlan.DataCdBytes;
            usedText = $"{used / (1024.0 * 1024.0):0.#} MB";
            totalText = $"{total / (1024.0 * 1024.0):0.#} MB";
        }

        var fits = DiscBurnPlan.Fits(mode, _tracks, total);
        var fraction = total > 0 ? Math.Clamp(used / total, 0, 1) : 1;

        CapacityBar.Value = fraction * 100.0;
        CapacityText.Text = $"{usedText} / {totalText}";

        var hasWarning = !fits || missingCount > 0;
        CapacityBar.Foreground = hasWarning
            ? WarningBrush
            : TryFindResource("ProgressBrush") as Brush ?? Brushes.Orange;
        CapacityText.Foreground = hasWarning
            ? WarningBrush
            : TryFindResource("TextFg") as Brush ?? Brushes.White;

        var warnings = new List<string>();
        if (_tracks.Count == 0)
            warnings.Add("No tracks queued to burn — open from a song, album, queue, or mixtape.");
        if (missingCount > 0)
            warnings.Add(missingCount == 1
                ? "1 server-only track needs to be downloaded offline before burning (or removed from this list)."
                : $"{missingCount} server-only tracks need to be downloaded offline before burning (or removed from this list).");
        if (!fits)
            warnings.Add("Tracks exceed the disc capacity — remove some tracks to fit.");
        if (drive is not null && (!drive.HasMedia || !drive.IsBlankOrWritable))
            warnings.Add("Insert a blank or writable CD to burn.");

        if (warnings.Count > 0)
        {
            WarningText.Text = string.Join(" ", warnings);
            WarningText.Foreground = WarningBrush;
            WarningText.Visibility = Visibility.Visible;
        }
        else
        {
            WarningText.Text = "";
            WarningText.Visibility = Visibility.Collapsed;
        }

        BurnButton.IsEnabled = !_burning
            && _tracks.Count > 0
            && missingCount == 0
            && fits
            && drive is { HasMedia: true, IsBlankOrWritable: true };
    }

    private static string FormatMinutesSeconds(double totalSeconds)
    {
        var rounded = Math.Max(0, (int)Math.Round(totalSeconds));
        return $"{rounded / 60}:{rounded % 60:00}";
    }

    private void SetBurningState(bool burning)
    {
        _burning = burning;
        DriveBox.IsEnabled = !burning;
        RefreshButton.IsEnabled = !burning && !_refreshing;
        AudioCdRadio.IsEnabled = !burning;
        DataCdRadio.IsEnabled = !burning;
        EjectCheck.IsEnabled = !burning;
        CancelButton.Content = burning ? "Cancel" : "Close";
        CancelButton.IsEnabled = true;
        BurnProgressBar.Visibility = burning ? Visibility.Visible : Visibility.Collapsed;
        if (burning)
            BurnProgressBar.Value = 0;

        UpdateTrackButtons();
        UpdateCapacityAndState();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = RefreshDrivesAsync();

    private void DriveBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        UpdateMediaStatus();
        UpdateCapacityAndState();
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        RefreshTrackList();
        UpdateCapacityAndState();
    }

    private void TrackList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateTrackButtons();

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        var idx = TrackList.SelectedIndex;
        if (idx <= 0 || idx >= _tracks.Count)
            return;
        (_tracks[idx - 1], _tracks[idx]) = (_tracks[idx], _tracks[idx - 1]);
        TrackList.SelectedIndex = idx - 1;
        RefreshTrackList();
    }

    private void Down_Click(object sender, RoutedEventArgs e)
    {
        var idx = TrackList.SelectedIndex;
        if (idx < 0 || idx >= _tracks.Count - 1)
            return;
        (_tracks[idx], _tracks[idx + 1]) = (_tracks[idx + 1], _tracks[idx]);
        TrackList.SelectedIndex = idx + 1;
        RefreshTrackList();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var idx = TrackList.SelectedIndex;
        if (idx < 0 || idx >= _tracks.Count)
            return;
        _tracks.RemoveAt(idx);
        RefreshTrackList();
        UpdateCapacityAndState();
    }

    private async void Burn_Click(object sender, RoutedEventArgs e)
    {
        if (_burning || SelectedDrive is not { HasMedia: true, IsBlankOrWritable: true } drive || _tracks.Count == 0)
            return;

        var mode = CurrentMode;
        var tracksSnapshot = _tracks.ToList();
        var eject = EjectCheck.IsChecked == true;

        _burnCts = new CancellationTokenSource();
        SetBurningState(true);
        StageText.Foreground = TryFindResource("SubtleFg") as Brush ?? Brushes.Gray;
        StageText.Text = "Preparing to burn...";
        BurnRegisteredBadge.Visibility = Visibility.Collapsed;
        BurnVisualPanel.Visibility = Visibility.Visible;
        Motion.Enter(BurnVisualPanel, 0, 8, 180);
        UpdateBurnVisual(BurnPhase.Verifying, 0.02);

        var progress = new Progress<(string Stage, double Fraction)>(update =>
        {
            var fraction = Math.Clamp(update.Fraction, 0, 1);
            StageText.Text = update.Stage;
            BurnProgressBar.Value = fraction;
            UpdateBurnVisual(DiscBurnPlan.ClassifyPhase(update.Stage, fraction), fraction);
        });

        try
        {
            await DiscBurner.BurnAsync(drive.UniqueId, mode, tracksSnapshot, eject, progress, _burnCts.Token);
            StageText.Foreground = TryFindResource("TextFg") as Brush ?? Brushes.White;
            StageText.Text = "Burn complete.";
            BurnProgressBar.Value = 1;
            _onBurnSucceeded?.Invoke(mode, tracksSnapshot);
            UpdateBurnVisual(BurnPhase.Complete, 1.0);
            if (_onBurnSucceeded is not null)
            {
                BurnRegisteredBadge.Visibility = Visibility.Visible;
                Motion.Enter(BurnRegisteredBadge, 0, 4, 200);
            }
        }
        catch (OperationCanceledException)
        {
            StageText.Foreground = TryFindResource("SubtleFg") as Brush ?? Brushes.Gray;
            StageText.Text = "Burn cancelled.";
            UpdateBurnVisual(BurnPhase.Failed, BurnProgressBar.Value);
        }
        catch (Exception ex)
        {
            StageText.Foreground = WarningBrush;
            StageText.Text = $"Burn failed: {ex.Message}";
            UpdateBurnVisual(BurnPhase.Failed, BurnProgressBar.Value);
        }
        finally
        {
            _burnCts?.Dispose();
            _burnCts = null;
            SetBurningState(false);
            await RefreshDrivesAsync();
        }
    }

    private void UpdateBurnVisual(BurnPhase phase, double fraction)
    {
        BurnDiscRing.SetState(phase, fraction);
        BurnPercentText.Text = $"{Math.Round(Math.Clamp(fraction, 0, 1) * 100):0}%";
        BurnPhaseText.Text = phase switch
        {
            BurnPhase.Verifying => "Verifying disc & tracks",
            BurnPhase.Writing => "Writing to CD-R",
            BurnPhase.Finalizing => "Finalizing disc",
            BurnPhase.Complete => "CD-R Burn Complete",
            BurnPhase.Failed => "Burn interrupted",
            _ => "Ready",
        };
        BurnPhaseSteps.Text = phase switch
        {
            BurnPhase.Verifying => "● Verifying  →  Writing  →  Finalizing",
            BurnPhase.Writing => "✓ Verifying  →  ● Writing  →  Finalizing",
            BurnPhase.Finalizing => "✓ Verifying  →  ✓ Writing  →  ● Finalizing",
            BurnPhase.Complete => "✓ Verifying  →  ✓ Writing  →  ✓ Finalized",
            _ => "Verifying  →  Writing  →  Finalizing",
        };
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_burning)
        {
            CancelButton.IsEnabled = false;
            StageText.Text = "Cancelling...";
            _burnCts?.Cancel();
            return;
        }
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _burnCts?.Cancel();
        base.OnClosing(e);
    }
}
