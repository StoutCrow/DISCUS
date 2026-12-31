namespace DiscusDesktop.Core;

/// <summary>A playlist made on this PC without a server. It can hold songs of this PC and of a server.</summary>
public sealed record OwnPlaylist(string Id, string Name, long ChangedAt, IReadOnlyList<QueueStore.Entry> Songs);

/// <summary>The playlists made on this PC, kept in playlists.json beside the settings and sent to the phone with the other
/// things made here (<see cref="MadeFile"/>).</summary>
public sealed class OwnPlaylists
{
    public const string Prefix = "own:";

    private readonly string _path;
    private readonly List<OwnPlaylist> _lists = [];
    private readonly bool _unreadable;

    public OwnPlaylists(string folder)
    {
        _path = Path.Combine(folder, "playlists.json");
        _lists.AddRange((KeptJson.Read<List<OwnPlaylist>>(_path, out _unreadable) ?? [])
            .Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Id) && !string.IsNullOrWhiteSpace(l.Name) && l.Songs is not null)
            .Select(l => l with { Songs = l.Songs.Where(e => e is { Id.Length: > 0 }).ToList() }));
    }

    public IReadOnlyList<OwnPlaylist> All => _lists;

    /// <summary>False when the file is there but could not be read: <see cref="All"/> is then not all there is.</summary>
    public bool Readable => !_unreadable;

    /// <summary>Raised after a change was written.</summary>
    public event Action? Saved;

    /// <summary>The playlist behind a group's id, or null.</summary>
    public OwnPlaylist? Find(string? groupId) =>
        groupId is not null && groupId.StartsWith(Prefix, StringComparison.Ordinal)
            ? _lists.FirstOrDefault(l => string.Equals(l.Id, groupId[Prefix.Length..], StringComparison.Ordinal))
            : null;

    /// <summary>Adds the playlist, or replaces the one with its id. False when the file could not be written.</summary>
    public bool Put(OwnPlaylist list)
    {
        if (_unreadable || string.IsNullOrWhiteSpace(list.Id) || string.IsNullOrWhiteSpace(list.Name) || list.Songs is null)
            return false;
        list = list with { ChangedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        Saved?.Invoke();
        return true;
    }
}
