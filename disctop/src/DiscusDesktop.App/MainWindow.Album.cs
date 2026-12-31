using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>One album page, reached from covers, discs, Home and elsewhere: the way back to where you came from, albums that
/// are not in the library, and the cover growing into the page. See docs/interface.md.</summary>
public partial class MainWindow
{
    private enum AlbumsView { Covers, Discs, List }

    private bool _discVisit;          // came in through "Disc collection", which leaves the remembered view alone
    private AnalogLook? _discLook;    // the open album was taken off the shelf: Play puts it on that machine
    private string? _albumFrom;       // "Home" or "Search" when the album was opened from there
    private LibraryGroup? _askedFor;  // asked for by name and not in the library
    private string? _backArtist;      // the artist page the album was opened from
    private FrameworkElement? _disc;  // the one taken off the shelf, focused again on the way back
    private CollectionWindow? _shelf;
    private Button? _missingTracksButton;
    private LibraryGroup? _missingTracksAlbum;

    private AlbumsView View => _discVisit ? AlbumsView.Discs
        : App.Settings.AlbumsAsDiscs ? AlbumsView.Discs
        : App.Settings.AlbumsAsList ? AlbumsView.List : AlbumsView.Covers;

    /// <summary>The album's page: the songs you have, or "Not in library" with a way to get it. False, and nothing
    /// happens, when the server could not be asked and this PC does not have it.</summary>
    internal async Task<bool> ShowAlbum(string artist, string album)
    {
        var from = ArtistHost.Visibility == Visibility.Visible ? _artistPage?.Shown : null;
        var (found, serverRead) = await _service.FindAlbumAsync(artist, album);
        if (found is null && !serverRead && App.Settings.ServerUrl is { Length: > 0 })
            return false;
        var group = found ?? new LibraryGroup(GroupKind.Album, $"{UnifiedLibrary.Normalize(artist)}|{UnifiedLibrary.Normalize(album)}", album, 0, null, artist);
        _askedFor = found is null ? group : null;
        _backArtist = from;
        GoTo(Section.Albums, group);
        return true;
    }

    /// <summary>A disc picked on the shelf. The shelf stays as it was behind the page.</summary>
    internal void OpenFromShelf(LibraryGroup album, FrameworkElement disc, AnalogLook look, bool missing = false)
    {
        (_discLook, _disc, _backArtist, _askedFor) = (look, disc, null, missing ? album : null);
        _wanted = album;
        OpenWantedGroup();
    }

    private void ShowDiscCollection()
    {
        _paneOnPage = false; // a shelf starts with the whole width
        _discVisit = true;
        _discLook = null;
        _albumFrom = null;
        AlbumBack.Visibility = Visibility.Collapsed; // to the shelf, not back into the album that was open
        CloseFullPlayer(animate: false);
        HidePage();
        CloseArtistPage();
        var tab = Tabs.Children.OfType<RadioButton>().First(b => (string)b.Tag == nameof(Section.Albums));
        if (tab.IsChecked == true)
            ShowView();
        else
            tab.IsChecked = true;
        ApplyHighlight();
    }

    /// <summary>Library, pressed while on the shelf by way of "Disc collection".</summary>
    private void EndShelfVisit()
    {
        if (!_discVisit)
            return;
        (_discVisit, _discLook) = (false, null);
        _paneOnPage = false;
        AlbumBack.Visibility = Visibility.Collapsed;
        var tabs = Tabs.Children.OfType<RadioButton>().ToList();
        if (tabs.FirstOrDefault(t => t.IsChecked == true) is { Visibility: not Visibility.Visible })
            tabs.First(t => t.Visibility == Visibility.Visible).IsChecked = true; // the Albums tab is hidden in Customize
        else
            ShowView();
        ApplyHighlight();
    }

    /// <summary>The shelf takes both columns. It is made again with the library, and kept while one of its albums is open.</summary>
    private void ApplyShelf(bool picked)
    {
        var discs = _section == Section.Albums && View == AlbumsView.Discs;
        ShelfHost.Visibility = discs && !picked ? Visibility.Visible : Visibility.Collapsed;
        GroupPane.Visibility = discs ? Visibility.Collapsed : Visibility.Visible; // the shelf has no background of its own
        if (!discs)
        {
            ShelfHost.Content = null;
            _shelf = null;
            return;
        }
        AlbumOrderButton.Visibility = Visibility.Collapsed; // the shelf sorts itself
        GroupColumn.Width = picked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        ListColumn.Width = picked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (_shelf is not null)
            return; // coming back to it: same place, same scroll (ShowView drops it when the library changes)
        _shelf = new CollectionWindow(this, _service);
        var shelf = (FrameworkElement)_shelf.Content;
        _shelf.Content = null;
        ShelfHost.Content = shelf;
    }

    private string BackName => _backArtist ?? _albumFrom ?? (_discVisit ? "Disc collection" : "Albums");

    private void AlbumViewButton_Click(object sender, RoutedEventArgs e)
    {
        var view = View;
        ShowMenu(AlbumViewButton, new[] { AlbumsView.Covers, AlbumsView.Discs, AlbumsView.List }
            .Select(v => (v == view ? $"\u2713 {v}" : v.ToString(), (Action)(() => ChooseView(v)))).ToList());
    }

    private void ChooseView(AlbumsView view)
    {
        (_discVisit, _discLook) = (false, null);
        AlbumBack.Visibility = Visibility.Collapsed;
        App.Settings.AlbumsAsDiscs = view == AlbumsView.Discs;
        App.Settings.AlbumsAsList = view == AlbumsView.List;
        App.SaveSettings(); // a lost choice only shows covers again
        ShowView();
        ApplyHighlight();
    }

