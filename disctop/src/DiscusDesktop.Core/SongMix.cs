namespace DiscusDesktop.Core;

public sealed record MixPick(Track Track, string Why);

/// <summary>What a mix is made from. Everything but <see cref="Seeds"/> is optional: a signal that is missing is left out of
/// the score rather than counted against a song.</summary>
public sealed record MixRequest(IReadOnlyList<Track> Seeds)
{
    /// <summary>Songs the listener asked for less of.</summary>
    public IReadOnlyList<Track> Disliked { get; init; } = [];

    /// <summary>Songs that must not be picked (the one already playing, say), by <see cref="SongMix.SongKey"/>.</summary>
    public IReadOnlySet<string> Exclude { get; init; } = new HashSet<string>();

    /// <summary>Songs the server called similar, by <see cref="SongMix.SongKey"/>.</summary>
    public IReadOnlySet<string> Similar { get; init; } = new HashSet<string>();

    /// <summary>0 to 1: how often a song was played in the same sitting as the seeds.</summary>
    public Func<Track, double> PlayedWith { get; init; } = _ => 0;

    /// <summary>A <see cref="LibraryService.Weights"/> weight: disliked songs are never picked, liked and starred ones more often.</summary>
    public Func<Track, int> Taste { get; init; } = t => t.Starred ? LibraryService.Hearted : LibraryService.Plain;

    public Func<Track, bool> HeardToday { get; init; } = _ => false;
    public Func<Track, bool> HeardThisWeek { get; init; } = _ => false;

    /// <summary>How a song sounds, when it has been measured.</summary>
    public Func<Track, SoundTraits?> Sound { get; init; } = _ => null;

    public int Count { get; init; } = SongMix.Size;
}

/// <summary>Picks songs like the seeds. Pure: the caller gathers the candidates. A song qualifies by its genre, by being the
/// seeds' artist, because the server or the listening history ties it to them, or, when a genre tag is missing, because it
/// sounds very much alike; never by its year or by luck.</summary>
public static class SongMix
{
    public const int Size = 50;

    private const int ArtistCap = 4, SeedArtistCap = 6, Enough = 20; // under this many, the artist and genre limits loosen
    private const double CloseEnough = 0.3, SoundsAlike = 0.8, SoundsSame = 0.85;

    /// <summary>The same song whichever copy or album it is filed under.</summary>
    public static string SongKey(Track t)
    {
        var title = UnifiedLibrary.Normalize(t.Title);
        return title.Length == 0 ? t.Id : UnifiedLibrary.Normalize(t.Artist) + "|" + title;
    }

    /// <summary>The words of a genre, so "Indie Rock" and "Alt. Rock" are half alike and "Hip-Hop" is one word.</summary>
    public static IReadOnlySet<string> GenreWords(string? genre) =>
        (genre ?? "").Split([' ', '/', ';', ',', '|'], StringSplitOptions.RemoveEmptyEntries)
            .Select(UnifiedLibrary.Normalize).Where(w => w.Length > 0 && w != "music").ToHashSet();

    private sealed record Profile(string Artist, IReadOnlySet<string> Genre, int Year, SoundTraits? Sound);

    private static Profile Of(Track t, MixRequest request) =>
        new(UnifiedLibrary.Normalize(t.Artist), GenreWords(t.Genre), t.Year, request.Sound(t));

    /// <summary>0 to 1 by genre words; null when either song has none, so that nothing matches nothing.</summary>
    private static double? GenreLikeness(Profile a, Profile b)
    {
        if (a.Genre.Count == 0 || b.Genre.Count == 0)
            return null;
        var shared = a.Genre.Count(b.Genre.Contains);
        return (double)shared / (a.Genre.Count + b.Genre.Count - shared);
    }

    private sealed record Scored(Track Track, string Artist, double Score, string Why);

