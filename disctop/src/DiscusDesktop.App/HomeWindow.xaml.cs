using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Where the app starts: what was played last and albums to pick up, as on the phone's Home.</summary>
public partial class HomeWindow : Window
{
    private const int MaxFetch = 16;

    public static readonly DependencyProperty GridColumnsProperty = DependencyProperty.Register(
        nameof(GridColumns), typeof(int), typeof(HomeWindow), new PropertyMetadata(6));

    public int GridColumns
    {
        get => (int)GetValue(GridColumnsProperty);
        set => SetValue(GridColumnsProperty, value);
    }

    private sealed record Tile(string Name, string Byline, object? Cover, Track? Song, LibraryGroup? Album)
    {
        public string Spoken => Byline.Length > 0 ? $"{Name}, {Byline}" : Name;
        public override string ToString() => Spoken; // what a screen reader says of the tile itself

        /// <summary>What it is (EP, Remaster and so on) before who made it.</summary>
        public static string By(string labels, string? artist) =>
            string.Join(" \u00B7 ", new[] { labels, TrackFormat.FormatDisplayArtist(artist) }.Where(x => !string.IsNullOrEmpty(x)));
    }

    private readonly MainWindow _main;
    private readonly PlayHistory _history;
    private readonly LibraryService _service;
    private List<Tile> _allRecent = [];
    private List<Tile> _allAlbums = [];
    private bool _closed;
    private int _load;

    internal HomeWindow(MainWindow main, PlayHistory history, LibraryService service)
    {
        InitializeComponent();
        (_main, _history, _service) = (main, history, service);
        Closed += (_, _) => _closed = true;
        // what Customize hides from the sidebar stays off Home too
        foreach (var (link, entry) in new[] { (MixesLink, "MixesButton"), (StatsLink, "StatsButton"), (YearLink, "YearButton") })
            link.Visibility = App.Settings.HiddenSidebar.Contains(entry) ? Visibility.Collapsed : Visibility.Visible;
        _ = LoadAsync();
    }

    /// <summary>The library or the history changed.</summary>
    internal void Reload() => _ = LoadAsync();

    private void HomeScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var avail = Math.Max(280, e.NewSize.Width - 48);
        var cols = Math.Clamp((int)Math.Floor(avail / 152.0), 2, 8);
        if (cols != GridColumns)
        {
            GridColumns = cols;
            ApplyGridCounts();
        }
    }

    private void ApplyGridCounts()
    {
        var cols = Math.Max(2, GridColumns);
        Recent.ItemsSource = _allRecent.Take(cols).ToList();
        Albums.ItemsSource = _allAlbums.Take(cols * 2).ToList();
    }

    private async Task LoadAsync()
    {
        var load = ++_load;
        try
        {
            _history.Refresh(); // the phone may have written since
            var songs = await _main.RecentSongsAsync(MaxFetch);
            if (_closed || load != _load)
                return;
            _allRecent = songs.Select(t => new Tile(t.Title, Tile.By(t.LabelText, t.Artist), t, t, null)).ToList();
            RecentEmpty.Visibility = songs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // newest first is the server's to say; without one, by name
            var found = await _service.AlbumsAsync(0, order: AlbumOrder.Newest);
            var newest = found.Groups.Count > 0;
            if (!newest)
                found = await _service.AlbumsAsync(0, order: AlbumOrder.Name);
            if (_closed || load != _load)
                return;
            AlbumsTitle.Text = newest ? "Recently added" : "Albums";
            _allAlbums = found.Groups.Take(MaxFetch).Select(g => new Tile(g.Name, Tile.By(g.ReleaseBadge, g.Artist), g.Cover, null, g)).ToList();
            AlbumsEmpty.Visibility = found.Groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyGridCounts();
        }
        catch (Exception ex)
        {
            AlbumsEmpty.Text = $"Could not load your library: {ex.Message}";
            AlbumsEmpty.Visibility = Visibility.Visible;
        }
    }

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Tile tile)
            return;
        if (tile.Album is { } album)
            _main.OpenAlbum(album);
        else if (tile.Song is { } song)
            _main.PlaySongs([song]);
    }

    private void Tile_Menu(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Tile tile } anchor)
            return;
        e.Handled = true;
        if (tile.Album is { } album)
            _main.ShowAlbumMenu(album, anchor);
        else if (tile.Song is { } song)
            _main.ShowSongMenu(anchor, [song], new() { Play = () => _main.PlaySongs([song]) });
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e) => _main.ShuffleEverything();

    private void Stats_Click(object sender, RoutedEventArgs e) => _main.OpenStats();

    private void Year_Click(object sender, RoutedEventArgs e) => _main.OpenYear();

    private void Mixes_Click(object sender, RoutedEventArgs e) => _main.OpenMixes((Button)sender);
}
