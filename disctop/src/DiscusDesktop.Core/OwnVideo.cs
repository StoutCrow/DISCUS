using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>A video file the person has. <paramref name="Episode"/> is null for a movie; for a show it is the same on every device
/// (docs/own-video.md, "Episodes").</summary>
public sealed record VideoFile(string Path, string? Episode, string Label)
{
    /// <summary>The name of the file, without what kind it is.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>The rules of docs/own-video.md that need no saved data: which files are episodes, and what counts as watched.</summary>
public static partial class OwnVideo
{
    /// <summary>From here on a place is worth keeping.</summary>
    public const int Enough = 60;

    public static readonly IReadOnlyList<string> Extensions =
        [".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".mpg", ".mpeg", ".ts", ".m2ts", ".webm"];

    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])s([0-9]{1,2})[ ._-]?e([0-9]{1,3})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeasonEpisode();

    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])([0-9]{1,2})x(?!26[45](?![0-9]))([0-9]{2,3})(?![\p{L}\p{Nd}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Crossed();

    private static (int Season, int Episode)? Numbers(string name) =>
        (SeasonEpisode().Match(name) is { Success: true } m ? m : Crossed().Match(name)) is { Success: true } found
            ? (int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(found.Groups[2].Value, CultureInfo.InvariantCulture)) : null;

    /// <summary>Which episode a file is, by its name.</summary>
    public static string Episode(string file) => Path.GetFileNameWithoutExtension(file) is var name && Numbers(name) is { } n
        ? $"s{n.Season}e{n.Episode}" : OwnedTitle.Plain(name);

    /// <summary>What is at <paramref name="path"/>: one movie, or the episodes in a folder in the order they are watched. Null when nothing
    /// is there. Asks the drive or the network, so not for the UI thread.</summary>
    public static IReadOnlyList<VideoFile>? Look(string path)
    {
        if (File.Exists(path))
            return [new VideoFile(path, null, Path.GetFileNameWithoutExtension(path))];
        if (!Directory.Exists(path))
            return null;
        try
        {
            return Episodes(Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }));
        }
        catch (IOException)
        {
            return null; // the drive left meanwhile
        }
    }

    public static IReadOnlyList<VideoFile> Episodes(IEnumerable<string> files)
    {
        var byName = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering | CompareOptions.IgnoreCase);
        var all = files.Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => (File: f, Id: Episode(f), Numbers: Numbers(Path.GetFileNameWithoutExtension(f)))).ToList();
        // "Season 1\Episode 1" and "Season 2\Episode 1" are told apart by their folders
        var shared = all.Where(f => f.Numbers is null).GroupBy(f => f.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return all.OrderBy(f => f.Numbers is null).ThenBy(f => f.Numbers).ThenBy(f => f.File, byName)
            .Select(f => new VideoFile(f.File,
                f.Numbers is null && shared.Contains(f.Id) ? OwnedTitle.Plain(Path.GetFileName(Path.GetDirectoryName(f.File)) ?? "") + f.Id : f.Id,
                f.Numbers is { } n ? $"S{n.Season} E{n.Episode}" : Path.GetFileNameWithoutExtension(f.File)))
            .DistinctBy(f => f.Episode).ToList(); // the same episode twice: the first
    }

    /// <summary>In the credits: the last 5 percent, but at most the last 5 minutes.</summary>
    public static bool AtEnd(double seconds, double length) => length > 0 && length - seconds <= Math.Min(length * 0.05, 300);

    /// <summary>A place is only good in a video as long as the one it was left in.</summary>
    public static bool SameCut(double of, double length) => Math.Abs(of - length) <= Math.Max(60, length * 0.01);

    /// <summary>"45:10" or "1:02:10".</summary>
    public static string Clock(double seconds) => TimeSpan.FromSeconds(seconds) is var t && t.TotalHours >= 1
        ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
}

/// <summary>How far a movie or an episode was watched: a line of the format in docs/own-video.md.</summary>
public sealed record WatchLine(string Kind, string Title, int? Year, string? Episode = null, int? Seconds = null, int? Of = null,
    bool? Watched = null, long ChangedAt = 0, bool? Removed = null) : ISharedLine
{
    /// <summary>What a newer version wrote and this one does not know; it is kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }

    [JsonIgnore]
    public string Key => $"{Kind}|{OwnedTitle.Plain(Title)}|{Year}|{Episode}";
}

/// <summary>What was watched of one movie or show, whichever discs it is owned on.</summary>
public sealed class Watching
{
    private readonly bool _alone;

    internal Watching(string title, int? year, bool alone, IEnumerable<WatchLine> lines)
    {
        (Title, Year, _alone) = (title, year, alone);
        Lines = lines.Where(l => Takes(l.Title, l.Year)).ToList();
    }

    public string Title { get; }
    public int? Year { get; }

    /// <summary>Every line about it, also older ones and those taken away.</summary>
    internal IReadOnlyList<WatchLine> Lines { get; }