    public static IReadOnlyList<MixPick> Build(MixRequest request, IEnumerable<Track> candidates, Random rng)
    {
        var all = candidates.ToList();
        var seeds = request.Seeds.Select(t => WithGenre(t, Of(t, request), all)).ToList();
        if (seeds.Count == 0)
            return [];
        var disliked = request.Disliked.Select(t => Of(t, request)).ToList();
        var seedArtists = seeds.Select(s => s.Artist).Where(a => a.Length > 0).ToHashSet();
        var seen = new HashSet<string>(request.Exclude);
        foreach (var t in request.Disliked)
            seen.Add(SongKey(t));

        var scored = new List<Scored>();
        var byEarOnly = new List<Scored>(); // another genre, but sounds very much alike: only to fill out a short mix
        foreach (var track in all) // the first copy of a song wins: callers put the server's first
        {
            var key = SongKey(track);
            if (!seen.Add(key) || request.Taste(track) == LibraryService.Never)
                continue;
            var p = Of(track, request);
            if (Score(track, key, seeds, seedArtists, request) is not { } s)
            {
                if (p.Sound is { } heard && seeds.Any(x => x.Sound is not null && heard.LikenessTo(x.Sound) >= SoundsSame))
                    byEarOnly.Add(new Scored(track, p.Artist, rng.NextDouble(), "Sounds alike"));
                continue;
            }
            var score = s.Score + rng.NextDouble() * 0.25;
            if (disliked.Count > 0)
                score -= disliked.Max(d => (p.Artist.Length > 0 && d.Artist == p.Artist ? 0.8 : 0) + 0.5 * (GenreLikeness(p, d) ?? 0));
            scored.Add(new Scored(track, p.Artist, score, s.Why));
        }
        var picks = new List<MixPick>();
        var left = scored.OrderByDescending(s => s.Score).ToList();
        var enough = Math.Min(Enough, request.Count);
        var taken = new Dictionary<string, int>();
        var recent = new List<string>();
        Order(picks, left, recent, taken, seedArtists, request.Count, capped: true);
        Order(picks, left, recent, taken, seedArtists, enough, capped: false); // more by the same artists beats a stub
        if (disliked.Count == 0)
            Order(picks, byEarOnly.OrderByDescending(s => s.Score).ToList(), recent, taken, seedArtists, enough, capped: true);
        return Spaced(picks);
    }

    /// <summary>The same songs, with an artist's songs moved apart where the list has others to put between them.</summary>
    private static IReadOnlyList<MixPick> Spaced(List<MixPick> picks)
    {
        var left = picks.Select(p => (Pick: p, Artist: UnifiedLibrary.Normalize(p.Track.Artist))).ToList();
        var spaced = new List<MixPick>();
        var last = "";
        while (left.Count > 0)
        {
            // the artist with the most songs still to place goes first, so they do not pile up at the end
            var crowded = left.Where(x => x.Artist.Length > 0).GroupBy(x => x.Artist).FirstOrDefault(g => g.Count() * 2 > left.Count)?.Key;
            var i = crowded is not null && crowded != last
                ? left.FindIndex(x => x.Artist == crowded)
                : left.FindIndex(x => x.Artist.Length == 0 || x.Artist != last);
            i = Math.Max(i, 0);
            spaced.Add(left[i].Pick);
            last = left[i].Artist;
            left.RemoveAt(i);
        }
        return spaced;
    }

    /// <summary>A seed with no genre tag borrows the words of the same album's songs, or else the same artist's.</summary>
    private static Profile WithGenre(Track seed, Profile p, List<Track> all)
    {
        if (p.Genre.Count > 0 || p.Artist.Length == 0)
            return p;
        var theirs = all.Where(t => !string.IsNullOrWhiteSpace(t.Genre) && UnifiedLibrary.Normalize(t.Artist) == p.Artist).ToList();
        var album = UnifiedLibrary.Normalize(seed.Album);
        var same = theirs.Where(t => album.Length > 0 && UnifiedLibrary.Normalize(t.Album) == album).ToList();
        var from = (same.Count > 0 ? same : theirs).GroupBy(t => t.Genre!).OrderByDescending(g => g.Count()).FirstOrDefault();
        return from is null ? p : p with { Genre = GenreWords(from.Key) };
    }

