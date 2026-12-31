using System.IO;
using System.Windows;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.App;

// The truck list: what the phones download from the server (docs/truck-list.md). "Keep offline" is about this PC; this is about the phone.
public partial class MainWindow
{
    private TruckList? _truck;

    internal TruckList Truck => _truck ??= new TruckList(App.SettingsDir, App.Settings.HistoryFolder);

    internal SubsonicClient? TruckServer => _service.Client;

    private void TruckButton_Click(object sender, RoutedEventArgs e) => ShowPage(_pages.Find(p => p.Source is TruckWindow)?.Source ?? new TruckWindow(this));

    internal void OpenSharedFolderSetting()
    {
        SettingsButton_Click(this, new RoutedEventArgs());
        _settings?.ShowTopic("Server and offline");
    }

    /// <summary>What went wrong, or null.</summary>
    internal string? ChangeTruck(Action<TruckList> change)
    {
        try
        {
            change(Truck);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The truck list could not be saved. {ex.Message}";
        }
    }

    /// <summary>In the menu of every album and playlist, also of one the phone cannot get: choosing it there says why.</summary>
    private void AddTruckItem(List<(string Text, Action Run)> items, LibraryGroup? group)
    {
        if (group is not { Kind: GroupKind.Album or GroupKind.Playlist or GroupKind.Smart })
            return;
        if (TruckSays.WhyNot(group) is { } why)
            items.Add(("Add to truck list", () => RunAsync(() => LookForTruckAsync(group, why))));
        else if (Truck.Has(KindOf(group), group.ServerId!))
            items.Add(("Take off truck list", () =>
                SayInList(ChangeTruck(t => t.Remove(new TruckPick(KindOf(group), group.ServerId!, group.Name, group.Artist)))
                    ?? $"{group.Name} is off the truck list. It leaves your phone when Discus next checks in.")));
        else
            items.Add(("Add to truck list", () => RunAsync(() => AddToTruckAsync(group))));
    }

    internal const string TruckSignIn = "Sign in to your music server first. Your phone downloads from there.";
    internal const string TruckNoAnswer = "Your music server did not answer, so Disctop cannot tell what is on it. Try again in a moment.";

    /// <summary>The playlists, and whether the server failed to give its own.</summary>
    internal async Task<(IReadOnlyList<LibraryGroup> Lists, bool Problem)> TruckPlaylistsAsync()
    {
        var (lists, message) = await _service.PlaylistsAsync();
        return (lists, message is not null && lists.Count > 0 || message?.StartsWith("Server", StringComparison.Ordinal) == true);
    }

    /// <summary>An album without a server id can still be on the server: its page of the list has not come yet, or the server was
    /// away when it did. So the server is asked before anyone is told that it is only here.</summary>
    private async Task LookForTruckAsync(LibraryGroup group, string why)
    {
        if (group.Kind == GroupKind.Album)
        {
            if (TruckServer is null)
            {
                SayInList(TruckSignIn);
                return;
            }
            var (album, read) = await _service.FindAlbumAsync(group.Artist ?? "", group.Name);
            if (!read)
            {
                SayInList(TruckNoAnswer);
                return;
            }
            if (album?.ServerId is { Length: > 0 })
            {
                await AddToTruckAsync(album);
                return;
            }
        }
        SayInList(why);
    }

    private async Task AddToTruckAsync(LibraryGroup group)
    {
        if (ChangeTruck(t => t.Add(KindOf(group), group.ServerId!, group.Name, group.Artist)) is { } problem)
        {
            SayInList(problem);
            return;
        }
        var says = Truck.Shared ? $"{group.Name} is on the truck list. Your phone downloads it on Wi-Fi when Discus next checks in."
            : $"{group.Name} is on the truck list. Your phone cannot see the list yet: choose the folder you share with it in Settings, Server and offline, under Shared with your phone.";
        SayInList(says);
        if (group.Kind != GroupKind.Album)
            return;
        // an album can be partly on the server and partly in a folder of this PC
        var songs = await _service.GroupTracksAsync(group);
        var here = songs.Tracks.Count(t => t.Source == TrackSource.Local);
        if (here > 0 && songs.Message is null && ListStatus.Text == says) // with a message the server did not answer, and every copy here would count
            SayInList($"{says} {TruckSays.Count(here, "song")} of it {(here == 1 ? "is" : "are")} only on this PC, so {(here == 1 ? "it stays" : "they stay")} here.");
    }
}