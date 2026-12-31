using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>One thing the person says about a movie, show or game: a line of the format in docs/owned-discs.md, "Ratings, statuses
/// and play times".</summary>
public sealed record TitleNote(string Kind, string Title, int? Year, string What, JsonElement? Value = null, string? Date = null,
    string? Source = null, int? Minutes = null, IReadOnlyList<string>? Includes = null, long ChangedAt = 0, bool? Removed = null,
    string? Format = null, [property: JsonPropertyName("of")] int? OutOf = null, string? Unit = null) : ISharedLine
{
    public const string RatingFact = "rating", StatusFact = "status", TimeFact = "time", ProgressFact = "progress", ListenedFact = "listened";

    /// <summary>What a newer version wrote and this one does not know; it is kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }

    [JsonIgnore]
    public string Key => $"{Kind}|{OwnedTitle.WorkName(Kind, Format, Title)}|{Year}|{Fact}";

    /// <summary>Which fact of its title this is.</summary>
    [JsonIgnore]
    public string Fact => What == TimeFact ? $"{What}|{OwnedTitle.Plain(Source ?? "")}" : What;

    /// <param name="halves">1 to 10, half stars; 0 takes the rating off.</param>
    public static TitleNote Rating(int halves) => halves > 0 ? Of(RatingFact) with { Value = JsonSerializer.SerializeToElement(halves) }
        : Of(RatingFact) with { Removed = true };

    /// <param name="status">Null takes it off.</param>
    public static TitleNote Status(string? status, DateOnly? day) => status is null ? Of(StatusFact) with { Removed = true }
        : Of(StatusFact) with { Value = JsonSerializer.SerializeToElement(status), Date = day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };

    /// <param name="minutes">0 takes the time off.</param>
    public static TitleNote Time(string source, int minutes, IReadOnlyList<string>? includes = null) => minutes > 0
        ? Of(TimeFact) with { Source = source, Minutes = minutes, Includes = includes is { Count: > 0 } ? includes : null }
        : Of(TimeFact) with { Source = source, Removed = true };

    /// <param name="page">0 takes it off.</param>
    public static TitleNote Page(int page, int? of) => page > 0
        ? Of(ProgressFact) with { Value = JsonSerializer.SerializeToElement(page), OutOf = of } : Of(ProgressFact) with { Removed = true };

    /// <param name="percent">0 takes it off.</param>
    public static TitleNote Percent(int percent) => percent > 0
        ? Of(ProgressFact) with { Value = JsonSerializer.SerializeToElement(percent), Unit = "percent" } : Of(ProgressFact) with { Removed = true };

    /// <param name="seconds">From the start of the whole audiobook; 0 takes it off.</param>
    public static TitleNote Listened(int seconds, int length) => seconds > 0
        ? Of(ListenedFact) with { Value = JsonSerializer.SerializeToElement(seconds), OutOf = length } : Of(ListenedFact) with { Removed = true };

    private static TitleNote Of(string what) => new("", "", null, what); // the title is filled in when it is saved
}

/// <summary>Time played in one place. <paramref name="Includes"/>: the places whose time is already in it.</summary>
public sealed record PlaySource(string Name, int Minutes, IReadOnlyList<string> Includes, bool Read = false);

/// <summary>Unified playtime breakdown across Steam, Xbox, Epic Games, and manual console/PC hours.</summary>
public sealed record PlaytimeBreakdown(int SteamMinutes, int XboxMinutes, int EpicMinutes, int ManualMinutes, int TotalMinutes)
{
    public string SummaryText
    {
        get
        {
            var parts = new List<string>();
            if (SteamMinutes > 0) parts.Add($"Steam {PlayTime.Text(SteamMinutes)}");
            if (XboxMinutes > 0) parts.Add($"Xbox {PlayTime.Text(XboxMinutes)}");
            if (EpicMinutes > 0) parts.Add($"Epic {PlayTime.Text(EpicMinutes)}");
            if (ManualMinutes > 0) parts.Add($"Manual {PlayTime.Text(ManualMinutes)}");
            return parts.Count == 0 ? "No play time yet." : string.Join(" · ", parts) + $" ({PlayTime.Text(TotalMinutes)} total)";
        }
    }
}

