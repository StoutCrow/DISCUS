using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Sync;

public enum SyncMatch
{
    /// <summary>The target playlist already has it.</summary>
    Present,
    /// <summary>Found on the target server; will be added.</summary>
    Add,
    /// <summary>Something close was found; added only if the person ticks it.</summary>
    Unsure,
    /// <summary>The target server does not have it.</summary>
    Missing,
}

public sealed record SyncRow(SyncSong Source, SyncMatch Match, SyncSong? Found);

/// <summary>What a sync would do, worked out without writing anything. <see cref="Extras"/> are songs only the target
/// playlist has, with their places in it.</summary>
public sealed record SyncPlan(string Name, string? TargetId, IReadOnlyList<string> Before, IReadOnlyList<SyncRow> Rows,
    IReadOnlyList<(int Index, SyncSong Song)> Extras);

/// <summary>One-way playlist sync into a server or service: plan, show, then apply.</summary>
public static partial class PlaylistSync
{
    public const string Changed = "The playlist changed while you were looking. Compare again.";

    public static async Task<SyncPlan> PlanAsync(IReadOnlyList<SyncSong> songs, IPlaylistTarget target, string name,
        IProgress<int>? done = null, CancellationToken ct = default)
    {
        var id = await FindAsync(target, name, ct);
        var existing = id is null ? [] : await target.SongsAsync(id, ct);
        var claimed = new bool[existing.Count];
        var rows = new List<SyncRow>();
        foreach (var song in songs)
        {
            // one entry on the target answers for one song here, so a song listed twice stays listed twice
            var at = Enumerable.Range(0, existing.Count).FirstOrDefault(i => !claimed[i] && Same(song, existing[i]), -1);
            if (at >= 0)
            {
                claimed[at] = true;
                rows.Add(new(song, SyncMatch.Present, existing[at]));
            }
            else
                rows.Add(await SearchAsync(song, target, ct));
            done?.Report(rows.Count);
        }
        // a near match already in the list (one ticked last time, say) counts, or it would be added again
        for (var r = 0; r < rows.Count; r++)
        {
            if (rows[r].Match == SyncMatch.Present)
                continue;
            var at = Enumerable.Range(0, existing.Count).FirstOrDefault(i => !claimed[i] && Resembles(rows[r].Source, existing[i]), -1);
            if (at < 0)
                continue;
            claimed[at] = true;
            rows[r] = new(rows[r].Source, SyncMatch.Present, existing[at]);
        }
        // anything that could be one of the source songs is never offered for removal
        var extras = existing.Select((t, i) => (Index: i, Song: t))
            .Where(e => !claimed[e.Index] && !songs.Any(s => Resembles(s, e.Song))).ToList();
        return new SyncPlan(name, id, existing.Select(t => t.Id).ToList(), rows, extras);
    }

    /// <summary>Adds the rows in <paramref name="add"/> and removes the extras at the places in <paramref name="removeAt"/>. Returns how many of each.</summary>
    public static async Task<(int Added, int Removed)> ApplyAsync(SyncPlan plan, IPlaylistTarget target,
        IReadOnlyCollection<SyncRow> add, IReadOnlyCollection<int> removeAt, CancellationToken ct = default)
    {
        var ids = plan.Rows.Where(r => r.Found is not null && r.Match != SyncMatch.Present && add.Contains(r))
            .Select(r => r.Found!.Id).ToList();
        var remove = target.CanRemove ? plan.Extras.Select(e => e.Index).Where(removeAt.Contains).ToList() : []; // only ever extras
        var now = await FindAsync(target, plan.Name, ct);
        if (now != plan.TargetId)
            throw new SyncException(Changed);
        if (now is null)
        {
            if (ids.Count > 0)
                await target.CreateAsync(plan.Name, ids, ct);
            return (ids.Count, 0);
        }
        if (!(await target.SongsAsync(now, ct)).Select(t => t.Id).SequenceEqual(plan.Before))
            throw new SyncException(Changed);
        // never a whole-list rewrite: a failure part way leaves every song that was not being removed where it was
        await target.EditAsync(now, remove, ids, ct);
        return (ids.Count, remove.Count);
    }

