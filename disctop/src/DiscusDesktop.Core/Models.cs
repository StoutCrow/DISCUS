using System.ComponentModel;

namespace DiscusDesktop.Core;

public enum TrackSource
{
    Server,
    Local,
}

/// <summary>ReplayGain tags: gains in dB, peaks as linear sample values (1.0 = full scale).</summary>
public sealed record ReplayGainInfo(double? TrackGain, double? AlbumGain, double? TrackPeak, double? AlbumPeak);

public sealed class Track : INotifyPropertyChanged
{
    private bool _starred;
    private bool _isCurrent;
    private bool _offline;
    private string? _subtitle, _durationText, _description;

    public event PropertyChangedEventHandler? PropertyChanged;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }

    /// <summary>Who the album is by, from the file's tag; a song with a guest still belongs to the one album.</summary>
    public string? AlbumArtist { get; init; }

    /// <summary>The name its album is listed under.</summary>
    public string? AlbumBy => string.IsNullOrWhiteSpace(AlbumArtist) ? MainArtist(Artist) : AlbumArtist;

    // without that tag, the first name: "Ann; Ben" and "Ann feat. Ben" are on Ann's album
    private static string? MainArtist(string? artist) =>
        artist is null ? null : System.Text.RegularExpressions.Regex.Split(artist, @"\s*;|\s+[\(\[]?(?:feat|ft)\.\s", System.Text.RegularExpressions.RegexOptions.IgnoreCase)[0] is { Length: > 0 } first ? first : artist;
    public string? Genre { get; init; }
    public TimeSpan Duration { get; init; }

    /// <summary>Release year; 0 when unknown.</summary>
    public int Year { get; init; }

    private string _why = "";

    /// <summary>Why a mix picked this song, in a few words; empty for a song no mix picked.</summary>
    public string Why
    {
        get => _why;
        set
        {
            if (_why == value)
                return;
            _why = value;
            _description = null;
            PropertyChanged?.Invoke(this, new(nameof(Why)));
            PropertyChanged?.Invoke(this, new(nameof(ArtistAndWhy)));
            PropertyChanged?.Invoke(this, new(nameof(Description)));
        }
    }

    /// <summary>The queue row's second line: the artist, and why a mix picked the song.</summary>
    public string ArtistAndWhy => string.Join(" · ", new[] { Artist, Why }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>Recording ids the server knows, for finding the same song somewhere else.</summary>
    public string? Mbid { get; init; }
    public string? Isrc { get; init; }
    public required TrackSource Source { get; init; }

    /// <summary>Bytes of the file; 0 when not told.</summary>
    public long Size { get; init; }

    /// <summary>"explicit" or "clean" when the tag or the server says so.</summary>
    public string? Advisory { get; init; }

    /// <summary>Set by <see cref="LibraryService"/> when the tags alone do not tell this song from another (or do too well).</summary>
    public string? SongKey { get; set; }

    private Track? _copy;

    /// <summary>The same song on the other side: the file on this PC for a server song, and the other way round.</summary>
    public Track? Copy
    {
        get => _copy;
        set
        {
            if (_copy == value)
                return;
            _copy = value;
            PropertyChanged?.Invoke(this, new(nameof(Copy)));
            PropertyChanged?.Invoke(this, new(nameof(SourceLabel)));
            _labels = null;
            PropertyChanged?.Invoke(this, new(nameof(LabelText)));
            _description = null;
            PropertyChanged?.Invoke(this, new(nameof(Description)));
        }
    }

    /// <summary>The server's 1 to 5 rating; 0 is none.</summary>
    public int Rating { get; set; }

    /// <summary>The server's play count and last play (local time), for smart playlists; 0 and null when not told.</summary>
    public int PlayCount { get; set; }
    public DateTime? Played { get; set; }

    /// <summary>When the server got the song (local time); null when not told.</summary>
    public DateTime? Added { get; init; }

    public bool Starred
    {
        get => _starred;
        set
        {
            if (_starred == value)
                return;
            _starred = value;
            PropertyChanged?.Invoke(this, new(nameof(Starred)));
            PropertyChanged?.Invoke(this, new(nameof(StarText)));
            _description = null;
            PropertyChanged?.Invoke(this, new(nameof(Description)));
        }
    }

    /// <summary>True while this track is the one playing or paused (drawn as the current row).</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value)
                return;
            _isCurrent = value;
            PropertyChanged?.Invoke(this, new(nameof(IsCurrent)));
        }
    }

    /// <summary>True while a copy of this server track is kept for offline play.</summary>
    public bool IsOffline
    {
        get => _offline;
        set
        {
            if (_offline == value)
                return;
            _offline = value;
            PropertyChanged?.Invoke(this, new(nameof(IsOffline)));
            _description = null;
            PropertyChanged?.Invoke(this, new(nameof(Description)));
        }
    }

    /// <summary>Stream URL for a server track, or local file path for a local track.</summary>
    public required string PlaybackUri { get; init; }

    /// <summary>Server cover id (Subsonic coverArt); null when the server has none.</summary>
    public string? CoverArtId { get; init; }

    /// <summary>Server ids of the artist and album (null for local tracks); radio and offline marks use them.</summary>
    public string? ArtistId { get; init; }
    public string? AlbumId { get; init; }

    /// <summary>ReplayGain values from the server or the file's tags; null when there are none.</summary>
    public ReplayGainInfo? Gain { get; init; }

    /// <summary>Format and quality badge as the server reports it, e.g. "FLAC 16/44.1"; local files are read when played.</summary>
    public string? Format { get; init; }

    /// <summary>Optional release-type tag (e.g. "Album", "EP", "Single", "Live", "Compilation").</summary>
    public string? ReleaseType { get; init; }

    /// <summary>Songs on the whole release, as the file's tag has it; 0 when not told.</summary>
    public int AlbumTotal { get; init; }

    private IReadOnlyList<string>? _labels;

    /// <summary>What sort of release it is on and which version it is, such as "Album" and "Remaster" (see <see cref="ReleaseLabels"/>).
    /// A server does not say how many songs a release has, so the file on this PC does.</summary>
    public IReadOnlyList<string> Labels => _labels ??= ReleaseLabels.Song(Title, ReleaseLabels.Release(Album, ReleaseType ?? Copy?.ReleaseType,
        Math.Max(AlbumTotal, Copy?.AlbumTotal ?? 0)));

    public string LabelText => ReleaseLabels.Text(Labels);

    /// <summary>Stable cache key for this track's cover; empty when it has no server cover.</summary>
    public string CoverKey => Source == TrackSource.Local ? "l:" + PlaybackUri : CoverArtId is null ? "" : "s:" + CoverArtId;

    /// <summary>The source badge: "Local", "Server", or "Both" for a song that is in both places.</summary>
    public string SourceLabel => Copy is not null ? "Both" : Source == TrackSource.Local ? "Local" : "Server";

    /// <summary>"Artist · Album", leaving out whichever is unknown.</summary>
    public string Subtitle => _subtitle ??= string.Join(" · ", new[] { Artist, Album }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string StarText => Starred ? "♥" : "";

    public string DurationText => _durationText ??= Duration > TimeSpan.Zero ? $"{(int)Duration.TotalMinutes}:{Duration.Seconds:00}" : "";

    /// <summary>What a screen reader says for the row.</summary>
    public string Description => _description ??=
        string.Join(", ", new[] { Title, Artist, Album, LabelText, Copy is not null ? "on the server and this PC" : SourceLabel, Starred ? "favorite" : null, IsOffline ? "available offline" : null, Why }
            .Where(s => !string.IsNullOrEmpty(s)));
}

public sealed class Album
{
    public bool Starred { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Artist { get; init; }
    public string? CoverArtId { get; init; }
    public int Year { get; init; }
    public string? Genre { get; init; }
    public string? ReleaseType { get; init; }
    public int SongCount { get; init; }
    public int DurationSeconds { get; init; }
    public required TrackSource Source { get; init; }
}

public sealed class Artist
{
    public bool Starred { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required TrackSource Source { get; init; }
}
