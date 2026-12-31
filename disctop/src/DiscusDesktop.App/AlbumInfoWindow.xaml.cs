using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Looks up every song of one album on this PC, and saves what is ticked as one step that Undo takes back whole.</summary>
public partial class AlbumInfoWindow : Window
{
    private sealed record CoverTile(string Caption, BitmapImage? Image, string? Url);

    private sealed class Row(Track track) : INotifyPropertyChanged
    {
        private string _found = "Waiting...";

        public event PropertyChangedEventHandler? PropertyChanged;

        public Track Track { get; set; } = track;
        public string Title => Track.Title;
        public bool Include { get; set; } = true;
        public FoundLyrics? Lyrics { get; set; }
        public SongDetails? Details { get; set; }

        public string Found
        {
            get => _found;
            set
            {
                _found = value;
                PropertyChanged?.Invoke(this, new(nameof(Found)));
            }
        }
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly MainWindow _main;
    private readonly SongInfoClient _client = new(Http);
    private readonly CancellationTokenSource _closed = new();
    private readonly ObservableCollection<CoverTile> _covers = [new("Keep current", null, null)];
    private List<Row> _rows;
    private IReadOnlyList<SaveRecord>? _lastSave;

    internal AlbumInfoWindow(MainWindow main, IReadOnlyList<Track> songs)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        _rows = songs.Select(t => new Row(t)).ToList();
        AlbumBox.Text = songs.FirstOrDefault()?.Album ?? "";
        AlbumText.Text = $"{AlbumBox.Text} \u00b7 {songs.Count} {(songs.Count == 1 ? "song" : "songs")} on this PC";
        Songs.ItemsSource = _rows;
        Covers.ItemsSource = _covers;
        Covers.SelectedIndex = 0;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closed += (_, _) => _closed.Cancel();
        Loaded += async (_, _) => await LookUpAsync();
    }

    private static bool IsNetwork(Exception ex) => ex is HttpRequestException or TaskCanceledException or JsonException;

