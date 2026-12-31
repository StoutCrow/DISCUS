using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Looks up lyrics, release date, contributors and covers for one local song, and saves what the user ticks.</summary>
public partial class SongInfoWindow : Window
{
    private sealed record CoverTile(string Caption, BitmapImage? Image, string? Url);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly MainWindow _main;
    private Track _track;
    private CancellationTokenSource? _search;
    private readonly SongInfoClient _client = new(Http);
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource? _details;
    private FoundLyrics? _lyrics;
    private SongDetails? _found;
    private SaveRecord? _lastSave;

    internal SongInfoWindow(MainWindow main, Track track)
    {
        InitializeComponent();
        _main = main;
        _track = track;
        Owner = main;
        ShowNames();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closed += (_, _) => _closed.Cancel();
        _client.Busy = (attempt, of) => StatusText.Text = _client.Waiting(attempt, of);
        Loaded += async (_, _) =>
        {
            await ShowCurrentAsync();
            await SearchAsync();
        };
    }

    private void ShowNames()
    {
        SongText.Text = string.Join(" \u00b7 ", new[] { _track.Title, _track.Artist }.Where(s => !string.IsNullOrWhiteSpace(s)));
        TitleBox.Text = _track.Title;
        ArtistBox.Text = _track.Artist ?? "";
        AlbumBox.Text = _track.Album ?? "";
        TitleCheck.IsChecked = ArtistCheck.IsChecked = AlbumCheck.IsChecked = false;
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (Matches.SelectedItem is not SongMatch match)
            return;
        TitleBox.Text = match.Title;
        ArtistBox.Text = match.Artist;
        AlbumBox.Text = match.Album ?? AlbumBox.Text;
        StatusText.Text = "Names copied. Tick the ones to save.";
    }

    /// <summary>The typed value when it is ticked, not empty and different from the file's.</summary>
    private static string? Correction(CheckBox check, TextBox box, string? current) =>
        check.IsChecked == true && box.Text.Trim() is { Length: > 0 } typed && typed != current ? typed : null;

    private static bool IsNetwork(Exception ex) => ex is HttpRequestException or TaskCanceledException or JsonException;

    private const string Ready = "Tick what you want to keep. Nothing is saved until you press Save.";
    private string _note = ""; // why the matches are not MusicBrainz's

