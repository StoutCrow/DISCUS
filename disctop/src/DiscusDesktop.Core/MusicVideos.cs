using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

public enum VideoSourceMode
{
    Local,
    Server,
    Both,
}

public sealed record MusicVideoCut(
    string Id,
    string Name,
    string? LocalPath,
    string? ServerUrl,
    VideoSourceMode Mode,
    long ChangedAt);

public sealed record MusicVideoLink(
    string SongKey,
    string? LocalPath,
    string? ServerUrl,
    VideoSourceMode Mode,
    string? Title,
    long ChangedAt)
{
    public List<MusicVideoCut>? Cuts { get; init; }
}

public sealed record PlayableMusicVideo(string Source, bool IsLocal);

/// <summary>Canonical song-keyed music video links backed by <c>music-videos.json</c> in the settings directory.</summary>
public sealed class MusicVideosStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;
    private readonly Dictionary<string, MusicVideoLink> _links = new(StringComparer.Ordinal);

    public MusicVideosStore(string settingsDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDir);
        _filePath = Path.Combine(settingsDir, "music-videos.json");
        Reload();
    }

    public string FilePath => _filePath;

    /// <summary>Canonical key matching <see cref="UnifiedLibrary"/> normalization (<c>artist|album|title</c>, or <c>artist|title</c> when album is absent) so local and server copies share one video identity.</summary>
    private static readonly string[] VideoEndings = [".mp4", ".mkv", ".webm", ".mov", ".m4v", ".avi", ".wmv"];

    /// <summary>A video kept with the song: in its folder or a "Videos" or "Music Videos" folder there, named like the
    /// song's file or its title ("Artist - Title (Official Video)"). Null when none is clearly it.</summary>
    public static string? FindFor(string? songPath, string? title, string? artist)
    {
        var folder = Path.GetDirectoryName(songPath);
        var name = Plain(Path.GetFileNameWithoutExtension(songPath));
        var wanted = Plain(title);
        var full = Plain($"{artist} {title}");
        if (string.IsNullOrEmpty(folder) || name.Length == 0)
            return null;
        try
        {
            var videos = new[] { folder, Path.Combine(folder, "Videos"), Path.Combine(folder, "Music Videos") }
                .Where(Directory.Exists).SelectMany(Directory.EnumerateFiles)
                .Where(f => VideoEndings.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .Select(f => (File: f, Name: Plain(Path.GetFileNameWithoutExtension(f)))).ToList();
            // the title alone, or with the artist before it; either may be followed by "official ..."
            bool Is(string video, string song) => song.Length > 0 && (video == song || video.StartsWith(song + " official", StringComparison.Ordinal));
            return videos.FirstOrDefault(v => v.Name == name).File
                ?? (wanted.Length > 0 ? videos.FirstOrDefault(v => Is(v.Name, full) || Is(v.Name, wanted)).File : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        // lower case, one space between words: brackets and dashes do not count
        static string Plain(string? text) => string.Join(" ", new string((text ?? "").Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string SongKey(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        return SongKey(track.Artist, track.Album, track.Title);
    }

    public static string SongKey(string? artist, string? album, string? title)
    {
        var normArtist = UnifiedLibrary.Fold(UnifiedLibrary.Known(artist));
        var normAlbum = UnifiedLibrary.Fold(UnifiedLibrary.Known(album));
        var normTitle = UnifiedLibrary.Fold(title);
        return normAlbum.Length > 0
            ? $"{normArtist}|{normAlbum}|{normTitle}"
            : $"{normArtist}|{normTitle}";
    }

    public MusicVideoLink? Get(Track track) => Get(SongKey(track));

    public MusicVideoLink? Get(string songKey) =>
        !string.IsNullOrWhiteSpace(songKey) && _links.TryGetValue(songKey, out var link) ? link : null;

    public IReadOnlyList<MusicVideoLink> All() => _links.Values.ToList();

    public void Set(MusicVideoLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentException.ThrowIfNullOrWhiteSpace(link.SongKey);

        var cleaned = link with
        {
            LocalPath = Clean(link.LocalPath),
            ServerUrl = Clean(link.ServerUrl),
            Title = Clean(link.Title),
            ChangedAt = link.ChangedAt > 0 ? link.ChangedAt : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        _links[cleaned.SongKey] = cleaned;
        Save();
    }

    public bool Remove(Track track) => Remove(SongKey(track));

    public bool Remove(string songKey)
    {
        if (string.IsNullOrWhiteSpace(songKey) || !_links.Remove(songKey))
            return false;
        Save();
        return true;
    }

    public IReadOnlyList<MusicVideoCut> GetCuts(Track track) => GetCuts(SongKey(track));

    public IReadOnlyList<MusicVideoCut> GetCuts(string songKey)
    {
        if (Get(songKey) is not { } link)
            return [];
        if (link.Cuts is { Count: > 0 } cuts)
            return cuts;
        if (Clean(link.LocalPath) is null && Clean(link.ServerUrl) is null)
            return [];
        return [new MusicVideoCut("default", Clean(link.Title) ?? "Main Cut", Clean(link.LocalPath), Clean(link.ServerUrl), link.Mode, link.ChangedAt)];
    }

    public void SetCut(string songKey, MusicVideoCut cut)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(songKey);
        ArgumentNullException.ThrowIfNull(cut);

        var id = string.IsNullOrWhiteSpace(cut.Id) ? Guid.NewGuid().ToString("N")[..8] : cut.Id.Trim();
        var cleanedCut = cut with
        {
            Id = id,
            Name = Clean(cut.Name) ?? "Main Cut",
            LocalPath = Clean(cut.LocalPath),
            ServerUrl = Clean(cut.ServerUrl),
            ChangedAt = cut.ChangedAt > 0 ? cut.ChangedAt : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

        var cuts = GetCuts(songKey).ToList();
        var idx = cuts.FindIndex(c => string.Equals(c.Id, id, StringComparison.Ordinal));
        if (idx >= 0)
            cuts[idx] = cleanedCut;
        else
            cuts.Add(cleanedCut);

        var primary = cuts[0];
        _links[songKey] = new MusicVideoLink(
            songKey,
            primary.LocalPath,
            primary.ServerUrl,
            primary.Mode,
            primary.Name,
            cleanedCut.ChangedAt)
        {
            Cuts = cuts,
        };
        Save();
    }

    public bool RemoveCut(string songKey, string cutId)
    {
        if (string.IsNullOrWhiteSpace(songKey) || string.IsNullOrWhiteSpace(cutId) || Get(songKey) is null)
            return false;
        var cuts = GetCuts(songKey).Where(c => !string.Equals(c.Id, cutId, StringComparison.Ordinal)).ToList();
        if (cuts.Count == 0)
            return Remove(songKey);

        var primary = cuts[0];
        _links[songKey] = new MusicVideoLink(
            songKey,
            primary.LocalPath,
            primary.ServerUrl,
            primary.Mode,
            primary.Name,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
        {
            Cuts = cuts,
        };
        Save();
        return true;
    }

    public PlayableMusicVideo? ResolvePlayable(Track track, Func<string, bool>? localExists = null) =>
        ResolvePlayable(SongKey(track), localExists);

    public PlayableMusicVideo? ResolvePlayable(string songKey, string? cutId, Func<string, bool>? localExists = null)
    {
        if (string.IsNullOrWhiteSpace(cutId))
            return ResolvePlayable(songKey, localExists);
        var cut = GetCuts(songKey).FirstOrDefault(c => string.Equals(c.Id, cutId, StringComparison.Ordinal));
        if (cut is null)
            return null;
        return ResolveSource(cut.LocalPath, cut.ServerUrl, cut.Mode, localExists);
    }

    /// <summary>Resolves the playable source for <paramref name="songKey"/>. Local always plays first whenever <see cref="MusicVideoLink.Mode"/> includes <see cref="VideoSourceMode.Local"/> and <see cref="MusicVideoLink.LocalPath"/> exists; falls back to <see cref="MusicVideoLink.ServerUrl"/> when local is unavailable (under <see cref="VideoSourceMode.Both"/>) or <see cref="VideoSourceMode.Server"/>.</summary>
    public PlayableMusicVideo? ResolvePlayable(string songKey, Func<string, bool>? localExists = null)
    {
        if (Get(songKey) is not { } link)
            return null;
        return ResolveSource(link.LocalPath, link.ServerUrl, link.Mode, localExists);
    }

    private static PlayableMusicVideo? ResolveSource(string? localPath, string? serverUrl, VideoSourceMode mode, Func<string, bool>? localExists)
    {
        var exists = localExists ?? File.Exists;
        var local = Clean(localPath);
        var server = Clean(serverUrl);

        if (mode is VideoSourceMode.Local or VideoSourceMode.Both
            && local is not null
            && exists(local))
        {
            return new PlayableMusicVideo(local, IsLocal: true);
        }

        if (mode is VideoSourceMode.Server or VideoSourceMode.Both && server is not null)
            return new PlayableMusicVideo(server, IsLocal: false);

        return null;
    }

    public void Reload()
    {
        _links.Clear();
        if (!File.Exists(_filePath))
            return;

        try
        {
            var json = File.ReadAllText(_filePath);
            var items = JsonSerializer.Deserialize<List<MusicVideoLink>>(json, Json);
            if (items is null)
                return;
            foreach (var item in items)
            {
                if (!string.IsNullOrWhiteSpace(item.SongKey))
                    _links[item.SongKey] = item;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // corrupt or unreadable file: keep store empty rather than crashing
        }
    }

    private void Save()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var temp = _filePath + ".tmp";
        var payload = JsonSerializer.Serialize(_links.Values.OrderBy(v => v.SongKey, StringComparer.Ordinal).ToList(), Json);
        File.WriteAllText(temp, payload);
        File.Move(temp, _filePath, overwrite: true);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
