using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>Where a custom transition leaves the first song and enters the second.</summary>
/// <param name="Speed">How fast the first song plays during the overlap, at the same pitch, so that its beat keeps time with the second.</param>
public readonly record struct Cue(TimeSpan OutAt, TimeSpan InAt, double Speed = 1)
{
    /// <summary>How far past the out point a transition may still start; later than that it is skipped.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);
}

/// <summary>How the volume changes across a transition overlap.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FadeCurve { Smooth, Linear, Sharp }

/// <summary>A transition the listener made between two songs. Times are in seconds; a length of 0 is a cut.
/// <see cref="Always"/> is about shuffle only: the second song then always follows the first there, otherwise now and then.</summary>
public sealed record Transition(QueueStore.Entry From, QueueStore.Entry To, double OutAt, double InAt, double Length, bool Always, FadeCurve Curve = FadeCurve.Smooth)
{
    [JsonIgnore]
    public Cue Cue => new(TimeSpan.FromSeconds(OutAt), TimeSpan.FromSeconds(InAt));
    [JsonIgnore]
    public TimeSpan Fade => TimeSpan.FromSeconds(Length);
}

/// <summary>Which part of a transition is held: the second song, its left edge, or the first song's right edge.</summary>
public enum SplicePart { Second, SecondStart, FirstEnd }

/// <summary>The three numbers of a transition while it is being dragged into place, in seconds.</summary>
public readonly record struct Splice(double OutAt, double InAt, double Length)
{
    public const double Longest = 30;

    /// <summary>These values with <paramref name="part"/> pulled <paramref name="by"/> seconds. The overlap never exceeds
    /// <see cref="Longest"/> or what is left of either song.</summary>
    public Splice Dragged(SplicePart part, double by, double firstSeconds, double secondSeconds)
    {
        static double Tenth(double v) => Math.Round(v, 1);
        double Overlap(double length, double outAt, double inAt) =>
            Tenth(Math.Clamp(length, 0, Math.Max(0, Math.Min(Longest, Math.Min(firstSeconds - outAt, secondSeconds - inAt)))));
        switch (part)
        {
            case SplicePart.FirstEnd:
                return this with { Length = Overlap(Length + by, OutAt, InAt) };
            case SplicePart.Second: // the first song's end stays, so sliding the second changes the overlap
                var outAt = Tenth(Math.Clamp(OutAt + by, 0, Math.Max(0, firstSeconds)));
                return new(outAt, InAt, Overlap(OutAt + Length - outAt, outAt, InAt));
            default: // trimming: the sound of the second song stays where it was
                var maxBy = Math.Max(0, Math.Min(secondSeconds - InAt, firstSeconds - OutAt));
                by = Math.Clamp(by, Math.Min(Math.Max(-InAt, -OutAt), maxBy), maxBy);
                var (o, i) = (Tenth(OutAt + by), Tenth(InAt + by));
                return new(o, i, Overlap(Length - by, o, i));
        }
    }
}

/// <summary>The transitions, in their own JSON file. They point to songs the way the play history does; no music file and no
/// server login is written.</summary>
public sealed class TransitionStore
{
    private const string UnreadableMessage = "The saved transitions could not be read, so they were left as they are. Restart Disctop and try again.";

    /// <summary>How often shuffle puts a "sometimes" pair together.</summary>
    public const double SometimesChance = 1.0 / 3;

    private static double SafeTime(double v) => double.IsFinite(v) && v >= 0 ? v : 0;

    private readonly string _path;
    private readonly List<Transition> _items = [];
    private SongGroups _songs = new();
    private List<(int From, int To, Transition Item)> _index = [];
    private readonly bool _unreadable; // the file is there but could not be read: never write over it

