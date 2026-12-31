using System.Text.Json;

namespace DiscusDesktop.Core;

public enum SmartOrder
{
    Shuffled,
    MostPlayed,
    LongestUnplayed,
    HighestRated,
    Artist,
}

/// <summary>A playlist Discus fills itself: every song that meets all the rules that are set. A rule left at zero or empty
/// is off. Only the rules are saved; the songs are looked up each time it is opened.</summary>
public sealed record SmartPlaylist
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int MinRating { get; init; }
    public bool StarredOnly { get; init; }
    public int NotPlayedMonths { get; init; }
    public int PlayedWithinMonths { get; init; }
    public int MinPlays { get; init; }

    /// <summary>Null is off; 0 means never played.</summary>
    public int? MaxPlays { get; init; }

    public string Genre { get; init; } = "";
    public string Artist { get; init; } = "";
    public int YearFrom { get; init; }
    public int YearTo { get; init; }
    public SmartOrder Order { get; init; }

    /// <summary>Most songs to list; 0 is all of them.</summary>
    public int Limit { get; init; }

    /// <summary>The songs that meet the rules, in the chosen order.</summary>
    /// <param name="history">What this PC and the phone remember; the server's own count and date are added to it.</param>
    /// <param name="now">Local time.</param>
    public IReadOnlyList<Track> Fill(IEnumerable<Track> songs, Func<Track, (int Plays, DateTime? Last)> history, DateTime now,
        Random random)
    {
        var notPlayedMonths = Math.Min(NotPlayedMonths, 1200);
        var playedWithinMonths = Math.Min(PlayedWithinMonths, 1200);
        var seen = new HashSet<(TrackSource Source, string Id)>();
        var found = new List<(Track Track, int Plays, DateTime? Last)>();
        foreach (var t in songs)
        {
            var id = t.Source == TrackSource.Local ? t.Id.ToUpperInvariant() : t.Id;
            if (!seen.Add((t.Source, id)))
                continue;
            var (plays, last) = history(t);
            plays = Math.Max(plays, t.PlayCount); // not the sum: this PC's plays of server songs are in both
            if (t.Played is { } server && (last is null || server > last))
                last = server;
            // a server that knows when a song was played, but not how often, still means it was played
            if (last is not null)
                plays = Math.Max(plays, 1);
            if (t.Rating < MinRating || (StarredOnly && !t.Starred)
                || (notPlayedMonths > 0 && last >= now.AddMonths(-notPlayedMonths))
                || (playedWithinMonths > 0 && !(last >= now.AddMonths(-playedWithinMonths)))
                || plays < MinPlays || plays > MaxPlays
                || !Has(t.Genre, Genre) || !Has(t.Artist, Artist)
                || (YearFrom > 0 && t.Year < YearFrom) || (YearTo > 0 && (t.Year == 0 || t.Year > YearTo)))
                continue;
            found.Add((t, plays, last));
        }
        var ordered = Order switch
        {
            SmartOrder.MostPlayed => found.OrderByDescending(f => f.Plays).ThenByDescending(f => f.Last),
            SmartOrder.LongestUnplayed => found.OrderBy(f => f.Last ?? DateTime.MinValue),
            SmartOrder.HighestRated => found.OrderByDescending(f => f.Track.Rating).ThenByDescending(f => f.Plays),
            SmartOrder.Artist => found.OrderBy(f => f.Track.Artist, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(f => f.Track.Album, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(f => f.Track.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => found.OrderBy(_ => random.Next()),
        };
        var tracks = ordered.Select(f => f.Track);
        return (Limit > 0 ? tracks.Take(Limit) : tracks).ToList();
    }

    private static bool Has(string? value, string wanted) =>
        string.IsNullOrWhiteSpace(wanted) || (value?.Contains(wanted.Trim(), StringComparison.OrdinalIgnoreCase) ?? false);
}

/// <summary>The smart playlists' rules, kept in smart-playlists.json beside the settings.</summary>
public sealed class SmartPlaylists
{
    private readonly string _path;
    private readonly List<SmartPlaylist> _lists = [];
    private readonly bool _unreadable;

    public SmartPlaylists(string path)
    {
        _path = path;
        _lists.AddRange((KeptJson.Read<List<SmartPlaylist>>(path, out _unreadable) ?? [])
            .Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Id) && !string.IsNullOrWhiteSpace(l.Name)));
    }

    public IReadOnlyList<SmartPlaylist> All => _lists;

    /// <summary>False when the file is there but could not be read: <see cref="All"/> is then not all there is.</summary>
    public bool Readable => !_unreadable;

    /// <summary>Raised after a change was written.</summary>
    public event Action? Saved;

    public SmartPlaylist? Find(string id) => _lists.FirstOrDefault(l => l.Id == id);

    /// <summary>Adds the playlist, or replaces the one with its id. False when the file could not be written.</summary>
    public bool Put(SmartPlaylist list)
    {
        if (_unreadable || string.IsNullOrWhiteSpace(list.Id) || string.IsNullOrWhiteSpace(list.Name))
            return false;
        var i = _lists.FindIndex(l => l.Id == list.Id);
        var prev = i < 0 ? null : _lists[i];
        if (i < 0)
            _lists.Add(list);
        else
            _lists[i] = list;
        if (Save())
            return true;
        if (i < 0)
            _lists.RemoveAt(_lists.Count - 1);
        else
            _lists[i] = prev!;
        return false;
    }

    public bool Remove(string id)
    {
        if (_unreadable)
            return false;
        var i = _lists.FindIndex(l => l.Id == id);
        if (i < 0)
            return false;
        var prev = _lists[i];
        _lists.RemoveAt(i);
        if (Save())
            return true;
        _lists.Insert(i, prev);
        return false;
    }

    private bool Save()
    {
        if (_unreadable)
            return false;
        try
        {
            KeptJson.Write(_path, _lists);
            Saved?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>A JSON file of the person's own work, which a bad moment must not wipe.</summary>
internal static class KeptJson
{
    /// <summary>Null when there is no such file or it is damaged (a copy is then kept beside it as .bad).
    /// <paramref name="unreadable"/>: it is there but could not be read or copied, so it must not be written over.</summary>
    public static T? Read<T>(string path, out bool unreadable) where T : class
    {
        unreadable = false;
        try
        {
            if (!File.Exists(path))
                return null;
            var text = File.ReadAllText(path);
            try
            {
                return JsonSerializer.Deserialize<T>(text);
            }
            catch (JsonException)
            {
                File.Copy(path, path + ".bad", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            unreadable = true;
        }
        return null;
    }

    /// <summary>Whole or not at all: a crash while writing leaves the old file.</summary>
    public static void Write<T>(string path, T value)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir)
            Directory.CreateDirectory(dir);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}

/// <summary>1 to 5 ratings on local songs: kept in the settings folder only, the music files are not touched.</summary>
public sealed class LocalRatings
{
    private readonly string _path;
    private readonly Dictionary<string, int> _ratings;
    private readonly bool _unreadable;

    public LocalRatings(string path)
    {
        _path = path;
        _ratings = KeptJson.Read<Dictionary<string, int>>(path, out _unreadable) ?? [];
    }

    public int Of(string trackId) => _ratings.GetValueOrDefault(trackId);

    /// <summary>Takes the rating off, if there is one.</summary>
    public void Clear(string trackId)
    {
        if (!_unreadable && _ratings.Remove(trackId))
            KeptJson.Write(_path, _ratings);
    }

    /// <summary>Saves the rating; 0 takes it off. Throws when the file cannot be written.</summary>
    public void Set(Track track, int rating)
    {
        if (_unreadable)
            throw new IOException("The saved ratings could not be read, so they were left as they are. Restart Disctop and try again.");
        if (rating > 0)
            _ratings[track.Id] = Math.Min(rating, 5);
        else
            _ratings.Remove(track.Id);
        KeptJson.Write(_path, _ratings);
        track.Rating = Of(track.Id);
    }
}
