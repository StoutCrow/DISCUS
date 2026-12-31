namespace DiscusDesktop.Core;

public sealed record CreditEntry(string Role, string Name);

public sealed record CreditDiscMatch(OwnedDisc Disc, DiscDetail? Detail, IReadOnlyList<string> Roles);

public sealed record CreditAlbumMatch(LibraryGroup Album, IReadOnlyList<string> Roles);

public sealed record CreditVideoMatch(MusicVideoLink Video, IReadOnlyList<MusicVideoCut> Cuts, IReadOnlyList<string> Roles);

public sealed record CreditGraphResult(
    string Query,
    IReadOnlyList<CreditDiscMatch> Discs,
    IReadOnlyList<CreditAlbumMatch> Albums,
    IReadOnlyList<CreditVideoMatch> Videos)
{
    public int TotalCount => Discs.Count + Albums.Count + Videos.Count;
}

/// <summary>Extracts human &amp; studio credits from <see cref="DiscDetail"/> and builds a cross-library graph of albums, discs, and music videos sharing a person or studio.</summary>
public static class ExtendedCredits
{
    private static readonly (string Role, Func<DiscDetail, string?> Get)[] CreditFields =
    [
        ("Producer", d => d.Producer),
        ("Mastering", d => d.MasteringEngineer),
        ("Mixing", d => d.MixingEngineer),
        ("Cover Art", d => d.CoverArtist),
        ("Photography", d => d.Photographer),
        ("Studio", d => d.Studio),
        ("Pressing Plant", d => d.PressingPlant),
        ("Label", d => d.Label),
    ];

    public static IReadOnlyList<string> SplitNames(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];
        return raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<CreditEntry> Extract(DiscDetail? detail)
    {
        if (detail is null)
            return [];
        var list = new List<CreditEntry>();
        foreach (var (role, get) in CreditFields)
        {
            foreach (var name in SplitNames(get(detail)))
                list.Add(new CreditEntry(role, name));
        }
        return list;
    }

    public static bool HasAnyExtended(DiscDetail? detail) => detail is not null && (
        !string.IsNullOrWhiteSpace(detail.Producer) ||
        !string.IsNullOrWhiteSpace(detail.MasteringEngineer) ||
        !string.IsNullOrWhiteSpace(detail.MixingEngineer) ||
        !string.IsNullOrWhiteSpace(detail.CoverArtist) ||
        !string.IsNullOrWhiteSpace(detail.Photographer) ||
        !string.IsNullOrWhiteSpace(detail.Studio) ||
        !string.IsNullOrWhiteSpace(detail.PressingPlant) ||
        !string.IsNullOrWhiteSpace(detail.MatrixRunout) ||
        !string.IsNullOrWhiteSpace(detail.ReleaseNotes));

