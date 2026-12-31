using System.Globalization;
using System.Text;

namespace DiscusDesktop.Core;

/// <summary>One thing the search can find. The text is folded once, when the entry is made, so typing stays fast.</summary>
public sealed class FindEntry
{
    private readonly string _name, _joined, _all;
    private string[]? _words; // for Closest only

    /// <param name="extra">Words that find it without being shown.</param>
    public FindEntry(string name, string detail, object target, string extra = "") : this(name, detail, target, [detail, extra])
    {
    }

    private FindEntry(string name, string detail, object target, IEnumerable<string?> also)
    {
        (Name, Detail, Target) = (name, detail, target);
        (_name, _joined) = (Finder.Fold(name), Finder.Joined(name));
        var all = new StringBuilder(_name);
        void Put(string text)
        {
            if (text.Length > 0)
                all.Append(' ').Append(text);
        }
        if (_joined != _name)
            Put(_joined);
        foreach (var text in also)
        {
            var (folded, joined) = (Finder.Fold(text), Finder.Joined(text));
            Put(folded);
            if (joined != folded)
                Put(joined);
        }
        _all = all.ToString();
    }

    /// <summary>A song: its title, artists, album and genre find it, and not the words "Server" or "Local" shown beside them.</summary>
    public static FindEntry Of(Track t) => new(t.Title, t.Subtitle, t,
        [t.Artist, t.AlbumArtist == t.Artist ? null : t.AlbumArtist, t.Album, t.Genre, t.Year > 0 ? t.Year.ToString(CultureInfo.InvariantCulture) : null]);

    public string Name { get; }
    public string Detail { get; }
    public object Target { get; }

    /// <summary>How well it fits, 0 best; -1 when a typed word is nowhere in it.</summary>
    internal int Score(in Finder.Query q)
    {
        if (q.Words.Length == 0) // symbols only ("+", "÷"): look for them as typed
            return Name.Contains(q.Raw, StringComparison.OrdinalIgnoreCase) ? Name.Length == q.Raw.Length ? 0 : 3 : -1;
        foreach (var word in q.Needed)
            if (!_all.Contains(word, StringComparison.Ordinal))
                return -1;
        if (_name == q.Folded || _joined == q.Joined)
            return 0;
        if (_name.StartsWith(q.Folded, StringComparison.Ordinal) || _joined.StartsWith(q.Joined, StringComparison.Ordinal))
            return 1;
        if (_name.Contains(" " + q.Folded, StringComparison.Ordinal))
            return 2;
        if (_name.Contains(q.Folded, StringComparison.Ordinal))
            return 3;
        foreach (var word in q.Needed)
            if (!_name.Contains(word, StringComparison.Ordinal) && !_joined.Contains(word, StringComparison.Ordinal))
                return 5;
        return 4;
    }

    /// <summary>How many letters off it is when every typed word is nearly one of its words; -1 when one is not.</summary>
    internal int Off(in Finder.Query q)
    {
        _words ??= _all.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        var off = 0;
        foreach (var word in q.Needed)
        {
            if (_all.Contains(word, StringComparison.Ordinal))
                continue;
            var allowed = word.Length < 4 ? 0 : word.Length < 8 ? 1 : 2;
            var best = allowed + 1;
            if (allowed > 0)
                foreach (var mine in _words)
                    if (mine[0] == word[0] && mine.Length >= word.Length - allowed)
                        best = Math.Min(best, Finder.Distance(word, mine, best - 1));
            if (best > allowed)
                return -1;
            off += best;
        }
        return off;
    }
}

public static class Finder
{
    // "Guns and Roses" is Guns N' Roses, "Earth Wind and Fire" is Earth, Wind & Fire, "the smiths" is Smiths: these are never what tells two songs apart
    private static readonly HashSet<string> Small = ["and", "n", "the", "feat", "ft", "featuring", "with"];

    /// <summary>What was typed, made ready once. Needed: the words an entry has to have.</summary>
    internal readonly record struct Query(string Raw, string Folded, string Joined, string[] Words, string[] Needed)
    {
        public static Query Of(string text)
        {
            var raw = text.Trim();
            var folded = Fold(raw);
            var words = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // "t.n.t." and "ac/dc" are looked for with and without the marks in them
            var needed = words.Where(w => !Small.Contains(w)).ToArray();
            return new(raw, folded, Finder.Joined(raw), words, needed.Length > 0 ? needed : words);
        }
    }

    /// <summary>Lower case, no accents, and one space wherever there was anything that is not a letter or digit.
    /// Apostrophes are dropped, so "dont" finds "Don't".</summary>
    public static string Fold(string? text) => Fold(text, spaced: true);

    /// <summary>The same, with the marks inside a word dropped: T.N.T. is "tnt", AC/DC "acdc", Jay-Z "jayz", Ke$ha "kesha".</summary>
    public static string Joined(string? text) => Fold(text, spaced: false);

