using System.IO;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The Posters tab.
public partial class AccountsWindow
{
    private void ShowPosters()
    {
        var linked = MainWindow.PosterToken is not null;
        PosterFields.Visibility = PosterLinkButton.Visibility = PosterKeyButton.Visibility = linked && !_main.PosterRefused ? Visibility.Collapsed : Visibility.Visible;
        PosterShelfButton.Visibility = PosterUnlinkButton.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
        PosterStatus.Text = !linked ? "" : _main.PosterProblem
            ?? "Posters are on. Disctop looks for them when you open Movies & TV. A title TMDB does not know keeps its plain case.";
    }

    private async void PosterLink_Click(object sender, RoutedEventArgs e)
    {
        var token = PosterTokenBox.Password.Trim();
        if (!PosterClient.IsToken(token))
        {
            PosterStatus.Text = token.Length == 0 ? "Paste your API Read Access Token first."
                : "That is not the token. Copy the long one, called API Read Access Token, not the short API key.";
            return;
        }
        PosterLinkButton.IsEnabled = false;
        PosterStatus.Text = "Asking TMDB...";
        try
        {
            await _main.LinkPostersAsync(token, _closed.Token);
            PosterTokenBox.Clear();
            ShowPosters();
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
            // the page was closed: nothing was saved
        }
        catch (Exception ex) when (ex is PosterException or InvalidOperationException)
        {
            PosterStatus.Text = ex is PosterException ? ex.Message : "Windows did not save the token, so posters stay off.";
        }
        PosterLinkButton.IsEnabled = true;
    }

    private void PosterUnlink_Click(object sender, RoutedEventArgs e)
    {
        string? left = null;
        try
        {
            if (!_main.UnlinkPosters())
                left = "Windows did not remove the token. Try again.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            left = $"The token was removed, but what TMDB said could not be deleted: {ex.Message}";
        }
        ShowPosters();
        PosterStatus.Text = left ?? "Posters are off. The token and what TMDB said were removed from this PC.";
    }

    private void PosterShelf_Click(object sender, RoutedEventArgs e) => _main.ShowMovies();

    private void PosterKey_Click(object sender, RoutedEventArgs e)
    {
        if (!MainWindow.OpenInBrowser("https://www.themoviedb.org/settings/api"))
            PosterStatus.Text = "Your browser did not open. The page is themoviedb.org/settings/api.";
    }
}
