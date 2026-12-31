using DiscusDesktop.Core.AmLyrics;

namespace DiscusDesktop.Core;

/// <summary>Characters <see cref="Start"/> until <see cref="End"/> of a line, sung from <see cref="From"/> to <see cref="To"/> (ms).
/// <see cref="Real"/>: the lyrics gave this time, it was not estimated.</summary>
public readonly record struct LyricPiece(int Start, int End, double From, double To, bool Real);

/// <summary>What the lyric stage needs to know about when things are sung.</summary>
public static class LyricPieces
{
    private const double MostMsPerLetter = 90;   // the last word of a word-timed line that was given no end
    // a line with no word times: these two came closest to the real ends of 5,700 word-timed lines. The phone app uses the same.
    private const double LineMsPerLetter = 130, LineShare = 0.95;
    private const double ShortestIntroMs = 4000; // before the first line; inside a song LyricBreak.Shortest counts

    /// <summary>The whole line cut into the pieces that light up one after the other: by its word times, or else word by word at an even pace.</summary>
    public static IReadOnlyList<LyricPiece> Cut(LyricLine line, TimeSpan? next)
    {
        if (line.Time is not { } time || line.Text.Length == 0)
            return [];
        var text = line.Text;
        var start = time.TotalMilliseconds;
        var until = next?.TotalMilliseconds ?? double.MaxValue;
        var pieces = new List<LyricPiece>();
        if (line.Words is { Count: > 0 } words)
        {
            if (words[0].Start > 0)
                pieces.Add(new(0, words[0].Start, Math.Min(start, words[0].Time.TotalMilliseconds), words[0].Time.TotalMilliseconds, true));
            for (var i = 0; i < words.Count; i++)
            {
                var from = words[i].Time.TotalMilliseconds;
                var end = i + 1 < words.Count ? words[i + 1].Start : text.Length;
                var to = words[i].End?.TotalMilliseconds ?? (i + 1 < words.Count ? words[i + 1].Time.TotalMilliseconds : Math.Min(until, from + (end - words[i].Start) * MostMsPerLetter));
                if (end > words[i].Start)
                    pieces.Add(new(words[i].Start, end, from, Math.Max(from, to), i + 1 < words.Count || words[i].End is not null));
            }
            return pieces;
        }
        var span = Math.Max(0, Math.Min((until - start) * LineShare, text.Length * LineMsPerLetter));
        for (var at = 0; at < text.Length;)
        {
            var end = at + 1;
            while (end < text.Length && !(char.IsWhiteSpace(text[end - 1]) && !char.IsWhiteSpace(text[end])))
                end++;
            pieces.Add(new(at, end, start + span * at / text.Length, start + span * end / text.Length, false));
            at = end;
        }
        return pieces;
    }

    /// <summary>When the lyrics say the line's singing ends; null when they do not.</summary>
    public static TimeSpan? EndOf(LyricLine line) =>
        line.Words is not { Count: > 0 } words ? null : words[^1].End ?? (words[^1].Start >= line.Text.TrimEnd().Length ? words[^1].Time : null);

    /// <summary>When each line is sung. Without an end of its own a line lasts until the next one.</summary>
    public static SungLine[] Times(IReadOnlyList<LyricLine> lines)
    {
        var times = new SungLine[lines.Count];
        for (var i = 0; i < times.Length; i++)
        {
            var start = lines[i].Time?.TotalMilliseconds ?? 0;
            var end = (EndOf(lines[i]) ?? (i + 1 < times.Length ? lines[i + 1].Time : null))?.TotalMilliseconds ?? start + 5000;
            if (lines[i].IsBreak)
                end -= LyricBreak.Collapse; // the next line slides in while the last of the dots goes
            times[i] = new(start, Math.Max(start, end), lines[i].IsBreak || lines[i].Words is { Count: > 0 });
        }
        return times;
    }

    /// <summary>The same lyrics with a line for the dots wherever nobody sings for a while: before the first line, where the lyrics
    /// have an empty line, and after a line whose end they give.</summary>
    public static Lyrics WithBreaks(this Lyrics lyrics)
    {
        if (!lyrics.Synced || lyrics.Lines.Count == 0)
            return lyrics;
        var result = new List<LyricLine>();
        var silentFrom = TimeSpan.Zero; // since when nobody sings, as far as the lyrics tell
        bool started = false, silent = true;
        foreach (var line in lyrics.Lines)
        {
            if (line.Time is not { } time)
                return lyrics;
            if (string.IsNullOrWhiteSpace(line.Text))
            {
                if (!silent)
                    (silentFrom, silent) = (time, true);
                continue;
            }
            if (silent && (time - silentFrom).TotalMilliseconds >= (started ? LyricBreak.Shortest : ShortestIntroMs))
                result.Add(new LyricLine(silentFrom, "") { IsBreak = true });
            result.Add(line);
            started = true;
            silent = EndOf(line) is { } end && end >= silentFrom; // a later voice may still be going: the latest end counts
            if (silent)
                silentFrom = EndOf(line)!.Value;
        }
        return lyrics with { Lines = result };
    }
}
