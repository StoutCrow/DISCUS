using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Albums as covers: the grid takes the list's room until one is opened. The list view is kept as a choice.</summary>
public partial class MainWindow
{
    private string _albumReleaseFilter = "all";

    /// <summary>Sets the two columns for the grid, an album opened from it, or the ordinary list.</summary>
    private void ApplyAlbumView(bool picked)
    {
        var albums = _section == Section.Albums;
        var grid = albums && View == AlbumsView.Covers;
        AlbumViewButton.Visibility = albums ? Visibility.Visible : Visibility.Collapsed;
        AlbumReleaseFilterBar.Visibility = albums && View != AlbumsView.Discs && !picked ? Visibility.Visible : Visibility.Collapsed;
        AlbumViewButton.Content = $"View: {View} \u25BE";
        AlbumBack.Visibility = albums && picked && (grid || View == AlbumsView.Discs || _albumFrom is not null) ? Visibility.Visible : Visibility.Collapsed;
        AlbumBack.Content = $"\u2039  {BackName}";
        System.Windows.Automation.AutomationProperties.SetName(AlbumBack, $"Back to {BackName}");
        NotOwned.Visibility = Visibility.Collapsed;
        GroupList.ItemsPanel = (ItemsPanelTemplate)FindResource(grid ? "TilePanel" : "RowPanel");
        ScrollViewer.SetHorizontalScrollBarVisibility(GroupList, ScrollBarVisibility.Disabled);
        if (grid)
        {
            GroupList.DisplayMemberPath = "";
            GroupList.ItemTemplate = (DataTemplate)FindResource("AlbumTile");
            GroupColumn.Width = picked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            ListColumn.Width = picked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        }
        else
        {
            ListColumn.Width = new GridLength(1, GridUnitType.Star);
            if (albums)
                GroupColumn.Width = new GridLength(GroupWidth);
        }
        ApplyShelf(picked);
    }

    private bool _openAlbum;

    // the cover grid cannot recycle its tiles, so a big library is added to it as you scroll
    private const int TileStep = 200;
    private const int TileMore = 40; // added while scrolling: few enough not to stall a frame

    private void AlbumReleaseFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || _albumReleaseFilter == tag)
            return;
        _albumReleaseFilter = tag;
        if (GroupList is not null)
            ListGroups();
    }

    private List<LibraryGroup> FilteredAlbumGroups() =>
        _section == Section.Albums && _albumReleaseFilter != "all"
            ? _groups.Where(g => ReleaseClassifier.MatchesFilter(g.ReleaseKind, _albumReleaseFilter)).ToList()
            : _groups;

    private void ListGroups()
    {
        var list = FilteredAlbumGroups();
        if (!AlbumGrid)
        {
            GroupList.ItemsSource = list.ToList();
            return;
        }
        var shown = (GroupList.ItemsSource as ObservableCollection<LibraryGroup>)?.Count ?? 0;
        GroupList.ItemsSource = new ObservableCollection<LibraryGroup>(list.Take(Math.Max(TileStep, shown)));
    }

    private void ShowTiles(int count)
    {
        if (GroupList.ItemsSource is not ObservableCollection<LibraryGroup> tiles)
            return;
        var list = FilteredAlbumGroups();
        while (tiles.Count < Math.Min(count, list.Count))
            tiles.Add(list[tiles.Count]);
    }

    private void GroupList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var list = FilteredAlbumGroups();
        if (e.ViewportHeight > 0 && e.VerticalOffset + e.ViewportHeight * 2 >= e.ExtentHeight
            && GroupList.ItemsSource is ObservableCollection<LibraryGroup> tiles && tiles.Count < list.Count)
            ShowTiles(tiles.Count + TileMore);
    }

    private bool AlbumGrid => _section == Section.Albums && View == AlbumsView.Covers;

    private void OpenPickedAlbum()
    {
        _openAlbum = true;
        GroupList_SelectionChanged(GroupList, null!); // returns at its first wait
        _openAlbum = false;
        AnimateAlbumOpen();
    }

    private void AnimateAlbumOpen()
    {
        Motion.Enter(TrackList, fromX: 0, fromY: 12, ms: 190, quintic: true);
        if (AlbumHeader is not null)
            Motion.Enter(AlbumHeader, fromX: 0, fromY: 10, ms: 190, quintic: true);
    }

    private (System.Windows.Media.Imaging.BitmapSource Image, Rect From)? _flying;

    private void OpenTile(ListBoxItem tile)
    {
        _flying = Snapshot((FrameworkElement?)FirstBorder(tile) ?? tile);
        OpenPickedAlbum();
    }

    private static Border? FirstBorder(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Border { Width: 132 } art)
                return art;
            if (FirstBorder(child) is { } inner)
                return inner;
        }
        return null;
    }

    private void GroupList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (AlbumGrid && ItemsControl.ContainerFromElement(GroupList, (DependencyObject)e.OriginalSource) is ListBoxItem tile)
            OpenTile(tile);
    }

    private void GroupList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (AlbumGrid && e.Key == Key.Enter && GroupList.SelectedItem is not null)
        {
            e.Handled = true;
            OpenPickedAlbum();
        }
    }
}