    public TransitionStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _items = (JsonSerializer.Deserialize<List<Transition>>(File.ReadAllText(path)) ?? [])
                    .Where(t => t is { From: not null, To: not null })
                    .Select(t => t with
                    {
                        OutAt = SafeTime(t.OutAt),
                        InAt = SafeTime(t.InAt),
                        Length = SafeTime(t.Length),
                        Curve = Enum.IsDefined(t.Curve) ? t.Curve : FadeCurve.Smooth,
                    })
                    .ToList();
        }
        catch (JsonException)
        {
            try { File.Copy(path, path + ".bad", true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _unreadable = true; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unreadable = true;
        }
        Reindex();
    }

    public IReadOnlyList<Transition> Items => _items;

    /// <summary>False when the file is there but could not be read: <see cref="Items"/> is then not all there is.</summary>
    public bool Readable => !_unreadable;

    /// <summary>Raised after a change was written.</summary>
    public event Action? Saved;

    /// <summary>A song that shuffle has to add to the queue because it "always" follows; null leaves it out.</summary>
    public Func<QueueStore.Entry, Track?> Resolve { get; set; } = e => e.ToTrack();

    private void Reindex()
    {
        _songs = new SongGroups();
        _index = _items.Select(t => (_songs.Add(t.From), _songs.Add(t.To), t)).ToList();
    }

    /// <summary>Which of the songs the transitions know this is; null for none.</summary>
    public int? Number(Track t) => _songs.Number(QueueStore.Entry.From(t));

    public int? Number(QueueStore.Entry e) => _songs.Number(e);

    /// <summary>The transition made from <paramref name="from"/> into <paramref name="to"/>.</summary>
    public Transition? Find(Track from, Track to) =>
        _items.Count > 0 && Number(from) is { } a && Number(to) is { } b
            ? _index.FirstOrDefault(x => x.From == a && x.To == b).Item : null;

    /// <summary>The song shuffle should put after <paramref name="from"/>: the "always" one, or now and then one of the others.</summary>
    public Transition? Follower(Track from, Random random)
    {
        if (_items.Count == 0 || Number(from) is not { } a)
            return null;
        var mine = _index.Where(x => x.From == a && x.To != a).Select(x => x.Item).ToList();
        if (mine.FirstOrDefault(t => t.Always) is { } always)
            return always;
        return mine.Count > 0 && random.NextDouble() < SometimesChance ? mine[random.Next(mine.Count)] : null;
    }

    /// <summary>True when <paramref name="song"/> is the song an entry points to.</summary>
    public static bool Is(Track song, QueueStore.Entry entry)
    {
        var songs = new SongGroups();
        songs.Add(entry);
        return songs.Has(QueueStore.Entry.From(song));
    }

    /// <summary>Adds or replaces the transition for this pair. A song has one "always" follower: the newest wins.
    /// Returns what went wrong, or null.</summary>
    public string? Put(Transition item)
    {
        if (_unreadable)
            return UnreadableMessage;
        if (!double.IsFinite(item.OutAt) || !double.IsFinite(item.InAt) || !double.IsFinite(item.Length))
            return "The transition times are not valid.";
        item = item with
        {
            OutAt = Math.Max(0, item.OutAt),
            InAt = Math.Max(0, item.InAt),
            Length = Math.Max(0, item.Length),
            Curve = Enum.IsDefined(item.Curve) ? item.Curve : FadeCurve.Smooth,
        };
        var (from, to) = (item.From.ToTrack(), item.To.ToTrack());
        if (Find(from, to) is { } old)
            _items.Remove(old);
        if (item.Always)
            for (var i = 0; i < _items.Count; i++)
                if (_items[i].Always && Is(from, _items[i].From))
                    _items[i] = _items[i] with { Always = false };
        _items.Add(item);
        Reindex();
        return Save();
    }

    public string? Remove(Transition item)
    {
        if (_unreadable)
            return UnreadableMessage;
        _items.Remove(item);
        Reindex();
        return Save();
    }

    private string? Save()
    {
        if (_unreadable)
            return UnreadableMessage;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(_items));
            File.Move(_path + ".new", _path, true);
            Saved?.Invoke();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not save the transition: {ex.Message}";
        }
    }
}
