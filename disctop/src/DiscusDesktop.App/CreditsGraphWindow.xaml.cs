using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

public partial class CreditsGraphWindow : Window
{
    private sealed record DiscRow(OwnedDisc Disc, string Title, string Subtitle);
    private sealed record AlbumRow(LibraryGroup Album, string Title, string Subtitle);
    private sealed record VideoRow(MusicVideoLink Link, string Title, string Subtitle);

    private readonly MainWindow _main;
    private readonly IReadOnlyList<LibraryGroup> _albums;

    public CreditsGraphWindow(MainWindow main, string personOrStudio, IReadOnlyList<LibraryGroup> albums)
    {
        InitializeComponent();
        Owner = main;
        _main = main;
        _albums = albums;
        QueryBox.Text = personOrStudio;
        LoadGraph(personOrStudio);
    }

    private void LoadGraph(string personOrStudio)
    {
        var query = personOrStudio.Trim();
        _main.Discs.Read();
        _main.DiscDetails.Read();
        var videoStore = new MusicVideosStore(App.SettingsDir);

        var result = ExtendedCredits.FindMatches(
            query,
            _main.Discs.All(),
            _main.DiscDetails.All(),
            _albums,
            videoStore.All(),
            videoStore);

        Title = $"Credits Graph — {result.Query}";
        HeadingText.Text = string.IsNullOrEmpty(result.Query) ? "Credits Graph" : $"Credited: {result.Query}";
        SummaryText.Text = $"{result.Discs.Count} {(result.Discs.Count == 1 ? "disc" : "discs")}  \u00b7  " +
            $"{result.Albums.Count} {(result.Albums.Count == 1 ? "album" : "albums")}  \u00b7  " +
            $"{result.Videos.Count} {(result.Videos.Count == 1 ? "music video" : "music videos")}";

        DiscsList.ItemsSource = result.Discs.Select(m => new DiscRow(
            m.Disc,
            $"{m.Disc.Album}" + (m.Disc.Year is > 0 ? $" ({m.Disc.Year})" : ""),
            $"{m.Disc.Format.ToUpperInvariant()}  \u00b7  {m.Disc.Artist}  \u00b7  Roles: {string.Join(", ", m.Roles)}")).ToList();
        DiscsSection.Visibility = result.Discs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        AlbumsList.ItemsSource = result.Albums.Select(m => new AlbumRow(
            m.Album,
            $"{m.Album.Name}" + (m.Album.Year > 0 ? $" ({m.Album.Year})" : ""),
            $"{m.Album.Artist}  \u00b7  Roles: {string.Join(", ", m.Roles)}")).ToList();
        AlbumsSection.Visibility = result.Albums.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        VideosList.ItemsSource = result.Videos.Select(m =>
        {
            var cutSummary = m.Cuts.Count > 0
                ? string.Join(", ", m.Cuts.Select(c => c.Name))
                : "Linked video";
            var title = !string.IsNullOrWhiteSpace(m.Video.Title) ? m.Video.Title : m.Video.SongKey.Replace("|", " — ");
            return new VideoRow(
                m.Video,
                title,
                $"{cutSummary}  \u00b7  Roles: {string.Join(", ", m.Roles)}");
        }).ToList();
        VideosSection.Visibility = result.Videos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        EmptyText.Visibility = result.TotalCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = result.TotalCount == 0 ? "No matches found." : $"Showing all {result.TotalCount} connections.";
    }

    private void Filter_Click(object sender, RoutedEventArgs e) => LoadGraph(QueryBox.Text);

    private void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            LoadGraph(QueryBox.Text);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void OpenDisc_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DiscRow row })
        {
            Close();
            _main.ShowDiscPage(row.Disc, null, missing: false);
        }
    }

    private void OpenAlbum_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AlbumRow row })
        {
            Close();
            _main.OpenFromShelf(row.Album, _main, AnalogLook.Cd, missing: false);
        }
    }

    private void OpenVideo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: VideoRow row })
        {
            var parts = row.Link.SongKey.Split('|');
            var artist = parts.Length >= 1 ? parts[0] : "";
            var album = parts.Length >= 3 ? parts[1] : "";
            var title = !string.IsNullOrWhiteSpace(row.Link.Title) ? row.Link.Title : (parts.Length >= 3 ? parts[2] : parts.ElementAtOrDefault(1) ?? "Music Video");
            var song = new Track
            {
                Id = row.Link.SongKey,
                Title = title,
                Artist = artist,
                Album = album,
                Duration = TimeSpan.Zero,
                Source = TrackSource.Local,
                PlaybackUri = row.Link.LocalPath ?? row.Link.ServerUrl ?? "",
            };
            Close();
            _main.OpenMusicVideo(song);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
