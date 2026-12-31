namespace DiscusDesktop.Core;

/// <summary>Where the listener wants the mood to go.</summary>
public enum DjAim { CalmDown, Keep, BuildUp }

public sealed record DjPick(Track Track, string Why);

/// <summary>Puts songs in an order that mixes well: each one follows the last by tempo, key and mood. Which songs are in
/// question (the same kind of music, no disliked ones) is <see cref="SongMix"/>'s work.</summary>
public sealed class AutoDj(Random rng)
{
    /// <summary>The tempo a song can be moved by without it sounding wrong, and the gap at which tempos stop counting as near.</summary>
    public const double Stretch = 0.06, Near = 0.08;

    private const double Step = 0.05; // how far each song moves the mood when it is to rise or fall

    private readonly List<string> _artists = []; // of the last few songs
    private double? _mood;
    private DjAim _aim = DjAim.Keep;

    public DjAim Aim
    {
        get => _aim;
        set
        {
            _aim = value;
            _mood = null; // from the song that is on
        }
    }

    /// <summary>The song the listener's own transitions put after this one, if any.</summary>
    public Func<Track, Track?> Follower { get; init; } = _ => null;

    /// <summary>Up to <paramref name="count"/> songs to play after <paramref name="from"/>, in order. The pool is in order
    /// of how close each song's kind of music is.</summary>
    public IReadOnlyList<DjPick> Choose(Track from, IReadOnlyList<MixPick> pool, Func<Track, DjSound?> sound, int count)
    {
        if (count <= 0)
            return [];
        var pickedKeys = new HashSet<string>([SongMix.SongKey(from)]);
        var left = pool.Select((p, i) => (Pick: p, Closeness: 1 - (double)i / pool.Count))
            .Where(x => !pickedKeys.Contains(SongMix.SongKey(x.Pick.Track))).ToList();
        var picks = new List<DjPick>();
        var last = from;
        Heard(last);
        while (picks.Count < count)
        {
            var before = sound(last);
            _mood ??= before?.Energy;
            if (Follower(last) is { } mine && pickedKeys.Add(SongMix.SongKey(mine)))
            {
                left.RemoveAll(x => SongMix.SongKey(x.Pick.Track) == SongMix.SongKey(mine));
                picks.Add(new DjPick(mine, "Your transition"));
                last = mine;
            }
            else if (left.Count > 0)
            {
                var target = _mood is { } mood ? Math.Clamp(mood + _aim switch { DjAim.BuildUp => Step, DjAim.CalmDown => -Step, _ => 0 }, 0, 1) : (double?)null;
                var best = left.MaxBy(x => Score(before, x.Pick.Track, sound(x.Pick.Track), target) + x.Closeness);
                var key = SongMix.SongKey(best.Pick.Track);
                pickedKeys.Add(key);
                left.RemoveAll(x => SongMix.SongKey(x.Pick.Track) == key);
                picks.Add(new DjPick(best.Pick.Track, Why(before, sound(best.Pick.Track), best.Pick.Why)));
                last = best.Pick.Track;
                if (_aim != DjAim.Keep)
                    _mood = target;
            }
            else
                break;
            Heard(last);
        }
        return picks;
    }

    private void Heard(Track t)
    {
        var artist = UnifiedLibrary.Normalize(t.Artist);
        if (artist.Length == 0 || (_artists.Count > 0 && _artists[^1] == artist))
            return; // empty artist does not evict real ones, and the song that was on stays once
        _artists.Add(artist);
        if (_artists.Count > 3)
            _artists.RemoveAt(0);
    }

    private double Score(DjSound? before, Track track, DjSound? sound, double? mood)
    {
        var score = rng.NextDouble() * 0.2;
        score += 2 * (TempoRatio(before, sound) is { } ratio ? 1 - Math.Min(Math.Max(0, Math.Abs(ratio - 1) - 0.01) / Near, 1) : 0.3);
        score += 1.3 * DjSound.Fit(before?.Key ?? -1, sound?.Key ?? -1) switch
        {
            KeyFit.Same => 1, KeyFit.Close => 0.9, KeyFit.Unknown => 0.3, _ => 0,
        };
        score += 1.6 * (sound is not null && mood is { } target ? 1 - Math.Min(Math.Abs(sound.Energy - target) / 0.25, 1) : 0.3);
        var artist = UnifiedLibrary.Normalize(track.Artist);
        if (artist.Length > 0 && _artists.Contains(artist))
            score -= artist == _artists[^1] ? 2.5 : 0.8;
        return score;
    }

