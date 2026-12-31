using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Liner notes (LinerNotesView): a section of the album page, after its songs.
public partial class MainWindow
{
    private LinerNotesView? _liner;
    private string? _linerShown, _linerWanted;

    /// <summary>Called whenever the page's header is set: puts the notes under an album's songs, and takes them away elsewhere.</summary>
    private void ShowLinerNotes()
    {
        var album = _section == Section.Albums && _shown.Count is > 0 and <= 300 && SelectedGroup is { Kind: GroupKind.Album } g
            && (GroupColumn.Width.Value != 0 || AlbumBack.Visibility == Visibility.Visible) ? g : null;
        var shown = album is null ? null : $"{album.Key}|{album.ServerId}";
        if (shown == _linerShown)
            return;
        _linerShown = shown;
        if (album is null)
        {
            _liner?.Stop();
            TrackList.Tag = null;
            TrackList.ClearValue(Control.TemplateProperty);
            return;
        }
        _liner ??= new LinerNotesView();
        if (_albumFoot is null)
        {
            _albumFoot = new StackPanel();
            _albumFoot.Children.Add(_liner);
            _albumFoot.Children.Add(_moreBy);
        }
        TrackList.Tag = _albumFoot;
        TrackList.Template = (ControlTemplate)_liner.Resources["ListWithNotes"];
        var artist = album.Artist is { Length: > 0 } a ? a : _shown[0].Artist ?? "";
        _ = _liner.ShowAsync(artist, album.Name, album.Year > 0 ? album.Year : _shown[0].Year, _shown.ToList());
        _ = ShowMoreByAsync(artist, album.Name, shown!);
        if (_linerWanted == album.Key)
        {
            _linerWanted = null;
            Dispatcher.BeginInvoke(() => _liner.BringIntoView(), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
    }

    private StackPanel? _albumFoot;
    private readonly StackPanel _moreBy = new() { Margin = new Thickness(12, 0, 12, 24) };

    /// <summary>The artist's other albums in the library, under the liner notes. Nothing when there are none.</summary>
    private async Task ShowMoreByAsync(string artist, string current, string shown)
    {
        _moreBy.Children.Clear();
        var albums = await _service.AlbumsByAsync(artist);
        albums = albums.Where(g => UnifiedLibrary.Normalize(g.Name) != UnifiedLibrary.Normalize(current)).Take(12).ToList();
        if (shown != _linerShown || albums.Count == 0)
            return;
        _moreBy.Children.Clear();
        _moreBy.Children.Add(new TextBlock { Text = $"More by {artist}", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        var tiles = new WrapPanel { Margin = new Thickness(-8, 0, -8, 0) };
        foreach (var album in albums)
        {
            var art = new Border { Width = 132, Height = 132, ClipToBounds = true };
            art.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");
            art.SetResourceReference(Border.CornerRadiusProperty, "ControlRadius");
            if (album.Cover is { } cover)
                art.Child = new CoverImage { Pixels = 264, Stretch = System.Windows.Media.Stretch.UniformToFill, Subject = cover };
            var words = new StackPanel { Width = 132 };
            words.Children.Add(art);
            words.Children.Add(new TextBlock { Text = album.Name, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            var year = new TextBlock { Text = album.Year > 0 ? $"{album.Year}" : "", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            year.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
            words.Children.Add(year);
            var tile = new Button { Content = words, Padding = new Thickness(8), Width = 148 };
            tile.SetResourceReference(StyleProperty, "MenuBtn");
            System.Windows.Automation.AutomationProperties.SetName(tile, $"Open {album.Name}");
            tile.Click += (_, _) => RunAsync(async () => await ShowAlbum(artist, album.Name));
            tiles.Children.Add(tile);
        }
        _moreBy.Children.Add(tiles);
    }

    /// <summary>The page of a disc on the shelf, scrolled to its liner notes.</summary>
    internal void OpenLinerNotes(LibraryGroup album, FrameworkElement disc, AnalogLook look)
    {
        _linerShown = null; // open already: show it again, and scroll to the notes
        _linerWanted = album.Key;
        OpenFromShelf(album, disc, look);
    }
}
