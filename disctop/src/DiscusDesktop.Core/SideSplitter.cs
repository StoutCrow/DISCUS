using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>Finds the songs on a recorded side of a record or tape by the quiet between them.</summary>
public static class SideSplitter
{
    public sealed record Song(TimeSpan Start, TimeSpan End);

    private const double ShortestGap = 1; // seconds of quiet that can part two songs
    private const double Lead = 0.3; // kept before a song starts

    /// <param name="levels">How loud each <paramref name="window"/> of the recording is, as RMS.</param>
    /// <param name="songs">How many songs are on the side, or 0 to take every gap.</param>
    /// <param name="shortest">Without a count, no song is made shorter than this.</param>
    public static IReadOnlyList<Song> Split(IReadOnlyList<float> levels, TimeSpan window, int songs = 0, double shortest = 30)
    {
        if (levels.Count == 0)
            return [];
        var sorted = levels.Order().ToList();
        float At(double share) => sorted[(int)(share * (sorted.Count - 1))];
        // above the hiss and crackle of the quietest parts, well below the music
        var quiet = Math.Max(Math.Min(At(0.02) * 3, At(0.9) * 0.25f), At(0.9) * 0.03f);
        var first = 0;
        while (first < levels.Count && levels[first] <= quiet)
            first++;
        if (first == levels.Count)
            return [];
        var last = levels.Count - 1;
        while (levels[last] <= quiet)
            last--;

        var perSecond = 1 / window.TotalSeconds;
        var gaps = new List<(int From, int To)>();
        for (var i = first; i <= last; i++)
        {
            if (levels[i] > quiet)
                continue;
            var from = i;
            while (levels[i] <= quiet)
                i++;
            if (i - from >= ShortestGap * perSecond)
                gaps.Add((from, i));
        }

        var begin = Math.Max(0, first - (int)(Lead * perSecond));
        var end = Math.Min(levels.Count, last + 1 + (int)(Lead * perSecond));
        var cuts = new List<int>();
        if (songs > 0)
            cuts.AddRange(gaps.OrderByDescending(g => g.To - g.From).Take(songs - 1).Select(g => g.To).Order());
        else
        {
            var since = begin;
            foreach (var (_, to) in gaps)
                if (to - since >= shortest * perSecond && end - to >= shortest * perSecond)
                    cuts.Add(since = to);
        }

        var starts = cuts.Select(c => c - (int)(Lead * perSecond)).Prepend(begin).ToList();
        return starts.Select((s, i) => new Song(s * window, (i + 1 < starts.Count ? starts[i + 1] : end) * window)).ToList();
    }

    /// <summary>The song's name from a track line of a disc, which may read "A1. Speak to Me (1:07)".</summary>
    public static string Title(string line) =>
        Regex.Replace(line.Trim(), @"^(?:[A-H]?\d{1,2}[.)]|[A-H]\d{1,2})\s+|\s*\(\d{1,3}:\d{2}\)$", "").Trim();

    /// <summary>A name that Windows takes as a file or folder name.</summary>
    public static string FileName(string name)
    {
        var safe = string.Concat(name.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return safe.Length > 0 ? safe : "Unknown";
    }
}