    private void AlbumBack_Click(object sender, RoutedEventArgs e)
    {
        ++_viewToken; // the songs still loading belong to the album that was left
        var left = GroupList.SelectedItem;
        var cover = AlbumHeader.IsVisible ? Snapshot(AlbumCover) : null;
        var (from, artist) = (_albumFrom, _backArtist);
        var missing = NotOwned.IsVisible ? _askedFor : null;
        (_albumFrom, _backArtist, _discLook, _askedFor, _flying) = (null, null, null, null, null);
        GroupList.SelectedItem = null;
        if (missing is not null && _groups.Remove(missing))
            ListGroups(); // it has no place among your albums
        ClearList("Pick an album.");
        ApplyAlbumView(picked: false);
        if (artist is not null)
            ShowArtist(artist);
        else if (from == "Get music")
            AddOns.GetMusic?.Open();
        else if (from == "Home")
            ShowHome();
        else if (from == "Search")
            SearchTab.IsChecked = true;
        else if (left is not null && View == AlbumsView.Covers)
        {
            GroupList.ScrollIntoView(left);
            GroupList.UpdateLayout();
            if (GroupList.ItemContainerGenerator.ContainerFromItem(left) is ListBoxItem tile)
            {
                tile.Focus();
                Fly(cover, tile, 132);
            }
        }
        else if (View == AlbumsView.Discs)
        {
            UpdateLayout();
            _disc?.Focus();
            _disc?.BringIntoView();
        }
    }

    /// <summary>Called once an opened album's songs are listed.</summary>
    private void AlbumShown(LibraryGroup album)
    {
        NotOwned.Visibility = _askedFor?.Key == album.Key && _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GetAlbumButton.Visibility = AddOns.GetMusic is null ? Visibility.Collapsed : Visibility.Visible;
        NotOwnedTitle.Text = album.Name;
        if (NotOwned.Visibility == Visibility.Visible)
            ListStatus.Visibility = Visibility.Collapsed;
        NotOwnedArtist.Text = album.Artist ?? "";
        ShowRealDiscButton(album);
        UpdateMissingTracksButton(album);
        if (NotOwned.Visibility == Visibility.Visible)
        {
            ClearList(null); // no "nothing here" underneath
            ListStatus.Visibility = Visibility.Collapsed;
        }
    }

    private void GetAlbumButton_Click(object sender, RoutedEventArgs e)
    {
        if (_askedFor is { } album)
            AddOns.GetMusic?.FindAlbum(album.Artist ?? "", album.Name);
    }

    private void UpdateMissingTracksButton(LibraryGroup? group)
    {
        if (_missingTracksButton is null && AlbumMoreButton.Parent is Panel panel)
        {
            _missingTracksButton = new Button
            {
                Content = "Check missing tracks...",
                Style = TryFindResource("Btn") as Style,
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "Compare this album against the official release tracklist",
            };
            _missingTracksButton.Click += MissingTracksButton_Click;
            panel.Children.Add(_missingTracksButton);
            GroupList.SelectionChanged += (_, _) => UpdateMissingTracksButton(SelectedGroup);
        }

        if (_missingTracksButton is null)
            return;

        var show = _section == Section.Albums
            && group is { Kind: GroupKind.Album }
            && NotOwned.Visibility != Visibility.Visible
            && _shown.Count > 0;
        _missingTracksAlbum = show ? group : null;
        _missingTracksButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MissingTracksButton_Click(object sender, RoutedEventArgs e)
    {
        if (_missingTracksAlbum is { Kind: GroupKind.Album } album && _shown.Count > 0)
            new IncompleteAlbumWindow(this, album, _shown.ToList(), _http, ResolveLocalPaths).Show();
    }

    // ---- the cover grows into the page, and back ----

    private static (BitmapSource Image, Rect From)? Snapshot(FrameworkElement element, Visual root)
    {
        if (element.ActualWidth < 1 || !element.IsVisible)
            return null;
        var dpi = VisualTreeHelper.GetDpi(element);
        var image = new RenderTargetBitmap((int)(element.ActualWidth * dpi.DpiScaleX), (int)(element.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
            context.DrawRectangle(new VisualBrush(element), null, new Rect(element.RenderSize));
        image.Render(drawing);
        return (image, element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize)));
    }

    private (BitmapSource Image, Rect From)? Snapshot(FrameworkElement element) => Snapshot(element, (Visual)Content);

    /// <summary>Moves a picture of the art from where it was to where it is now.</summary>
    private void Fly((BitmapSource Image, Rect From)? art, FrameworkElement to, double size)
    {
        if (art is not { } a || !SystemParameters.ClientAreaAnimation || !to.IsVisible)
            return;
        var end = to.TransformToAncestor((Visual)Content).TransformBounds(new Rect(to.RenderSize));
        var picture = new Image { Source = a.Image, Stretch = Stretch.UniformToFill, Width = a.From.Width, Height = a.From.Height,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Margin = new Thickness(a.From.X, a.From.Y, 0, 0) };
        var root = (Grid)Content;
        Grid.SetRowSpan(picture, Math.Max(1, root.RowDefinitions.Count));
        Grid.SetColumnSpan(picture, Math.Max(1, root.ColumnDefinitions.Count));
        root.Children.Add(picture);
        var time = TimeSpan.FromMilliseconds(280);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var move = new ThicknessAnimation(new Thickness(end.X, end.Y, 0, 0), time) { EasingFunction = ease };
        move.Completed += (_, _) => root.Children.Remove(picture);
        picture.BeginAnimation(MarginProperty, move);
        picture.BeginAnimation(WidthProperty, new DoubleAnimation(Math.Min(size, end.Width), time) { EasingFunction = ease });
        picture.BeginAnimation(HeightProperty, new DoubleAnimation(Math.Min(size, end.Height), time) { EasingFunction = ease });
    }
}