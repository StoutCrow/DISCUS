using System.Windows;
using System.Windows.Media;

namespace DiscusDesktop.App;

// The wall poster: the cover of every disc owned, on any format, in the shelf's order of names.
public partial class CollectionWindow
{
    private const int MostOnPoster = 900;

    private async void Wall_Click(object sender, RoutedEventArgs e)
    {
        var of = _main.Discs.Lookup();
        var owned = _albums.Where(g => of(g) != Core.OwnedFormats.None)
            .OrderBy(g => g.Artist, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Year).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MostOnPoster).ToList();
        if (owned.Count == 0)
        {
            Status.Text = "Mark what you own first; the poster shows those.";
            return;
        }
        WallButton.IsEnabled = false;
        var discs = new List<(ImageSource?, string)>();
        foreach (var group in owned)
        {
            Status.Text = $"Gathering covers... {discs.Count} of {owned.Count}";
            discs.Add((group.Cover is null ? null : await CoverCache.LargeAsync(group.Cover, 300), group.Name));
            if (_closed)
                return;
        }
        WallButton.IsEnabled = true;
        Say();
        Posters.Save(Window.GetWindow(this) ?? _main, Posters.Wall(discs), "My record wall", scale: 1.5);
    }
}