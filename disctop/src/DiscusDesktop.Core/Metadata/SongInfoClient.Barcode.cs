using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>A release on MusicBrainz that carries a barcode. <see cref="Format"/> is "record", "cd" or "tape", or null when
/// it is something else or not said.</summary>
public sealed record BarcodeMatch(string ReleaseId, string Artist, string Album, string? Format, string? Country,
    string? Medium, string? GroupId, string? About = null)
{
    /// <summary>Empty for MusicBrainz, else who said it.</summary>
    public string Source { get; init; } = "";
}

/// <summary>What a release says about one pressing. <paramref name="Tracks"/>: "A1. Speak to Me (1:07)".</summary>
public sealed record ReleaseDetails(string? Label, string? Catalog, string? Edition, string? Barcode, IReadOnlyList<string> Tracks);

public sealed partial class SongInfoClient
{
    /// <summary>The digits of what was typed or scanned, or null when that is not a barcode (6 to 14 digits).</summary>
    public static string? BarcodeDigits(string typed)
    {
        if (typed.Any(c => !char.IsAsciiDigit(c) && !char.IsWhiteSpace(c) && c != '-'))
            return null;
        var digits = new string(typed.Where(char.IsAsciiDigit).ToArray());
        return digits.Length is >= 6 and <= 14 ? digits : null;
    }

    /// <summary>The releases with this barcode. Empty when MusicBrainz has none.</summary>
    public async Task<IReadOnlyList<BarcodeMatch>> BarcodeAsync(string barcode, CancellationToken ct = default)
    {
        // a 12-digit UPC is also written as the 13-digit EAN with a leading zero, and scanners differ
        var forms = barcode.Length == 12 ? new[] { barcode, "0" + barcode }
            : barcode.Length == 13 && barcode[0] == '0' ? [barcode, barcode[1..]]
            : [barcode];
        var query = string.Join(" OR ", forms.Select(f => "barcode:" + f));
        if (await MbAsync($"release?query={Esc(query)}&limit=15&fmt=json", ct) is not { } root || !root.TryGetProperty("releases", out var list))
            return [];
        return Matches(list.EnumerateArray());
    }

    /// <summary>The releases of an album by its name, those in this format or in none given. Only the artist and album are sent.</summary>
    public async Task<IReadOnlyList<BarcodeMatch>> ReleasesAsync(string artist, string album, string format, CancellationToken ct = default)
    {
        var query = $"release:\"{Lucene(album)}\"" + (artist.Length > 0 ? $" AND artist:\"{Lucene(artist)}\"" : "");
        if (await MbAsync($"release?query={Esc(query)}&limit=100&fmt=json", ct) is not { } root)
            return [];
        var wanted = OwnedDisc.KeyOf(artist, album);
        return Matches(Items(root, "releases")).Where(m => OwnedDisc.KeyOf(artist.Length > 0 ? m.Artist : artist, m.Album) == wanted && (m.Format ?? format) == format)
            .Take(40).ToList();
    }

    /// <summary>The label, tracks and more of one release. Null when MusicBrainz no longer has it.</summary>
    public async Task<ReleaseDetails?> ReleaseAsync(string id, CancellationToken ct = default)
    {
        if (await MbAsync($"release/{Esc(id)}?inc=recordings+labels&fmt=json", ct) is not { } r)
            return null;
        var labels = Items(r, "label-info").Select(l => (Name: Inside(l, "label", "name")?.GetString(), Number: Str(l, "catalog-number"))).ToList();
        static string? Words(IEnumerable<string?> words) => string.Join(", ", words.Where(w => !string.IsNullOrEmpty(w)).Distinct()) is { Length: > 0 } all ? all : null;
        return new ReleaseDetails(Words(labels.Select(l => l.Name)), Words(labels.Select(l => l.Number)),
            Words([Str(r, "date") is { Length: >= 4 } d ? d[..4] : null, Country(Str(r, "country")), Str(r, "disambiguation")]),
            BarcodeDigits(Str(r, "barcode") ?? ""),
            Items(r, "media").SelectMany(m => Items(m, "tracks")).Select(t => $"{Str(t, "number")}. {Str(t, "title")}"
                + (Num(t, "length") is { } ms && ms > 0 ? $" ({(int)ms / 60000}:{(int)ms / 1000 % 60:00})" : "")).ToList());
    }

