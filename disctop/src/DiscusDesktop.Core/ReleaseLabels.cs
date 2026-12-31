using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>The labels of songs and albums: what sort of release (Album, EP, Single, Live, Compilation, Soundtrack...) and which version
/// (Remaster, Remix, Live, Deluxe...). A release type comes from the file's or the server's own tag first, then from the words in the name,
/// then from how many songs the release has by its tag. How many of them are in the library says nothing: most albums there are not whole.
/// What none of these tell has no label, and "Original" is only for what calls itself that.</summary>
public static partial class ReleaseLabels
{
    private const string Join = " \u00B7 ";

    private static readonly (Regex Words, string Label)[] SongVersions =
    [
        (new(@"\bremaster(ed|ing)?\b", Loose), "Remaster"),
        (new(@"^original$|\boriginal( \w+)? (mix|version|master|recording|release|pressing)\b", Loose), "Original"),
        (new(@"\blive\b(?! your)|\bin concert\b|\bunplugged\b", Loose), "Live"),
        (new(@"\bacoustic\b", Loose), "Acoustic"),
        (new(@"\bdemos?\b|\brough mix\b|\bearly take\b", Loose), "Demo"),
        (new(@"\binstrumentals?\b", Loose), "Instrumental"),
        (new(@"\bkaraoke\b", Loose), "Karaoke"),
        (new(@"\bcover\b", Loose), "Cover"),
        (new(@"\bradio (edit|mix|version)\b", Loose), "Radio edit"),
        (new(@"\bsingle (edit|mix|version)\b", Loose), "Single version"),
        (new(@"\bextended\b|\bfull length\b", Loose), "Extended"),
        (new(@"\bre-?record(ed|ing)\b|\btaylor.s version\b", Loose), "Re-recorded"),
        (new(@"\bsped[ -]?up\b|\bnightcore\b", Loose), "Sped up"),
        (new(@"\bslowed\b", Loose), "Slowed"),
        (new(@"\blo-?fi\b", Loose), "Lo-fi"),
        (new(@"\b(vinyl|lp)[ _-]?rip\b|\bneedle ?drop\b", Loose), "Vinyl rip"),
        (new(@"\bmono\b", Loose), "Mono"),
        (new(@"\bremix(ed|es)?\b|\brework\b|\bmashup\b|(?<!\b(original|stereo|mono|radio|single|rough|extended)( \w+)? )\bmix\b", Loose), "Remix"),
    ];

    private static readonly (Regex Words, string Label)[] AlbumEditions =
    [
        (new(@"\bremaster(ed|ing)?\b", Loose), "Remaster"),
        (new(@"\bdeluxe\b", Loose), "Deluxe"),
        (new(@"\bexpanded\b", Loose), "Expanded"),
        (new(@"\banniversary\b", Loose), "Anniversary"),
        (new(@"\bbonus\b", Loose), "Bonus tracks"),
        (new(@"\breissue\b", Loose), "Reissue"),
        (new(@"\b(special|limited|collector.?s) edition\b", Loose), "Special edition"),
        (new(@"\bre-?recorded\b|\btaylor.s version\b", Loose), "Re-recorded"),
        (new(@"\b(vinyl|lp)[ _-]?rip\b", Loose), "Vinyl rip"),
    ];

