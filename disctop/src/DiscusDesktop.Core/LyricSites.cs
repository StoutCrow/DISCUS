using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace DiscusDesktop.Core;

/// <summary>Reads the answers of the lyric sites, and writes lyrics as LRC text with word tags. Backing voices are left out.</summary>
public static class LyricSites
{
    private readonly record struct Sung(string Text, double From, double To); // ms

    internal static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    internal static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    /// <summary>lrc.red: times in seconds, words as lists of syllables.</summary>
    public static Lyrics? FromRed(JsonElement song)
    {
        if (!song.TryGetProperty("lyrics", out var lyrics))
            return null;
        var lines = new List<LyricLine?>();
        foreach (var line in Items(lyrics, "lines"))
        {
            if (Num(line, "begin") is not { } begin)
                continue;
            var sung = new List<Sung>();
            foreach (var word in Items(line, "words").Where(w => w.ValueKind == JsonValueKind.Array))
            {
                if (sung.Count > 0)
                    sung[^1] = sung[^1] with { Text = sung[^1].Text + " " };
                foreach (var s in word.EnumerateArray())
                    if (Num(s, "begin") is { } from)
                        sung.Add(new(Str(s, "text") ?? "", from * 1000, (Num(s, "end") ?? from) * 1000));
            }
            lines.Add(Line(begin * 1000, sung, Str(line, "text")));
        }
        return Whole(lines);
    }

    /// <summary>LyricsPlus: times in ms.</summary>
    public static Lyrics? FromPlus(JsonElement answer)
    {
        var byLine = Str(answer, "type") is "Line" or "line";
        var lines = new List<LyricLine?>();
        foreach (var line in Items(answer, "lyrics"))
        {
            if (Num(line, "time") is not { } time || lines.Count == 0 && Num(line, "duration") is < 400)
                continue; // the song's name and writers, flashed before the singing
            var sung = byLine ? [] : Items(line, "syllabus")
                .Where(s => Num(s, "time") is not null && !(s.TryGetProperty("isBackground", out var b) && b.ValueKind == JsonValueKind.True))
                .Select(s => new Sung(Str(s, "text") ?? "", Num(s, "time")!.Value, Num(s, "time")!.Value + (Num(s, "duration") ?? 0))).ToList();
            lines.Add(Line(time, sung, Str(line, "text")));
        }
        return Whole(lines);
    }

    /// <summary>TTML: one p per line, one span per syllable; white space between spans parts the words.</summary>
    public static Lyrics? FromTtml(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var lines = new List<LyricLine?>();
        foreach (var p in XDocument.Load(reader, LoadOptions.PreserveWhitespace).Descendants().Where(e => e.Name.LocalName == "p"))
        {
            if (Time(p, "begin") is not { } begin)
                continue;
            var sung = new List<Sung>();
            void Walk(XElement parent)
            {
                foreach (var node in parent.Nodes())
                    if (node is XText space && sung.Count > 0 && space.Value.Length > 0 && char.IsWhiteSpace(space.Value[0]) && !sung[^1].Text.EndsWith(' '))
                        sung[^1] = sung[^1] with { Text = sung[^1].Text + " " };
                    else if (node is XElement span && !span.Attributes().Any(a => a.Name.LocalName == "role" && a.Value == "x-bg"))
                    {
                        if (span.HasElements || Time(span, "begin") is not { } from)
                            Walk(span);
                        else
                            sung.Add(new(span.Value, from, Time(span, "end") ?? from));
                    }
            }
            Walk(p);
            lines.Add(Line(begin, sung, p.Value));
        }
        return Whole(lines);
    }

    private static double? Time(XElement e, string name)
    {
        var parts = (string?)e.Attribute(name) is { } s ? s.Trim().TrimEnd('s').Split(':') : [];
        double seconds = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var n))
                return null;
            seconds = seconds * 60 + n;
        }
        return parts.Length == 0 ? null : seconds * 1000;
    }

    private static Lyrics? Whole(List<LyricLine?> lines) =>
        lines.OfType<LyricLine>().OrderBy(l => l.Time).ToList() is { Count: > 0 } found ? new Lyrics(found, true) : null;

    private static LyricLine? Line(double time, IReadOnlyList<Sung> sung, string? plain)
    {
        var start = TimeSpan.FromMilliseconds(Math.Round(time));
        if (!sung.Any(s => !string.IsNullOrWhiteSpace(s.Text)))
            return string.IsNullOrWhiteSpace(plain) ? null : new LyricLine(start, string.Join(' ', plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        var text = new StringBuilder();
        var words = new List<LyricWord>();
        foreach (var s in sung)
        {
            if (string.IsNullOrWhiteSpace(s.Text))
            {
                if (text.Length > 0 && text[^1] != ' ')
                    text.Append(' ');
                continue;
            }
            words.Add(new LyricWord(text.Length, TimeSpan.FromMilliseconds(Math.Round(s.From)), TimeSpan.FromMilliseconds(Math.Round(Math.Max(s.From, s.To)))));
            text.Append(text.Length == 0 ? s.Text.TrimStart() : s.Text);
        }
        return new LyricLine(start, text.ToString().TrimEnd(), words);
    }

    /// <summary>As LRC, with word tags where there are word times. A tag at the end of a word tells that its note stops before the next one.</summary>
    public static string ToLrc(this Lyrics lyrics)
    {
        static string Stamp(TimeSpan t) => $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
        var lrc = new StringBuilder();
        foreach (var line in lyrics.Lines)
        {
            if (line.Time is { } time)
                lrc.Append('[').Append(Stamp(time)).Append(']');
            if (line.Words is not { Count: > 0 } words)
            {
                lrc.Append(line.Text).Append('\n');
                continue;
            }
            lrc.Append(line.Text, 0, words[0].Start);
            for (var i = 0; i < words.Count; i++)
            {
                var next = i + 1 < words.Count ? words[i + 1] : null;
                var piece = line.Text[words[i].Start..(next?.Start ?? line.Text.Length)];
                lrc.Append('<').Append(Stamp(words[i].Time)).Append('>');
                if (words[i].End is { } end && (next is null || next.Time - end > TimeSpan.FromMilliseconds(20)))
                    lrc.Append(piece.TrimEnd()).Append('<').Append(Stamp(end)).Append('>').Append(piece[piece.TrimEnd().Length..]);
                else
                    lrc.Append(piece);
            }
            lrc.Append('\n');
        }
        return lrc.ToString();
    }
}