    /// <summary>Whether something saved under this title and year is about it ("Which game or movie a fact belongs to" in
    /// docs/owned-discs.md).</summary>
    internal bool Takes(string title, int? year) => OwnedTitle.Plain(title) == OwnedTitle.Plain(Title)
        && (year == Year || !_alone && (year is null || Year is null));

    /// <summary>What counts for a movie (null) or an episode.</summary>
    public WatchLine? At(string? episode) => Lines.Where(l => l.Episode == episode)
        .OrderByDescending(l => l.ChangedAt).ThenBy(l => l.Removed == true).FirstOrDefault() is { Removed: not true } line ? line : null;

    public int EpisodesWatched => Lines.Select(l => l.Episode).OfType<string>().Distinct().Count(e => At(e)?.Watched == true);

    /// <summary>The one Play goes on with: the last one played when it was not finished, else the next one not watched.</summary>
    public VideoFile? Next(IReadOnlyList<VideoFile> files)
    {
        var last = files.Select((f, i) => (Line: At(f.Episode), Index: i)).Where(x => x.Line is not null)
            .OrderByDescending(x => x.Line!.ChangedAt).Select(x => (x.Line, x.Index)).FirstOrDefault();
        if (last.Line?.Seconds is not null)
            return files[last.Index];
        bool Open(VideoFile f) => At(f.Episode)?.Watched != true;
        return files.Skip(last.Line is null ? 0 : last.Index + 1).FirstOrDefault(Open) ?? files.FirstOrDefault(Open) ?? files.FirstOrDefault();
    }
}

/// <summary>The movies and shows on the shelf with what was watched of each. Made anew when either changed.</summary>
public sealed class WatchBook(IEnumerable<OwnedTitle> owned, WatchList list)
{
    private readonly ILookup<string, OwnedTitle> _owned = owned.Where(t => t.Kind == OwnedTitle.Movie).ToLookup(t => OwnedTitle.Plain(t.Title));
    private readonly ILookup<string, WatchLine> _lines = list.Lines().ToLookup(l => OwnedTitle.Plain(l.Title));

    public Watching Of(OwnedTitle title)
    {
        var name = OwnedTitle.Plain(title.Title);
        var years = _owned[name].Select(t => t.Year).OfType<int>().Distinct().ToList();
        return new Watching(title.Title, years.Count == 1 ? years[0] : title.Year, alone: years.Count > 1, _lines[name]); // remakes: each year stands alone
    }

    /// <summary>Whether something on the shelf still takes what was saved under this title and year.</summary>
    internal bool Uses(string title, int? year) => _owned[OwnedTitle.Plain(title)].Any(t => Of(t).Takes(title, year));
}

/// <summary>Places and watched marks, shared with the phone app in files of their own. The place of what is playing is also kept in a
/// small private file, so it is not lost when Disctop is cut off. Not for use from several threads.</summary>
public sealed class WatchList : SharedLines<WatchLine>
{
    private readonly string _now;

    /// <param name="recover">False for a backup or a restore: the place being kept belongs to the video that is playing.</param>
    public WatchList(string settingsDir, string? sharedRoot = null, bool recover = true)
        : base(settingsDir, sharedRoot, "watch.jsonl", "discus-watch", "watch-", "Your places in movies and shows")
    {
        _now = Path.Combine(settingsDir, "watching.json");
        try
        {
            if (!recover || !File.Exists(_now))
                return;
            var line = JsonSerializer.Deserialize<WatchLine>(File.ReadAllText(_now), OwnedTitles.Json);
            if (line is not null && Good(line) && !(Winners().TryGetValue(line.Key, out var known) && known.ChangedAt >= line.ChangedAt))
                Save([line]);
            File.Delete(_now);
        }
        catch (JsonException)
        {
            // cut off while it was written: the place before that one still counts
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // tried again at the next start
        }
    }

