using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Compares an album's owned tracks against its official MusicBrainz release tracklist.</summary>
public partial class IncompleteAlbumWindow : Window
{
    private static readonly Brush HaveBrush = CreateFrozenBrush(0x3F, 0xB9, 0x50);
    private static readonly Brush MissingBrush = CreateFrozenBrush(0xE0, 0x9F, 0x3E);

    private sealed class TrackComparisonRow
    {
        public TrackComparisonRow(AlbumTrackItem item, bool multiDisc)
        {
            var official = item.Official;
            NumberText = multiDisc ? $"D{official.Disc} {official.Number}." : $"{official.Number}.";
            Title = official.Title;
            DurationText = official.Duration is { } d && d > TimeSpan.Zero
                ? $"{(int)d.TotalMinutes}:{d.Seconds:00}"
                : "";
            StatusText = item.Have ? "\u2713 Have" : "\u2022 Missing";
            StatusBrush = item.Have ? HaveBrush : MissingBrush;
        }

        public string NumberText { get; }
        public string Title { get; }
        public string DurationText { get; }
        public string StatusText { get; }
        public Brush StatusBrush { get; }
    }

    private readonly MainWindow _main;
    private readonly string _album;
    private readonly string _artist;
    private readonly IReadOnlyList<Track> _owned;
    private readonly SongInfoClient _info;
    private readonly Func<IReadOnlyList<Track>, IReadOnlyList<BurnTrack>> _resolveLocalPaths;

    private CancellationTokenSource? _cts;
    private AlbumCompletionReport? _report;
    private string? _releaseId;

    public IncompleteAlbumWindow(
        MainWindow main,
        LibraryGroup album,
        IReadOnlyList<Track> owned,
        HttpClient http,
        Func<IReadOnlyList<Track>, IReadOnlyList<BurnTrack>> resolveLocalPaths)
    {
        InitializeComponent();
        Owner = main;
        _main = main;
        _album = album.Name;
        _artist = !string.IsNullOrWhiteSpace(album.Artist)
            ? album.Artist!
            : owned.Select(t => t.AlbumBy ?? t.Artist).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) ?? "";
        _owned = owned;
        _info = new SongInfoClient(http);
        _resolveLocalPaths = resolveLocalPaths;

        AlbumTitleText.Text = _album;
        ArtistText.Text = string.IsNullOrWhiteSpace(_artist) ? "Unknown Artist" : _artist;
        GuideText.Text = IncompleteAlbums.HighQualitySourcesGuide(AddOns.GetMusic is not null);

        _ = LoadOfficialTracklistAsync();
    }

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private async Task LoadOfficialTracklistAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        RetryButton.Visibility = Visibility.Collapsed;
        FetchMissingButton.IsEnabled = false;
        BurnOfficialButton.IsEnabled = false;
        SummaryText.Text = "Looking up official tracklist on MusicBrainz...";
        StatusText.Text = "";
        TrackList.ItemsSource = null;

        try
        {
            var existingCd = _main.Discs.Find("cd", _artist, _album);
            var lookupDisc = existingCd ?? new OwnedDisc("cd", _artist, _album);
            var pressing = await _info.PressingAsync(lookupDisc, _owned.Count, ct);

            if (ct.IsCancellationRequested)
                return;

            if (pressing is null || pressing.Songs.Count == 0)
            {
                _report = null;
                _releaseId = null;
                SummaryText.Text = "No official CD release tracklist found on MusicBrainz.";
                RetryButton.Visibility = Visibility.Visible;
                return;
            }

            _releaseId = pressing.ReleaseId;
            var official = IncompleteAlbums.FromPressing(pressing);
            _report = IncompleteAlbums.Compare(_album, _artist, _owned, official);

            var multiDisc = official.Select(t => t.Disc).Distinct().Count() > 1;
            TrackList.ItemsSource = _report.Items.Select(i => new TrackComparisonRow(i, multiDisc)).ToList();
            SummaryText.Text = _report.Summary;

            FetchMissingButton.IsEnabled = _report.MissingCount > 0;
            BurnOfficialButton.IsEnabled = _report.Items.Any(i => i.Have && i.OwnedTrack is not null);

            if (_report.IsComplete)
                StatusText.Text = "This album matches the official release.";
        }
        catch (OperationCanceledException)
        {
            // Window closed or restarted.
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested)
                return;
            SummaryText.Text = ex.Message;
            RetryButton.Visibility = Visibility.Visible;
        }
    }

    private void Retry_Click(object sender, RoutedEventArgs e) => _ = LoadOfficialTracklistAsync();

    private void FetchMissing_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null || _report.MissingCount == 0)
            return;

        GuideText.Text = IncompleteAlbums.HighQualitySourcesGuide(AddOns.GetMusic is not null);
        GuidePanel.Visibility = Visibility.Visible;

        if (AddOns.GetMusic is { } getMusic && getMusic.FindAlbum(_artist, _album))
        {
            StatusText.Text = "Opened Get music to search for missing tracks.";
            return;
        }

        var missingQueries = _report.Items
            .Where(i => !i.Have)
            .Select(i => string.IsNullOrWhiteSpace(_artist)
                ? $"{i.Official.Title} ({_album})"
                : $"{_artist} - {i.Official.Title} ({_album})")
            .ToList();

        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, missingQueries));
            StatusText.Text = missingQueries.Count == 1
                ? "Copied 1 missing track search query to clipboard."
                : $"Copied {missingQueries.Count} missing track search queries to clipboard.";
        }
        catch
        {
            StatusText.Text = "See the high-quality sources guide below.";
        }
    }

    private void BurnOfficial_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null)
            return;

        var tracksInOfficialOrder = _report.Items
            .Where(i => i.Have && i.OwnedTrack is not null)
            .Select(i => i.OwnedTrack!)
            .ToList();

        if (tracksInOfficialOrder.Count == 0)
            return;

        var burnWindow = new BurnWindow(this, tracksInOfficialOrder, _resolveLocalPaths, (_, _) => RecordBurnedCd());
        burnWindow.Show();
    }

    private void RecordBurnedCd()
    {
        var year = _owned.Where(t => t.Year > 0).Select(t => t.Year).FirstOrDefault();
        _main.Discs.Add(new OwnedDisc("cd", _artist, _album, year > 0 ? year : null, ReleaseId: _releaseId));
        _main.DiscsChanged();
        StatusText.Text = "Burn complete — saved CD entry to your disc collection.";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        base.OnClosing(e);
    }
}
