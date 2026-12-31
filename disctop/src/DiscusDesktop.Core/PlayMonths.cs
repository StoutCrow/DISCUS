using System.Globalization;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>Play times are totals with no dates, so this writes down how each game's total grows, for the hours of a year. Kept
/// on this PC and published for the phone to read (docs/stats.md, "Hours played per year").</summary>
public sealed class PlayMonths
{
    public sealed record Game(string Kind, string Title, int? Year, string Since, int Start, SortedDictionary<string, int> Months)
    {
        /// <summary>Where the total came from when last written; kept on this PC only.</summary>
        public List<string>? Sources { get; init; }

        /// <summary>The total last seen up to a month ("yyyy-MM").</summary>
        private int Upto(string month) => Months.Where(m => string.CompareOrdinal(m.Key, month) <= 0).Select(m => (int?)m.Value).LastOrDefault() ?? Start;

        public int In(int year) => string.CompareOrdinal(Since, $"{year:0000}-99") > 0 ? 0 : Math.Max(0, Upto($"{year:0000}-12") - Upto($"{year - 1:0000}-12"));
    }

    private readonly string _own, _device;
    private readonly string? _root;
    private readonly List<Game> _games;
    private readonly bool _unreadable;

    public PlayMonths(string settingsDir, string? sharedRoot)
    {
        _own = Path.Combine(settingsDir, "play-months.json");
        _root = string.IsNullOrWhiteSpace(sharedRoot) ? null : sharedRoot;
        _device = HistoryFiles.DeviceId(Path.Combine(settingsDir, "device-id.txt"));
        _games = KeptJson.Read<List<Game>>(_own, out _unreadable) ?? [];
    }

    private string? SharedFile => _root is null ? null : Path.Combine(HistoryFiles.FolderIn(_root, "discs"), $"play-months-{_device}.jsonl");

    /// <summary>The day the first total was written down, or null.</summary>
    public DateOnly? Since => _games.Count == 0 ? null
        : DateOnly.ParseExact(_games.Min(g => g.Since)!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The years something was written down in.</summary>
    public IEnumerable<int> Years => _games.SelectMany(g => g.Months.Keys.Append(g.Since))
        .Select(m => int.Parse(m[..4], CultureInfo.InvariantCulture)).Distinct();

    private Game? Of(TitleWork work, IEnumerable<CollectionStats.Entry> shelf)
    {
        var name = OwnedTitle.Plain(work.Title);
        var same = _games.Where(g => OwnedTitle.Plain(g.Title) == name).ToList();
        return same.FirstOrDefault(g => g.Year == work.Year)
            // one title of that name on the shelf: a year added or taken away since does not start it again
            ?? (shelf.Count(e => e.Work.Kind == work.Kind && OwnedTitle.Plain(e.Name) == name) == 1 ? same.FirstOrDefault() : null);
    }

    /// <summary>Minutes of a game that were first seen in <paramref name="year"/>.</summary>
    public int In(TitleWork work, IEnumerable<CollectionStats.Entry> shelf, int year) => Of(work, shelf)?.In(year) ?? 0;

    /// <summary>Writes down today's totals and publishes them. Throws an IOException when this PC's file cannot be written.</summary>
    public void Record(IReadOnlyList<CollectionStats.Entry> shelf, DateOnly today, bool shareSteam)
    {
        // a shared folder that is away means the phone's play times are missing: a total seen now would be too low
        if (_unreadable || _root is not null && !Directory.Exists(_root))
            return;
        var month = today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var changed = false;
        var shown = new List<Game>();
        foreach (var e in shelf.Where(e => e.Work.Kind == OwnedTitle.Game))
        {
            var game = Of(e.Work, shelf);
            if (e.Work.Minutes > 0 || e.Work.Steam.Count > 0)
            {
                // Steam counts as there at 0 minutes too, or the first play of a new game would pass for a new source
                var sources = e.Work.Times.Select(t => OwnedTitle.Plain(t.Name)).Concat(e.Work.Steam.Count > 0 ? ["steam"] : Array.Empty<string>())
                    .Distinct().Order(StringComparer.Ordinal).ToList();
                if (game is not null && !sources.SequenceEqual(game.Sources ?? []))
                {
                    // a source added or taken away brings old time with it, not play: the earlier totals move by as much
                    var jump = e.Work.Minutes - (game.Months.Count > 0 ? game.Months.Values.Last() : game.Start);
                    foreach (var key in game.Months.Keys.ToList())
                        game.Months[key] += jump;
                    _games[_games.IndexOf(game)] = game = game with { Start = game.Start + jump, Sources = sources };
                    changed = true;
                }
                if (game is null)
                {
                    game = new Game(e.Work.Kind, e.Name, e.Work.Year, today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), e.Work.Minutes, []) { Sources = sources };
                    _games.Add(game);
                    changed = true;
                }
                else if (e.Work.Minutes != (game.Months.Count > 0 ? game.Months.Values.Last() : game.Start))
                {
                    game.Months[month] = e.Work.Minutes;
                    changed = true;
                }
            }
            if (game is not null)
                shown.Add(game with { Title = e.Name, Year = e.Work.Year, Sources = null });
        }
        if (changed)
            KeptJson.Write(_own, _games);
        if (!shareSteam && shelf.Any(e => e.Work.Steam.Count > 0))
            Unshare(); // the hours would name the Steam games the person does not share
        else
            Publish(shown);
    }

    private void Publish(IReadOnlyList<Game> games)
    {
        if (SharedFile is not { } file)
            return;
        if (games.Count == 0)
        {
            Unshare();
            return;
        }
        try
        {
            var text = JsonSerializer.Serialize(new { Type = "discus-play-months", Version = 1, Device = _device, Name = "PC" }, OwnedTitles.Json) + "\n"
                + string.Concat(games.Select(g => JsonSerializer.Serialize(g, OwnedTitles.Json) + "\n"));
            if (!File.Exists(file) || File.ReadAllText(file) != text)
                OwnedTitles.Write(file, Path.Combine(Path.GetDirectoryName(file)!, $"~syncthing~play-months-{_device}.tmp"), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder is away or the file open: written the next time
        }
    }

    /// <summary>Takes the phone's copy away.</summary>
    public void Unshare()
    {
        try
        {
            if (SharedFile is { } file && File.Exists(file))
                File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