/// <summary>Adds up play times so that none is counted twice (the rule in docs/owned-discs.md, "Adding up play time").</summary>
public static class PlayTime
{
    public static int Total(IReadOnlyList<PlaySource> sources)
    {
        var byName = sources.GroupBy(s => OwnedTitle.Plain(s.Name)).ToDictionary(g => g.Key, g => g.MaxBy(s => s.Minutes)!);
        var reach = byName.Keys.ToDictionary(n => n, n => Reach(n, byName));
        // those that include each other are one source, named after the first
        string Group(string n) => reach[n].Where(m => reach[m].Contains(n)).Append(n).Min(StringComparer.Ordinal)!;
        var groups = byName.Keys.GroupBy(Group).ToDictionary(g => g.Key, g => (long)g.Max(n => byName[n].Minutes));
        var below = groups.Keys.ToDictionary(g => g, g => reach[g].Select(Group).Where(m => m != g).ToHashSet());
        var parts = new Dictionary<string, long>();
        // what a source includes always reaches fewer groups than the source itself, so it is worked out first
        foreach (var g in groups.Keys.OrderBy(g => below[g].Count))
            parts[g] = Math.Max(0, groups[g] - below[g].Sum(m => parts[m]));
        return (int)Math.Min(int.MaxValue, parts.Values.Sum());
    }

    private static HashSet<string> Reach(string from, Dictionary<string, PlaySource> all)
    {
        var found = new HashSet<string>();
        var next = new Queue<string>([from]);
        while (next.TryDequeue(out var n))
            foreach (var m in all[n].Includes.Select(OwnedTitle.Plain).Where(all.ContainsKey))
                if (found.Add(m))
                    next.Enqueue(m);
        return found;
    }

    /// <summary>"12 h 34 min".</summary>
    public static string Text(int minutes) => minutes < 60 ? $"{minutes} min"
        : minutes % 60 == 0 ? $"{minutes / 60:N0} h" : $"{minutes / 60:N0} h {minutes % 60} min";
}

/// <summary>How far a book is: a page, a percentage, or seconds into its audiobook.</summary>
public sealed record BookPlace(int Value, int? Of, bool InPercent, bool Heard, long ChangedAt)
{
    /// <summary>0 to 100, or null when the length is not known.</summary>
    public int? Percent => InPercent ? Value : Of > 0 ? (int)Math.Min(100, 100L * Value / Of.Value) : null;

    /// <summary>"Page 120 of 535", "40%" or "2 h 1 min of 21 h".</summary>
    public string Text => InPercent ? $"{Value}%"
        : Heard ? $"{PlayTime.Text(Value / 60)} of {PlayTime.Text((Of ?? 0) / 60)}"
        : Of is { } of ? $"Page {Value} of {of}" : $"Page {Value}";
}

/// <summary>Anything on a shelf with all that is said about it, whichever discs, editions or accounts it is owned on.</summary>
public sealed class TitleWork
{
    internal TitleWork(string kind, string title, int? year, IReadOnlyList<TitleNote> lines, IReadOnlyList<SteamGame> steam, string? collection = null)
    {
        Collection = collection;
        (Kind, Title, Year, Lines, Steam) = (kind, title, year, lines, steam);
        Facts = lines.GroupBy(l => l.Fact).Select(g => g.OrderByDescending(l => l.ChangedAt).ThenBy(l => l.Removed == true).First())
            .Where(l => l.Removed != true).ToList();
        var steamMinutes = (int)Math.Min(int.MaxValue, steam.Sum(g => (long)(g.Minutes ?? 0)));
        var times = Facts.Where(f => f.What == TitleNote.TimeFact && f.Minutes > 0)
            .Where(f => steamMinutes == 0 || OwnedTitle.Plain(f.Source!) != "steam") // read from Steam, so not typed
            .Select(f => new PlaySource(f.Source!, f.Minutes!.Value, f.Includes ?? []));
        Times = [.. steamMinutes > 0 ? [new PlaySource("Steam", steamMinutes, [], Read: true)] : Array.Empty<PlaySource>(),
            .. times.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
        Minutes = PlayTime.Total(Times);
    }

    public string Kind { get; }
    public string Title { get; }
    public int? Year { get; }

    /// <summary>The named collection it is in; null for every other kind.</summary>
    public string? Collection { get; }

    /// <summary>The same for every copy of it.</summary>
    public string Key => $"{Kind}|{OwnedTitle.WorkName(Kind, Collection, Title)}|{Year}";

    /// <summary>The page or percentage reached.</summary>
    public BookPlace? Read => Place(TitleNote.ProgressFact);

    /// <summary>The place in the audiobook.</summary>
    public BookPlace? Heard => Place(TitleNote.ListenedFact);

    /// <summary>The one of the two that changed last.</summary>
    public BookPlace? Reached => Read is { } read && !(Heard?.ChangedAt > read.ChangedAt) ? read : Heard;

    private BookPlace? Place(string what)
    {
        if (Fact(what) is not { Value: { ValueKind: JsonValueKind.Number } v } fact || !v.TryGetInt32(out var value) || value <= 0)
            return null;
        var (heard, percent) = (what == TitleNote.ListenedFact, what == TitleNote.ProgressFact && fact.Unit == "percent");
        return fact.Unit is not null && !percent || percent && value > 100 || heard && !(fact.OutOf > 0) ? null
            : new BookPlace(value, percent ? null : fact.OutOf, percent, heard, fact.ChangedAt);
    }

    /// <summary>What to save with a new place in a book: reading it means it was started.</summary>
    public IEnumerable<TitleNote> Starting(DateOnly day) => Status is null or "planned" ? [TitleNote.Status("started", day)] : [];

    public IReadOnlyList<SteamGame> Steam { get; }
    public IReadOnlyList<PlaySource> Times { get; }

    /// <summary>All the time played, counted once.</summary>
    public int Minutes { get; }

    /// <summary>Every line about it, also older ones and those taken away.</summary>
    internal IReadOnlyList<TitleNote> Lines { get; }
    internal IReadOnlyList<TitleNote> Facts { get; }

    /// <summary>1 to 10, or 0.</summary>
    public int Rating => Fact(TitleNote.RatingFact)?.Value is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var n) && n is >= 1 and <= 10 ? n : 0;

