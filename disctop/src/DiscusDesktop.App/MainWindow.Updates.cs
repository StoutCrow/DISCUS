using System.Windows;
using System.Windows.Threading;

namespace DiscusDesktop.App;

public partial class MainWindow
{
    private int _keeping; // offline downloads in progress

    private void SetUpUpdates()
    {
        if (Updater.Current is null)
            return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => _ = CheckForUpdateAsync();
        timer.Start();
        _ = CheckForUpdateAsync();
        // GitHub is only asked when the person has turned that on in Settings, Updates
        var github = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        github.Tick += (_, _) => _ = AutoGitHubAsync(atStart: false);
        github.Start();
        _ = AutoGitHubAsync(atStart: true);
        if (Updater.LastError is { } error) // the app closed and reopened for nothing: say why
            _ = Dispatcher.BeginInvoke(() => PromptWindow.Tell(this, "Update", $"The last update did not work: {error}"));
    }

    internal async Task<DiscusDesktop.Core.BuildInfo?> CheckForUpdateAsync()
    {
        var found = await Task.Run(() => Updater.Find());
        UpdateButton.Visibility = found is null ? Visibility.Collapsed : Visibility.Visible;
        return found;
    }

    private bool _githubApplied;

    /// <summary>The check Settings, Updates runs on request. Works whether or not automatic updates are on.</summary>
    internal async Task<string> CheckGitHubNowAsync()
    {
        if (Updater.Current is not { } current)
            return "This copy was not installed by install.ps1, so it does not update itself.";
        var (_, message) = await GitHubUpdates.CheckAsync(current);
        await CheckForUpdateAsync();
        return message;
    }

    /// <summary>With automatic updates on: looks at GitHub, and at the start of a run also installs what was found, before anything is playing.</summary>
    private async Task AutoGitHubAsync(bool atStart)
    {
        if (!App.Settings.AutoUpdateFromGitHub || Updater.Current is null)
            return;
        await CheckGitHubNowAsync();
        if (atStart && !_githubApplied && UpdateButton.Visibility == Visibility.Visible && UpdateBlocker() is null)
        {
            _githubApplied = true;
            Apply(this, goBack: false);
        }
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e) => await ApplyUpdateAsync(this);

    /// <summary>Why the app must not close right now, or null. An open window may be downloading or writing files.</summary>
    /// <param name="asking">The page that asks: it closes itself.</param>
    private string? UpdateBlocker(Window? asking = null)
    {
        if (Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w != this && w is not SettingsWindow and not PromptWindow) is { } open)
            return $"Close {open.Title} first, so nothing is cut off.";
        // pages are never visible windows: one that was left may still be downloading or hold unsaved work
        if (_pages.Find(p => !Passing(p.Source) && p.Source != asking) is { } page)
            return $"Close the {page.Source.Title} page first, so nothing is cut off.";
        if (Updater.OtherCopyOpen())
            return "Disctop is open twice. Close the other window first.";
        if (AddOns.GetMusic?.Busy is { } busy)
            return busy;
        return _keeping > 0 ? "Songs are still being saved for offline play. Try again when that has finished." : null;
    }

    internal async Task ApplyUpdateAsync(Window owner)
    {
        if (UpdateBlocker() is null && await Task.Run(() => Updater.Find(recheck: true)) is null)
        {
            await CheckForUpdateAsync();
            PromptWindow.Tell(owner, "Update", "The new build is not complete yet. Try again in a moment.");
            return;
        }
        Apply(owner, goBack: false);
    }

    internal void GoBack(Window owner)
    {
        var warning = Updater.Previous is { } previous
            ? $"Go back to build {previous.Label}? Disctop closes and opens again."
            : "Go back to the earlier version? It has no in-app updates, so returning to this one means running install.ps1 by hand.";
        if (UpdateBlocker() is not null || PromptWindow.Confirm(owner, "Go back", warning, "Go back"))
            Apply(owner, goBack: true);
    }

    private void Apply(Window owner, bool goBack)
    {
        // asked again here: a download may have started while the files were being checked
        if ((UpdateBlocker() ?? Updater.Start(goBack)) is { } why)
        {
            PromptWindow.Tell(owner, "Update", why);
            return;
        }
        Application.Current.Shutdown(); // the windows' Closing handlers still save the queue
    }
}