    /// <summary>How much faster the first song has to go to keep time with the second, half and double time counting as the
    /// same; null when either has no steady beat.</summary>
    internal static double? TempoRatio(DjSound? from, DjSound? to)
    {
        if (from is null || to is null)
            return null;
        var a = from.OutBpm > 0 ? from.OutBpm : from.HasBeat ? from.Bpm : 0;
        var b = to.InBpm > 0 ? to.InBpm : to.HasBeat ? to.Bpm : 0;
        return a <= 0 || b <= 0 ? null : new[] { b / a / 2, b / a, b / a * 2 }.MinBy(r => Math.Abs(Math.Log2(r)));
    }

    private static string Why(DjSound? before, DjSound? sound, string kind)
    {
        var why = new List<string>();
        if (sound is null)
            why.Add("Tempo and key not known yet");
        else
        {
            if (DjSound.Fit(before?.Key ?? -1, sound.Key) is var fit and (KeyFit.Same or KeyFit.Close))
                why.Add(fit == KeyFit.Same ? "Same key" : "Matching key");
            if (TempoRatio(before, sound) is { } ratio && Math.Abs(ratio - 1) <= Near)
            {
                var gap = (int)Math.Round((ratio - 1) * (before!.OutBpm > 0 ? before.OutBpm : before.Bpm));
                why.Add(gap == 0 ? "Same tempo" : $"{Math.Abs(gap)} BPM {(gap > 0 ? "faster" : "slower")}");
            }
            if (before is not null && Math.Abs(sound.Energy - before.Energy) is > 0.08 and < 1 && why.Count < 2)
                why.Add(sound.Energy > before.Energy ? "Livelier" : "Calmer");
        }
        if (kind.Length > 0)
            why.Add(kind.Split(" \u00B7 ")[0]);
        return string.Join(" \u00B7 ", why);
    }
}

/// <summary>How one song goes into the next when the listener has made no transition for the two.</summary>
/// <param name="Beats">How many beats the songs share, on the beat; 0 for a plain fade.</param>
public readonly record struct DjBlend(Cue Cue, TimeSpan Fade, int Beats)
{
    private const double Longest = 12.5, Usual = 5;

    /// <param name="fadeSeconds">The crossfade in Settings, for songs that cannot be put beat on beat; 0 for the usual length.</param>
    public static DjBlend Plan(DjSound? from, DjSound? to, TimeSpan fromLength, TimeSpan toLength, int fadeSeconds)
    {
        var (end, start) = (from?.End ?? fromLength.TotalSeconds, to?.Start ?? 0);
        var room = Math.Min(end, (to?.End ?? toLength.TotalSeconds) - start) / 4;
        if (from is { OutBpm: > 0 } && to is { InBpm: > 0 } && AutoDj.TempoRatio(from, to) is { } speed && Math.Abs(speed - 1) <= AutoDj.Stretch)
        {
            // counted at the first song's own beat, so that half time still gives a blend of the usual length
            var beat = 60 / from.OutBpm / speed;
            foreach (var beats in new[] { 32, 16, 8 })
            {
                var length = beats * beat;
                if (length > (beats == 32 ? 9 : Longest) || length > room)
                    continue;
                // the last beat of the first song that leaves room for the overlap before its sound ends
                var own = 60 / from.OutBpm;
                var back = Math.Ceiling((from.OutBeat - (end - length * speed)) / own - 1e-6);
                return new(new Cue(TimeSpan.FromSeconds(from.OutBeat - back * own), TimeSpan.FromSeconds(to.InBeat), speed),
                    TimeSpan.FromSeconds(length), beats);
            }
        }
        var fade = Math.Max(0, Math.Min(fadeSeconds > 0 ? fadeSeconds : Usual, room));
        return new(new Cue(TimeSpan.FromSeconds(Math.Max(0, end - fade)), TimeSpan.FromSeconds(start)), TimeSpan.FromSeconds(fade), 0);
    }

    public string Text => Beats > 0 ? "Comes in on the beat" : Fade > TimeSpan.Zero ? $"Fades in over {Fade.TotalSeconds:0} s" : "";
}
