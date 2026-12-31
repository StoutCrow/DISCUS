using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Metadata;

/// <summary>One song in the editor: what its file holds, and what was typed over it. Nothing reaches the file before the save.</summary>
public sealed class SongRow(Track track, string? path, IReadOnlyDictionary<string, string> saved) : INotifyPropertyChanged
{
    private IReadOnlyDictionary<string, string> _saved = saved;
    private readonly Dictionary<string, string> _typed = [];
    private CoverEdit? _cover;
    private string? _lyrics;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The song as the list gave it; it can be the server's.</summary>
    public Track Track { get; set; } = track;

    /// <summary>Its file on this PC; null for a song only the server has.</summary>
    public string? Path { get; } = path;

    public bool Editable => Path is not null;

    /// <summary>Why the file could not be read, or why the last save left it as it was.</summary>
    public string? Error { get; private set; }

    public bool HasError => Error is not null;

    public string FileName => Path is null ? "Only on the server" : System.IO.Path.GetFileName(Path);

    public string this[string key]
    {
        get => _typed.TryGetValue(key, out var typed) ? typed : Saved(key);
        set
        {
            if (!Editable && !TagFields.IsMark(key) || TagFields.IsLocked(key))
                return;
            var text = (value ?? "").Trim();
            if (text == this[key])
                return;
            if (text == Saved(key))
                _typed.Remove(key);
            else
                _typed[key] = text;
            Tell();
        }
    }

    public string Saved(string key) => _saved.GetValueOrDefault(key, "");

    public IEnumerable<string> Keys => _saved.Keys.Union(_typed.Keys);

    public CoverEdit? Cover { get => _cover; set { _cover = Editable ? value : null; Tell(); } }

    public string? Lyrics { get => _lyrics; set { _lyrics = Editable ? value : null; Tell(); } }

    public IReadOnlyDictionary<string, string> Typed => _typed;

    public bool Changed => _typed.Count > 0 || _cover is not null || _lyrics is not null;

    /// <summary>The first thing typed that cannot be saved, or null.</summary>
    public string? Problem => _typed.Select(t => TagFields.Problem(t.Key, t.Value) is { } p ? $"{TagFields.LabelOf(t.Key)}: {p}" : null).FirstOrDefault(p => p is not null);

    /// <summary>What goes to the file; the favorite and the rating are not kept there.</summary>
    public SongEdit? Edit() => Path is null || _cover is null && _lyrics is null && _typed.Keys.All(TagFields.IsMark) ? null
        : new(Path, _typed.Where(t => !TagFields.IsMark(t.Key)).ToDictionary(), _cover, _lyrics);

    public IEnumerable<KeyValuePair<string, string>> Marks => _typed.Where(t => TagFields.IsMark(t.Key));

    /// <summary>A favorite or rating that was set in the app or on the server.</summary>
    public void MarkSaved(string key, string value)
    {
        _saved = new Dictionary<string, string>(_saved) { [key] = value };
        _typed.Remove(key);
        Tell();
    }

    public void Discard()
    {
        _typed.Clear();
        (_cover, _lyrics, Error) = (null, null, null);
        Tell();
    }

    /// <summary>After a save or an undo: what the file holds now. What could not be saved stays typed.</summary>
    public void Reload(IReadOnlyDictionary<string, string> now, bool keepTyped = false)
    {
        _saved = now;
        if (!keepTyped)
        {
            foreach (var key in _typed.Keys.Where(k => !TagFields.IsMark(k)).ToList()) // a rating the server refused is still to be saved
                _typed.Remove(key);
            (_cover, _lyrics, Error) = (null, null, null);
        }
        Tell();
    }

    public void Fail(string? error)
    {
        Error = error;
        Tell();
    }

    private void Tell()
    {
        PropertyChanged?.Invoke(this, new("Item[]"));
        PropertyChanged?.Invoke(this, new(nameof(Changed)));
        PropertyChanged?.Invoke(this, new(nameof(Error)));
        PropertyChanged?.Invoke(this, new(nameof(HasError)));
    }
}

