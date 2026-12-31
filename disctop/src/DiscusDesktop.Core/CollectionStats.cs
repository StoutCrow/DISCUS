namespace DiscusDesktop.Core;

/// <summary>The lists about what is on the Movies &amp; TV and Games shelves (docs/stats.md). The phone counts them the same way.</summary>
public static class CollectionStats
{
    /// <summary>One title, however many copies of it there are, under the name it is shown by.</summary>
    public sealed record Entry(TitleWork Work, string Name, bool Tv);

    public sealed record YearGame(Entry Title, int Minutes, string? Status, DateOnly? Day);

    public sealed record YearMediaSummary(int Year, int MoviesFinished, int GamesFinished, int BooksFinished, int MusicPlays, TimeSpan MusicTime, int GameMinutes);

    public static YearMediaSummary YearInMedia(PlayHistory history, IEnumerable<Entry> shelf, PlayMonths months, int year, DateTime? today = null)
    {
        var list = shelf.ToList();
        var movies = list.Count(e => e.Work.Kind == OwnedTitle.Movie && e.Work.Status == "finished" && e.Work.Day?.Year == year);
        var games = list.Count(e => e.Work.Kind == OwnedTitle.Game && e.Work.Status == "finished" && e.Work.Day?.Year == year);
        var books = list.Count(e => e.Work.Kind == OwnedTitle.Book && e.Work.Status == "finished" && e.Work.Day?.Year == year);
        var gameMinutes = list.Where(e => e.Work.Kind == OwnedTitle.Game).Sum(e => months.In(e.Work, list, year));
        var music = history.Year(year, today ?? DateTime.Today);
        return new YearMediaSummary(year, movies, games, books, music?.Plays ?? 0, music?.Time ?? TimeSpan.Zero, gameMinutes);
    }

    public static IReadOnlyList<Entry> Shelf(IEnumerable<OwnedTitle> owned, IEnumerable<SteamGame> steam, TitleBook book) =>
        owned.OrderBy(t => t.AddedAt).ThenBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => new Entry(book.Of(t), t.Title, t.Tv == true))
            .Concat(steam.OrderBy(g => g.AppId).Select(g => new Entry(book.Of(g), g.Title, false)))
            .GroupBy(e => e.Work.Key)
            .Select(g => g.First() with { Tv = g.Any(e => e.Tv) })
            .ToList();

    public static IReadOnlyList<Entry> MostPlayed(IEnumerable<Entry> shelf, int top = 10) =>
        ByName(shelf.Where(e => e.Work.Kind == OwnedTitle.Game && e.Work.Minutes > 0).OrderByDescending(e => e.Work.Minutes)).Take(top).ToList();

    public static IReadOnlyList<Entry> BestRatedMovies(IEnumerable<Entry> shelf, int top = 10) =>
        ByName(shelf.Where(e => e.Work.Kind == OwnedTitle.Movie && e.Work.Rating > 0).OrderByDescending(e => e.Work.Rating)).Take(top).ToList();

    /// <summary>Finished movies, shows, games and books by the month of their day, newest first; those without a day come last, with no month.</summary>
    public static IReadOnlyList<(DateOnly? Month, IReadOnlyList<Entry> Titles)> Finished(IEnumerable<Entry> shelf) =>
        ByName(shelf.Where(e => e.Work.Kind is OwnedTitle.Movie or OwnedTitle.Game or "book" && e.Work.Status == "finished").OrderByDescending(e => e.Work.Day ?? DateOnly.MinValue))
            .GroupBy(e => e.Work.Day is { } d ? new DateOnly(d.Year, d.Month, 1) : (DateOnly?)null)
            .Select(g => (g.Key, (IReadOnlyList<Entry>)g.ToList())).ToList();

    private static bool Dated(TitleWork work) => work.Kind == OwnedTitle.Game && work.Status is "started" or "finished" or "stopped" && work.Day is not null;

    public static IReadOnlyList<YearGame> Games(IEnumerable<Entry> shelf, PlayMonths months, int year, int top = 10)
    {
        var all = shelf.ToList();
        var games = all.Where(e => e.Work.Kind == OwnedTitle.Game).Select(e =>
        {
            var dated = Dated(e.Work) && e.Work.Day!.Value.Year == year;
            return new YearGame(e, months.In(e.Work, all, year), dated ? e.Work.Status : null, dated ? e.Work.Day : null);
        }).Where(g => g.Minutes > 0 || g.Day is not null);
        return games.OrderByDescending(g => g.Minutes).ThenByDescending(g => g.Title.Work.Rating)
            .ThenBy(g => OwnedTitle.Plain(g.Title.Name), StringComparer.Ordinal).ThenBy(g => g.Title.Work.Year ?? 0).Take(top).ToList();
    }

    /// <summary>The years some game belongs to.</summary>
    public static IReadOnlyList<int> GameYears(IEnumerable<Entry> shelf, PlayMonths months)
    {
        var all = shelf.ToList();
        return all.Where(e => Dated(e.Work)).Select(e => e.Work.Day!.Value.Year)
            .Concat(months.Years.Where(y => all.Any(e => e.Work.Kind == OwnedTitle.Game && months.In(e.Work, all, y) > 0)))
            .Distinct().OrderDescending().ToList();
    }

    private static IOrderedEnumerable<Entry> ByName(IOrderedEnumerable<Entry> first) =>
        first.ThenBy(e => OwnedTitle.Plain(e.Name), StringComparer.Ordinal).ThenBy(e => e.Work.Year ?? 0);
}
