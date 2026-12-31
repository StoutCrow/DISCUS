using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

public partial class CompareVersionsWindow : Window
{
    private readonly Func<Track, string> _resolveUri;
    private readonly Func<Track, Loudness?> _measured;
    private readonly Action _pauseMain;
    private readonly Func<float> _volume;
    private readonly Action<IReadOnlyList<Track>> _sendToStudio;
    private readonly List<SongVersion> _versions;
    private readonly NAudioPlayer _preview = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private bool _loading = true;
    private char? _activeSide;

    internal CompareVersionsWindow(
        Window owner,
        Track seed,
        IReadOnlyList<Track> grouped,
        Func<Track, string> resolveUri,
        Func<Track, Loudness?> measured,
        Action pauseMain,
        Func<float> volume,
        Action<IReadOnlyList<Track>> sendToStudio)
    {
        InitializeComponent();
        Owner = owner;
        _resolveUri = resolveUri;
        _measured = measured;
        _pauseMain = pauseMain;
        _volume = volume;
        _sendToStudio = sendToStudio;

        _versions = grouped.Select(t => VersionCompare.Describe(t, _measured(t))).ToList();
        SongHeaderText.Text = seed.Title;
        SongSubText.Text = $"{seed.Artist ?? "Unknown artist"} · {_versions.Count} {(_versions.Count == 1 ? "version found" : "versions found")}";

        var labels = _versions.Select(v => v.Label).ToList();
        PickerA.ItemsSource = labels;
        PickerB.ItemsSource = labels;
        PickerA.SelectedIndex = 0;
        PickerB.SelectedIndex = _versions.Count > 1 ? 1 : 0;
        _loading = false;

        RefreshComparison();
        _tick.Tick += (_, _) => UpdatePreviewStatus();
        _preview.Ended += () => Dispatcher.BeginInvoke(StopPreview);
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closed += (_, _) =>
        {
            _tick.Stop();
            _preview.Dispose();
        };
    }

    private SongVersion? SelectedA => PickerA.SelectedIndex >= 0 && PickerA.SelectedIndex < _versions.Count ? _versions[PickerA.SelectedIndex] : null;
    private SongVersion? SelectedB => PickerB.SelectedIndex >= 0 && PickerB.SelectedIndex < _versions.Count ? _versions[PickerB.SelectedIndex] : null;

    private void Picker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
            RefreshComparison();
    }

    private void RefreshComparison()
    {
        var a = SelectedA;
        var b = SelectedB;
        if (a is null || b is null)
            return;

        KindAText.Text = $"{VersionCompare.KindLabel(a.Kind)} {(a.Track.Year > 0 ? $"({a.Track.Year})" : "")}".Trim();
        MetaAText.Text = $"{a.Track.Album ?? "Unknown album"} · {a.Track.Format ?? "Audio"} · {a.Track.Source}";
        HeadroomAText.Text = a.HeadroomSummary;

        KindBText.Text = $"{VersionCompare.KindLabel(b.Kind)} {(b.Track.Year > 0 ? $"({b.Track.Year})" : "")}".Trim();
        MetaBText.Text = $"{b.Track.Album ?? "Unknown album"} · {b.Track.Format ?? "Audio"} · {b.Track.Source}";
        HeadroomBText.Text = b.HeadroomSummary;

        SummaryText.Text = _versions.Count < 2
            ? "Only one version of this song is in your library right now. Add another release or master to compare."
            : VersionCompare.CompareSummary(a, b);
    }

    private async void ListenA_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedA is { } a)
            await PlaySideAsync('A', a);
    }

    private async void ListenB_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedB is { } b)
            await PlaySideAsync('B', b);
    }

    private async Task PlaySideAsync(char side, SongVersion version)
    {
        var uri = _resolveUri(version.Track);
        if (string.IsNullOrWhiteSpace(uri))
        {
            PlaybackStatusText.Text = $"No playable source for Version {side}.";
            return;
        }

        _pauseMain();
        var pos = _activeSide is not null ? _preview.Position : TimeSpan.Zero;
        var gain = VersionCompare.LevelMatchedGain(version.Track, _measured(version.Track));
        _preview.Volume = _volume();
        _activeSide = side;
        StopButton.IsEnabled = true;

        try
        {
            var ok = await _preview.PlayAsync(uri, gain);
            if (!ok)
                return;
            if (pos > TimeSpan.Zero && pos < _preview.Duration)
                _preview.Seek(pos);
            _tick.Start();
            UpdatePreviewStatus();
        }
        catch (Exception ex)
        {
            PlaybackStatusText.Text = $"Could not preview Version {side}: {ex.Message}";
            StopPreview();
        }
    }

    private void UpdatePreviewStatus()
    {
        if (_activeSide is null)
            return;
        PlaybackStatusText.Text = $"Previewing Version {_activeSide} (level-matched) · {_preview.Position:m\\:ss} / {_preview.Duration:m\\:ss}";
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopPreview();

    private void StopPreview()
    {
        _tick.Stop();
        _preview.Stop();
        _activeSide = null;
        StopButton.IsEnabled = false;
        PlaybackStatusText.Text = "Stopped.";
    }

    private void SendStudio_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedA is not { } a || SelectedB is not { } b)
            return;
        StopPreview();
        var pair = ReferenceEquals(a.Track, b.Track) ? new[] { a.Track } : new[] { a.Track, b.Track };
        _sendToStudio(pair);
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
