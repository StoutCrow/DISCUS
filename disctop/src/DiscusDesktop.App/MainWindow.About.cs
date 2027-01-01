using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

// The description of the album on show. It is asked for only when "About" is pressed, and kept until the app closes.
public partial class MainWindow
{
    private readonly Dictionary<string, ArtistBio?> _abouts = [];
    private string _aboutKey = "", _aboutArtist = "", _aboutAlbum = "";

    private void ShowAbout(LibraryGroup group)
    {
        var artist = _shown.Select(t => t.AlbumArtist is { Length: > 0 } a ? a : t.Artist).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) ?? "";
        var key = artist + "\n" + group.Name;
        var album = group.Kind == GroupKind.Album && artist.Length > 0;
        AlbumAboutButton.Visibility = album ? Visibility.Visible : Visibility.Collapsed;
        if (album && key == _aboutKey)
            return; // the same album, redrawn
        (_aboutKey, _aboutArtist, _aboutAlbum) = (album ? key : "", artist, group.Name);
        AlbumAboutBox.Visibility = Visibility.Collapsed;
    }

    private async void AlbumAboutButton_Click(object sender, RoutedEventArgs e)
    {
        if (AlbumAboutBox.Visibility == Visibility.Visible)
        {
            AlbumAboutBox.Visibility = Visibility.Collapsed;
            return;
        }
        var key = _aboutKey;
        AlbumAboutBox.Visibility = Visibility.Visible;
        if (!_abouts.TryGetValue(key, out var about))
        {
            ShowAboutText("Looking...", null);
            try
            {
                about = await new SongInfoClient(_http).AlbumAboutAsync(_aboutArtist, _aboutAlbum);
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                if (key == _aboutKey)
                    ShowAboutText("Could not look it up. Check the connection and press About again.", null);
                return;
            }
            _abouts[key] = about;
        }
        if (key == _aboutKey)
            ShowAboutText(about?.Text ?? "No description of this album was found.", about?.Url);
    }

    private void ShowAboutText(string text, string? url)
    {
        AlbumAboutText.Text = text;
        AlbumAboutLink.NavigateUri = url is null ? null : new Uri(url);
        AlbumAboutSource.Text = url is null ? "" : url.Contains("last.fm") ? "From Last.fm" : "From TheAudioDB";
    }

    private void AlbumAboutLink_Navigate(object sender, RequestNavigateEventArgs e)
    {
        if (e.Uri.Scheme == Uri.UriSchemeHttps)
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }
}