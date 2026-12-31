namespace DiscusDesktop.Core;

/// <summary>Plays one audio source (URL or file path) at a time.</summary>
public interface IAudioPlayer : IDisposable
{
    /// <summary>Opens and starts <paramref name="uri"/>; opening a stream happens off the calling thread.
    /// Returns false when a later call replaced this one before it started.</summary>
    /// <param name="gain">Linear ReplayGain factor for this track (1 = unchanged).</param>
    Task<bool> PlayAsync(string uri, float gain = 1f);

    /// <summary>Opens the track that follows the current one so it can start with no gap (or overlapped by <paramref name="fade"/>).
    /// Null clears it. A later PlayAsync or Stop drops it. With a <paramref name="cue"/> (a custom transition) it starts
    /// at the cue's in point, when the current track reaches the out point.</summary>
    Task PreloadAsync(string? uri, float gain, TimeSpan fade, Cue? cue = null);

    /// <summary>Changes the ReplayGain factor of the track that is playing now (a settings change applies at once).</summary>
    void SetCurrentGain(float gain);

    /// <summary>Raised when playback moved on by itself to the preloaded uri.</summary>
    event Action<string>? Advanced;

    /// <summary>Raised when the current track ends with nothing preloaded, or fails (not on Stop or when replaced by Play).</summary>
    event Action? Ended;

    /// <summary>0..1 multiplier on top of Volume, used by the sleep timer to fade out.</summary>
    float FadeLevel { get; set; }
    void Pause();
    void Resume();
    void Stop();
    void Seek(TimeSpan position);
    TimeSpan Position { get; }
    TimeSpan Duration { get; }

    /// <summary>0..1; kept across tracks.</summary>
    float Volume { get; set; }
}

public enum PlaybackState
{
    Stopped,
    Playing,
    Paused,
}

public enum RepeatMode
{
    Off,
    All,
    One,
}

/// <summary>Queue, play/pause/stop, seek, volume, next/previous and auto-advance on top of an <see cref="IAudioPlayer"/>.</summary>
public sealed class PlaybackController
{
    private readonly IAudioPlayer _player;
    private readonly List<Track> _queue = [];
    private int _index = -1;
    private int _generation;
    private int _preloadedIndex = -1;
    private int _preloadSeq;
    private string? _preloadedUri; // as the player was given it: asking again could answer differently
    private ReplayGainMode _gainMode;
    private int _crossfade;
    private bool _stopAfterCurrent;
    private RepeatMode _repeat;
    private bool _shuffle;
    private bool _plain;
    private bool _artistIntentMode;
    // While shuffle is on: the queue in its own order, and the same entries as they are queued now. Entries and not songs,
    // because one song can be queued twice.
    private List<Entry>? _unshuffled, _mixed;

    private sealed class Entry(Track song)
    {
        public Track Song => song;
    }
    private readonly Random _random;
    private TimeSpan _resumeAt; // where a restored song carries on from
    private float _currentGain = 1, _preloadedGain = 1;

    /// <summary>With <see cref="ReplayGainMode.Auto"/>: what has been measured of a song, and the gain to guess (dB) without it.</summary>
    public Func<Track, Loudness?>? Measured { get; set; }
    public Func<double>? TypicalGain { get; set; }

    public PlaybackController(IAudioPlayer player, Random? random = null)
    {
        _player = player;
        _random = random ?? Random.Shared;
    }

    /// <summary>Raised when the player moved on by itself: a new play, even when it is the same song again.</summary>
    public event Action? Restarted;

    public RepeatMode Repeat
    {
        get => _repeat;
        set
        {
            _repeat = value;
            Preload();
            Changed?.Invoke();
        }
    }

