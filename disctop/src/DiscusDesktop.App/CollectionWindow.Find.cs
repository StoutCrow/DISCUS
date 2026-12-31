using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Searching a shelf, and narrowing it to one genre or one place it is kept.
public partial class CollectionWindow
{
    private string _find = "", _findKind = "";
    private string? _genre, _place;
    private bool _clearing;

    /// <summary>Whether it is shown with the search and the genre or place chosen.</summary>
    private bool Found(TitleItem t)
    {
        if (_genre is not null && t.Owned?.Genres.Contains(_genre, StringComparer.CurrentCultureIgnoreCase) != true)
            return false;
        if (_place is not null && !PlacesOf(t).Contains(_place, StringComparer.CurrentCultureIgnoreCase))
            return false;
        return _find.Length == 0 || (t.Owned?.Matches(_find)
            ?? _find.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => t.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
    }

    /// <summary>The same for an album on the music shelf, with what is known about the disc of it.</summary>
    private bool Found(LibraryGroup g, DiscDetail? d)
    {
        if (_genre is not null && !OwnedTitle.Split(d?.Genre ?? g.Genre).Contains(_genre, StringComparer.CurrentCultureIgnoreCase))
            return false;
        if (_place is not null && !PlacesOf(d?.Place).Contains(_place, StringComparer.CurrentCultureIgnoreCase))
            return false;
        return _find.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => new[] { g.Name, g.Artist, g.Genre, g.Year > 0 ? $"{g.Year}" : null }
            .Any(s => s?.Contains(w, StringComparison.CurrentCultureIgnoreCase) == true) || d?.Matches(w) == true);
    }

    private bool Narrowed => _find.Length > 0 || _genre is not null || _place is not null;

    private static string[] PlacesOf(TitleItem t) => PlacesOf(t.Owned?.Place);

    private static string[] PlacesOf(string? place) =>
        (place ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void Find_Changed(object sender, TextChangedEventArgs e)
    {
        FindHint.Visibility = FindBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_main is null || _clearing)
            return;
        (_find, _findKind) = (FindBox.Text.Trim(), _kind);
        Fill();
    }

    private void Narrow_Click(object sender, RoutedEventArgs e)
    {
        var owned = _kind.Length > 0 ? OnThisShelf() : [];
        var discs = _kind.Length > 0 ? [] : _main.DiscDetails.All().Where(d => d.Format == FormatName).ToList();
        var genres = (_kind.Length > 0 ? owned.SelectMany(t => t.Genres) : _albums.SelectMany(g => OwnedTitle.Split(g.Genre)).Concat(discs.SelectMany(d => OwnedTitle.Split(d.Genre))))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase);
        var choices = new List<(string Text, Action Run)>();
        if (_genre is not null || _place is not null)
            choices.Add(("Show everything", () => Narrow(null, null)));
        choices.AddRange(genres.Select(g => ($"Genre: {g}", (Action)(() => Narrow(g, null)))));
        choices.AddRange(TitleWindow.Places(owned.Select(t => t.Place).Concat(discs.Select(d => d.Place))).Select(p => ($"Kept in {p}", (Action)(() => Narrow(null, p)))));
        if (choices.Count == 0)
            choices.Add(("Nothing here has a genre or a place yet. Give them one on their pages.", () => { }));
        _main.ShowChoices(NarrowButton, choices);
    }

    private void Narrow(string? genre, string? place)
    {
        (_genre, _place, _findKind) = (genre, place, _kind);
        NarrowButton.Content = genre is not null ? $"Genre: {genre} \u25BE" : place is not null ? $"Kept in {place} \u25BE" : "Genre or place \u25BE";
        Fill();
    }

    private void ClearFind()
    {
        _clearing = true;
        FindBox.Text = "";
        _clearing = false;
        (_find, _genre, _place, _findKind) = ("", null, null, _kind);
        NarrowButton.Content = "Genre or place \u25BE";
    }

    /// <summary>A heading for each place, numbers in order of number, and what has none at the end.</summary>
    private static List<(string Heading, List<TitleItem> Items)> ByPlace(List<TitleItem> shown)
    {
        var places = TitleWindow.Places(shown.Select(t => t.Owned?.Place));
        var sections = places.Select(p => (Heading: $"Kept in {p}", Items: shown.Where(t => PlacesOf(t).Contains(p, StringComparer.CurrentCultureIgnoreCase)).ToList())).ToList();
        var none = shown.Where(t => PlacesOf(t).Length == 0).ToList();
        if (none.Count > 0)
            sections.Add((Heading: "Place not given", Items: none));
        return sections;
    }
}
