using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The discs the user owns (docs/owned-discs.md) and the page that adds them by barcode. One already there is on the page of MainWindow.ShelfPictures.cs.
public partial class MainWindow
{
    private OwnedDiscs? _discs;

    /// <summary>One store for the shelf, search and the barcode page, so none of them saves over another's change.</summary>
    internal OwnedDiscs Discs => _discs ??= new OwnedDiscs(App.SettingsDir, App.Settings.HistoryFolder);

    private void ScanBarcodeButton_Click(object sender, RoutedEventArgs e) => ShowPage(BarcodePage());

    private BarcodeWindow BarcodePage() =>
        _pages.Find(p => p.Source is BarcodeWindow)?.Source as BarcodeWindow ?? new BarcodeWindow(this, _http);

    /// <summary>The discs owned that are not among these albums, each as an album of its own.</summary>
    internal static HashSet<LibraryGroup> MissingDiscs(IReadOnlyList<OwnedDisc> discs, IReadOnlyList<LibraryGroup> albums)
    {
        var have = albums.Select(g => OwnedDisc.KeyOf(g.Artist, g.Name)).ToHashSet();
        return discs.Where(d => !have.Contains(d.Key)).DistinctBy(d => d.Key)
            .Select(d => new LibraryGroup(GroupKind.Album, d.Key, d.Album, 0, null, d.Artist, Year: d.Year ?? 0))
            .ToHashSet<LibraryGroup>(ReferenceEqualityComparer.Instance);
    }

    /// <summary>The shelf is made again, under the open album if one is open.</summary>
    internal void DiscsChanged()
    {
        _shelf = null;
        ShelfHost.Content = null;
        if (_section == Section.Albums && View == AlbumsView.Discs)
            ApplyShelf(picked: GroupList.SelectedItem is not null);
    }
}
