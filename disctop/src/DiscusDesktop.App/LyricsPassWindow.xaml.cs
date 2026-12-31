using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Finds synced lyrics for the songs on this PC that have none, shows them, and adds only the ticked ones as new
/// .lrc files. No audio file or existing lyric file is touched.</summary>
public partial class LyricsPassWindow : Window
{
    private sealed class Row(Track track, string text)
    {
        public Track Track => track;
        public string Text => text;
        public bool Include { get; set; } = true;
        public string Name => string.Join(" \u00b7 ", track.Title, track.Artist);
        public string FirstLine => LrcParser.Parse(text)?.Lines.Select(l => l.Text).FirstOrDefault(l => l.Length > 0) ?? "";
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly MainWindow _main;
    private readonly IReadOnlyList<Track> _local;
    private readonly SongInfoClient _client = new(Http);
    private readonly ObservableCollection<Row> _rows = [];
    private readonly List<(string Path, string Text)> _added = [];
    private IReadOnlyList<Track> _missing = [];
    private CancellationTokenSource? _looking;

    internal LyricsPassWindow(MainWindow main, IReadOnlyList<Track> local)
    {
        InitializeComponent();
        _main = main;
        _local = local;
        Owner = main;
        Found.ItemsSource = _rows;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closed += (_, _) => _looking?.Cancel();
        Loaded += async (_, _) => await CountAsync();
    }

    private async Task CountAsync()
    {
        StatusText.Text = "Checking your songs...";
        _missing = await Task.Run(() => LibraryInfo.MissingLyrics(_local));
        LookButton.IsEnabled = _missing.Count > 0;
        StatusText.Text = _missing.Count == 0
            ? "Every song that can be looked up already has lyrics."
            : $"{_missing.Count} of {_local.Count} songs have no synced lyrics. Look up sends their titles, artists, albums and lengths to LRCLIB. Nothing is saved until you press Add.";
    }

    private async void LookButton_Click(object sender, RoutedEventArgs e)
    {
        if (_looking is not null)
        {
            _looking.Cancel(); // the button reads Stop
            return;
        }
        var cts = _looking = new CancellationTokenSource();
        LookButton.Content = "Stop";
        SaveButton.IsEnabled = false;
        _rows.Clear();
        int done = 0, failed = 0, inARow = 0;
        try
        {
            foreach (var track in _missing)
            {
                StatusText.Text = $"Looking up {++done} of {_missing.Count}. Found {_rows.Count}.";
                try
                {
                    var found = await _client.LyricsAsync(track.Title, track.Artist!, track.Album, track.Duration, cts.Token);
                    if (found is { Synced: true })
                        _rows.Add(new Row(track, found.Text));
                    inARow = 0;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !cts.IsCancellationRequested)
                {
                    failed++;
                    if (++inARow == 5)
                        break; // the site is down or asking us to slow down
                    await Task.Delay(TimeSpan.FromSeconds(2 * inARow), cts.Token);
                }
                await Task.Delay(300, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        _looking = null;
        LookButton.Content = "Look up";
        SaveButton.IsEnabled = _rows.Count > 0;
        StatusText.Text = $"Found synced lyrics for {_rows.Count} of {done} songs checked."
            + (failed > 0 ? $" {failed} lookups failed: press Look up to try again." : "")
            + " Untick any that look wrong, then press Add.";
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var rows = _rows.Where(r => r.Include).ToList();
        SaveButton.IsEnabled = LookButton.IsEnabled = false;
        var count = 0;
        try
        {
            await Task.Run(() =>
            {
                foreach (var row in rows)
                    if (LibraryInfo.AddLyrics(row.Track, row.Text) is { } added)
                    {
                        _added.Add(added);
                        count++;
                    }
            });
            foreach (var row in rows)
                _rows.Remove(row);
            StatusText.Text = $"Added {count} lyric {(count == 1 ? "file" : "files")}. Your sync carries them to the server.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Added {count}, then stopped: {ex.Message}";
        }
        UndoButton.Visibility = _added.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LookButton.IsEnabled = true;
        SaveButton.IsEnabled = _rows.Count > 0;
        await _main.LyricsAddedAsync();
    }

    private async void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await Task.Run(() => LibraryInfo.RemoveLyrics(_added));
            _added.Clear();
            UndoButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "Undone. The lyric files added here are removed.";
            await CountAsync();
            await _main.LyricsAddedAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not remove them all: {ex.Message}";
        }
    }

    private void TimeButton_Click(object sender, RoutedEventArgs e) => _main.TimePlayingSong();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