    private static (double Score, string Why)? Score(Track track, string key, List<Profile> seeds, HashSet<string> seedArtists, MixRequest request)
    {
        var p = Of(track, request);
        // the nearest few seeds, not their average: an averaged playlist of two kinds of music resembles neither
        var near = seeds.Select(s => (Seed: s, Genre: GenreLikeness(p, s))).OrderByDescending(x => x.Genre ?? 0).Take(3).ToList();
        var genre = near.Average(x => x.Genre ?? 0); // ranks
        var closest = near[0].Genre ?? 0; // decides: one seed of this kind is enough
        double? sound = p.Sound is { } heard && seeds.Any(s => s.Sound is not null)
            ? seeds.Where(s => s.Sound is not null).Select(s => heard.LikenessTo(s.Sound!)).OrderByDescending(v => v).Take(3).Average()
            : null;
        // sound alone lets a song in only where the tags cannot say: two known genres that differ stay apart
        var byEar = sound >= SoundsSame && near.Any(x => x.Genre is null);
        var sameArtist = seedArtists.Contains(p.Artist);
        var similar = request.Similar.Contains(key);
        var together = Math.Clamp(request.PlayedWith(track), 0, 1);
        if (closest < CloseEnough && !sameArtist && !similar && together <= 0 && !byEar)
            return null;

        var years = seeds.Where(s => s.Year > 0).ToList();
        var yearGap = p.Year > 0 && years.Count > 0 ? years.Min(s => Math.Abs(s.Year - p.Year)) : (int?)null;
        var score = 2 * genre + (yearGap is { } gap ? 0.4 * (1 - Math.Min(gap, 20) / 20.0) : 0)
                    + (sameArtist ? 0.5 : 0) + (similar ? 0.8 : 0) + (sound is { } alike ? 2 * (alike - 0.6) : 0) + 0.6 * together
                    + request.Taste(track) switch { LibraryService.Hearted => 0.5, LibraryService.Liked => 0.25, _ => 0 };
        if (request.HeardToday(track))
            score -= 1;
        else if (request.HeardThisWeek(track))
            score -= 0.3;

        var why = new List<string>();
        if (sameArtist)
            why.Add("same artist");
        if (similar)
            why.Add("similar on the server");
        if (together > 0)
            why.Add("played together");
        if (closest >= 0.99 && !string.IsNullOrEmpty(track.Genre))
            why.Add($"also {track.Genre}");
        else if (closest >= CloseEnough)
            why.Add($"close genre, {track.Genre}");
        if (sound >= SoundsAlike)
            why.Add("sounds alike");
        if (yearGap <= 2)
            why.Add($"from {track.Year}");
        var text = string.Join(" · ", why.Take(2));
        return (score, text.Length == 0 ? "" : char.ToUpper(text[0]) + text[1..]);
    }

    /// <summary>Adds the best of what is left until there are <paramref name="count"/>, with no artist twice in three songs
    /// where there is a choice, and (when capped) no artist taking over.</summary>
    private static void Order(List<MixPick> picks, List<Scored> left, List<string> recent, Dictionary<string, int> taken,
        HashSet<string> seedArtists, int count, bool capped)
    {
        bool Room(Scored s) => !capped || s.Artist.Length == 0
            || taken.GetValueOrDefault(s.Artist) < (seedArtists.Contains(s.Artist) ? SeedArtistCap : ArtistCap);
        while (picks.Count < count)
        {
            var i = left.FindIndex(s => Room(s) && (s.Artist.Length == 0 || !recent.Contains(s.Artist)));
            if (i < 0)
                i = left.FindIndex(s => Room(s) && (recent.Count == 0 || recent[^1] != s.Artist));
            if (i < 0)
                i = left.FindIndex(Room);
            if (i < 0)
                break;
            var next = left[i];
            left.RemoveAt(i);
            picks.Add(new MixPick(next.Track, next.Why));
            taken[next.Artist] = taken.GetValueOrDefault(next.Artist) + 1;
            recent.Add(next.Artist);
            if (recent.Count > 2)
                recent.RemoveAt(0);
        }
    }
}