    private static bool IsFile(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException;

    /// <summary>Shows what the file already holds; needs no network.</summary>
    private async Task ShowCurrentAsync()
    {
        try
        {
            var tags = await Task.Run(() => SongInfoWriter.Read(_track.PlaybackUri));
            var lines = new List<string>();
            if (tags.FirstReleased is { } date)
                lines.Add($"First released: {date}");
            if (tags.Credits.Count > 0)
                lines.Add(Describe(tags.Credits));
            CurrentText.Text = "In the file now\n" + string.Join("\n", lines);
            CurrentText.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) when (IsFile(ex))
        {
            CurrentText.Text = $"Could not read the file's tags: {ex.Message}";
            CurrentText.Visibility = Visibility.Visible;
        }
    }

    private async Task<BitmapImage?> CurrentCoverAsync() =>
        Decode(await Task.Run(() => LocalCover.Read(_track.PlaybackUri, App.Settings.MusicFolder)));

    /// <summary>After a save or undo: nothing stays ticked, so a second press cannot save again by accident.</summary>
    private async Task SettleAsync()
    {
        var before = (_track.Title, _track.Artist, _track.Album);
        _track = await Task.Run(() => LocalLibraryScanner.ReadTrack(_track.PlaybackUri)) ?? _track;
        ShowNames();
        LyricsCheck.IsChecked = DateCheck.IsChecked = CreditsCheck.IsChecked = false;
        await ShowCurrentAsync();
        if (Covers.ItemsSource is System.Collections.ObjectModel.ObservableCollection<CoverTile> tiles && tiles.Count > 0)
        {
            tiles[0] = tiles[0] with { Image = await CurrentCoverAsync() };
            Covers.SelectedIndex = 0;
        }
        await _main.SongChangedAsync(_track, before != (_track.Title, _track.Artist, _track.Album));
    }

    /// <summary>Looks up whatever is typed in the title and artist boxes.</summary>
    private async Task SearchAsync()
    {
        _search?.Cancel();
        _details?.Cancel();
        var cts = _search = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        var ct = cts.Token;
        var (title, artist) = (TitleBox.Text.Trim(), ArtistBox.Text.Trim());
        _lyrics = null;
        _found = null;
        Matches.ItemsSource = null;
        Covers.ItemsSource = null;
        MatchPanel.Visibility = DetailPanel.Visibility = RetryButton.Visibility = Visibility.Collapsed;
        LyricsCheck.IsChecked = LyricsCheck.IsEnabled = CopyButton.IsEnabled = false;
        LyricsText.Text = "";
        SaveButton.IsEnabled = true; // names can be saved with nothing found
        if (title.Length == 0)
        {
            StatusText.Text = "Type a title to search.";
            return;
        }
        StatusText.Text = "Searching LRCLIB and MusicBrainz...";
        var problems = new List<string>();
        var existing = await Task.Run(() => LocalLyrics.Read(_track.PlaybackUri));
        try
        {
            var lyrics = await _client.LyricsAsync(title, artist, _track.Album, _track.Duration, ct);
            ct.ThrowIfCancellationRequested();
            _lyrics = lyrics;
            var kind = _lyrics is null ? "None found." : _lyrics.Synced ? "Synced lyrics found." : "Plain lyrics found (no timing).";
            var have = existing is null ? "" : existing.Synced ? " This song already has synced lyrics." : " This song already has plain lyrics.";
            LyricsText.Text = _lyrics is null ? kind + have : $"{kind}{have}\n{Preview(_lyrics.Text)}";
            LyricsCheck.IsEnabled = _lyrics is not null;
            // without an artist the match is a guess: leave the choice to the user
            LyricsCheck.IsChecked = _lyrics is not null && existing is null && artist.Length > 0;
        }
        catch (Exception ex) when (IsNetwork(ex) && !ct.IsCancellationRequested)
        {
            problems.Add("Could not reach LRCLIB.");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await FindMatchesAsync(problems);
    }
    private async Task FindMatchesAsync(List<string> problems)
    {
        var ct = _search?.Token ?? _closed.Token;
        RetryButton.Visibility = Visibility.Collapsed;
        try
        {
            var (matches, _, note) = await _client.FindSongAsync(TitleBox.Text.Trim(), ArtistBox.Text.Trim(), _track.Duration, ct);
            ct.ThrowIfCancellationRequested();
            _note = note;
            if (note.Length > 0)
                problems.Add(note + " It has no contributors.");
            if (matches.Count == 0)
                problems.Add("MusicBrainz, iTunes and Deezer have no matching recording.");
            else
            {
                MatchPanel.Visibility = Visibility.Visible;
                Matches.ItemsSource = matches;
                Matches.SelectedIndex = 0; // loads its details
            }
        }
        catch (Exception ex) when (IsNetwork(ex) && !ct.IsCancellationRequested)
        {
            problems.Add(SongInfoClient.Explain(ex) + " Press Retry in a moment.");
            RetryButton.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        StatusText.Text = problems.Count > 0 ? string.Join(" ", problems) : Ready;
        if (_note.Length > 0)
            RetryButton.Visibility = Visibility.Visible;
    }

    private async void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "Asking MusicBrainz again...";
        if (Matches.SelectedItem is not SongMatch { Source.Length: 0 })
            await FindMatchesAsync([]); // nothing yet, or another source stood in
        else
            Matches_SelectionChanged(Matches, null!); // the search worked; only the details are missing
    }

    private static string Preview(string lyrics)
    {
        var lines = LrcParser.Parse(lyrics)?.Lines.Select(l => l.Text).ToArray() ?? [];
        return string.Join("\n", lines.Take(4)) + (lines.Length > 4 ? "\n..." : "");
    }

    private async void Matches_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _details?.Cancel();
        if (Matches.SelectedItem is not SongMatch match)
            return;
        var cts = _details = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _found = null;
        DetailPanel.Visibility = Visibility.Visible;
        RetryButton.Visibility = Visibility.Collapsed;
        DateCheck.IsEnabled = CreditsCheck.IsEnabled = false;
        DateCheck.IsChecked = CreditsCheck.IsChecked = false;
        DateText.Text = "Loading...";
        CopyButton.IsEnabled = true;
        CreditsText.Text = "";
        Covers.ItemsSource = null;
        try
        {
            var found = await _client.DetailsAsync(match, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            _found = found;
            StatusText.Text = _note.Length > 0 ? $"{_note} It has no contributors. {Ready}" : Ready;
            if (_note.Length > 0)
                RetryButton.Visibility = Visibility.Visible;
            DateText.Text = found.FirstReleased is not { } day ? "Not listed."
                : match.Source.Length > 0 ? $"{day} (from {match.Source}, which may mean a later edition)" : day;
            DateCheck.IsEnabled = found.FirstReleased is not null;
            CreditsText.Text = found.Credits.Count == 0 ? "None listed." : Describe(found.Credits);
            CreditsCheck.IsEnabled = found.Credits.Count > 0;
            SaveButton.IsEnabled = true;

            var tiles = new System.Collections.ObjectModel.ObservableCollection<CoverTile>
            {
                new("Keep current", await CurrentCoverAsync(), null),
            };
            Covers.ItemsSource = tiles;
            Covers.SelectedIndex = 0;
            foreach (var cover in found.Covers)
            {
                var bytes = await _client.ImageAsync(cover.ThumbUrl, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                tiles.Add(new CoverTile(cover.Caption, Decode(bytes), cover.ImageUrl));
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (IsNetwork(ex) || IsFile(ex))
        {
            if (_found is null)
            {
                StatusText.Text = SongInfoClient.Explain(ex) + " Press Retry in a moment.";
                DateText.Text = "Could not load the details.";
                RetryButton.Visibility = Visibility.Visible;
            }
            else
                StatusText.Text = "Some covers could not be loaded.";
        }
    }

    private static string Describe(IReadOnlyList<Credit> credits) => string.Join("\n",
        credits.GroupBy(c => c.Role).Select(g => $"{char.ToUpperInvariant(g.Key[0])}{g.Key[1..]}: {string.Join(", ", g)}"));

    private static BitmapImage? Decode(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(bytes);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 240;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or FileFormatException)
        {
            return null;
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = false; // before the first await, so a second press cannot start a second save
        var tile = Covers.SelectedItem as CoverTile;
        var lyrics = LyricsCheck.IsChecked == true ? _lyrics?.Text : null;
        var date = DateCheck.IsChecked == true ? _found?.FirstReleased : null;
        var credits = CreditsCheck.IsChecked == true ? _found?.Credits : null;
        // the list shows the file name for a blank title, so compare with the tag itself or that name could not be saved
        var title = Correction(TitleCheck, TitleBox, await Task.Run(() => SongInfoWriter.ReadTitle(_track.PlaybackUri)));
        var artist = Correction(ArtistCheck, ArtistBox, _track.Artist);
        var album = Correction(AlbumCheck, AlbumBox, _track.Album);
        if (lyrics is null && date is null && credits is null && tile?.Url is null && title is null && artist is null && album is null)
        {
            StatusText.Text = "Nothing is ticked.";
            SaveButton.IsEnabled = true;
            return;
        }
        StatusText.Text = "Saving...";
        try
        {
            var cover = tile?.Url is { } url ? await _client.ImageAsync(url, _closed.Token) : null;
            var changes = new SongChanges(lyrics, date, credits, cover, title, artist, album);
            _lastSave = await Task.Run(() => SongInfoWriter.Save(_track.PlaybackUri, changes, Path.Combine(App.SettingsDir, "song-info-backups")));
            UndoButton.Visibility = Visibility.Visible;
            StatusText.Text = "Saved. Your sync carries it to the server.";
            await SettleAsync();
        }
        catch (Exception ex) when (IsFile(ex))
        {
            StatusText.Text = changesFailed(ex);
        }
        catch (Exception ex) when (IsNetwork(ex))
        {
            StatusText.Text = "Could not download that cover, so nothing was saved.";
        }
        SaveButton.IsEnabled = true;

        static string changesFailed(Exception ex) =>
            $"Nothing was saved. If this song is playing, press Stop and try again. ({ex.Message})";
    }

    private async void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSave is not { } save)
            return;
        try
        {
            await Task.Run(() => SongInfoWriter.Undo(save));
            _lastSave = null;
            UndoButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "Undone. The song is as it was before the last save.";
            await SettleAsync();
        }
        catch (Exception ex) when (IsFile(ex))
        {
            StatusText.Text = $"Could not undo. If this song is playing, press Stop and try again. ({ex.Message})";
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
