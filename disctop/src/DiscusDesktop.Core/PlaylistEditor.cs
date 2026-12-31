namespace DiscusDesktop.Core;

/// <summary>Moves and removes songs in a server playlist, and takes the last such change back.</summary>
public sealed class PlaylistEditor(LibraryService service)
{
    public const string Changed = "This playlist changed on the server. Here it is as it is now.";

    // Partial: the write failed, so the server may hold only the start of what was being written
    private (string Id, List<string> Before, List<string> After, bool Partial)? _undo;

    public bool CanUndo(LibraryGroup g) => _undo is { } u && u.Id == g.ServerId;

    /// <summary>Moves the song at <paramref name="index"/> by <paramref name="by"/> places. <paramref name="shown"/> is the list
    /// the person acted on: if the server's differs, nothing is changed.</summary>
    public Task<string?> MoveAsync(LibraryGroup g, IReadOnlyList<Track> shown, int index, int by) =>
        EditAsync(g, shown, ids =>
        {
            var to = index + by;
            if (index < 0 || index >= ids.Count || to < 0 || to >= ids.Count)
                return false;
            var id = ids[index];
            ids.RemoveAt(index);
            ids.Insert(to, id);
            return true;
        });

    public Task<string?> RemoveAsync(LibraryGroup g, IReadOnlyList<Track> shown, int index) =>
        EditAsync(g, shown, ids =>
        {
            if (index < 0 || index >= ids.Count)
                return false;
            ids.RemoveAt(index);
            return true;
        }, removedAt: index);

    /// <summary>Several at once, taken back as one.</summary>
    public Task<string?> RemoveAsync(LibraryGroup g, IReadOnlyList<Track> shown, IReadOnlyList<int> rows) =>
        EditAsync(g, shown, ids =>
        {
            foreach (var row in rows.Where(r => r >= 0 && r < ids.Count).Distinct().OrderDescending().ToList())
                ids.RemoveAt(row);
            return rows.Count > 0;
        });

    public async Task<string?> UndoAsync(LibraryGroup g)
    {
        if (!CanUndo(g))
            return "There is nothing to undo in this playlist.";
        var u = _undo!.Value;
        var (now, error) = await service.PlaylistIdsAsync(g);
        if (error is not null)
            return error;
        // anything added or moved since (here, on the phone) would be lost: leave it alone
        if (!now.SequenceEqual(u.After) && !(u.Partial && (now.SequenceEqual(u.Before) || StartOf(now, u.After) || StartOf(now, u.Before))))
            return Changed;
        error = await service.ReplacePlaylistAsync(g, u.Before);
        if (error is null)
        {
            _undo = null;
            return null;
        }
        _undo = u with { Partial = true };
        return Incomplete(error);
    }

    private static bool StartOf(List<string> part, List<string> whole) => part.Count < whole.Count && part.SequenceEqual(whole.Take(part.Count));

    private static string Incomplete(string error) => $"{error} The playlist may be incomplete: Ctrl+Z puts it back.";

    private async Task<string?> EditAsync(LibraryGroup g, IReadOnlyList<Track> shown, Func<List<string>, bool> edit, int? removedAt = null)
    {
        // before _undo is touched: a refused change must not replace the one that can be taken back
        if (LibraryService.Locked(g) is { } why)
            return why;
        var (before, error) = await service.PlaylistIdsAsync(g); // the server takes a whole new list: never write over a newer one
        if (error is not null)
            return error;
        if (!before.SequenceEqual(shown.Select(t => t.Id)))
            return Changed;
        var after = before.ToList();
        if (!edit(after))
            return null;
        _undo = (g.ServerId, before, after, false);
        error = removedAt is { } i ? await service.RemoveFromPlaylistAsync(g, i) : await service.ReplacePlaylistAsync(g, after);
        if (error is null)
            return null;
        _undo = (g.ServerId, before, after, true);
        return removedAt is null ? Incomplete(error) : error;
    }
}