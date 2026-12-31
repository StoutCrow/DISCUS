using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Core;

/// <summary>A song on a real disc. Sides count from 0.</summary>
public sealed record DiscSong(Track Track, int Side);

/// <summary>Follows a disc on the user's own player by the clock, by the rules in docs/real-discs.md. It makes no sound. The
/// caller passes the time in. Not for use from several threads.</summary>
public sealed class DiscSession(IReadOnlyList<DiscSong> songs)
{
    /// <summary>A longer gap than this between two ticks means the PC slept.</summary>
    public static readonly TimeSpan Asleep = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Mistake = TimeSpan.FromSeconds(15);

    private Dictionary<int, ScrobbleTracker> _plays = [];
    private (int Song, ScrobbleTracker Play)? _pickedFrom;
    private TimeSpan _sincePick;

    public IReadOnlyList<DiscSong> Songs { get; private set; } = songs;

    /// <summary>The song under the needle, or the one to start next while <see cref="Waiting"/>.</summary>
    public int Index { get; private set; }
    public TimeSpan Position { get; private set; }
    public bool Running { get; private set; }

    /// <summary>Not started, or a side is over: a song has to be started.</summary>
    public bool Waiting { get; private set; } = true;

    /// <summary>The last side was played to its end.</summary>
    public bool Finished { get; private set; }

    public Track Song => Songs[Index].Track;
    public int Sides => Songs[^1].Side + 1;

    /// <summary>A play that has just counted; once for each play.</summary>
    public event Action<ScrobbleTracker>? Counted;

    /// <summary>A play paused or left: its time played is right as of now.</summary>
    public event Action<ScrobbleTracker>? Rested;

    /// <summary>The user hears the first note of this song.</summary>
    public void Start(int song, DateTimeOffset now)
    {
        var before = Waiting ? null : _plays.GetValueOrDefault(Index);
        if (before is null || song != Index)
        {
            Rest();
            var back = !Waiting && _pickedFrom is { } from && from.Song == song && _sincePick < Mistake ? from.Play : null;
            _plays = back is null ? [] : new() { [song] = back };
            _pickedFrom = before is null ? null : (Index, before);
            _sincePick = TimeSpan.Zero;
        }
        (Waiting, Finished, Running, Position) = (false, false, true, TimeSpan.Zero);
        Enter(song, now);
    }

    public void Hold()
    {
        if (!Running)
            return;
        Rest();
        Running = false;
    }

    public void Resume() => Running = !Waiting;

    /// <summary>Moves the place, over the edge of a song where needed but never off this side. Time played stays as it is.</summary>
    public void Shift(TimeSpan by, DateTimeOffset now)
    {
        if (Waiting)
            return;
        var to = Position + by;
        var song = Index;
        while (to < TimeSpan.Zero && song > 0 && SameSide(song - 1) && Songs[song - 1].Track.Duration > TimeSpan.Zero)
            to += Songs[--song].Track.Duration;
        while (Songs[song].Track.Duration is var length && length > TimeSpan.Zero && to >= length && song + 1 < Songs.Count && SameSide(song + 1))
        {
            to -= length;
            song++;
        }
        var last = Songs[song].Track.Duration;
        Position = to < TimeSpan.Zero ? TimeSpan.Zero : last > TimeSpan.Zero && to > last ? last : to;
        if (song == Index)
            return;
        Rest();
        Enter(song, now);
    }

    public bool HasNext => !Waiting && Index + 1 < Songs.Count && SameSide(Index + 1);

    /// <summary>The next song on this side starts now.</summary>
    public void Next(DateTimeOffset now)
    {
        if (!HasNext)
            return;
        Rest();
        (Position, Running) = (TimeSpan.Zero, true);
        Enter(Index + 1, now);
    }

    /// <summary>The side ran out here, for a disc whose sides are not known. The clock may already be a little way into the
    /// first song of the next side. False when there is nothing left for another side.</summary>
    public bool EndSide()
    {
        if (Waiting)
            return false;
        var length = Song.Duration;
        var early = Position < (length > TimeSpan.Zero ? length / 2 : TimeSpan.FromMinutes(1));
        var first = early && Index > 0 && SameSide(Index - 1) ? Index : Index + 1;
        Rest();
        if (first >= Songs.Count)
        {
            Over(Index);
            return false;
        }
        if (SameSide(first))
            Songs = Songs.Select((s, i) => i < first ? s : s with { Side = s.Side + 1 }).ToList();
        Over(first - 1);
        return true;
    }

    /// <summary>Time that has passed. False when it was too long to believe, and the disc is paused instead.</summary>
    public bool Tick(TimeSpan passed, DateTimeOffset now)
    {
        if (!Running || passed <= TimeSpan.Zero)
            return true;
        if (passed > Asleep)
        {
            Hold();
            return false;
        }
        _sincePick += passed;
        while (passed > TimeSpan.Zero && Running)
        {
            var length = Song.Duration;
            var step = length > TimeSpan.Zero && length - Position < passed ? length - Position : passed;
            var play = _plays[Index];
            if (step > TimeSpan.Zero && play.AddPlayed(step))
                Counted?.Invoke(play);
            Position += step;
            passed -= step;
            if (length <= TimeSpan.Zero || Position < length)
                continue;
            Rest();
            if (HasNext)
            {
                Position = TimeSpan.Zero;
                Enter(Index + 1, now - passed);
            }
            else
                Over(Index);
        }
        return true;
    }

    /// <summary>The side is over after this song; the next one waits to be started.</summary>
    private void Over(int last)
    {
        Finished = last + 1 >= Songs.Count;
        (Index, Position, Running, Waiting) = (Finished ? 0 : last + 1, TimeSpan.Zero, false, true);
    }