    public string? Status => Fact(TitleNote.StatusFact)?.Value is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    public ProgressState Progress => ProgressTracker.FromStatus(Status);

    public string ProgressLabel => ProgressTracker.Label(Progress);

    public PlaytimeBreakdown PlaytimeBreakdown()
    {
        int steam = 0, xbox = 0, epic = 0, manual = 0;
        foreach (var t in Times)
        {
            var plain = OwnedTitle.Plain(t.Name);
            if (plain == "steam")
                steam += t.Minutes;
            else if (plain.Contains("xbox", StringComparison.Ordinal))
                xbox += t.Minutes;
            else if (plain.Contains("epic", StringComparison.Ordinal))
                epic += t.Minutes;
            else
                manual += t.Minutes;
        }
        return new PlaytimeBreakdown(steam, xbox, epic, manual, Minutes);
    }

    public DateOnly? Day => Status is not null
        && DateOnly.TryParseExact(Fact(TitleNote.StatusFact)?.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private TitleNote? Fact(string what) => Facts.FirstOrDefault(f => f.What == what);

    /// <summary>Statuses as saved and as shown.</summary>
    public static IReadOnlyList<(string Word, string Name)> Statuses(string kind) => ShelfKind.Of(kind).Statuses;

    /// <summary>One this version does not know is shown as it is written.</summary>
    public string? StatusName => Status is { } s ? Statuses(Kind).FirstOrDefault(x => x.Word == s).Name ?? s : null;

    /// <summary>"★★★★½" for 9.</summary>
    public static string Stars(int halves) => new string('★', halves / 2) + (halves % 2 == 1 ? "½" : "");
}

/// <summary>What is on the shelf, with the notes that belong to each title (docs/owned-discs.md, "Which game or movie a fact
/// belongs to"). Made anew when any of them changed.</summary>
public sealed class TitleBook
{
    private sealed class Name
    {
        public HashSet<int> Years { get; } = [];
        public bool WithoutYear { get; set; }
        public List<SteamGame> Steam { get; } = [];
    }

    private readonly Dictionary<(string Kind, string Name), Name> _names = [];
    private readonly ILookup<(string Kind, string Name), TitleNote> _notes;

    public TitleBook(IEnumerable<OwnedTitle> owned, IEnumerable<SteamGame> steam, TitleNotes notes, IEnumerable<AudioBook>? audio = null)
    {
        foreach (var t in owned)
            if (t.Year is { } year)
                At(t.Kind, t.Title, t.Format).Years.Add(year);
            else
                At(t.Kind, t.Title, t.Format).WithoutYear = true;
        foreach (var b in audio ?? [])
            At(OwnedTitle.Book, b.Title).WithoutYear = true;
        foreach (var g in steam)
        {
            var name = At(OwnedTitle.Game, g.Title);
            name.WithoutYear = true;
            name.Steam.Add(g);
        }
        _notes = notes.Lines().ToLookup(n => (n.Kind, OwnedTitle.WorkName(n.Kind, n.Format, n.Title)));
    }

    private Name At(string kind, string title, string? format = null)
    {
        var key = (kind, OwnedTitle.WorkName(kind, format, title));
        return _names.TryGetValue(key, out var name) ? name : _names[key] = new Name();
    }

    public TitleWork Of(OwnedTitle t) => Of(t.Kind, t.Title, t.Year, t.Kind == OwnedTitle.Item ? t.Format : null);