    private static async Task<string?> FindAsync(IPlaylistSource target, string name, CancellationToken ct)
    {
        var found = (await target.PlaylistsAsync(ct)).Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count > 1)
            throw new SyncException($"There are {found.Count} playlists called {name} there. Rename all but one.");
        if (found is [{ Editable: false }])
            throw new SyncException($"{name} is read-only there (smart, or someone else's).");
        return found.Count == 0 ? null : found[0].Id;
    }

    internal static async Task<SyncRow> SearchAsync(SyncSong song, IPlaylistTarget target, CancellationToken ct)
    {
        var title = Bracketed().Replace(Remaster().Replace(song.Title, ""), "").Trim();
        if (title.Length == 0)
            title = song.Title;
        var found = await target.SearchAsync(song, title, FirstArtist(song.Artist), ct);
        if (!found.Any(t => Resembles(song, t)))
            found = await target.SearchAsync(song, title, "", ct);
        return Choose(song, found);
    }

    /// <summary>Picks the target song for a source song among search results.</summary>
    public static SyncRow Choose(SyncSong song, IReadOnlyList<SyncSong> found)
    {
        if (found.FirstOrDefault(t => SameId(song, t)) is { } exact)
            return new(song, SyncMatch.Add, exact);
        var alike = found.Where(t => Resembles(song, t)).ToList();
        if (alike.Count == 0)
            return new(song, SyncMatch.Missing, null);
        var close = alike.Where(t => Same(song, t)).ToList();
        var album = close.FirstOrDefault(t => Key(t.Album) == Key(song.Album));
        if (album is not null || close.Count == 1)
            return new(song, SyncMatch.Add, album ?? close[0]);
        return new(song, SyncMatch.Unsure, close.Count > 0 ? close[0] : alike[0]);
    }

    private static bool SameId(SyncSong s, SyncSong t) =>
        (s.Mbid is { Length: > 0 } && s.Mbid.Equals(t.Mbid, StringComparison.OrdinalIgnoreCase))
        || (s.Isrc is { Length: > 0 } && s.Isrc.Equals(t.Isrc, StringComparison.OrdinalIgnoreCase));

    private static bool Resembles(SyncSong s, SyncSong t) =>
        SameId(s, t) || (Key(Remaster().Replace(s.Title, "")) == Key(Remaster().Replace(t.Title, ""))
            && Key(FirstArtist(s.Artist)) == Key(FirstArtist(t.Artist)));

    private static bool Same(SyncSong s, SyncSong t) =>
        SameId(s, t) || (Resembles(s, t) && Key(s.Title) == Key(t.Title) && Key(s.Artist).Length > 0
            && (s.Duration <= TimeSpan.Zero || t.Duration <= TimeSpan.Zero || (s.Duration - t.Duration).Duration() <= TimeSpan.FromSeconds(3)));

    private static string FirstArtist(string? artist) => artist is null ? "" : OtherArtists().Split(artist)[0].Trim();

    /// <summary>Letters and digits only, without accents, case or "feat." credits. "(Live)" and "(Remix)" stay: other songs.</summary>
    private static string Key(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var plain = new string(Featuring().Replace(text, "").Normalize(NormalizationForm.FormD)
            .Where(c => char.IsLetterOrDigit(c)
                || (c > 127 && CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpacingCombiningMark))
            .ToArray()).ToLowerInvariant();
        return plain.Length > 0 ? plain : text.Trim().ToLowerInvariant();
    }

    [GeneratedRegex(@"\s*[\(\[]\s*(feat|ft|featuring)\b[^\)\]]*[\)\]]|\s+(feat\.|ft\.|featuring)\s.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    // "Song - Remastered 2011" may be "Song" on the other side: close enough to offer, not to add unasked
    [GeneratedRegex(@"\s+-\s+[^-]*\bremaster(ed)?\b.*$|\s*[\(\[][^\)\]]*\bremaster(ed)?\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Remaster();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"\s*(?:[,;/&•·]|\bfeat\b\.?|\bft\b\.?|\bfeaturing\b)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex OtherArtists();
}