/// <summary>One line of the preview.</summary>
public sealed record PlannedChange(SongRow Song, string Field, string From, string To);

public enum LetterCase { EachWord, Sentence, Upper, Lower }

/// <summary>The tools that fill in many songs at once. They only type into the rows.</summary>
public static partial class BulkEdit
{
    /// <summary>The value the songs share, or Mixed when they differ.</summary>
    public static (string Value, bool Mixed) Shared(IReadOnlyCollection<SongRow> rows, string key)
    {
        // songs that cannot be edited count only when there are no others
        var none = rows.All(r => !r.Editable);
        var values = rows.Where(r => none || r.Editable || TagFields.IsMark(key)).Select(r => r[key]).Distinct(StringComparer.Ordinal).Take(2).ToList();
        return values.Count > 1 ? ("", true) : (values.FirstOrDefault() ?? "", false);
    }

    public static IReadOnlyList<PlannedChange> Plan(IEnumerable<SongRow> rows) => rows.Where(r => r.Changed).SelectMany(r =>
        r.Typed.Select(t => new PlannedChange(r, TagFields.LabelOf(t.Key), r.Saved(t.Key), t.Value))
            .Concat(r.Cover is { } c ? [new PlannedChange(r, "Cover", "", c.Image is null ? "" : "New picture")] : [])
            .Concat(r.Lyrics is { } l ? [new PlannedChange(r, "Lyrics", "", l.Length == 0 ? "" : "New words")] : [])).ToList();

    /// <summary>Numbers the songs in the order given, starting again at each album or disc if asked, and can fill in the totals.</summary>
    public static void Number(IReadOnlyList<SongRow> rows, int start, bool perDisc, bool totals)
    {
        var groups = perDisc
            ? rows.GroupBy(r => (UnifiedLibrary.Normalize(r["album"]), UnifiedLibrary.Normalize(r["albumartist"]), r["disc"])).Select(g => g.ToList())
            : [rows.ToList()];
        foreach (var group in groups)
            for (var i = 0; i < group.Count; i++)
            {
                group[i]["track"] = (start + i).ToString(CultureInfo.InvariantCulture);
                if (totals)
                    group[i]["tracktotal"] = (start + group.Count - 1).ToString(CultureInfo.InvariantCulture);
            }
    }