    private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"[\(\[]([^\(\)\[\]]+)[\)\]]")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"\s+[-\u2013\u2014]\s+")]
    private static partial Regex Dash();

    [GeneratedRegex(@"^\s*(feat|ft|featuring|with|from|prod)\b", Loose)]
    private static partial Regex Credit();

    [GeneratedRegex(@"\bsoundtrack\b|\bOST\b|\boriginal score\b|\bmotion picture\b", Loose)]
    private static partial Regex Soundtrack();

    [GeneratedRegex(@"\b(greatest hits|the hits|best of|anthology|compilation|the essential|the collection|complete singles)\b|\bhits$", Loose)]
    private static partial Regex Compilation();

    [GeneratedRegex(@"\blive (at|from)\b|\bunplugged\b|\bin concert\b", Loose)]
    private static partial Regex LiveName();

    [GeneratedRegex(@"\bremixes$|\bthe remixes\b", Loose)]
    private static partial Regex RemixName();

    [GeneratedRegex(@"\bE\.?P\.?$|[\(\[]E\.?P\.?[\)\]]", RegexOptions.CultureInvariant)]
    private static partial Regex EpName();

    /// <summary>What stands in brackets or after a dash, where names say which version they are. The name itself is left out:
    /// "Live in the Moment" is not a live recording.</summary>
    private static List<string> Qualifiers(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return [];
        var parts = Bracketed().Matches(name).Select(m => m.Groups[1].Value).ToList();
        parts.AddRange(Dash().Split(Bracketed().Replace(name, " ").Trim()).Skip(1));
        return parts.Select(p => p.Trim()).Where(p => p.Length > 0 && !Credit().IsMatch(p)).ToList();
    }

    /// <summary>Which version of the song the title says it is; empty when it says nothing.</summary>
    public static IReadOnlyList<string> Versions(string? title)
    {
        var parts = Qualifiers(title);
        var found = SongVersions.Where(v => parts.Any(v.Words.IsMatch)).Select(v => v.Label).ToList();
        if (found.Count == 0 && parts.Any(p => Regex.IsMatch(p, @"\bversion\b|\balternat(e|ive)\b|\btake \d+\b", Loose) && !Regex.IsMatch(p, @"\b(album|explicit|clean) version\b", Loose)))
            found.Add("Alternate version");
        return found;
    }

    /// <summary>What sort of release it is and its edition.</summary>
    /// <param name="type">The release-type tag: "Album", "Single", "Album, Live" and the like.</param>
    /// <param name="total">Songs on the whole release; 0 when not known.</param>
    /// <param name="length">How long the songs known to be on it are together.</param>
    public static ReleaseLook Release(string? name, string? type = null, int total = 0, TimeSpan length = default)
    {
        name = (name ?? "").Trim();
        var tokens = (type ?? "").ToLowerInvariant().Split([',', ';', '/', '+', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parts = Qualifiers(name);

        ReleaseKind? size = tokens.Contains("single") ? ReleaseKind.Single
            : tokens.Contains("ep") ? ReleaseKind.EP
            : tokens.Contains("album") || tokens.Contains("lp") ? ReleaseKind.Album
            : EpName().IsMatch(name) ? ReleaseKind.EP
            : parts.Any(p => p.Equals("single", StringComparison.OrdinalIgnoreCase)) ? ReleaseKind.Single
            : total <= 0 ? null
            : total >= 7 || length >= TimeSpan.FromMinutes(30) ? ReleaseKind.Album
            : total <= 2 ? ReleaseKind.Single : ReleaseKind.EP;

        ReleaseKind? sort = tokens.Contains("live") || LiveName().IsMatch(name) || parts.Any(p => Regex.IsMatch(p, @"\blive\b(?! your)", Loose)) ? ReleaseKind.Live
            : tokens.Contains("soundtrack") || Soundtrack().IsMatch(name) ? ReleaseKind.Soundtrack
            : tokens.Contains("compilation") || Compilation().IsMatch(name) ? ReleaseKind.Compilation
            : tokens.Contains("remix") || RemixName().IsMatch(name) || parts.Any(p => Regex.IsMatch(p, @"\bremix(ed|es)?\b", Loose)) ? ReleaseKind.Remix
            : tokens.Contains("demo") || parts.Any(p => Regex.IsMatch(p, @"\bdemos?\b", Loose)) || Regex.IsMatch(name, @"\bdemos$", Loose) ? ReleaseKind.Demo
            : tokens.Contains("mixtape") || tokens.Contains("dj-mix") ? ReleaseKind.Mixtape
            : null;

        var labels = new List<string>();
        if (size is { } s && (sort is null || s != ReleaseKind.Album)) // a compilation is an album: saying so twice helps nobody
            labels.Add(ReleaseClassifier.Badge(s));
        if (sort is { } t)
            labels.Add(ReleaseClassifier.Badge(t));
        labels.AddRange(AlbumEditions.Where(e => parts.Any(e.Words.IsMatch)).Select(e => e.Label));
        // a live single is a single when the list is filtered; a live album is live
        var kind = size is ReleaseKind.EP or ReleaseKind.Single ? size.Value : sort ?? size ?? ReleaseKind.Unknown;
        return new(kind, labels);
    }

    /// <summary>A song's labels: the release it is on, then which version it is. A song on a remastered album is remastered.</summary>
    public static IReadOnlyList<string> Song(string? title, ReleaseLook release)
    {
        var versions = Versions(title);
        return [.. release.Labels.Where(l => l == "Remaster" || AlbumEditions.All(e => e.Label != l)).Concat(versions).Distinct()];
    }

    public static string Text(IEnumerable<string> labels) => string.Join(Join, labels);
}

/// <summary>What <see cref="ReleaseLabels"/> could tell about a release.</summary>
public sealed record ReleaseLook(ReleaseKind Kind, IReadOnlyList<string> Labels)
{
    public static ReleaseLook None { get; } = new(ReleaseKind.Unknown, []);
}