    private static bool IsFile(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException;

    private async Task LookUpAsync()
    {
        var ct = _closed.Token;
        var coversDone = false;
        var done = 0;
        _client.Busy = (attempt, of) => StatusText.Text = $"Song {done} of {_rows.Count}. {_client.Waiting(attempt, of)}";
        foreach (var row in _rows)
        {
            StatusText.Text = $"Looking up song {++done} of {_rows.Count}...";
            var track = row.Track;
            var found = new List<string>();
            try
            {
                if (await Task.Run(() => LocalLyrics.Read(track.PlaybackUri)) is { Synced: true })
                    found.Add("already has synced lyrics");
                else if (!string.IsNullOrWhiteSpace(track.Artist))
                {
                    var lyrics = await _client.LyricsAsync(track.Title, track.Artist, track.Album, track.Duration, ct);
                    row.Lyrics = lyrics is { Synced: true } ? lyrics : null;
                    found.Add(row.Lyrics is null ? "no synced lyrics" : "synced lyrics");
                }
                var matches = await _client.MatchesAsync(track.Title, track.Artist ?? "", track.Duration, ct);
                if (LibraryInfo.Confident(matches, track) is { } match && !string.IsNullOrWhiteSpace(track.Artist))
                {
                    row.Details = await _client.DetailsAsync(match.Id, ct, withCovers: !coversDone);
                    found.Add(row.Details.FirstReleased is { } date ? $"released {date}" : "no date");
                    found.Add($"{row.Details.Credits.Count} contributors");
                    if (!coversDone && row.Details.Covers.Count > 0)
                    {
                        coversDone = true;
                        foreach (var cover in row.Details.Covers)
                            _covers.Add(new CoverTile(cover.Caption, Decode(await _client.ImageAsync(cover.ThumbUrl, ct)), cover.ImageUrl));
                    }
                }
                else
                    found.Add("no sure match for date and contributors");
            }
            catch (Exception ex) when (IsNetwork(ex) && !ct.IsCancellationRequested)
            {
                found.Add(ex is MusicBrainzBusyException ? "MusicBrainz overloaded, open again to retry" : "lookup failed, open again to retry");
            }
            catch (Exception ex) when (IsFile(ex))
            {
                found.Add("could not read the file");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            row.Found = string.Join(", ", found);
        }
        SaveButton.IsEnabled = true;
        StatusText.Text = "Tick what you want to keep. Nothing is saved until you press Save.";
    }

    private static BitmapImage? Decode(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(bytes);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 200;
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
        var album = AlbumBox.Text.Trim();
        var (lyrics, dates, credits, rename) =
            (LyricsCheck.IsChecked == true, DateCheck.IsChecked == true, CreditsCheck.IsChecked == true, RenameCheck.IsChecked == true);
        var coverUrl = (Covers.SelectedItem as CoverTile)?.Url;
        var rows = _rows.Where(r => r.Include).ToList();
        SaveButton.IsEnabled = false;
        StatusText.Text = "Saving...";
        try
        {
            var cover = coverUrl is null ? null : await _client.ImageAsync(coverUrl, _closed.Token);
            var saved = await Task.Run(() =>
            {
                var songs = new List<(string, SongChanges)>();
                foreach (var row in rows)
                {
                    var path = row.Track.PlaybackUri;
                    var tags = SongInfoWriter.Read(path);
                    var changes = new SongChanges(
                        lyrics && !File.Exists(Path.ChangeExtension(path, ".lrc")) ? row.Lyrics?.Text : null,
                        dates && tags.FirstReleased is null ? row.Details?.FirstReleased : null,
                        credits && tags.Credits.Count == 0 && row.Details is { Credits.Count: > 0 } d ? d.Credits : null,
                        cover,
                        Album: rename && album.Length > 0 && album != row.Track.Album ? album : null);
                    if (changes.TouchesAudio || changes.Lyrics is not null)
                        songs.Add((path, changes));
                }
                return SongInfoWriter.SaveAll(songs, Path.Combine(App.SettingsDir, "song-info-backups"));
            });
            if (saved.Count == 0)
                StatusText.Text = "Nothing to save: tick something the songs are missing.";
            else
            {
                _lastSave = saved;
                UndoButton.Visibility = Visibility.Visible;
                StatusText.Text = $"Saved {saved.Count} {(saved.Count == 1 ? "song" : "songs")}. Your sync carries it to the server.";
                await RefreshAsync();
            }
        }
        catch (Exception ex) when (IsFile(ex))
        {
            StatusText.Text = $"Nothing was saved. If a song is playing, press Stop and try again. ({ex.Message})";
        }
        catch (Exception ex) when (IsNetwork(ex))
        {
            StatusText.Text = "Could not download that cover, so nothing was saved.";
        }
        SaveButton.IsEnabled = true;
    }

    private async void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSave is not { } saved)
            return;
        try
        {
            await Task.Run(() => SongInfoWriter.UndoAll(saved));
            _lastSave = null;
            UndoButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "Undone. The songs are as they were before the last save.";
            await RefreshAsync();
        }
        catch (Exception ex) when (IsFile(ex))
        {
            StatusText.Text = $"Could not undo everything. Stop playback and press Undo again. ({ex.Message})";
        }
    }

    /// <summary>After a save or undo: clear the ticks and read the files again.</summary>
    private async Task RefreshAsync()
    {
        LyricsCheck.IsChecked = DateCheck.IsChecked = CreditsCheck.IsChecked = RenameCheck.IsChecked = false;
        Covers.SelectedIndex = 0;
        foreach (var row in _rows)
            row.Track = await Task.Run(() => LocalLibraryScanner.ReadTrack(row.Track.PlaybackUri)) ?? row.Track;
        foreach (var row in _rows)
            await _main.SongChangedAsync(row.Track, namesChanged: row == _rows[^1]);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