    /// <returns>How many songs it changed.</returns>
    public static int Replace(IEnumerable<SongRow> rows, IReadOnlyCollection<string> keys, string find, string with, bool matchCase, bool wholeWord)
    {
        if (find.Length == 0)
            return 0;
        var pattern = Regex.Escape(find);
        if (wholeWord)
            pattern = $@"(?<!\w){pattern}(?!\w)";
        var regex = new Regex(pattern, matchCase ? RegexOptions.CultureInvariant : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return Each(rows, keys, text => regex.Replace(text, _ => with));
    }

    public static int Recase(IEnumerable<SongRow> rows, IReadOnlyCollection<string> keys, LetterCase to) => Each(rows, keys, text => Recase(text, to));

    /// <summary>Takes out double spaces, underscores for spaces, and what video sites add, such as "(Official Video)".</summary>
    public static int Tidy(IEnumerable<SongRow> rows, IReadOnlyCollection<string> keys) => Each(rows, keys, Tidy);

    public static int Copy(IEnumerable<SongRow> rows, string from, string to) => rows.Count(r =>
    {
        var old = r[to];
        r[to] = r[from];
        return r[to] != old;
    });

    private static int Each(IEnumerable<SongRow> rows, IReadOnlyCollection<string> keys, Func<string, string> change)
    {
        var count = 0;
        foreach (var row in rows.Where(r => r.Editable))
        {
            var changed = false;
            foreach (var key in keys)
                if (row[key] is { Length: > 0 } old && change(old).Trim() is { Length: > 0 } text && text != old)
                {
                    row[key] = text; // never emptied by a tool: a title of only "(Official Video)" stays
                    changed = true;
                }
            if (changed)
                count++;
        }
        return count;
    }

    [GeneratedRegex(@"\s*[\(\[]\s*(?:the\s+)?(?:official|offizielles)?\s*(?:music|lyrics?|hd|hq|4k)?\s*(?:video|audio|visuali[sz]er|lyrics?|hd|hq|4k)(?:\s+(?:video|hd|hq|4k))?\s*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex VideoWords();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    public static string Tidy(string text)
    {
        text = VideoWords().Replace(text, "");
        if (!text.Contains(' ') && text.Contains('_'))
            text = text.Replace('_', ' ');
        return Spaces().Replace(text, " ").Trim();
    }

    public static string Recase(string text, LetterCase to)
    {
        var culture = CultureInfo.CurrentCulture;
        if (to == LetterCase.Upper)
            return text.ToUpper(culture);
        if (to == LetterCase.Lower)
            return text.ToLower(culture);
        // in a line of capitals no word is a name spelled that way
        var shouted = !text.Any(char.IsLower);
        var first = true;
        return Words().Replace(text, m =>
        {
            var word = m.Value;
            var start = first;
            first = false;
            // "McCartney", "ABBA" and "iPhone" in an ordinary line are spelled like that on purpose
            if (!shouted && word.Skip(1).Any(char.IsUpper))
                return word;
            var lower = word.ToLower(culture);
            return to == LetterCase.EachWord || start || lower is "i" || lower.StartsWith("i'", StringComparison.Ordinal) || lower.StartsWith("i\u2019", StringComparison.Ordinal)
                ? char.ToUpper(lower[0], culture) + lower[1..] : lower;
        });
    }

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}\p{M}'\u2019]*")]
    private static partial Regex Words();

    // ---- names from file names ----

    /// <summary>What a pattern may hold, and the field each fills. %skip% matches anything and fills nothing.</summary>
    public static IReadOnlyDictionary<string, string> Tokens { get; } = new Dictionary<string, string>
    {
        ["%title%"] = "title", ["%artist%"] = "artist", ["%album%"] = "album", ["%albumartist%"] = "albumartist", ["%track%"] = "track",
        ["%disc%"] = "disc", ["%year%"] = "date", ["%genre%"] = "genre", ["%skip%"] = "",
    };

    /// <summary>The fields a file's name gives by a pattern such as "%artist%\%album%\%track% - %title%"; null when it does not fit.</summary>
    public static IReadOnlyDictionary<string, string>? FromName(string path, string pattern)
    {
        var levels = pattern.Replace('/', '\\').Trim('\\').Split('\\').Length;
        pattern = pattern.Replace('/', '\\').Trim('\\');
        var parts = System.IO.Path.ChangeExtension(path, null).Replace('/', '\\').Split('\\');
        if (parts.Length < levels)
            return null;
        var name = string.Join('\\', parts[^levels..]);
        var keys = new List<string>();
        var regex = Regex.Replace(Regex.Escape(pattern), "%[a-z]+%", m =>
        {
            if (!Tokens.TryGetValue(m.Value, out var key))
                return m.Value;
            keys.Add(key);
            return key is "track" or "disc" ? @"\s*0*(\d{1,4})\s*" : key == "date" ? @"\s*(\d{4})\s*" : @"([^\\]+?)";
        });
        if (keys.All(k => k.Length == 0) || Regex.Match(name, $"^{regex}$", RegexOptions.IgnoreCase) is not { Success: true } match)
            return null;
        var found = new Dictionary<string, string>();
        for (var i = 0; i < keys.Count; i++)
            if (keys[i].Length > 0 && match.Groups[i + 1].Value.Trim() is { Length: > 0 } value && value != "0")
                found[keys[i]] = value;
        return found;
    }

    /// <returns>How many songs' names did not fit the pattern.</returns>
    public static int FillFromNames(IEnumerable<SongRow> rows, string pattern)
    {
        var missed = 0;
        foreach (var row in rows.Where(r => r.Editable))
        {
            if (FromName(row.Path!, pattern) is not { } found)
            {
                missed++;
                continue;
            }
            foreach (var (key, value) in found)
                row[key] = value;
        }
        return missed;
    }
}