    internal int PutBack(IEnumerable<WatchLine> lines, string? into) => PutBack(lines, into, (here, l) =>
        l with { Removed = null, ChangedAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), (here.GetValueOrDefault(l.Key)?.ChangedAt ?? 0) + 1) });

    protected override bool Good(WatchLine l) => l.Kind == OwnedTitle.Movie && !string.IsNullOrWhiteSpace(l.Title)
        && (l.Removed == true || l.Watched == true || l is { Seconds: >= 0, Of: > 0 });

    protected override IEnumerable<WatchLine> Ordered(IEnumerable<WatchLine> lines) =>
        lines.OrderBy(l => l.ChangedAt).ThenBy(l => l.Key, StringComparer.Ordinal);

    internal IEnumerable<WatchLine> Lines() => Winners().Values;

    /// <summary>The line for having got this far, or null when it is not worth one.</summary>
    private static WatchLine? Reached(Watching work, string? episode, double seconds, double length)
    {
        var end = OwnVideo.AtEnd(seconds, length);
        if (length <= 0 || !end && seconds < OwnVideo.Enough)
            return null;
        var before = work.At(episode);
        return new WatchLine(OwnedTitle.Movie, work.Title, work.Year, episode, end ? null : (int)seconds, (int)Math.Round(length),
            end || before?.Watched == true ? true : null, Later(work, episode)) { More = before?.More };
    }

    /// <summary>Saves the place, or that it was watched to the end. Throws an IOException when this PC's file cannot be written.</summary>
    public void Leave(Watching work, string? episode, double seconds, double length)
    {
        if (Reached(work, episode, seconds, length) is { } line
            && !(work.At(episode) is { } before && (before.Seconds, before.Watched) == (line.Seconds, line.Watched)))
            Save([line]);
        File.Delete(_now);
    }

    /// <summary>The place of what is playing, on this PC only.</summary>
    public void Keep(Watching work, string? episode, double seconds, double length)
    {
        if (Reached(work, episode, seconds, length) is { } line)
            OwnedTitles.Write(_now, _now + ".tmp", JsonSerializer.Serialize(line, OwnedTitles.Json));
    }

    /// <summary>The person says an episode was watched, or was not.</summary>
    public void Mark(Watching work, string episode, bool watched)
    {
        var at = Later(work, episode);
        Save(watched
            ? [new WatchLine(OwnedTitle.Movie, work.Title, work.Year, episode, null, work.At(episode)?.Of, true, at) { More = work.At(episode)?.More }]
            : work.Lines.Where(l => l.Episode == episode && l.Removed != true).Select(l => l with { Removed = true, ChangedAt = at }).ToList());
    }

    /// <summary>After a title or year was corrected: what was watched goes along, except where the new title has its own.</summary>
    public void Move(Watching was, Watching now, WatchBook shelf)
    {
        var moved = was.Lines.Select(l => l.Episode).Distinct().Select(e => (Line: was.At(e), Has: now.At(e) is not null))
            .Where(x => x.Line is not null && !x.Has)
            .Select(x => x.Line! with { Title = now.Title, Year = now.Year, ChangedAt = Math.Max(Later(was, x.Line!.Episode), Later(now, x.Line.Episode)) }).ToList();
        var keys = moved.Select(m => m.Key).ToHashSet();
        var left = was.Lines.Where(l => l.Removed != true && !keys.Contains(l.Key) && !shelf.Uses(l.Title, l.Year))
            .Select(l => l with { Removed = true, ChangedAt = Later(was, l.Episode) });
        List<WatchLine> lines = [.. moved, .. left];
        if (lines.Count > 0)
            Save(lines);
    }

    private static long Later(Watching than, string? episode) => Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        than.Lines.Where(l => l.Episode == episode).Select(l => l.ChangedAt).DefaultIfEmpty().Max() + 1);
}

/// <summary>Which file or folder on this PC belongs to which title. Private: never shared and not in a backup.</summary>
public sealed class VideoLinks
{
    private sealed record Link(string Title, int? Year, string Path);

    private readonly string _file;
    private readonly List<Link> _links = [];
    private readonly bool _unreadable;

    public VideoLinks(string settingsDir)
    {
        _file = Path.Combine(settingsDir, "videos.json");
        try
        {
            if (File.Exists(_file))
                _links = (JsonSerializer.Deserialize<List<Link?>>(File.ReadAllText(_file), OwnedTitles.Json) ?? [])
                    .OfType<Link>().Where(l => l is { Title: not null, Path: not null }).ToList();
        }
        catch (JsonException)
        {
            File.Copy(_file, _file + ".bad", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unreadable = true;
        }
    }

    public string? Of(Watching work) => _links.Find(l => work.Takes(l.Title, l.Year))?.Path;

    /// <param name="path">Null takes it off; the file itself is left alone.</param>
    public void Set(Watching work, string? path)
    {
        var after = _links.Where(l => !work.Takes(l.Title, l.Year)).ToList();
        if (path is not null)
            after.Add(new Link(work.Title, work.Year, path));
        Save(after);
    }

    /// <summary>After a title or year was corrected.</summary>
    public void Move(Watching was, Watching now, WatchBook shelf)
    {
        var after = _links.Where(l => !was.Takes(l.Title, l.Year) || shelf.Uses(l.Title, l.Year)).ToList();
        if (Of(was) is { } path && Of(now) is null)
            after.Add(new Link(now.Title, now.Year, path));
        if (!after.SequenceEqual(_links))
            Save(after);
    }

    private void Save(List<Link> links)
    {
        if (_unreadable)
            throw new IOException("The list of your video files could not be read, so it was left as it is. Restart Disctop and try again.");
        OwnedTitles.Write(_file, _file + ".tmp", JsonSerializer.Serialize(links, OwnedTitles.Json));
        _links.Clear();
        _links.AddRange(links);
    }
}