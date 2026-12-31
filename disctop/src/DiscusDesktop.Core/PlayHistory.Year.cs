namespace DiscusDesktop.Core;

public sealed partial class PlayHistory
{
    public sealed record Top(string Name, string? Detail, int Plays);

    /// <summary>One year of listening on every device. <see cref="From"/> and <see cref="To"/> are the days the figures can
    /// speak for: not before the history began, and not after today. <see cref="Periods"/> is the time listened per day when
    /// that span is up to a month, else per month (dated the first of it).</summary>
    public sealed record YearReview(int Year, DateTime From, DateTime To, bool StartedLate, bool Unfinished, int Plays,
        TimeSpan Time, int DaysWithMusic, int SongCount, int ArtistCount, IReadOnlyList<Top> Songs, IReadOnlyList<Top> Artists,
        IReadOnlyList<Top> Albums, bool ByDay, IReadOnlyList<(DateTime Start, TimeSpan Time)> Periods);

    private static bool SharedTitle(string album) => new[] { "greatest hits", "best of", "the essential", "collection", "singles" }
        .Any(word => album.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>The years with something played, newest first.</summary>
    public IReadOnlyList<int> Years() => All.Select(p => p.At.Year).Distinct().OrderDescending().ToList();

    /// <summary>Null when nothing was played that year.</summary>
    public YearReview? Year(int year, DateTime today, int top = 10)
    {
        // oldest first: which plays are the same song depends on the order (docs/stats.md)
        var plays = All.Where(p => p.At.Year == year).OrderBy(p => p.At).ThenBy(p => p.Song.Title, StringComparer.Ordinal).ToList();
        if (plays.Count == 0)
            return null;
        var newYear = new DateTime(year, 1, 1);
        var began = All.Min(p => p.At).Date;
        var startedLate = began >= newYear.AddDays(7); // a first week without music is not a gap worth a warning
        var from = startedLate ? began : newYear;
        var unfinished = today.Year == year && today.Date < new DateTime(year, 12, 31);
        var to = unfinished ? today.Date : new DateTime(year, 12, 31);
        var latest = plays.Max(p => p.At).Date;
        if (to < latest)
            to = latest; // another device's clock ran ahead

        var songs = Ranked(plays).ToList();
        var artists = plays.Where(p => !string.IsNullOrWhiteSpace(p.Song.Artist))
            .GroupBy(p => UnifiedLibrary.Normalize(p.Song.Artist))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Top(g.MaxBy(p => p.At)!.Song.Artist!, null, g.Count())).ToList();
        // one album, whoever sang each song; titles that many artists use stay apart by artist
        var albums = plays.Where(p => !string.IsNullOrWhiteSpace(p.Song.Album))
            .GroupBy(p => (Album: UnifiedLibrary.Normalize(p.Song.Album),
                Artist: SharedTitle(p.Song.Album!) ? UnifiedLibrary.Normalize(p.Song.Artist) : ""))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Album, StringComparer.Ordinal).ThenBy(g => g.Key.Artist, StringComparer.Ordinal)
            .Select(g =>
            {
                var last = g.MaxBy(p => p.At)!.Song;
                var one = g.Select(p => UnifiedLibrary.Normalize(p.Song.Artist)).Distinct().Count() == 1;
                return new Top(last.Album!, one ? last.Artist : "Various artists", g.Count());
            });

        var byDay = (to - from).Days < 31;
        var spent = plays.GroupBy(p => byDay ? p.At.Date : new DateTime(year, p.At.Month, 1))
            .ToDictionary(g => g.Key, g => TimeSpan.FromMilliseconds(g.Sum(p => p.PlayedMs)));
        var periods = new List<(DateTime, TimeSpan)>();
        for (var at = byDay ? from : new DateTime(year, from.Month, 1); at <= to; at = byDay ? at.AddDays(1) : at.AddMonths(1))
            periods.Add((at, spent.GetValueOrDefault(at)));

        return new YearReview(year, from, to, startedLate, unfinished, plays.Count,
            TimeSpan.FromMilliseconds(plays.Sum(p => p.PlayedMs)), plays.Select(p => p.At.Date).Distinct().Count(),
            songs.Count, artists.Count,
            songs.Take(top).Select(c => new Top(c.Last.Song.Title, c.Last.Song.Artist, c.Plays)).ToList(),
            artists.Take(top).ToList(), albums.Take(5).ToList(), byDay, periods);
    }
}
