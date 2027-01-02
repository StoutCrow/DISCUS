using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DiscusDesktop.App;

/// <summary>Puts the choices of the Customize page on the window: which sidebar buttons and library tabs show, and the turntable.
/// Home, Library, Add music folder and Settings always show, so there is always a way back.</summary>
public partial class MainWindow
{
    internal ButtonBase[] OptionalSidebar =>
    [
        PlaylistsTab, CollectionButton, MixesButton, DjButton, MixtapesButton, StudioButton, TransitionsButton, StatsButton, YearButton, TruckButton, DiaryButton, AccountsButton,
        MetadataButton, LyricsPassButton, CleanupButton, .. AddOns.GetMusic is null ? Array.Empty<ButtonBase>() : [GetMusicButton], ScanBarcodeButton, DigitizeButton, ReadButton, PhotosButton, RecordButton, CastButton, ConvertButton,
    ];

    internal RadioButton[] LibraryTabs => [.. Tabs.Children.OfType<RadioButton>().Where(t => t != SearchTab)];

    internal void ApplyLayout()
    {
        var hidden = App.Settings.HiddenSidebar;
        foreach (var button in OptionalSidebar)
            button.Visibility = hidden.Contains(button.Name) ? Visibility.Collapsed : Visibility.Visible;
        var tabs = LibraryTabs;
        var none = tabs.All(t => App.Settings.HiddenTabs.Contains((string)t.Tag)); // a damaged file must not leave the library empty
        foreach (var tab in tabs)
            tab.Visibility = !none && App.Settings.HiddenTabs.Contains((string)tab.Tag) ? Visibility.Collapsed : Visibility.Visible;
        var first = tabs.First(t => t.Visibility == Visibility.Visible);
        if (_libraryTab is { Visibility: not Visibility.Visible })
            _libraryTab = first;
        if (tabs.FirstOrDefault(t => t.IsChecked == true) is { Visibility: not Visibility.Visible })
        {
            var page = _shownPage;
            first.IsChecked = true;
            if (page is not null)
                ShowPage(page.Source); // choosing a tab leaves the page; stay on the one the choice was made on
        }
        ApplyPages();
    }

    /// <summary>A tool whose button is hidden is listed under Open while it has a page, so its work stays reachable.</summary>
    private bool ButtonHidden(Window w) => w switch
    {
        TransitionWindow => TransitionsButton.Visibility != Visibility.Visible,
        _ when IsGetMusic(w) => GetMusicButton.Visibility != Visibility.Visible,
        StudioWindow => StudioButton.Visibility != Visibility.Visible,
        MetadataWindow => MetadataButton.Visibility != Visibility.Visible,
        CleanupWindow => CleanupButton.Visibility != Visibility.Visible,
        LyricsPassWindow => LyricsPassButton.Visibility != Visibility.Visible,
        AccountsWindow => AccountsButton.Visibility != Visibility.Visible,
        _ => false,
    };

    internal void RepaintDecks()
    {
        _smallDeck.Repaint();
        _machine?.Deck.Repaint();
    }
}