    private static string Fold(string? text, bool spaced)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var made = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                if (Plain(c) is { } letters)
                    made.Append(letters);
                else
                    made.Append(char.ToLowerInvariant(c));
            }
            else if (c is '\'' or '’' or '‘' or '`' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            else if (!spaced && c == '$' && made.Length > 0 && made[^1] != ' ')
                made.Append('s');
            else if (!spaced && !char.IsWhiteSpace(c))
                continue;
            else if (made.Length > 0 && made[^1] != ' ')
                made.Append(' ');
        }
        while (made.Length > 0 && made[^1] == ' ')
            made.Length--;
        return made.ToString().Normalize(NormalizationForm.FormC);
    }

    // letters that are not a plain letter with a mark on it, so taking the marks off leaves them as they are
    private static string? Plain(char c) => c switch
    {
        'ø' or 'Ø' => "o", 'ł' or 'Ł' => "l", 'đ' or 'Đ' => "d", 'ı' => "i",
        'æ' or 'Æ' => "ae", 'œ' or 'Œ' => "oe", 'ß' => "ss", 'þ' or 'Þ' => "th", 'ð' or 'Ð' => "d",
        _ => null,
    };

    /// <summary>The best <paramref name="most"/> entries for what was typed, best first; nothing for an empty box.</summary>
    public static List<FindEntry> Best(IEnumerable<FindEntry> entries, string query, int most)
    {
        var q = Query.Of(query);
        return q.Raw.Length == 0 ? [] : Top(entries.Select(e => (Entry: e, Score: e.Score(q))), most);
    }

    /// <summary>For a query nothing fits: entries whose words are a letter or two away from what was typed.</summary>
    public static List<FindEntry> Closest(IEnumerable<FindEntry> entries, string query, int most)
    {
        var q = Query.Of(query);
        return q.Words.Length == 0 ? [] : Top(entries.Select(e => (Entry: e, Score: e.Off(q))), most);
    }

    private static List<FindEntry> Top(IEnumerable<(FindEntry Entry, int Score)> scored, int most) =>
        scored.Where(x => x.Score >= 0)
            .OrderBy(x => x.Score).ThenBy(x => x.Entry.Name.Length).ThenBy(x => x.Entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(most).Select(x => x.Entry).ToList();

    /// <summary>The slips between what was typed and a word, or the start of it (typing may not be done): a letter wrong, missing,
    /// extra, or two swapped. Anything over <paramref name="most"/> comes back as most + 1.</summary>
    internal static int Distance(string typed, string word, int most)
    {
        if (most < 0)
            return 0;
        // only as much of the word as could still count
        var n = Math.Min(word.Length, typed.Length + most);
        Span<int> before = stackalloc int[n + 1], last = stackalloc int[n + 1], now = stackalloc int[n + 1];
        for (var j = 0; j <= n; j++)
            last[j] = j;
        for (var i = 1; i <= typed.Length; i++)
        {
            now[0] = i;
            var least = i;
            for (var j = 1; j <= n; j++)
            {
                now[j] = Math.Min(Math.Min(last[j], now[j - 1]) + 1, last[j - 1] + (typed[i - 1] == word[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && typed[i - 1] == word[j - 2] && typed[i - 2] == word[j - 1])
                    now[j] = Math.Min(now[j], before[j - 2] + 1);
                least = Math.Min(least, now[j]);
            }
            if (least > most)
                return most + 1;
            var spare = before;
            before = last;
            last = now;
            now = spare;
        }
        var best = most + 1;
        for (var j = Math.Max(0, typed.Length - most); j <= n; j++)
            best = Math.Min(best, last[j]);
        return best;
    }
}

/// <summary>A song's lyrics, ready to be searched.</summary>
public sealed class LyricText
{
    private readonly string _all;
    private readonly (string Folded, string Shown)[] _lines;

    public LyricText(string lines)
    {
        _lines = lines.Split('\n').Select(l => (Folded: $" {Finder.Fold(l)} ", Shown: l.Trim())).Where(l => l.Folded.Length > 2).ToArray();
        _all = string.Concat(_lines.Select(l => l.Folded)).Replace("  ", " ");
    }

    public bool IsEmpty => _lines.Length == 0;

    /// <summary>The line that holds what was typed, or null. Words must be at the start of a word, one after another, so
    /// a phrase that runs over two lines is found and "me" does not find every "home".</summary>
    public string? Line(string query)
    {
        var phrase = Finder.Fold(query);
        if (phrase.Length < 3)
            return null;
        phrase = " " + phrase;
        if (!_all.Contains(phrase, StringComparison.Ordinal))
            return null;
        foreach (var (folded, shown) in _lines)
            if (folded.Contains(phrase, StringComparison.Ordinal))
                return shown;
        // it runs over two lines: show the one it starts in
        var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _lines.FirstOrDefault(l => l.Folded.Contains($" {words[0]}", StringComparison.Ordinal)).Shown;
    }
}
