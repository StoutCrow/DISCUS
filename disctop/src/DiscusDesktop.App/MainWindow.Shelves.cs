using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The collection as a place of its own: a "Collection" part of the sidebar with every shelf one click away, and a shelf that
// is not dressed as the music library (no Songs, Albums, Artists tabs over it, no queue column unless it is asked for).
public partial class MainWindow
{
    /// <summary>On a shelf reached by the sidebar, as opposed to the library's Albums shown as discs.</summary>
    private bool OnShelf => _discVisit && _section == Section.Albums && _shownPage is null;

    private static string ShelfIconData(string kind) => kind switch
    {
        OwnedTitle.Movie => "M4 5 H20 V19 H4 Z M8 5 V19 M16 5 V19 M4 9 H8 M4 15 H8 M16 9 H20 M16 15 H20",
        OwnedTitle.Game => "M6 9 H18 A3 3 0 0 1 21 12 L20 17 A2 2 0 0 1 16.5 18 L14.5 15 H9.5 L7.5 18 A2 2 0 0 1 4 17 L3 12 A3 3 0 0 1 6 9 M8 11 V14 M6.5 12.5 H9.5 M15.5 11.5 H15.51 M17.5 13 H17.51",
        OwnedTitle.Book => "M4 5 A2 2 0 0 1 6 3 H12 V19 H6 A2 2 0 0 0 4 21 Z M20 5 A2 2 0 0 0 18 3 H12 V19 H18 A2 2 0 0 1 20 21 Z",
        OwnedTitle.Tech => "M7 3 H17 A2 2 0 0 1 19 5 V19 A2 2 0 0 1 17 21 H7 A2 2 0 0 1 5 19 V5 A2 2 0 0 1 7 3 M11 18 H13",
        OwnedTitle.BoardGame => "M4 4 H20 V20 H4 Z M8.5 8.5 H8.51 M15.5 8.5 H15.51 M12 12 H12.01 M8.5 15.5 H8.51 M15.5 15.5 H15.51",
        OwnedTitle.Card => "M7 4 H17 A2 2 0 0 1 19 6 V18 A2 2 0 0 1 17 20 H7 A2 2 0 0 1 5 18 V6 A2 2 0 0 1 7 4 M9 9 H15 M9 13 H13",
        _ => "M4 7 L12 3 L20 7 V17 L12 21 L4 17 Z M4 7 L12 11 L20 7 M12 11 V21",
    };

    private void MoreShelves_Click(object sender, RoutedEventArgs e) => ShowChoices(MoreShelvesButton,
    [
        .. CollectionWindow.Others.Select(k => (ShelfKind.Of(k).Shelf, (Action)(() => ShowShelf(k)))),
        .. Collections().Select(c => (c, (Action)(() => ShowShelf(OwnedTitle.Item, c)))),
        ("New collection...", () => ShowTitlePage(OwnedTitle.Item, collection: "")),
    ]);

    private void BuildShelfButtons()
    {
        foreach (var kind in ShelfKind.Shelves)
        {
            var button = new Button { Content = kind.Shelf, Tag = kind.Word, Style = (Style)FindResource("SideNavBtn") };
            NavIcon.SetData(button, System.Windows.Media.Geometry.Parse(ShelfIconData(kind.Word)));
            AutomationProperties.SetName(button, $"Disc collection: {kind.Shelf}");
            button.Click += (_, _) => ShowShelf(kind.Word);
            ShelfButtons.Children.Add(button);
        }
        // a shelf's own kind buttons change what is on show: keep the sidebar's highlight with it
        ShelfHost.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) =>
            Dispatcher.BeginInvoke(ApplyHighlight, System.Windows.Threading.DispatcherPriority.Background)));
    }

    /// <summary>The shelves most people fill always have their entry; the rest show once they hold something, so the tools
    /// below still fit a small screen. The rest are under "More shelves".</summary>
    private static readonly string[] MainShelves = [OwnedTitle.Movie, OwnedTitle.Game, OwnedTitle.Book, OwnedTitle.Tech];

    private HashSet<string>? _filledKinds;

    private void ApplyShelfButtons()
    {
        if (_filledKinds is null)
        {
            try
            {
                _filledKinds = Titles.All().Select(t => t.Kind).ToHashSet();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                _filledKinds = []; // the shelves are still under "More shelves"
            }
        }
        var shown = OnShelf ? CollectionWindow.ShownKind : null;
        foreach (var button in ShelfButtons.Children.OfType<Button>())
        {
            var kind = (string)button.Tag;
            button.Visibility = MainShelves.Contains(kind) || _filledKinds.Contains(kind) || kind == shown ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>The sidebar entry for the shelf on show: Music discs, or the button of that kind.</summary>
    private ButtonBase? ShelfPlace()
    {
        if (!OnShelf)
            return null;
        var kind = CollectionWindow.ShownKind;
        return kind.Length == 0 ? CollectionButton : ShelfButtons.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == kind) ?? CollectionButton;
    }

    /// <summary>A shelf gets the whole width under the header: the library's tab row goes, and the queue column with it.</summary>
    private void ApplyShelfChrome()
    {
        if (_full || PageTabs is null)
            return;
        if (ShelfButtons.Children.Count > 0)
        {
            if (OnShelf)
                _filledKinds = null; // something may have been added or taken off a shelf
            ApplyShelfButtons();
        }
        if (OnShelf)
            PageTabs.Visibility = Visibility.Collapsed;
        else if (_shownPage is null)
            PageTabs.Visibility = Visibility.Visible;
        ApplyNowPane();
    }
}
