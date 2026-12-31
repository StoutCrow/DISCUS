using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// "From other apps": Spotify listening and Letterboxd films.
public partial class MainWindow
{
    private void AccountsButton_Click(object sender, RoutedEventArgs e)
    {
        var open = _pages.Find(p => p.Source is AccountsWindow)?.Source;
        ShowPage(open ?? new AccountsWindow(this, _service, _http));
    }

    internal void PlaySongs(IReadOnlyList<Track> songs) => PlayList(songs, shuffle: false);

    internal Task ShowNewPlaylistAsync() => RefreshPlaylistsAsync(null);
}