    public TitleWork Of(AudioBook b) => Of(OwnedTitle.Book, b.Title, null);

    public TitleWork Of(SteamGame g) => Of(OwnedTitle.Game, g.Title, null);

    private TitleWork Of(string kind, string title, int? year, string? collection = null)
    {
        var key = (kind, OwnedTitle.WorkName(kind, collection, title));
        var name = _names.GetValueOrDefault(key) ?? new Name();
        var lines = _notes[key];
        if (name.Years.Count > 1) // remakes: each year stands alone
            return new TitleWork(kind, title, year, lines.Where(l => l.Year == year).ToList(), year is null ? name.Steam : [], collection);
        year = name.Years.Count == 1 ? name.Years.First() : year;
        return new TitleWork(kind, title, year, lines.Where(l => year is null || l.Year is null || l.Year == year).ToList(), name.Steam, collection);
    }

    /// <summary>Whether something on the shelf still takes the notes of this title and year.</summary>
    internal bool Uses(TitleNote n) => Uses(n.Kind, OwnedTitle.WorkName(n.Kind, n.Format, n.Title), n.Year);

    private bool Uses(string kind, string plain, int? year) => _names.TryGetValue((kind, plain), out var name)
        && (year is { } y ? name.Years.Contains(y) || name.Years.Count == 0 : name.WithoutYear || name.Years.Count == 1);
}

/// <summary>Ratings, statuses and typed play times, one line each, shared with the phone app in files of their own. Not for use
/// from several threads.</summary>
public sealed class TitleNotes(string settingsDir, string? sharedRoot = null)
    : SharedLines<TitleNote>(settingsDir, sharedRoot, "title-notes.jsonl", "discus-title-notes", "title-notes-", "Your saved ratings and play times")
{
    protected override bool Good(TitleNote n) => ShelfKind.Known(n.Kind) && !string.IsNullOrWhiteSpace(n.Title)
        && (n.Kind != OwnedTitle.Item || !string.IsNullOrWhiteSpace(n.Format))
        && !string.IsNullOrWhiteSpace(n.What) && (n.What != TitleNote.TimeFact || !string.IsNullOrWhiteSpace(n.Source));

    protected override IEnumerable<TitleNote> Ordered(IEnumerable<TitleNote> notes) =>
        notes.OrderBy(n => n.ChangedAt).ThenBy(n => n.Key, StringComparer.Ordinal);

    internal IEnumerable<TitleNote> Lines() => Winners().Values;

    /// <summary>Saves facts about a title. Throws an IOException when this PC's file cannot be read or written.</summary>
    public void Set(TitleWork work, IReadOnlyList<TitleNote> facts)
    {
        var lines = new List<TitleNote>();
        foreach (var fact in facts)
        {
            var before = work.Lines.Where(l => l.Fact == fact.Fact).ToList();
            var at = Later(before);
            if (fact.Removed == true)
                lines.AddRange(before.Where(l => l.Removed != true).Select(l => l with { Removed = true, ChangedAt = at }));
            else
                lines.Add(fact with { Kind = work.Kind, Title = work.Title, Year = work.Year, Format = work.Collection, ChangedAt = at, More = before.MaxBy(l => l.ChangedAt)?.More });
        }
        if (lines.Count > 0)
            Save(lines);
    }

    /// <summary>After a title or year was corrected: its facts go along, except where the new title has its own.</summary>
    public void Move(TitleWork was, TitleWork now, TitleBook shelf)
    {
        var has = now.Facts.Select(f => f.Fact).ToHashSet();
        var moved = was.Facts.Where(f => !has.Contains(f.Fact))
            .Select(f => f with { Kind = now.Kind, Title = now.Title, Year = now.Year, Format = now.Collection, ChangedAt = Later([f, .. now.Lines.Where(l => l.Fact == f.Fact)]) }).ToList();
        var keys = moved.Select(m => m.Key).ToHashSet();
        var left = was.Lines.Where(l => l.Removed != true && !keys.Contains(l.Key) && !shelf.Uses(l))
            .Select(l => l with { Removed = true, ChangedAt = Later([l]) });
        List<TitleNote> lines = [.. moved, .. left];
        if (lines.Count > 0)
            Save(lines);
    }

    private static long Later(IReadOnlyList<TitleNote> than) =>
        Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), than.Select(l => l.ChangedAt).DefaultIfEmpty().Max() + 1);

    internal int PutBack(IEnumerable<TitleNote> notes, string? into) =>
        PutBack(notes, into, (here, n) => n with { Removed = null, ChangedAt = Later(here.TryGetValue(n.Key, out var gone) ? [gone] : []) });
}
