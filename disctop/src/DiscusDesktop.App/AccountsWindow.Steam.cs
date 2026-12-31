using System.IO;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The Steam tab. The key and the Steam ID are one saved credential, "id key", so neither is ever in a file.
public partial class AccountsWindow
{
    private const string SteamName = "steam";

    private static (string Id, string Key)? SteamLogin() =>
        CredentialStore.Read(SteamName, SteamName)?.Split(' ') is [var id, var key] ? (id, key) : null;

    private static string SteamAddress =>
#if DEBUG
        Environment.GetEnvironmentVariable("DISCUS_STEAM_URL") is { Length: > 0 } test ? test : // automated checks ask a mock
#endif
        "https://api.steampowered.com/";

    private void ShowSteam()
    {
        var linked = SteamLogin() is not null;
        SteamFields.Visibility = SteamKeyButton.Visibility = linked ? Visibility.Collapsed : Visibility.Visible;
        SteamUnlinkButton.Visibility = SteamShelfButton.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
        SteamLinkButton.Content = linked ? "Refresh" : "Link Steam";
        SteamShare.IsChecked = App.Settings.ShareSteamGames;
        SteamStatus.Text = linked ? _main.Steam.ReadAt is { } at ? $"{Games(_main.Steam.Games.Count)}, read {at.LocalDateTime:g}. Press Refresh after you buy new ones."
            : "Linked. Press Refresh to read your games." : "";
    }

    private static string Games(int count) => count == 1 ? "1 game" : $"{count} games";

    private async void SteamLink_Click(object sender, RoutedEventArgs e)
    {
        var saved = SteamLogin();
        var (typed, key) = saved ?? (SteamIdBox.Text.Trim(), SteamKeyBox.Password.Trim());
        if (typed.Length == 0 || !SteamClient.IsKey(key))
        {
            SteamStatus.Text = typed.Length == 0 ? "Type your Steam ID, or paste the link to your Steam profile." : "A Steam key is 32 letters and digits. Copy it from Steam's key page.";
            return;
        }
        SteamLinkButton.IsEnabled = SteamUnlinkButton.IsEnabled = false;
        SteamStatus.Text = "Asking Steam...";
        try
        {
            using var http = SteamClient.NewHttp();
            var steam = new SteamClient(http, key, SteamAddress);
            var id = await steam.FindIdAsync(typed, _closed.Token);
            var games = await steam.GamesAsync(id, _closed.Token);
            if (saved is null)
                CredentialStore.Save(SteamName, SteamName, $"{id} {key}");
            SteamKeyBox.Clear();
            _main.Steam.Keep(games, App.Settings.ShareSteamGames);
            _main.TitlesChanged();
            ShowSteam();
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
            // the page was closed: nothing was saved
        }
        catch (Exception ex) when (ex is SteamException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowSteam();
            SteamStatus.Text = ex switch
            {
                SteamException => ex.Message,
                InvalidOperationException => "Windows did not save the key, so Steam was not linked.",
                _ => $"The list of games could not be saved: {ex.Message}",
            };
        }
        SteamLinkButton.IsEnabled = SteamUnlinkButton.IsEnabled = true;
    }

    private void SteamUnlink_Click(object sender, RoutedEventArgs e)
    {
        CredentialStore.Delete(SteamName);
        var left = SteamLogin() is not null ? "Windows did not remove the key. Try again." : null;
        try
        {
            if (!_main.Steam.Forget())
                left ??= "Unlinked, but the list for your phone could not be deleted now. Disctop tries again the next time it starts.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            left ??= $"The key was removed, but the list of games could not be deleted: {ex.Message}";
        }
        _main.TitlesChanged();
        ShowSteam();
        SteamStatus.Text = left ?? "Unlinked. The key, your Steam ID and the list of games were removed from this PC. To end the key itself, use Steam's key page.";
    }

    private void SteamShare_Changed(object sender, RoutedEventArgs e)
    {
        if (SteamShare.IsChecked == App.Settings.ShareSteamGames)
            return; // only being shown
        App.Settings.ShareSteamGames = SteamShare.IsChecked == true;
        var problem = App.SaveSettings();
        _main.CountShelf(); // its hours per year name the games too
        if (!_main.Steam.Share(App.Settings.ShareSteamGames) && _main.Steam.Games.Count > 0)
            problem ??= "The folder shared with your phone could not be changed now. Disctop tries again the next time it starts.";
        if (problem is not null)
            SteamStatus.Text = problem;
    }

    private void SteamShelf_Click(object sender, RoutedEventArgs e) => _main.ShowGames();

    private void SteamKey_Click(object sender, RoutedEventArgs e)
    {
        if (!MainWindow.OpenInBrowser("https://steamcommunity.com/dev/apikey"))
            SteamStatus.Text = "Your browser did not open. The page is steamcommunity.com/dev/apikey.";
    }
}
