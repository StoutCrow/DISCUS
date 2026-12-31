using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Artist pages (ArtistPage): shown over the list, from the Artists tab and from a song's menu.
public partial class MainWindow
{
    private ArtistPage? _artistPage;

    private void ArtistPageButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is { Kind: GroupKind.Artist } artist)
            ShowArtist(artist.Name);
        else
            SayInList("Pick an artist first.");
    }

    private void ShowArtist(string name)
    {
        CloseFind(restore: false);
        CloseFullPlayer(animate: false);
        HidePage();
        _artistPage ??= new ArtistPage(this, _service);
        ArtistHost.Child = _artistPage;
        ArtistHost.Visibility = Visibility.Visible;
        GroupPane.Visibility = ListPane.Visibility = AirHost.Visibility = Visibility.Hidden;
        _artistPage.Open(name);
    }

    internal void CloseArtistPage()
    {
        if (ArtistHost is not { Visibility: Visibility.Visible }) // null while the window is still being built
            return;
        _artistPage?.Stop();
        ArtistHost.Visibility = Visibility.Collapsed;
        if (AirHost.Child is not null)
            AirHost.Visibility = Visibility.Visible; // it was opened over Radio or Podcasts
        else
            GroupPane.Visibility = ListPane.Visibility = Visibility.Visible;
    }

    internal void ShowArtistSongs(LibraryGroup artist) => GoTo(Section.Artists, artist);
}