    private static List<BarcodeMatch> Matches(IEnumerable<JsonElement> releases)
    {
        return releases
            .Where(r => Str(r, "id") is not null && Str(r, "title") is not null)
            .Select(r =>
            {
                var medium = Items(r, "media").Select(m => Str(m, "format")).FirstOrDefault(f => !string.IsNullOrEmpty(f));
                return new BarcodeMatch(Str(r, "id")!, ArtistCredit(r) ?? "", Str(r, "title")!, FormatOf(medium), Str(r, "country"), medium,
                    r.TryGetProperty("release-group", out var g) ? Str(g, "id") : null,
                    string.Join(" \u00b7 ", new[] { medium ?? "Format not given", Str(r, "date") is { Length: >= 4 } d ? d[..4] : null, Country(Str(r, "country")),
                        Items(r, "label-info").Select(l => string.Join(" ", new[] { Inside(l, "label", "name")?.GetString(), Str(l, "catalog-number") }
                            .Where(s => !string.IsNullOrEmpty(s)))).FirstOrDefault(s => s.Length > 0), Str(r, "disambiguation") }.Where(s => !string.IsNullOrEmpty(s))));
            })
            .ToList();
    }

    private static string? FormatOf(string? medium) =>
        medium is null ? null
        : medium.Contains("Vinyl", StringComparison.OrdinalIgnoreCase) || medium.Contains("Shellac", StringComparison.OrdinalIgnoreCase) ? "record"
        : medium.Contains("Cassette", StringComparison.OrdinalIgnoreCase) ? "tape"
        : medium.Contains("CD", StringComparison.Ordinal) ? "cd"
        : null;

    /// <summary>The barcodes of the releases of an album, for recognising a scan with no network. Only releases whose title,
    /// and artist when one is given, match are taken.</summary>
    public async Task<IReadOnlyList<AlbumCode>> AlbumCodesAsync(string artist, string album, CancellationToken ct = default)
    {
        var query = $"release:\"{Lucene(album)}\"" + (artist.Length > 0 ? $" AND artist:\"{Lucene(artist)}\"" : "");
        if (await MbAsync($"release?query={Esc(query)}&limit=100&fmt=json", ct) is not { } root)
            return [];
        var wanted = OwnedDisc.KeyOf(artist, album);
        return Items(root, "releases")
            .Where(r => Str(r, "title") is { } title && OwnedDisc.KeyOf(artist.Length > 0 ? ArtistCredit(r) : artist, title) == wanted)
            .Select(r => (Code: BarcodeDigits(Str(r, "barcode") ?? ""),
                Format: FormatOf(Items(r, "media").Select(m => Str(m, "format")).FirstOrDefault(f => !string.IsNullOrEmpty(f)))))
            .Where(r => r.Code is not null)
            .DistinctBy(r => (r.Code!.TrimStart('0'), r.Format))
            .Select(r => new AlbumCode(r.Code!, r.Format))
            .ToList();
    }
    /// <summary>The year the album first came out, whatever pressing is in hand. Null when unknown.</summary>
    public async Task<int?> FirstYearAsync(string releaseGroupId, CancellationToken ct = default) =>
        await MbAsync($"release-group/{Uri.EscapeDataString(releaseGroupId)}?fmt=json", ct) is { } group
        && Str(group, "first-release-date") is { Length: >= 4 } date && int.TryParse(date[..4], out var year) ? year : null;
}
