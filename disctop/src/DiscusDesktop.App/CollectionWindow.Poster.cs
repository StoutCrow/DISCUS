using System.Windows;
using System.Windows.Media;

namespace DiscusDesktop.App;

// The wall poster: the cover of every disc owned, on any format, in the shelf's order of names.
public partial class CollectionWindow
{
    private const int MostOnPoster = 900;

    private static ImageSource? Small(string? path)
    {
        if (path is null || !System.IO.File.Exists(path))
            return null;
        try
        {
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 300;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException)
        {
            return null; // its name stands in its place
        }
    }

    private async void Wall_Click(object sender, RoutedEventArgs e)
    {
        var of = _main.Discs.Lookup();
        var library = _albums.Except(_added).ToList();
        // the albums of the library that are owned, and what is only on disc
        var owned = library.Where(g => of(g) != Core.OwnedFormats.None)
            .Concat(MainWindow.MissingDiscs(_main.Discs.All(), library))
            .DistinctBy(g => Core.OwnedDisc.KeyOf(g.Artist, g.Name))
            .OrderBy(g => g.Artist, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Year).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MostOnPoster).ToList();
        if (owned.Count == 0)
        {
            Status.Text = "Mark what you own first; the poster shows those.";
            return;
        }
        WallButton.IsEnabled = false;
        var details = _main.DiscDetails.Lookup();
        var records = _main.Discs.All().DistinctBy(d => d.Key).ToDictionary(d => d.Key);
        var discs = new List<(ImageSource?, string)>();
        foreach (var group in owned)
        {
            Status.Text = $"Gathering covers... {discs.Count} of {owned.Count}";
            var record = records.GetValueOrDefault(Core.OwnedDisc.KeyOf(group.Artist, group.Name));
            var picture = group.Cover is not null ? await CoverCache.LargeAsync(group.Cover, 300)
                : Small(_main.Photos.PathOf(record is null ? null : details(record.Format, record.Artist, record.Album)?.Photo)
                    ?? (record is null ? null : _main.FoundPicture(record)));
            discs.Add((picture, group.Name));
            if (_closed)
                return;
        }
        WallButton.IsEnabled = true;
        Say();
        Posters.Save(_main, Posters.Wall(discs), "My record wall", scale: 1.5);
    }
}