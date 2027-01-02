using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Set on the Library and Playlists entries while a page covers them, so only one place is highlighted.</summary>
public static class NavState
{
    public static readonly DependencyProperty MutedProperty = DependencyProperty.RegisterAttached(
        "Muted", typeof(bool), typeof(NavState), new PropertyMetadata(false));

    public static bool GetMuted(DependencyObject d) => (bool)d.GetValue(MutedProperty);

    public static void SetMuted(DependencyObject d, bool value) => d.SetValue(MutedProperty, value);
}

/// <summary>The sidebar: Home, the folding tool groups and which entry is highlighted. Names are in docs/interface.md.</summary>
public partial class MainWindow
{
    private (Button Header, Panel Items, string Name, string Label)[] NavGroups =>
    [
        (MixingGroup, MixingPanel, "Mixing", "Mixing"),
        (TidyGroup, TidyPanel, "Tidy up", "Tidy up"),
        (ListeningGroup, ListeningPanel, "Listening", "Listening"),
        (MediaGroup, MediaPanel, "Media", "Media"),
        (AddGroup, AddPanel, "Add music", "Add music"),
    ];

    private void HomeButton_Click(object sender, RoutedEventArgs e) => ShowHome();

    internal void ShowHome() => ShowPage(_pages.Find(p => p.Source is HomeWindow)?.Source ?? new HomeWindow(this, _history, _service));

    private void ReloadHome() => (_shownPage?.Source as HomeWindow)?.Reload();

    internal void OpenAlbum(LibraryGroup album)
    {
        (_askedFor, _backArtist) = (null, null);
        GoTo(Section.Albums, album);
    }

    /// <summary>The last songs played, newest first, for Home.</summary>
    internal Task<IReadOnlyList<Track>> RecentSongsAsync(int count) =>
        _history.MostPlayedAsync(DateTime.MinValue, _client is null ? null : App.Settings.ServerUrl, _service.LocalTracks,
            _service.ServerSongAsync, count, latestFirst: true);

    internal void ShuffleEverything() => ShuffleButton_Click(this, new RoutedEventArgs());

    internal void OpenStats() => StatsButton_Click(this, new RoutedEventArgs());

    internal void OpenYear() => YearButton_Click(this, new RoutedEventArgs());

    internal void OpenMixes(FrameworkElement anchor) => ShowMixes(anchor);

    private void NavGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = NavGroups.First(g => g.Header == sender);
        var open = App.Settings.OpenGroups;
        if (group.Items.Visibility == Visibility.Visible)
            open.Remove(group.Name);
        else
        {
            open.Clear(); // one at a time keeps the sidebar short
            open.Add(group.Name);
        }
        App.SaveSettings(); // a lost choice only means a folded group next time
        ApplyGroups();
        if (group.Items.Visibility == Visibility.Visible)
            Motion.Enter((FrameworkElement)group.Items, fromY: -8, ms: 200);
    }

    private ButtonBase? PlaceOf(Window? w) => w switch
    {
        HomeWindow => HomeButton,
        AutoDjWindow => DjButton,
        MixtapeWindow => MixtapesButton,
        StudioWindow => StudioButton,
        TransitionWindow => TransitionsButton,
        StatsWindow => StatsButton,
        YearWindow => YearButton,
        CollectionStatsWindow => CollectionButton,
        TruckWindow => TruckButton,
        DiaryWindow => DiaryButton,
        ReaderWindow => ReadButton,
        PhotosWindow => PhotosButton,
        RecordWindow => RecordButton,
        CastWindow => CastButton,
        ConvertWindow => ConvertButton,
        AccountsWindow => AccountsButton,
        BarcodeWindow => ScanBarcodeButton,
        LyricsPassWindow => LyricsPassButton,
        MetadataWindow => MetadataButton,
        CleanupWindow => CleanupButton,
        _ when IsGetMusic(w) => GetMusicButton,
        SettingsWindow => SettingsButton,
        _ => null,
    };

    /// <summary>A group shows while Customize leaves it an entry, and is unfolded when asked or when you are in it.</summary>
    private void ApplyGroups()
    {
        var here = PlaceOf(_shownPage?.Source);
        foreach (var (header, items, name, label) in NavGroups)
        {
            var any = items.Children.OfType<ButtonBase>().Any(b => b.Visibility == Visibility.Visible);
            var open = any && (App.Settings.OpenGroups.Contains(name) || (here is not null && items.Children.Contains(here)));
            header.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            items.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            header.Content = $"{(open ? "\u25BE" : "\u25B8")}  {label.ToUpperInvariant()}";
            AutomationProperties.SetName(header, $"{label}, {(open ? "open" : "closed")}");
        }
    }

    private void ApplyHighlight()
    {
        if (ShelfButtons.Children.Count == 0 && ShelfHost is not null) // also called while the window is still being built
            BuildShelfButtons();
        var here = PlaceOf(_shownPage?.Source) ?? ShelfPlace();
        ButtonBase[] places = [HomeButton, SettingsButton, ScanFolderButton, .. OptionalSidebar.Where(b => b is Button), .. ShelfButtons.Children.OfType<Button>()];
        foreach (var button in places)
        {
            if (button == here)
            {
                button.SetResourceReference(Control.BackgroundProperty, "SelectionBg");
                button.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                button.ClearValue(Control.BackgroundProperty);
                button.ClearValue(Control.FontWeightProperty);
            }
        }
        NavState.SetMuted(LibraryNav, here is not null);
        NavState.SetMuted(PlaylistsTab, here is not null);
        ApplyShelfChrome();
    }
}
