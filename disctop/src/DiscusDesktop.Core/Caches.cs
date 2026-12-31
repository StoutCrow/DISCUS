using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>A least-recently-used cache bounded by total size (bytes), safe to use from any thread.</summary>
public sealed class SizedLru<T> where T : class
{
    private readonly long _max;
    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, T Value, long Size)>> _map = [];
    private readonly LinkedList<(string Key, T Value, long Size)> _order = new();
    private long _size;

    public SizedLru(long maxBytes) => _max = maxBytes;

    public long Size
    {
        get
        {
            lock (_lock)
                return _size;
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
                return _map.Count;
        }
    }

    public bool TryGet(string key, out T? value)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
        }
        value = null;
        return false;
    }

    public void Remove(string key)
    {
        lock (_lock)
            if (_map.Remove(key, out var node))
            {
                _order.Remove(node);
                _size -= node.Value.Size;
            }
    }

    public void Put(string key, T value, long size)
    {
        lock (_lock)
        {
            if (_map.Remove(key, out var old))
            {
                _order.Remove(old);
                _size -= old.Value.Size;
            }
            _map[key] = _order.AddFirst((key, value, size));
            _size += size;
            while (_size > _max && _order.Count > 1)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                _size -= last.Value.Size;
            }
        }
    }
}

/// <summary>Cover image bytes kept on disk (one file per key and size), pruned to a size limit, oldest first.</summary>
public sealed class DiskCoverCache
{
    private readonly string _dir;
    private readonly long _max;

    public DiskCoverCache(string dir, long maxBytes)
    {
        _dir = dir;
        _max = maxBytes;
    }

    private string PathFor(string key) =>
        Path.Combine(_dir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..20] + ".img");

    public byte[]? Read(string key)
    {
        try
        {
            var p = PathFor(key);
            return File.Exists(p) ? File.ReadAllBytes(p) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Write(string key, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(_dir);
            var tmp = PathFor(key) + ".tmp" + Environment.CurrentManagedThreadId;
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, PathFor(key), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the cover just is not kept
        }
    }

    /// <summary>Deletes the oldest files until the folder is under 80% of the limit (only when it is over the limit).</summary>
    public void Prune()
    {
        try
        {
            if (!Directory.Exists(_dir))
                return;
            var files = new DirectoryInfo(_dir).GetFiles("*.img").OrderBy(f => f.LastWriteTimeUtc).ToList();
            var total = files.Sum(f => f.Length);
            if (total <= _max)
                return;
            foreach (var f in files)
            {
                if (total <= _max * 8 / 10)
                    break;
                total -= f.Length;
                f.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>The last scan of the local music folder, so the next start shows those songs before the folder is read again.</summary>
public static class LocalLibraryCache
{
    private sealed record Entry(string Id, string Title, string? Artist, string? Album, string? Genre, double Seconds, ReplayGainInfo? Gain, string? Format = null, int Year = 0, string? Mbid = null, string? AlbumArtist = null, long Size = 0, string? Advisory = null, string? ReleaseType = null, int AlbumTotal = 0);

    /// <summary>Changes when anything the lists show changes, so a new scan replaces the cached one.</summary>
    public static int Signature(IReadOnlyList<Track> tracks) => tracks.Aggregate(tracks.Count, (h, t) =>
        h ^ HashCode.Combine(t.Id, t.Title, HashCode.Combine(t.Artist, t.AlbumArtist, t.Album), t.Format, t.Genre, t.Year, t.Mbid, HashCode.Combine(t.Size, t.Advisory, t.ReleaseType, t.AlbumTotal)));

    public static void Save(string path, IEnumerable<Track> tracks)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var entries = tracks.Select(t => new Entry(t.Id, t.Title, t.Artist, t.Album, t.Genre, t.Duration.TotalSeconds, t.Gain, t.Format, t.Year, t.Mbid, t.AlbumArtist, t.Size, t.Advisory, t.ReleaseType, t.AlbumTotal));
            File.WriteAllText(path, JsonSerializer.Serialize(entries));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The saved songs whose files still exist is not checked here (that would read the disk once per song);
    /// a missing file simply fails when played and disappears at the next scan.</summary>
    public static IReadOnlyList<Track> Load(string path)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? [])
                .Select(e => new Track
                {
                    Id = e.Id, Title = e.Title, Artist = e.Artist, Album = e.Album, Genre = e.Genre,
                    Duration = TimeSpan.FromSeconds(e.Seconds), Source = TrackSource.Local, PlaybackUri = e.Id, Gain = e.Gain, Format = e.Format, Year = e.Year, Mbid = e.Mbid, AlbumArtist = e.AlbumArtist, Size = e.Size, Advisory = e.Advisory, ReleaseType = e.ReleaseType, AlbumTotal = e.AlbumTotal,
                }).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
