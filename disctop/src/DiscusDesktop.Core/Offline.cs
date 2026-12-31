using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>An album or playlist the user keeps for offline play.</summary>
public sealed record OfflineMark(string Kind, string Id, string Name);

public sealed class OfflineEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public string? Genre { get; set; }
    public double Seconds { get; set; }
    public string? CoverArtId { get; set; }
    public string? ArtistId { get; set; }
    public string? AlbumId { get; set; }
    public ReplayGainInfo? Gain { get; set; }
    public string File { get; set; } = "";
    public long Size { get; set; }

    /// <summary>The marks (for example "album:al-1") that keep this song; it is deleted when the last one is released.</summary>
    public List<string> Owners { get; set; } = [];
}

public enum DownloadResult
{
    Done,
    AlreadyKept,
    LimitReached,
}

/// <summary>Server tracks kept on disk for offline play, plus the albums and playlists marked for it.
/// Files live in one folder; a JSON index remembers each track's details so lists work with the server unreachable.</summary>
public sealed class OfflineCache
{
    public const long DefaultLimitMb = 2048;

    private sealed class Index
    {
        public List<OfflineEntry> Tracks { get; set; } = [];
        public List<OfflineMark> Marks { get; set; } = [];
    }

    private readonly string _dir;
    private readonly string _indexPath;
    private Index _index = new();

    public OfflineCache(string dir)
    {
        _dir = dir;
        _indexPath = Path.Combine(dir, "index.json");
        try
        {
            _index = JsonSerializer.Deserialize<Index>(File.ReadAllText(_indexPath)) ?? new();
            _index.Tracks.RemoveAll(e => !File.Exists(e.File));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _index = new();
        }
    }

    /// <summary>Storage limit in bytes; downloads past it are refused.</summary>
    public long LimitBytes { get; set; } = DefaultLimitMb * 1024 * 1024;

    public long TotalBytes => _index.Tracks.Sum(e => e.Size);

    public int Count => _index.Tracks.Count;

    public IReadOnlyList<OfflineMark> Marks => _index.Marks;

    public bool IsMarked(string kind, string id) => _index.Marks.Any(m => m.Kind == kind && m.Id == id);

    public void SetMark(OfflineMark mark, bool on)
    {
        _index.Marks.RemoveAll(m => m.Kind == mark.Kind && m.Id == mark.Id);
        if (on)
            _index.Marks.Add(mark);
        Save();
    }

    public bool Has(string trackId) => _index.Tracks.Any(e => e.Id == trackId);

    /// <summary>Path of the kept copy of a server track, or null.</summary>
    public string? Resolve(Track track) =>
        track.Source == TrackSource.Server && _index.Tracks.FirstOrDefault(e => e.Id == track.Id) is { } e && File.Exists(e.File) ? e.File : null;

    /// <summary>Kept tracks as playable tracks (their uri is the file).</summary>
    public IReadOnlyList<Track> Tracks() => _index.Tracks.Select(e => new Track
    {
        Id = e.Id, Title = e.Title, Artist = e.Artist, Album = e.Album, Genre = e.Genre, Duration = TimeSpan.FromSeconds(e.Seconds),
        Source = TrackSource.Server, PlaybackUri = e.File, CoverArtId = e.CoverArtId, ArtistId = e.ArtistId, AlbumId = e.AlbumId,
        Gain = e.Gain, IsOffline = true,
    }).ToList();

    /// <summary>Key of a mark, used as the owner of the songs it keeps.</summary>
    public static string OwnerOf(OfflineMark m) => m.Kind + ":" + m.Id;

    /// <summary>Stops <paramref name="owner"/> keeping songs; songs nobody keeps any more are deleted.</summary>
    public void Release(string owner)
    {
        foreach (var e in _index.Tracks.ToList())
        {
            e.Owners.Remove(owner);
            if (e.Owners.Count == 0)
            {
                try { File.Delete(e.File); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                _index.Tracks.Remove(e);
            }
        }
        Save();
    }

    public async Task<DownloadResult> DownloadAsync(Track track, string url, HttpClient http, string owner, CancellationToken ct = default)
    {
        if (_index.Tracks.FirstOrDefault(e => e.Id == track.Id) is { } have)
        {
            if (!have.Owners.Contains(owner))
            {
                have.Owners.Add(owner);
                Save();
            }
            track.IsOffline = true;
            return DownloadResult.AlreadyKept;
        }
        if (TotalBytes >= LimitBytes)
            return DownloadResult.LimitReached;
        Directory.CreateDirectory(_dir);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var ext = response.Content.Headers.ContentType?.MediaType switch
        {
            "audio/wav" or "audio/x-wav" => ".wav",
            "audio/flac" or "audio/x-flac" => ".flac",
            "audio/ogg" or "application/ogg" => ".ogg",
            "audio/mp4" or "audio/x-m4a" or "audio/aac" => ".m4a",
            _ => ".mp3",
        };
        var path = Path.Combine(_dir, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(track.Id)))[..16] + ext);
        long size;
        try
        {
            await using (var file = File.Create(path))
            {
                await using var body = await response.Content.ReadAsStreamAsync(ct);
                var buffer = new byte[81920];
                int n;
                var budget = LimitBytes - TotalBytes;
                while ((n = await body.ReadAsync(buffer, ct)) > 0)
                {
                    if (file.Length + n > budget)
                        throw new InvalidDataException("limit");
                    await file.WriteAsync(buffer.AsMemory(0, n), ct);
                }
                size = file.Length;
            }
        }
        catch (InvalidDataException)
        {
            File.Delete(path);
            return DownloadResult.LimitReached;
        }
        catch
        {
            if (File.Exists(path))
                File.Delete(path);
            throw;
        }
        _index.Tracks.Add(new OfflineEntry
        {
            Id = track.Id, Title = track.Title, Artist = track.Artist, Album = track.Album, Genre = track.Genre,
            Seconds = track.Duration.TotalSeconds, CoverArtId = track.CoverArtId, ArtistId = track.ArtistId, AlbumId = track.AlbumId,
            Gain = track.Gain, File = path, Size = size, Owners = [owner],
        });
        Save();
        track.IsOffline = true;
        return DownloadResult.Done;
    }

    /// <summary>Deletes every kept file and mark.</summary>
    public void Clear()
    {
        foreach (var e in _index.Tracks)
            try { File.Delete(e.File); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _index = new();
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(_indexPath, JsonSerializer.Serialize(_index));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // index stays in memory
        }
    }
}
