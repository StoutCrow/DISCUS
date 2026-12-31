namespace DiscusDesktop.Core;

/// <summary>The parts of a song that sing and practice mode repeats.</summary>
public static class Practice
{
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1), Longest = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LeadIn = TimeSpan.FromMilliseconds(150);

    /// <summary>The sung line at <paramref name="at"/>, or the next one when nothing is sung there: from just before it to just
    /// before the line after it. Null when there is none.</summary>
    public static (TimeSpan From, TimeSpan To)? LineAt(Lyrics lyrics, TimeSpan at, TimeSpan duration)
    {
        if (!lyrics.Synced)
            return null;
        var lines = lyrics.Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not { Time: { } start, IsBreak: false } || string.IsNullOrWhiteSpace(lines[i].Text))
                continue;
            // the line after it, not a second voice or a translation with the same time
            var end = lines.Skip(i + 1).FirstOrDefault(l => l.Time > start)?.Time - LeadIn ?? duration;
            if (end > at)
                return Fit(start - LeadIn, end, duration);
        }
        return null;
    }

    /// <summary>A part that lies in the song and is neither too short nor too long; null when that cannot be.</summary>
    public static (TimeSpan From, TimeSpan To)? Fit(TimeSpan from, TimeSpan to, TimeSpan duration)
    {
        if (from < TimeSpan.Zero)
            from = TimeSpan.Zero;
        if (duration > TimeSpan.Zero && to > duration)
            to = duration;
        if (to <= from)
            return null;
        if (to - from < Shortest)
            to = from + Shortest;
        if (to - from > Longest)
            to = from + Longest;
        return duration > TimeSpan.Zero && to > duration ? null : (from, to);
    }
}
