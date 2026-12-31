using System.IO;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Smart playlists: rules the person sets, filled by LibraryService.
public partial class MainWindow
{
    private void InitSmart()
    {
        _service.Smart = new SmartPlaylists(Path.Combine(App.SettingsDir, "smart-playlists.json"));
        _service.Smart.Saved += ShareMade;
        _service.Ratings = new LocalRatings(Path.Combine(App.SettingsDir, "local-ratings.json"));
        _service.Listening = () =>
        {
            _history.Refresh();
            return _history.Heard();
        };
    }

    private void AddSmartItems(List<(string Text, Action Run)> items, LibraryGroup? group)
    {
        items.Add(("New smart playlist...", () => RunAsync(() => EditSmartAsync(null))));
        if (group is not { Kind: GroupKind.Smart } || _service.Smart?.Find(group.Key["smart|".Length..]) is not { } list)
            return;
        items.Add(("Edit rules...", () => RunAsync(() => EditSmartAsync(list))));
        items.Add(("Delete smart playlist...", () => RunAsync(() => DeleteSmartAsync(list))));
    }

    private Task EditSmartAsync(SmartPlaylist? list)
    {
        // a new one starts as an example that can be changed or cleared
        var window = new SmartWindow(this, list ?? new SmartPlaylist
        {
            Id = Guid.NewGuid().ToString("N"), Name = "Forgotten favourites", MinRating = 4, NotPlayedMonths = 3,
        });
        window.Closed += (_, _) => RunAsync(async () =>
        {
            if (window.Result is not { } made)
                return;
            var saved = _service.Smart!.Put(made);
            HidePage();
            await RefreshPlaylistsAsync("smart|" + made.Id);
            if (!saved)
                SayInList("The playlist could not be saved, so it will be gone after a restart.");
        });
        ShowPage(window);
        return Task.CompletedTask;
    }

    private async Task DeleteSmartAsync(SmartPlaylist list)
    {
        if (!PromptWindow.Confirm(this, "Delete smart playlist", $"Delete the smart playlist {list.Name}? The songs stay in your library.", "Delete"))
            return;
        var removed = _service.Smart!.Remove(list.Id);
        await RefreshPlaylistsAsync(null);
        SayInList(removed ? $"Deleted {list.Name}." : $"{list.Name} could not be deleted from disk.");
    }
}