    private bool SameSide(int song) => Songs[song].Side == Songs[Index].Side;

    private void Enter(int song, DateTimeOffset now)
    {
        Index = song;
        if (!_plays.ContainsKey(song))
            _plays[song] = new ScrobbleTracker(Song, now);
    }

    private void Rest()
    {
        if (!Waiting && _plays.GetValueOrDefault(Index) is { } play)
            Rested?.Invoke(play);
    }
}

/// <summary>What is on a disc: its songs in order, with the sides when they are known.</summary>
public static class DiscSongs
{
    /// <param name="library">The album's songs in the library; may be empty.</param>
    /// <param name="pressing">The disc on MusicBrainz, or null.</param>
    /// <param name="sideStarts">Where the user said new sides start, for a disc whose pressing does not tell.</param>
    public static IReadOnlyList<DiscSong> Of(string artist, string album, IReadOnlyList<Track> library, Pressing? pressing,
        IReadOnlyList<int>? sideStarts = null)
    {
        var tracks = library;
        IReadOnlyList<int> sides = new int[library.Count];
        if (pressing is { Songs.Count: > 0 } p)
        {
            var left = library.ToList();
            var own = p.Songs.Select(s =>
            {
                var match = left.Find(t => ArtistAlbums.TitleKey(t.Title) == ArtistAlbums.TitleKey(s.Title));
                if (match is not null)
                    left.Remove(match);
                return match;
            }).ToList();
            // hardly a title in common: this is not the album in the library
            if (library.Count == 0 || own.Count(t => t is not null) * 2 >= Math.Min(library.Count, p.Songs.Count))
            {
                if (library.Count == p.Songs.Count)
                    for (var i = 0; i < own.Count; i++)
                        if (own[i] is null && left.Remove(library[i]))
                            own[i] = library[i];
                tracks = p.Songs.Select((s, i) => own[i] ?? NotInLibrary(s, artist, album, i)).ToList();
                sides = p.Songs.Select(s => s.Side).ToList();
            }
        }
        if (sideStarts is not null && sides.All(s => s == 0))
            sides = tracks.Select((_, i) => sideStarts.Count(start => start <= i)).ToList();
        return tracks.Select((t, i) => new DiscSong(t, sides[i])).ToList();
    }

    /// <summary>A local song whose file does not exist: the history then keeps no server id for it, and nothing tries to play it.</summary>
    private static Track NotInLibrary(PressedSong song, string artist, string album, int number)
    {
        var id = $"disc:{OwnedDisc.KeyOf(artist, album)}:{number}";
        return new Track
        {
            Id = id, PlaybackUri = id, Source = TrackSource.Local, Title = song.Title, Artist = song.Artist.Length > 0 ? song.Artist : artist,
            Album = album, AlbumArtist = artist, Duration = TimeSpan.FromSeconds(song.Seconds), Mbid = song.Mbid,
        };
    }

    public static bool InLibrary(Track track) => !track.Id.StartsWith("disc:", StringComparison.Ordinal);
}

/// <summary>Looked-up discs and the sides the user marked, in Disctop's own folder, so a disc is asked about once.</summary>
public sealed class DiscStore
{
    private static readonly TimeSpan AskAgain = TimeSpan.FromDays(30);

    public sealed record Kept(Pressing? Pressing, DateTime Asked, string? ReleaseId = null, List<int>? SideStarts = null, int Songs = 0);

    private readonly string _path;
    private readonly Dictionary<string, Kept> _discs;
    private readonly bool _unreadable;

    public DiscStore(string settingsDir)
    {
        _path = Path.Combine(settingsDir, "disc-songs.json");
        _discs = KeptJson.Read<Dictionary<string, Kept>>(_path, out _unreadable) ?? [];
    }

    private static string KeyOf(OwnedDisc disc) => $"{disc.Format}|{disc.Key}";

    public Pressing? Find(OwnedDisc disc) => _discs.GetValueOrDefault(KeyOf(disc))?.Pressing;

    /// <summary>Whether to ask MusicBrainz: never asked, found nothing a month ago, or the disc now has another release id.</summary>
    public bool ShouldAsk(OwnedDisc disc, DateTime now) => _discs.GetValueOrDefault(KeyOf(disc)) is not { } kept
        || kept.ReleaseId != disc.ReleaseId || (kept.Pressing is null && now - kept.Asked > AskAgain);

    public void Keep(OwnedDisc disc, Pressing? pressing, DateTime now)
    {
        var before = _discs.GetValueOrDefault(KeyOf(disc));
        _discs[KeyOf(disc)] = new Kept(pressing, now, disc.ReleaseId, before?.SideStarts, before?.Songs ?? 0);
        Save();
    }

    public IReadOnlyList<int>? SideStarts(OwnedDisc disc, int songs) =>
        _discs.GetValueOrDefault(KeyOf(disc)) is { SideStarts: { } starts } kept && kept.Songs == songs ? starts : null;

    /// <summary>Null forgets them.</summary>
    public void KeepSides(OwnedDisc disc, IReadOnlyList<DiscSong>? songs)
    {
        // never asked about stays that way: an old date with no answer is asked about again
        var kept = _discs.GetValueOrDefault(KeyOf(disc)) ?? new Kept(null, DateTime.MinValue, disc.ReleaseId);
        _discs[KeyOf(disc)] = kept with
        {
            SideStarts = songs is null ? null : Enumerable.Range(1, songs.Count - 1).Where(i => songs[i].Side != songs[i - 1].Side).ToList(),
            Songs = songs?.Count ?? 0,
        };
        Save();
    }

    private void Save()
    {
        if (!_unreadable)
            KeptJson.Write(_path, _discs);
    }
}
