using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>One lyric line; <see cref="Time"/> is null for unsynced text.</summary>
public sealed record LyricLine(TimeSpan? Time, string Text, IReadOnlyList<LyricWord>? Words = null)
{
    /// <summary>Not a line but a pause without singing, shown as three dots.</summary>
    public bool IsBreak { get; init; }

    public override string ToString() => Text;
}

/// <summary>An enhanced-LRC word tag: from <see cref="Time"/> on, the text from index <see cref="Start"/> is sung.
/// A start at the end of the text marks when the line's singing ends.</summary>
public sealed record LyricWord(int Start, TimeSpan Time, TimeSpan? End = null);

public sealed record Lyrics(IReadOnlyList<LyricLine> Lines, bool Synced)
{
    /// <summary>The lyric site they came from, and who made them where the site tells.</summary>
    public string? Credit { get; init; }

    /// <summary>They may be another recording's.</summary>
    public bool Unsure { get; init; }

    /// <summary>Whether words have times of their own.</summary>
    public bool HasWords => Synced && Lines.Any(l => l.Words is { Count: > 0 });

    public static Lyrics? FromPlain(string? text)
    {
        var lines = (text ?? "").Replace("\r", "").Split('\n').Select(l => new LyricLine(null, l.TrimEnd())).ToList();
        while (lines.Count > 0 && lines[^1].Text.Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines.Count == 0 ? null : new Lyrics(lines, false);
    }
}

public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d+):(\d{1,2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"<(\d+):(\d{1,2})(?:[.:](\d{1,3}))?>")]
    private static partial Regex WordTag();

    [GeneratedRegex(@"^\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTag();

    /// <summary>Parses LRC text: several timestamps per line, [offset:ms] (positive shows lines sooner), enhanced word tags kept as word times,
    /// [ar:]-style info tags ignored. Text with no timestamp at all comes back as plain (unsynced) lines. Null for empty text.</summary>
    public static Lyrics? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var offsetMs = 0L;
        var timed = new List<LyricLine>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (OffsetTag().Match(line) is { Success: true } o)
            {
                offsetMs = long.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture);
                continue;
            }
            var stamps = new List<TimeSpan>();
            var pos = 0;
            while (Stamp().Match(line, pos) is { Success: true } m && m.Index == pos)
            {
                stamps.Add(TimeOf(m));
                pos = m.Index + m.Length;
            }
            if (stamps.Count == 0)
                continue;
            var (sung, words) = SplitWords(line[pos..]);
            foreach (var s in stamps) // word tags belong to the first stamp: a repeated line gets them moved along
                timed.Add(new LyricLine(s, sung, words?.Select(w => w with { Time = w.Time + (s - stamps[0]) }).ToList()));
        }
        if (timed.Count == 0)
        {
            // not LRC: keep it as plain text, minus any [tag:value] info lines
            var plain = string.Join("\n", text.Replace("\r", "").Split('\n').Where(l => !Regex.IsMatch(l.Trim(), @"^\[[a-z]+:.*\]$", RegexOptions.IgnoreCase)));
            return Lyrics.FromPlain(plain);
        }
        var shift = TimeSpan.FromMilliseconds(offsetMs);
        var lines = timed
            .Select(l => l with
            {
                Time = Max(l.Time!.Value - shift, TimeSpan.Zero),
                Words = l.Words?.Select(w => w with { Time = Max(w.Time - shift, TimeSpan.Zero) }).ToList(),
            })
            .OrderBy(l => l.Time) // stable: equal times keep file order
            .ToList();
        return new Lyrics(lines, true);
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan TimeOf(Match m)
    {
        var ms = (long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60
                  + long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) * 1000;
        if (m.Groups[3].Success)
            ms += (long)(double.Parse("0." + m.Groups[3].Value, CultureInfo.InvariantCulture) * 1000 + 0.5);
        return TimeSpan.FromMilliseconds(ms);
    }

    /// <summary>The text of a line without its word tags, and where in that text each tag falls (null when there are none).</summary>
    private static (string Text, List<LyricWord>? Words) SplitWords(string rest)
    {
        var tags = WordTag().Matches(rest);
        var bare = WordTag().Replace(rest, "");
        var text = bare.Trim();
        if (tags.Count == 0)
            return (text, null);
        var lead = bare.Length - bare.TrimStart().Length;
        var removed = 0;
        var words = new List<LyricWord>();
        foreach (Match m in tags)
        {
            words.Add(new LyricWord(Math.Clamp(m.Index - removed - lead, 0, text.Length), TimeOf(m)));
            removed += m.Length;
        }
        return (text, words);
    }}

public static class LyricLookup
{
    /// <summary>Index of the line being sung at <paramref name="position"/> (the last line whose time has passed); -1 before the first
    /// line or when the lyrics are not synced.</summary>
    public static int IndexAt(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        int lo = 0, hi = lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].Time is not { } t)
                return -1;
            if (t <= position)
            {
                found = mid;
                lo = mid + 1;
            }
            else
                hi = mid - 1;
        }
        return found;
    }
}

/// <summary>Where a local track's lyrics come from: a sibling .lrc with the same name, then the file's own tag
/// (ID3 USLT, Vorbis LYRICS, MP4 lyrics; text with timestamps is read as LRC). Embedded SYLT frames are not read.</summary>
public static class LocalLyrics
{
    /// <summary>Embedded synchronised lyrics (ID3v2 SYLT frame, millisecond or MPEG-frame stamps are read when in milliseconds), or null.</summary>
    private static Lyrics? FromSylt(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2, false) is not TagLib.Id3v2.Tag id3)
            return null;
        foreach (var frame in id3.GetFrames<TagLib.Id3v2.SynchronisedLyricsFrame>())
        {
            if (frame.Format != TagLib.Id3v2.TimestampFormat.AbsoluteMilliseconds)
                continue; // MPEG-frame stamps would need the frame rate: skipped
            var lines = frame.Text
                .Where(s => !string.IsNullOrWhiteSpace(s.Text))
                .Select(s => new LyricLine(TimeSpan.FromMilliseconds(s.Time), s.Text.Trim()))
                .OrderBy(l => l.Time).ToList();
            if (lines.Count > 0)
                return new Lyrics(lines, true);
        }
        return null;
    }

    public static Lyrics? Read(string filePath)
    {
        try
        {
            var lrc = Path.ChangeExtension(filePath, ".lrc");
            if (File.Exists(lrc) && LrcParser.Parse(File.ReadAllText(lrc, Encoding.UTF8)) is { } fromFile)
                return fromFile;
            using var file = TagLib.File.Create(filePath);
            return FromSylt(file) ?? LrcParser.Parse(file.Tag.Lyrics); // MP4 (the lyrics atom), Vorbis and USLT come through Tag.Lyrics
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            return null;
        }
    }
}
