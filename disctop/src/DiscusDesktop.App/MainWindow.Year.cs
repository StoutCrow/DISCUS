using System.IO;
using System.Windows;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

public partial class MainWindow
{
    private void YearButton_Click(object sender, RoutedEventArgs e) => ShowYear();

    internal void ShowYear() => ShowPage(_pages.Find(p => p.Source is YearWindow)?.Source ?? new YearWindow(this, _history));

    private PlayMonths? _months;

    internal void ShowCollectionStats() =>
        ShowPage(_pages.Find(p => p.Source is CollectionStatsWindow)?.Source ?? new CollectionStatsWindow(this));

    /// <summary>The shelf as it is now, with each game's total written down for the hours of a year (docs/stats.md).</summary>
    internal (IReadOnlyList<CollectionStats.Entry> Shelf, PlayMonths Months) CountShelf()
    {
        Titles.Read(); // the phone may have added some
        Notes.Read();
        var shelf = CollectionStats.Shelf(Titles.All(), Steam.Games, TitleBook());
        _months ??= new PlayMonths(App.SettingsDir, App.Settings.HistoryFolder);
        try
        {
            _months.Record(shelf, DateOnly.FromDateTime(DateTime.Today), App.Settings.ShareSteamGames);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the lists still show; the total is written down the next time
        }
        return (shelf, _months);
    }

    private void CountShelfWhenIdle() => Dispatcher.BeginInvoke(() => CountShelf(), DispatcherPriority.ApplicationIdle);
}