    public static IReadOnlyList<string> AllPeople(IEnumerable<DiscDetail> details) =>
        details.SelectMany(Extract)
            .Select(c => c.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static CreditGraphResult FindMatches(
        string personOrStudio,
        IEnumerable<OwnedDisc> discs,
        IEnumerable<DiscDetail> details,
        IEnumerable<LibraryGroup> albums,
        IEnumerable<MusicVideoLink> videos,
        MusicVideosStore? videoStore = null)
    {
        var query = personOrStudio?.Trim() ?? "";
        if (query.Length == 0)
            return new CreditGraphResult("", [], [], []);

        var detailByKey = details
            .Where(d => d.Removed != true)
            .GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);

        var discMatches = new List<CreditDiscMatch>();
        var creditedAlbumKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var disc in discs.Where(d => d.Removed != true))
        {
            detailByKey.TryGetValue(DiscDetail.KeyOf(disc.Format, disc.Artist, disc.Album), out var detail);
            var roles = new List<string>();
            if (MatchesName(disc.Artist, query))
                roles.Add("Artist");
            if (detail is not null)
            {
                foreach (var entry in Extract(detail))
                {
                    if (string.Equals(entry.Name, query, StringComparison.OrdinalIgnoreCase) && !roles.Contains(entry.Role, StringComparer.OrdinalIgnoreCase))
                        roles.Add(entry.Role);
                }
            }
            if (roles.Count == 0)
                continue;

            discMatches.Add(new CreditDiscMatch(disc, detail, roles));
            var albumKey = OwnedDisc.KeyOf(disc.Artist, disc.Album);
            if (!creditedAlbumKeys.TryGetValue(albumKey, out var roleSet))
                creditedAlbumKeys[albumKey] = roleSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in roles)
                roleSet.Add(r);
        }

        // Also include orphaned details that might not have an OwnedDisc entry in the caller's list
        var matchedDiscKeys = discMatches.Select(m => DiscDetail.KeyOf(m.Disc.Format, m.Disc.Artist, m.Disc.Album)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var detail in detailByKey.Values)
        {
            if (matchedDiscKeys.Contains(detail.Key))
                continue;
            var roles = new List<string>();
            if (MatchesName(detail.Artist, query))
                roles.Add("Artist");
            foreach (var entry in Extract(detail))
            {
                if (string.Equals(entry.Name, query, StringComparison.OrdinalIgnoreCase) && !roles.Contains(entry.Role, StringComparer.OrdinalIgnoreCase))
                    roles.Add(entry.Role);
            }
            if (roles.Count == 0)
                continue;
            var syntheticDisc = new OwnedDisc(detail.Format, detail.Artist, detail.Album);
            discMatches.Add(new CreditDiscMatch(syntheticDisc, detail, roles));
            var albumKey = OwnedDisc.KeyOf(detail.Artist, detail.Album);
            if (!creditedAlbumKeys.TryGetValue(albumKey, out var roleSet))
                creditedAlbumKeys[albumKey] = roleSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in roles)
                roleSet.Add(r);
        }

        var albumMatches = new List<CreditAlbumMatch>();
        var foldedAlbumKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var album in albums.Where(a => a.Kind == GroupKind.Album))
        {
            var roles = new List<string>();
            if (MatchesName(album.Artist, query))
                roles.Add("Artist");
            if (creditedAlbumKeys.TryGetValue(OwnedDisc.KeyOf(album.Artist, album.Name), out var discRoles))
            {
                foreach (var r in discRoles)
                {
                    if (!roles.Contains(r, StringComparer.OrdinalIgnoreCase))
                        roles.Add(r);
                }
            }
            if (roles.Count == 0)
                continue;
            albumMatches.Add(new CreditAlbumMatch(album, roles));
            foldedAlbumKeys.Add($"{UnifiedLibrary.Fold(UnifiedLibrary.Known(album.Artist))}|{UnifiedLibrary.Fold(UnifiedLibrary.Known(album.Name))}");
        }

        // Also add folded keys from matched discs in case the album isn't in the digital library
        foreach (var m in discMatches)
            foldedAlbumKeys.Add($"{UnifiedLibrary.Fold(UnifiedLibrary.Known(m.Disc.Artist))}|{UnifiedLibrary.Fold(UnifiedLibrary.Known(m.Disc.Album))}");

        var foldedQuery = UnifiedLibrary.Fold(query);
        var videoMatches = new List<CreditVideoMatch>();
        foreach (var video in videos)
        {
            var roles = new List<string>();
            var parts = video.SongKey.Split('|');
            var songArtistFolded = parts.Length >= 1 ? parts[0] : "";
            var songAlbumFolded = parts.Length >= 3 ? parts[1] : "";

            if (foldedQuery.Length > 0 && string.Equals(songArtistFolded, foldedQuery, StringComparison.OrdinalIgnoreCase))
                roles.Add("Artist");
            if (songAlbumFolded.Length > 0 && foldedAlbumKeys.Contains($"{songArtistFolded}|{songAlbumFolded}"))
                roles.Add("Credited Album");

            var cuts = videoStore is not null
                ? videoStore.GetCuts(video.SongKey)
                : (video.Cuts is { Count: > 0 } c ? c : []);
            if ((!string.IsNullOrWhiteSpace(video.Title) && video.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                || cuts.Any(cut => cut.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                roles.Add("Video Credit");
            }

            if (roles.Count == 0)
                continue;
            videoMatches.Add(new CreditVideoMatch(video, cuts, roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
        }

        return new CreditGraphResult(query, discMatches, albumMatches, videoMatches);
    }

    private static bool MatchesName(string? field, string query)
    {
        if (string.IsNullOrWhiteSpace(field))
            return false;
        if (string.Equals(field.Trim(), query, StringComparison.OrdinalIgnoreCase))
            return true;
        return SplitNames(field).Any(n => string.Equals(n, query, StringComparison.OrdinalIgnoreCase));
    }
}