    /// <summary>Mixes the songs after the current one; turning it off puts the queue back in its own order.</summary>
    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (_shuffle == value)
                return;
            _shuffle = value;
            if (value)
            {
                KeepOwnOrder();
                MixAfter(_index);
                Pair(_index);
            }
            else if (_unshuffled is not null)
            {
                _index = Current is null ? -1 : _unshuffled.IndexOf(_mixed![_index]);
                _queue.Clear();
                _queue.AddRange(_unshuffled.Select(e => e.Song));
                KeepOwnOrder();
            }
            QueueVersion++;
            Preload();
            Changed?.Invoke();
        }
    }

    /// <summary>Gives each song's weight for shuffle (see <see cref="LibraryService.Weights"/>); null shuffles evenly.</summary>
    public Func<Func<Track, int>>? Taste { get; set; }

    /// <summary>Takes the queue as it is now as its own order (nothing to keep while shuffle is off).</summary>
    private void KeepOwnOrder()
    {
        _unshuffled = _shuffle ? _queue.ConvertAll(t => new Entry(t)) : null;
        _mixed = _unshuffled is null ? null : [.. _unshuffled];
    }

    private void Swap(int i, int j)
    {
        (_queue[i], _queue[j]) = (_queue[j], _queue[i]);
        if (_mixed is not null)
            (_mixed[i], _mixed[j]) = (_mixed[j], _mixed[i]);
    }

    private void MixAfter(int index)
    {
        var start = index + 1;
        if (_artistIntentMode && _queue.Count - start > 1 && _queue.Skip(start).All(t => CrossfadePlan.SameAlbum(_queue[start], t)))
            return;
        Func<Track, int>? weight = null;
        if (Taste?.Invoke() is { } w && _queue.Skip(start).Any(t => w(t) != LibraryService.Plain))
        {
            weight = w;
            var mixed = Enumerable.Range(start, _queue.Count - start)
                .OrderByDescending(i => LibraryService.ShuffleKey(w(_queue[i]), _random))
                .Select(i => (_queue[i], _mixed?[i]))
                .ToList();
            for (var i = 0; i < mixed.Count; i++)
            {
                _queue[start + i] = mixed[i].Item1;
                if (_mixed is not null)
                    _mixed[start + i] = mixed[i].Item2!;
            }
        }
        else
        {
            for (var i = _queue.Count - 1; i > start; i--)
                Swap(i, _random.Next(start, i + 1));
        }
        AvoidRepeats(start, weight);
    }

    private void AvoidRepeats(int start, Func<Track, int>? weight)
    {
        bool Never(int i) => weight is not null && weight(_queue[i]) <= LibraryService.Never;
        bool OkAt(int pos, Track song) =>
            (pos == 0 || !Same(_queue[pos - 1], song))
            && (pos + 1 >= _queue.Count || !Same(_queue[pos + 1], song));

        for (var i = Math.Max(1, start); i < _queue.Count; i++)
        {
            if (!Same(_queue[i], _queue[i - 1]) || Never(i))
                continue;
            var swap = -1;
            for (var j = i + 1; j < _queue.Count; j++)
            {
                if (!Never(j) && !Same(_queue[j], _queue[i - 1]) && !Same(_queue[j], _queue[i])
                    && (i + 1 >= _queue.Count || !Same(_queue[j], _queue[i + 1])))
                {
                    swap = j;
                    break;
                }
            }
            if (swap < 0)
            {
                for (var j = start; j < i - 1; j++)
                {
                    if (!Never(j) && !Same(_queue[j], _queue[i]) && OkAt(j, _queue[i])
                        && !Same(_queue[j], _queue[i - 1]) && (i + 1 >= _queue.Count || !Same(_queue[j], _queue[i + 1])))
                    {
                        swap = j;
                        break;
                    }
                }
            }
            if (swap >= 0)
                Swap(i, swap);
        }
    }

    /// <summary>The listener's own transitions, used when one song runs into the next and by shuffle to put pairs together.</summary>
    public TransitionStore? Transitions { get; set; }

    /// <summary>How to go from one song into the next where the listener made no transition (Auto DJ); null leaves it to the
    /// crossfade setting.</summary>
    public Func<Track, Track, (Cue Cue, TimeSpan Fade)?>? Blend { get; set; }

    /// <summary>After a transition was made, changed or removed: a new "always" pair takes effect in the shuffled queue
    /// that is already there ("sometimes" is only decided by a shuffle).</summary>
    public void TransitionsChanged()
    {
        if (_shuffle && Pair(_index, alwaysOnly: true))
        {
            QueueVersion++;
            Changed?.Invoke();
        }
        Preload();
    }

    /// <summary>After a mix: puts the songs that belong together by the listener's transitions next to each other. The
    /// song at <paramref name="index"/> and those before it stay; every later song may move. A follower that is not queued
    /// is added when the pair is "always". True when the queue changed.</summary>
    private bool Pair(int index, bool alwaysOnly = false)
    {
        if (Transitions is not { Items.Count: > 0 } made || _queue.Count == 0 || index >= _queue.Count)
            return false;
        var first = Math.Max(0, index);
        var songs = _queue.Skip(first).ToList(); // the one at 0 stays at the head
        var count = songs.Count;
        var played = _queue.Take(first).Select(made.Number).OfType<int>().ToHashSet();
        // everything is kept by place, not by the song: the same one can be queued twice
        var places = new Dictionary<int, List<int>>();
        void Note(int place)
        {
            if (made.Number(songs[place]) is not { } n)
                return;
            if (!places.TryGetValue(n, out var list))
                places[n] = list = [];
            list.Add(place);
        }
        for (var i = 0; i < count; i++)
            Note(i);

        var rolls = new List<(int Song, Transition Pair)>();
        var added = false;
        var entries = _mixed?.Skip(first).ToList();
        void Roll(int place)
        {
            if (made.Follower(songs[place], _random) is { } pair && (pair.Always || !alwaysOnly))
                rolls.Add((place, pair));
        }
        for (var i = 0; i < count; i++)
            Roll(i);

        var next = new Dictionary<int, int>();
        var followers = new HashSet<int>();
        bool Link(int song, int follower)
        {
            if ((index >= 0 && follower == 0) || followers.Contains(follower) || next.ContainsKey(song))
                return false;
            for (var at = follower; ; at = next[at])
            {
                if (at == song)
                    return false; // that would go round in a circle
                if (!next.ContainsKey(at))
                    break;
            }
            next[song] = follower;
            followers.Add(follower);
            return true;
        }
        bool LinkQueued(int song, int number) => places.TryGetValue(number, out var list) && list.Any(place => Link(song, place));

        // "always" links first, so a "sometimes" one cannot take their song; the list grows while it is read
        for (var i = 0; i < rolls.Count; i++)
        {
            var (song, pair) = rolls[i];
            if (!pair.Always || made.Number(pair.To) is not { } number)
                continue;
            if (!LinkQueued(song, number) && !places.ContainsKey(number) && !played.Contains(number) && made.Resolve(pair.To) is { } fresh)
            {
                songs.Add(fresh);
                Note(songs.Count - 1);
                Link(song, songs.Count - 1);
                added = true;
                if (entries is not null)
                {
                    entries.Add(new Entry(fresh));
                    _unshuffled!.Insert(_unshuffled.IndexOf(entries[song]) + 1, entries[^1]);
                }
                Roll(songs.Count - 1);
            }
        }
        foreach (var (song, pair) in rolls)
            if (!pair.Always && made.Number(pair.To) is { } number)
                LinkQueued(song, number);

        var order = new List<int>(songs.Count);
        void Chain(int place)
        {
            order.Add(place);
            while (next.TryGetValue(place, out place))
                order.Add(place);
        }
        for (var i = 0; i < songs.Count; i++)
            if (!followers.Contains(i))
                Chain(i);
        if (!added && order.Select((place, i) => place == i).All(same => same))
            return false;
        _queue.RemoveRange(first, _queue.Count - first);
        _queue.AddRange(order.Select(place => songs[place]));
        if (_mixed is not null)
        {
            _mixed.RemoveRange(first, _mixed.Count - first);
            _mixed.AddRange(order.Select(place => entries![place]));
        }
        return true;
    }

    /// <summary>The song that follows by itself; null when playback ends after this one.</summary>
    public Track? UpNext => AutoNext() is var i && i >= 0 ? _queue[i] : null;

    private int AutoNext()
    {
        if (_index < 0 || _index >= _queue.Count || _stopAfterCurrent)
            return -1;
        if (_repeat == RepeatMode.One)
            return _index;
        if (_index + 1 < _queue.Count)
            return _index + 1;
        return _repeat == RepeatMode.All ? 0 : -1;
    }

    /// <summary>The last song of the queue is playing and playback would end after it.</summary>
    public bool RunsOut => State == PlaybackState.Playing && _repeat == RepeatMode.Off && !_stopAfterCurrent
        && _index >= 0 && _index == _queue.Count - 1;

    /// <summary>Raised after any change to the queue, current track or state.</summary>
    public event Action? Changed;

    /// <summary>Where to play a track from (a kept offline copy, say); defaults to the track's own uri.</summary>
    public Func<Track, string>? ResolveUri { get; set; }

    /// <summary>Another place to play the song from when the first (given here) could not be opened; null when there is none.</summary>
    public Func<Track, string, string?>? OtherCopy { get; set; }

    /// <summary>When enabled, uses album-level loudness and preserves original album track order.</summary>
    public bool ArtistIntentMode
    {
        get => _artistIntentMode;
        set
        {
            if (_artistIntentMode == value)
                return;
            _artistIntentMode = value;
            if (_index >= 0 && _index < _queue.Count)
                _player.SetCurrentGain(_currentGain = GainOf(_index, keepRun: false));
            Preload();
        }
    }

    public ReplayGainMode GainMode
    {
        get => _gainMode;
        set
        {
            if (_gainMode == value)
                return; // settings are applied again after every change: the song playing keeps its level
            _gainMode = value;
            if (_index >= 0 && _index < _queue.Count)
                _player.SetCurrentGain(_currentGain = GainOf(_index, keepRun: false));
            Preload();
        }
    }

    /// <summary>Crossfade in seconds; 0 is off.</summary>
    public int CrossfadeSeconds
    {
        get => _crossfade;
        set
        {
            _crossfade = Math.Clamp(value, 0, CrossfadePlan.MaxSeconds);
            Preload();
        }
    }

    /// <summary>When set, the current track is the last one: nothing is preloaded and playback stops when it ends (the sleep timer).</summary>
    public bool StopAfterCurrent
    {
        get => _stopAfterCurrent;
        set
        {
            _stopAfterCurrent = value;
            Preload();
            Changed?.Invoke();
        }
    }

    /// <summary>Songs follow each other with no crossfade, custom transition or blend, which other devices could not follow.</summary>
    public bool Plain
    {
        get => _plain;
        set
        {
            _plain = value;
            Preload();
        }
    }

    /// <summary>What the player was given for the current song.</summary>
    public string? PlayingUri { get; private set; }

    private string UriOf(Track t) => ResolveUri?.Invoke(t) ?? t.PlaybackUri;

    /// <summary>The linear gain for the song at <paramref name="index"/>. In an album played in order the songs take over the
    /// gain of the one before, so a late measurement cannot move the level in the middle of it.</summary>
    private float GainOf(int index, bool keepRun = true)
    {
        var song = _queue[index];
        if (_artistIntentMode)
        {
            var measured = Measured ?? (_ => null);
            var typical = TypicalGain?.Invoke() ?? Levelling.UnknownDb;
            var (first, last) = AlbumRun(index);
            if (keepRun && first != last && _index >= first && _index <= last && State != PlaybackState.Stopped)
                return _currentGain;
            return Levelling.Album(_queue.GetRange(first, last - first + 1), measured, typical);
        }
        if (_gainMode != ReplayGainMode.Auto)
            return (float)ReplayGain.Multiplier(song.Gain, _gainMode);
        {
            var measured = Measured ?? (_ => null);
            var typical = TypicalGain?.Invoke() ?? Levelling.UnknownDb;
            var (first, last) = AlbumRun(index);
            if (first == last)
                return Levelling.Track(song, measured(song), typical);
            if (keepRun && _index >= first && _index <= last && State != PlaybackState.Stopped)
                return _currentGain;
            return Levelling.Album(_queue.GetRange(first, last - first + 1), measured, typical);
        }
    }

    /// <summary>The songs around <paramref name="index"/> from the same album; only itself with shuffle on (unless ArtistIntentMode keeps album order).</summary>
    public (int First, int Last) AlbumRun(int index)
    {
        int first = index, last = index;
        if (_shuffle && !_artistIntentMode)
            return (first, last);
        while (first > 0 && CrossfadePlan.SameAlbum(_queue[first - 1], _queue[first]))
            first--;
        while (last < _queue.Count - 1 && CrossfadePlan.SameAlbum(_queue[last], _queue[last + 1]))
            last++;
        return (first, last);
    }

    /// <summary>Call when more has been measured: the song to follow gets its new gain. The one playing is left alone.</summary>
    public void GainsChanged() => Preload();

    public IReadOnlyList<Track> Queue => _queue;

    /// <summary>Changes whenever the queue's contents change (not when only the current song or state does).</summary>
    public int QueueVersion { get; private set; }
    public int Index => _index;
    public Track? Current => _index >= 0 && _index < _queue.Count ? _queue[_index] : null;
    public PlaybackState State { get; private set; } = PlaybackState.Stopped;

    /// <summary>True while a track is being opened (a stream can take seconds to start).</summary>
    public bool Opening { get; private set; }

    /// <summary>Message of the last track that failed to start during auto-advance or Next.</summary>
    public string? LastError { get; private set; }

    public TimeSpan Position => State == PlaybackState.Stopped ? _resumeAt : _player.Position;

    /// <summary>Brings back a saved queue, stopped: Play carries on from <paramref name="position"/>. Only into an empty queue.</summary>
    public void Restore(IReadOnlyList<Track> tracks, int index, TimeSpan position)
    {
        if (_queue.Count > 0 || index < 0 || index >= tracks.Count)
            return;
        _queue.AddRange(tracks);
        KeepOwnOrder();
        _index = index;
        _resumeAt = position;
        QueueVersion++;
        Changed?.Invoke();
    }

    public TimeSpan Duration =>
        State != PlaybackState.Stopped && _player.Duration > TimeSpan.Zero ? _player.Duration : Current?.Duration ?? TimeSpan.Zero;

    public float Volume
    {
        get => _player.Volume;
        set => _player.Volume = Math.Clamp(value, 0f, 1f);
    }

    public static bool Same(Track a, Track b) => ReferenceEquals(a, b) || (a.Source == b.Source && a.Id == b.Id);

    /// <summary>Resumes the track if it is the paused current one; otherwise plays it (queueing it if needed).</summary>
    public Task PlayAsync(Track track)
    {
        if (State == PlaybackState.Paused && Current is { } cur && Same(cur, track))
        {
            Resume();
            return Task.CompletedTask;
        }

        var i = _queue.FindIndex(t => Same(t, track));
        if (i < 0)
        {
            Append([track]);
            QueueVersion++;
            i = _queue.Count - 1;
        }
        return PlayAtAsync(i);
    }

    /// <summary>Resumes a paused track.</summary>
    public void Resume()
    {
        if (State != PlaybackState.Paused)
            return;
        _player.Resume();
        State = PlaybackState.Playing;
        Changed?.Invoke();
    }

    /// <summary>Replaces the queue with <paramref name="tracks"/> and plays the one at <paramref name="start"/>.</summary>
    public Task PlayFromAsync(IReadOnlyList<Track> tracks, int start, bool alreadyMixed = false)
    {
        Forget(_queue);
        Forget(tracks);
        _queue.Clear();
        _queue.AddRange(tracks);
        KeepOwnOrder();
        var isSingleAlbum = tracks.Count > 1 && tracks.All(t => CrossfadePlan.SameAlbum(tracks[0], t));
        if (_shuffle && !(_artistIntentMode && isSingleAlbum) && start >= 0 && start < _queue.Count)
        {
            Swap(0, start); // the chosen song first, the rest mixed
            MixAfter(0);
            start = 0;
            Pair(0);
        }
        else if (alreadyMixed && start == 0)
            Pair(0);
        QueueVersion++;
        _index = -1;
        return PlayAtAsync(start);
    }

    /// <summary>Takes over a queue from another device: its order as it is (shuffle does not mix it again), from
    /// <paramref name="position"/> in the song at <paramref name="start"/>.</summary>
    public Task ContinueAsync(IReadOnlyList<Track> tracks, int start, TimeSpan position)
    {
        if (start < 0 || start >= tracks.Count)
            return Task.CompletedTask;
        Forget(_queue);
        Forget(tracks);
        _queue.Clear();
        _queue.AddRange(tracks);
        KeepOwnOrder();
        QueueVersion++;
        _index = start;
        _resumeAt = position;
        return PlayAtAsync(start);
    }

    /// <summary>Puts a queue in place stopped, so Play starts at <paramref name="position"/>: a queue sent over paused, or
    /// the one that was here before another replaced it.</summary>
    public void Load(IReadOnlyList<Track> tracks, int index, TimeSpan position)
    {
        Stop();
        Forget(_queue);
        Forget(tracks);
        _queue.Clear();
        _queue.AddRange(tracks);
        KeepOwnOrder();
        QueueVersion++;
        _index = tracks.Count == 0 ? -1 : Math.Clamp(index, 0, tracks.Count - 1);
        _resumeAt = tracks.Count == 0 ? TimeSpan.Zero : position;
        Changed?.Invoke();
    }

    /// <summary>Plays the queue item at <paramref name="index"/>, dropping whatever was playing or paused.
    /// A later call replaces an open still in progress; the replaced one ends quietly.</summary>
    public async Task PlayAtAsync(int index)
    {
        var generation = ++_generation;
        // worked out while the old place is still known, so Next inside an album keeps its level
        var gain = index >= 0 && index < _queue.Count ? GainOf(index, keepRun: index != _index) : 1;
        if (index != _index)
            _resumeAt = TimeSpan.Zero;
        _index = index;
        _preloadedIndex = -1;
        _currentGain = gain;
        State = PlaybackState.Stopped;
        Opening = true;
        Changed?.Invoke();
        bool started;
        try
        {
            var song = _queue[index];
            var uri = PlayingUri = UriOf(song);
            try
            {
                if (uri.Length == 0) // a restored server song, before the server is there
                    throw new InvalidOperationException("Connect to the server to play this song.");
                started = await _player.PlayAsync(uri, gain);
            }
            catch when (generation == _generation && OtherCopy?.Invoke(song, uri) is { Length: > 0 } other)
            {
                PlayingUri = other;
                started = await _player.PlayAsync(other, gain);
            }
        }
        catch when (generation != _generation)
        {
            return; // replaced meanwhile: its failure no longer matters
        }
        catch
        {
            Opening = false;
            Changed?.Invoke();
            throw;
        }
        if (!started || generation != _generation)
            return;
        Opening = false;
        State = PlaybackState.Playing;
        LastError = null;
        if (_resumeAt > TimeSpan.Zero)
            _player.Seek(_resumeAt);
        _resumeAt = TimeSpan.Zero;
        Preload();
        Changed?.Invoke();
    }

    /// <summary>Tells the player which track to open next (none while stopped, when the queue ends, or when a stop is planned).</summary>
    private void Preload()
    {
        var generation = _generation;
        var i = AutoNext();
        var seq = ++_preloadSeq;
        if (State == PlaybackState.Stopped || Current is not { } cur || i < 0)
        {
            _preloadedIndex = -1;
            _ = _player.PreloadAsync(null, 1f, TimeSpan.Zero);
            return;
        }
        var next = _queue[i];
        _preloadedIndex = i;
        // a transition made for this pair beats the crossfade setting and the gapless rule for albums
        var made = _plain || _repeat == RepeatMode.One ? null
            : Transitions?.Find(cur, next) is { } own ? (own.Cue, own.Fade)
            : Blend?.Invoke(cur, next);
        if (made is { } m && _player.Position > m.Cue.OutAt + Cue.Grace)
            made = null; // its moment has passed, so the next song starts at its beginning
        _ = PreloadAsync(next, made?.Fade ?? (_plain ? TimeSpan.Zero : CrossfadePlan.Length(cur, next, _crossfade)), made?.Cue, i, generation, seq);
    }

    private async Task PreloadAsync(Track next, TimeSpan fade, Cue? cue, int index, int generation, int seq)
    {
        try
        {
            if (seq != _preloadSeq || generation != _generation)
                return;
            var uri = _preloadedUri = UriOf(next);
            var gain = _preloadedGain = GainOf(index);
            try
            {
                await _player.PreloadAsync(uri, gain, fade, cue);
            }
            catch when (seq == _preloadSeq && generation == _generation && OtherCopy?.Invoke(next, uri) is { Length: > 0 } other)
            {
                _preloadedUri = other;
                await _player.PreloadAsync(other, gain, fade, cue);
            }
            if (seq != _preloadSeq || generation != _generation)
                return;
        }
        catch
        {
            // could not open it early: the normal advance reports the failure
            if (seq == _preloadSeq && generation == _generation && _preloadedIndex == index)
                _preloadedIndex = -1;
        }
    }

    /// <summary>Call when the player moved on to the preloaded track by itself (gapless or crossfade).</summary>
    public void NotifyAdvanced(string uri)
    {
        if (State == PlaybackState.Stopped || _preloadedIndex < 0 || _preloadedIndex != AutoNext()
            || _preloadedUri != uri)
            return;
        _index = _preloadedIndex;
        PlayingUri = uri;
        _currentGain = _preloadedGain;
        _preloadedIndex = -1;
        LastError = null;
        Restarted?.Invoke();
        Preload();
        Changed?.Invoke();
    }

    public void Enqueue(Track track) => Enqueue([track]);

    public void Enqueue(IReadOnlyList<Track> tracks)
    {
        Forget(tracks); // queued by hand (a mix sets its reasons afterwards)
        Append(tracks);
        QueueVersion++;
        Preload();
        Changed?.Invoke();
    }

    private void Append(IReadOnlyList<Track> tracks)
    {
        _queue.AddRange(tracks);
        var entries = tracks.Select(t => new Entry(t)).ToList();
        _unshuffled?.AddRange(entries);
        _mixed?.AddRange(entries);
    }

    private void Drop(int index)
    {
        _queue.RemoveAt(index);
        if (_mixed is null)
            return;
        _unshuffled!.Remove(_mixed[index]);
        _mixed.RemoveAt(index);
    }

    /// <summary>Library songs are reused between queues: a mix's reason goes when the song leaves or is queued again.</summary>
    private static void Forget(IEnumerable<Track> songs)
    {
        foreach (var t in songs)
            t.Why = "";
    }

    /// <summary>Takes out the songs after the current one that <paramref name="drop"/> names, then adds <paramref name="add"/>
    /// at the end. The current song and everything before it stay.</summary>
    public void ReplaceUpcoming(Func<Track, bool> drop, IReadOnlyList<Track> add)
    {
        for (var i = _queue.Count - 1; i > _index; i--)
            if (drop(_queue[i]))
            {
                _queue[i].Why = "";
                Drop(i);
            }
        Enqueue(add);
    }

    /// <summary>Puts songs right after the current one.</summary>
    public void PlayNext(IReadOnlyList<Track> tracks)
    {
        Forget(tracks);
        _queue.InsertRange(_index + 1, tracks);
        if (_mixed is not null)
        {
            var entries = tracks.Select(t => new Entry(t)).ToList();
            _unshuffled!.InsertRange(Current is null ? 0 : _unshuffled.IndexOf(_mixed[_index]) + 1, entries);
            _mixed.InsertRange(_index + 1, entries);
        }
        QueueVersion++;
        Preload();
        Changed?.Invoke();
    }

    /// <summary>Takes one song out. Removing the song that is on moves to the one that took its place.</summary>
    public async Task RemoveAtAsync(int index)
    {
        if (index < 0 || index >= _queue.Count)
            return;
        var removed = _queue[index];
        removed.Why = "";
        var wasCurrent = index == _index;
        var state = State;
        var opening = Opening;
        if (wasCurrent)
            Stop();
        Drop(index);
        QueueVersion++;
        if (index < _index)
            _index--;
        else if (_index >= _queue.Count)
            _index = _queue.Count - 1;
        if (wasCurrent && (state == PlaybackState.Playing || opening) && index < _queue.Count)
        {
            await PlayAtAsync(index);
            return;
        }
        Preload();
        Changed?.Invoke();
    }

    /// <summary>Moves one queue item up or down; the song that is on stays on.</summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= _queue.Count || to < 0 || to >= _queue.Count || from == to)
            return;
        var track = _queue[from];
        _queue.RemoveAt(from);
        _queue.Insert(to, track);
        if (_mixed is not null)
        {
            var entry = _mixed[from];
            _mixed.RemoveAt(from);
            _mixed.Insert(to, entry);
        }
        // by position, not by looking the song up: the same one can be queued twice
        if (_index == from)
            _index = to;
        else if (from < _index && to >= _index)
            _index--;
        else if (from > _index && to <= _index)
            _index++;
        QueueVersion++;
        Preload();
        Changed?.Invoke();
    }

    /// <summary>Empties the queue, keeping only the track that is playing, paused or about to play.</summary>
    public void ClearQueue()
    {
        var keep = State == PlaybackState.Stopped && !Opening ? null : Current;
        Forget(_queue.Where(t => !ReferenceEquals(t, keep)));
        _queue.Clear();
        QueueVersion++;
        if (keep is not null)
            _queue.Add(keep);
        KeepOwnOrder();
        _index = keep is null ? -1 : 0;
        if (keep is null)
            _resumeAt = TimeSpan.Zero;
        Preload();
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (State != PlaybackState.Playing)
            return;
        _player.Pause();
        State = PlaybackState.Paused;
        Changed?.Invoke();
    }

    public void Stop()
    {
        _generation++; // an open in progress no longer starts
        _preloadedIndex = -1;
        _resumeAt = TimeSpan.Zero;
        _player.Stop();
        Opening = false;
        State = PlaybackState.Stopped;
        Changed?.Invoke();
    }

    /// <summary>Plays the next queue item. A local file that fails is skipped; a server track that fails (network) stops
    /// playback with <see cref="LastError"/> set, rather than trying the rest of the queue one timeout at a time.</summary>
    public async Task NextAsync()
    {
        var start = _index;
        for (var step = 1; step <= _queue.Count; step++)
        {
            var i = start + step;
            if (i >= _queue.Count)
            {
                if (_repeat != RepeatMode.All)
                    break;
                i %= _queue.Count;
            }
            try
            {
                await PlayAtAsync(i);
                return;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                if (_queue[i].Source == TrackSource.Server)
                    break;
            }
        }
        Stop();
    }

    /// <summary>Restarts the current track if it has played over 3 s, otherwise goes back one.</summary>
    public async Task PreviousAsync()
    {
        if (Current is null)
            return;
        if (State != PlaybackState.Stopped && Position > TimeSpan.FromSeconds(3))
            Seek(TimeSpan.Zero);
        else
            await PlayAtAsync(Math.Max(0, _index - 1));
    }

    public void Seek(TimeSpan position)
    {
        if (State == PlaybackState.Stopped)
            return;
        _player.Seek(position < TimeSpan.Zero ? TimeSpan.Zero : position);
        Preload(); // a jump can pass a transition's out point, or bring it back
    }

    /// <summary>Call when the player reports the track ended on its own: auto-advance.</summary>
    public Task NotifyEndedAsync()
    {
        if (State == PlaybackState.Stopped)
            return Task.CompletedTask;
        if (_stopAfterCurrent)
        {
            _stopAfterCurrent = false;
            Stop();
            return Task.CompletedTask;
        }
        return _repeat == RepeatMode.One ? PlayAtAsync(_index) : NextAsync();
    }
}
