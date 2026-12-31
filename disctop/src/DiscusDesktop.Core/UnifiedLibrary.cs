namespace DiscusDesktop.Core;

public enum GroupKind
{
    Artist,
    Album,
    Genre,
    Playlist,
    /// <summary>A playlist Discus fills from rules.</summary>
    Smart,
}

/// <summary>An artist, album or genre row. <see cref="ServerId"/> is the server's id when the server has it;
/// <see cref="Count"/> 0 means unknown (not shown).</summary>
public enum AlbumOrder
{
    Name,
    Newest,
    RecentlyPlayed,
    MostPlayed,
    Random,
    Starred, // added last: the number is what settings.json holds
}

public sealed record LibraryGroup(GroupKind Kind, string Key, string Name, int Count, string? ServerId = null, string? Artist = null, string? LocalPath = null, bool Starred = false, bool ReadOnly = false, string? CoverArtId = null, int Year = 0, string? Genre = null, ReleaseLook? Release = null)
{
    public override string ToString() => Label;

    public ReleaseKind ReleaseKind => Release?.Kind ?? ReleaseKind.Unknown;

    /// <summary>An album's labels, such as "Single" or "Album \u00B7 Remaster"; empty when nothing says what it is.</summary>
    public string ReleaseBadge => Release is null ? "" : ReleaseLabels.Text(Release.Labels);

    public bool HasReleaseBadge => ReleaseBadge.Length > 0;

    /// <summary>A playlist made on this PC (OwnPlaylists), which no server knows.</summary>
    public bool IsOwn => ServerId?.StartsWith(OwnPlaylists.Prefix, StringComparison.Ordinal) == true;

    /// <summary>A stand-in song that carries the server's cover id, so the list can load the picture; null without one.</summary>
    public Track? Cover =>
        CoverArtId is not null ? new Track { Source = TrackSource.Server, Id = CoverArtId, Title = Name, PlaybackUri = "", CoverArtId = CoverArtId }
        // an album only on this PC: the picture in its first song
        : Kind == GroupKind.Album && LocalPath is not null ? new Track { Source = TrackSource.Local, Id = LocalPath, Title = Name, PlaybackUri = LocalPath }
        : null;
    public string Label =>(Starred ? "\u2665 " : "") + (Artist is { Length: > 0 } ? $"{Name} · {Artist}" : Name) + (Count > 0 ? $" ({Count})" : "");
}

/// <summary>Merges server and local tracks into one deduplicated library with artist/album/genre/starred/random/search views.</summary>
public sealed class UnifiedLibrary
{
    private readonly List<Track> _tracks = [];

    public IReadOnlyList<Track> AllTracks => _tracks;

    /// <summary>Lower-case letters and digits only, so "The Beatles!" and "the beatles" compare equal.</summary>
    public static string Normalize(string? name) =>
        string.Concat((name ?? "").Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>One key for one song: its tags, unless <see cref="SongCopies"/> found that they say too little or too much.</summary>
    public static string DedupeKey(Track t) => t.SongKey ?? TagKey(t);

    public static string TagKey(Track t) => $"{Fold(Known(t.Artist))}|{Fold(Known(t.Album))}|{Fold(t.Title)}";

    /// <summary>The tag, or nothing for the words a server puts where a file has none.</summary>
    public static string Known(string? tag) => tag?.Trim() is not { Length: > 0 } text
        || text.Equals("[Unknown Artist]", StringComparison.OrdinalIgnoreCase) || text.Equals("[Unknown Album]", StringComparison.OrdinalIgnoreCase) ? "" : text;

    /// <summary>Like <see cref="Normalize"/>, and a name of signs only keeps them. Accents compare equal however they are written.</summary>
    internal static string Fold(string? text)
    {
        var whole = (text ?? "").Trim();
        try
        {
            whole = whole.Normalize(System.Text.NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // broken text in a tag: compared as it is
        }
        return Normalize(whole) is { Length: > 0 } letters ? letters : whole;
    }

    /// <summary>Server tracks first; a local track whose artist, album and title match one already present is dropped.</summary>
    public void ReplaceAll(IEnumerable<Track> serverTracks, IEnumerable<Track> localTracks)
    {
        _tracks.Clear();
        var seen = new HashSet<string>();
        foreach (var t in serverTracks)
        {
            seen.Add(DedupeKey(t));
            _tracks.Add(t);
        }
        foreach (var t in localTracks)
        {
            if (seen.Add(DedupeKey(t)))
                _tracks.Add(t);
        }
    }

    private static string KeyOf(GroupKind kind, Track t) => Normalize(kind switch
    {
        GroupKind.Artist => t.Artist,
        GroupKind.Album => t.Album,
        _ => t.Genre,
    });

    private static string NameOf(GroupKind kind, Track t) => (kind switch
    {
        GroupKind.Artist => t.Artist,
        GroupKind.Album => t.Album,
        _ => t.Genre,
    }) is { Length: > 0 } s ? s : "Unknown";

    public IReadOnlyList<LibraryGroup> Groups(GroupKind kind) =>
        _tracks.GroupBy(t => KeyOf(kind, t))
            .Select(g => new LibraryGroup(kind, g.Key, NameOf(kind, g.First()), g.Count()))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Every track in the group, server and local alike (a server album's list includes matching local tracks).</summary>
    public IReadOnlyList<Track> TracksIn(GroupKind kind, string key) =>
        _tracks.Where(t => KeyOf(kind, t) == key).ToList();

    public IReadOnlyList<Track> Starred() => _tracks.Where(t => t.Starred).ToList();

    public IReadOnlyList<Track> Random(int count, Random? rng = null)
    {
        rng ??= System.Random.Shared;
        return _tracks.OrderBy(_ => rng.Next()).Take(count).ToList();
    }

    public IReadOnlyList<Track> Search(string query) =>
        _tracks.Where(t =>
            t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (t.Artist?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (t.Album?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (t.Genre?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
}
