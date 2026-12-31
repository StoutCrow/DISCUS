using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Most played games, best rated movies and what was finished each month (docs/stats.md).</summary>
public partial class CollectionStatsWindow : Window
{
    internal CollectionStatsWindow(MainWindow owner)
    {
        InitializeComponent();
        Owner = owner;
        var shelf = owner.CountShelf().Shelf;

        List("Most played games", CollectionStats.MostPlayed(shelf).Select(e => (e.Name, PlayTime.Text(e.Work.Minutes))),
            "No play time yet. Add it on a game's page, or link Steam in Add music, From other apps.");
        List("Best rated movies", CollectionStats.BestRatedMovies(shelf).Select(e => (e.Tv ? $"{e.Name} (TV show)" : e.Name, TitleWork.Stars(e.Work.Rating))),
            "No ratings yet. Rate a movie on its page.");
        var months = CollectionStats.Finished(shelf);
        if (months.Count == 0)
            List("Finished", [], "Nothing finished yet. Set a movie to Watched, or a game to Finished, on its page.");
        foreach (var (month, titles) in months)
            List($"Finished, {month?.ToString("MMMM yyyy", CultureInfo.CurrentCulture) ?? "no date"}",
                titles.Select(e => (e.Name, e.Work.Day?.ToString("MMM d", CultureInfo.CurrentCulture) ?? "")), "");
    }

    private void List(string title, IEnumerable<(string Name, string Value)> items, string empty)
    {
        var rows = YearWindow.Section(Sections, title);
        foreach (var (name, value) in items)
        {
            var row = YearWindow.Row(0, new GridLength(1, GridUnitType.Star));
            row.Children.Add(YearWindow.Cell(name, 1));
            var said = YearWindow.Cell(value, 2, quiet: true);
            said.Margin = new Thickness(12, 0, 0, 0);
            row.Children.Add(said);
            row.ToolTip = name;
            rows.Children.Add(row);
        }
        if (rows.Children.Count > 0)
            return;
        var none = new TextBlock { Text = empty, TextWrapping = TextWrapping.Wrap };
        none.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        rows.Children.Add(none);
    }
}
