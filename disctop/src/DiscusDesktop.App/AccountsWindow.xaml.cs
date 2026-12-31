using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.App;

/// <summary>Spotify listening and Letterboxd films, set against the library. Nothing is read from either until asked,
/// and downloads only start in Get music when the person presses Download there.</summary>
public partial class AccountsWindow : Window
{
    private sealed record SongRow(SyncSong Song, SyncMatch? Match)
    {
        public string Title => Song.Title;
        public string Artist => Song.Artist ?? "";
        public string State => Match switch
        {
            SyncMatch.Add => "In your library",
            SyncMatch.Unsure => "You may have this",
            SyncMatch.Missing => "Not in your library",
            _ => "Not on this PC",
        };
        public Visibility GetVisibility => Match is SyncMatch.Add || AddOns.GetMusic is null ? Visibility.Collapsed : Visibility.Visible;
        public string GetName => $"Get music: {Title}, {Artist}";
    }

    private sealed record FilmRow(Film Film, IReadOnlyList<LibraryGroup> Found)
    {
        public string Heading => (Film.Year.Length > 0 ? $"{Film.Title} ({Film.Year})" : Film.Title)
            + (Film.Rating > 0 ? $"   {Film.Rating:0.#} stars" : "");
        public string Albums => Found.Count == 0 ? "No soundtrack in your library"
            : string.Join(", ", Found.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Count() == 1 && !string.IsNullOrWhiteSpace(g.First().Artist) ? $"{g.Key} by {g.First().Artist}" : g.Key));
        public Visibility PlayVisibility => Found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility FindVisibility => Found.Count > 0 || AddOns.GetMusic is null ? Visibility.Collapsed : Visibility.Visible;
        public string PlayName => $"Play the soundtrack of {Film.Title}";
        public string PlaylistName => $"Make a playlist of the soundtrack of {Film.Title}";
        public string FindName => $"Find the soundtrack of {Film.Title}";
    }

    private readonly MainWindow _main;
    private readonly LibraryService _service;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _closed = new();
    private List<SongRow> _songs = [];
    private List<FilmRow> _films = [];

    internal AccountsWindow(MainWindow main, LibraryService service, HttpClient http)
    {
        InitializeComponent();
        (_main, _service, _http) = (main, service, http);
        Owner = main;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closed += (_, _) => _closed.Cancel();
        ClientIdBox.Text = App.Settings.SpotifyClientId ?? "";
        RedirectBox.Text = SpotifyAuth.RedirectUri;
        ShowConnected();
    }

    private void Account_Changed(object sender, RoutedEventArgs e)
    {
        if (PostersPanel is null)
            return; // still loading
        foreach (var (tab, panel) in new (RadioButton, FrameworkElement)[] { (SpotifyTab, SpotifyPanel), (FilmsTab, FilmsPanel), (SteamTab, SteamPanel), (PostersTab, PostersPanel) })
            panel.Visibility = tab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (SteamTab.IsChecked == true)
            ShowSteam();
        if (PostersTab.IsChecked == true)
            ShowPosters();
    }

    // ---- Spotify ----

    private void ShowConnected()
    {
        var connected = CredentialStore.Read(SpotifyLogin.Name, ClientIdBox.Text.Trim()) is not null;
        SetupFields.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        DisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        CredentialStore.Delete(SpotifyLogin.Name);
        _songs = [];
        ShowSongs();
        ShowConnected();
        SpotifyStatus.Text = "Disconnected. The saved Spotify sign-in was removed from this PC.";
    }

    private async void Show_Click(object sender, RoutedEventArgs e)
    {
        var range = new[] { Weeks }.Concat(((Panel)Weeks.Parent).Children.OfType<RadioButton>()).First(r => r.IsChecked == true).Tag as string;
        ShowButton.IsEnabled = DisconnectButton.IsEnabled = false;
        _songs = [];
        ShowSongs();
        SpotifyStatus.Text = "Reading...";
        try
        {
            var spotify = await SpotifyLogin.ConnectAsync(_http, ClientIdBox.Text.Trim(), t => SpotifyStatus.Text = t, _closed.Token);
            ShowConnected();
            var songs = string.IsNullOrEmpty(range)
                ? await spotify.RecentSongsAsync(_closed.Token)
                : await spotify.TopSongsAsync(range, _closed.Token);
            var local = _service.LocalTracks.Select(SyncSong.From).ToList();
            var server = _service.Client is { } client ? new SubsonicPlaylists(client) : null;
            var asked = server is not null;
            foreach (var song in songs)
            {
                SpotifyStatus.Text = $"Looking in your library... {_songs.Count + 1} of {songs.Count}";
                SyncMatch? match;
                try
                {
                    match = await Task.Run(() => Holdings.CheckAsync(song, local, server, _closed.Token), _closed.Token);
                }
                catch (Exception ex) when (ex is HttpRequestException or Core.Subsonic.SubsonicException or System.Text.Json.JsonException
                    || (ex is TaskCanceledException && !_closed.IsCancellationRequested))
                {
                    server = null; // one failed call is enough: the rest is checked against this PC only
                    match = await Holdings.CheckAsync(song, local, null, _closed.Token);
                }
                _songs.Add(new SongRow(song, match));
            }
            ShowSongs();
            var missing = _songs.Count(r => r.Match is SyncMatch.Missing or null);
            SpotifyStatus.Text = songs.Count == 0 ? "Spotify has nothing to show for this yet."
                : server is not null ? $"From Spotify: {songs.Count} songs, {missing} not in your library."
                : $"From Spotify: {songs.Count} songs. {(asked ? "The server did not answer" : "No server is connected")}, so only this PC was checked.";
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            SpotifyStatus.Text = ex switch
            {
                SyncException s => s.Message,
                OperationCanceledException => "No answer in time.",
                HttpRequestException => "Could not reach Spotify. Check your connection.",
                _ => $"That did not work: {ex.Message}",
            };
            ShowConnected();
        }
        ShowButton.IsEnabled = DisconnectButton.IsEnabled = true;
    }

    private void MissingOnly_Click(object sender, RoutedEventArgs e) => ShowSongs();

    private void ShowSongs() =>
        Songs.ItemsSource = MissingOnly.IsChecked == true ? _songs.Where(r => r.Match is SyncMatch.Missing or null).ToList() : _songs.ToList();

    private void GetSong_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SongRow row && AddOns.GetMusic?.FindSong(row.Artist.Split(';')[0], row.Title) == false)
            SpotifyStatus.Text = "Get music is busy. Try again when it has finished.";
    }

    // ---- Letterboxd ----

    private async void Choose_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose your Letterboxd export", Filter = "Letterboxd export (*.zip;*.csv)|*.zip;*.csv" };
        if (dialog.ShowDialog(_main) == true)
            await LoadFilmsAsync(dialog.FileName);
    }

    internal async Task LoadFilmsAsync(string path)
    {
        ChooseButton.IsEnabled = AllButton.IsEnabled = false;
        FilmStatus.Text = "Reading...";
        try
        {
            var films = await Task.Run(() => Letterboxd.Read(path), _closed.Token);
            var (albums, problem) = await SoundtracksAsync();
            _films = films.Select(f => new FilmRow(f, albums.GetValueOrDefault(Letterboxd.Key(f.Title)) ?? []))
                .OrderByDescending(r => r.Found.Count > 0).ThenByDescending(r => r.Film.Rating)
                .ThenBy(r => r.Film.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            ShowFilms();
            var found = _films.Count(r => r.Found.Count > 0);
            FilmStatus.Text = $"{_films.Count} films, {found} with a soundtrack in your library." + (problem is null ? "" : " " + problem);
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            FilmStatus.Text = ex.Message;
        }
        ChooseButton.IsEnabled = true;
        AllButton.IsEnabled = _films.Any(r => r.Found.Count > 0);
    }

    /// <summary>The library's soundtrack albums by the film they name.</summary>
    private async Task<(Dictionary<string, List<LibraryGroup>> Albums, string? Problem)> SoundtracksAsync()
    {
        var all = new Dictionary<string, LibraryGroup>();
        var seen = new HashSet<string>();
        string? problem = null;
        for (var page = 0; ; page++)
        {
            var got = await _service.AlbumsAsync(page, seen, _closed.Token, AlbumOrder.Name);
            foreach (var album in got.Groups)
                if (!all.TryGetValue(album.Key, out var had) || had.ServerId is null)
                    all[album.Key] = album;
            if (got.Message is { } message && message != "No albums found.")
                problem = message;
            if (!got.HasMore)
                break;
        }
        return (all.Values.Select(a => (Film: Letterboxd.SoundtrackOf(a.Name), Album: a)).Where(x => x.Film is not null)
            .GroupBy(x => x.Film!).ToDictionary(g => g.Key, g => g.Select(x => x.Album).ToList()), problem);
    }

    private void FoundOnly_Click(object sender, RoutedEventArgs e) => ShowFilms();

    private void ShowFilms() => Films.ItemsSource = FoundOnly.IsChecked == true ? _films.Where(r => r.Found.Count > 0).ToList() : _films;

    /// <summary>The albums' songs, each once. <c>Problem</c> is set when a server album could not be read in full.</summary>
    private async Task<(IReadOnlyList<Track> Tracks, string? Problem)> TracksAsync(IEnumerable<LibraryGroup> albums)
    {
        var tracks = new List<Track>();
        string? problem = null;
        foreach (var album in albums.OrderBy(a => a.ServerId is null).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var got = await _service.GroupTracksAsync(album, _closed.Token);
            tracks.AddRange(got.Tracks);
            if (album.ServerId is not null && got.Message is not null)
                problem = got.Message;
        }
        return (Letterboxd.EachOnce(tracks), problem);
    }

    private void PlayFilm_Click(object sender, RoutedEventArgs e) => Run(async () =>
    {
        var row = (FilmRow)((FrameworkElement)sender).DataContext;
        var (tracks, _) = await TracksAsync(row.Found);
        if (tracks.Count == 0)
            FilmStatus.Text = "Those songs could not be read just now.";
        else
            _main.PlaySongs(tracks);
    });

    private void PlaylistFilm_Click(object sender, RoutedEventArgs e) => Run(async () =>
    {
        var row = (FilmRow)((FrameworkElement)sender).DataContext;
        await MakePlaylistAsync($"{row.Film.Title} soundtrack", row.Found);
    });

    private void PlaylistAll_Click(object sender, RoutedEventArgs e) => Run(() =>
        MakePlaylistAsync("Film soundtracks", _films.SelectMany(r => r.Found).DistinctBy(a => a.Key)));

    private async Task MakePlaylistAsync(string name, IEnumerable<LibraryGroup> albums)
    {
        if (_service.Client is null)
        {
            FilmStatus.Text = "Playlists live on your server. Connect to it, or use Play.";
            return;
        }
        FilmStatus.Text = $"Making {name}...";
        var lists = await _service.PlaylistsAsync(_closed.Token);
        if (lists.Groups.Any(g => g.ServerId is not null && g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            FilmStatus.Text = $"You already have a playlist called {name}.";
            return;
        }
        var (tracks, problem) = await TracksAsync(albums);
        if (problem is not null)
        {
            FilmStatus.Text = $"Nothing was made, because not every album could be read. {problem}";
            return;
        }
        var onServer = tracks.Count(t => t.Source == TrackSource.Server);
        // a server playlist takes the server's songs; when there are none, the playlist is kept on this PC
        var songs = onServer > 0 ? tracks.Where(t => t.Source == TrackSource.Server).ToList() : tracks.ToList();
        var error = await _service.CreatePlaylistAsync(name, songs, _closed.Token);
        FilmStatus.Text = error ?? $"Made {name} with {songs.Count} song{(songs.Count == 1 ? "" : "s")}."
            + (tracks.Count > songs.Count ? $" Left out, because they are only on this PC: {tracks.Count - songs.Count}." : "");
        if (error is null)
            await _main.ShowNewPlaylistAsync();
    }

    private void FindFilm_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is FilmRow row && AddOns.GetMusic?.FindAlbum(row.Film.Title, "soundtrack") == false)
            FilmStatus.Text = "Get music is busy. Try again when it has finished.";
    }

    private async void Run(Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            FilmStatus.Text = $"That did not work: {ex.Message}";
        }
    }
}
