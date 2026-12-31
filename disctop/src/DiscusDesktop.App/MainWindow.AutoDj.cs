using System.IO;
using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>A line of the Auto DJ page.</summary>
/// <param name="Into">How the song before goes into this one.</param>
internal sealed record DjRow(Track Track, DjSound? Sound, string Into, bool Now);

// Auto DJ: keeps the queue filled with songs that follow each other by tempo, key and mood (AutoDj), and tells the player
// how to blend them (DjBlend). It is on until it is stopped or other music is started.
public partial class MainWindow
{
    private const int DjAhead = 8, DjLow = 5, DjPool = 200, DjRemembered = 150;

    private AutoDj? _dj;
    private int _djRun;
    private bool _djFilling;
    private Track? _djDry; // nothing more was found to follow this one: not asked again for it
    private readonly HashSet<Track> _djSongs = new(ReferenceEqualityComparer.Instance);
    private readonly List<Track> _djSeeds = [];
    private readonly List<string> _djHeard = []; // not picked again for a while, by SongMix.SongKey
    private CancellationTokenSource? _djListening;

    /// <summary>Raised when what the page shows has changed.</summary>
    internal event Action? DjChanged;

    internal bool DjOn => _dj is not null;

    internal DjAim DjAim { get; private set; } = DjAim.Keep;

    /// <summary>What Auto DJ is busy with or could not do; empty when all is well.</summary>
    internal string DjSays { get; private set; } = "";

    /// <summary>The song Auto DJ would start from: the one that is on.</summary>
    internal Track? DjWouldStartFrom => _playback.Current;

    private void DjButton_Click(object sender, RoutedEventArgs e) =>
        ShowPage(_pages.Find(p => p.Source is AutoDjWindow)?.Source ?? new AutoDjWindow(this));

    private void TellDj(string text)
    {
        DjSays = text;
        DjChanged?.Invoke();
    }

    /// <summary>Starts from <paramref name="seed"/>, or from the song that is on, or from any song of the library.</summary>
    internal async Task StartDjAsync(Track? seed = null, bool surprise = false)
    {
        if (seed is null && !surprise)
            seed = _playback.Current;
        if (seed is null)
        {
            var any = await _service.ShuffleAllAsync();
            // one that is measured already can be mixed from at once
            seed = any.FirstOrDefault(t => DjSoundOf(t) is { HasBeat: true }) ?? any.FirstOrDefault();
        }
        if (seed is null)
        {
            TellDj("There are no songs to mix yet. Add a music folder or connect to a server first.");
            return;
        }
        StopDj();
        _mixRun++; // a mix still being made must not land on top of this
        _dj = new AutoDj(Random.Shared) { Aim = DjAim, Follower = DjFollower };
        _djSeeds.Add(seed);
        _djHeard.Add(SongMix.SongKey(seed));
        _playback.Blend = BlendOf;
        _djFilling = true; // the queue is about to change under its feet
        try
        {
            if (_playback.Current is { } current && PlaybackController.Same(current, seed) && _playback.State != PlaybackState.Stopped)
            {
                seed = current;
                _playback.ReplaceUpcoming(_ => true, []);
            }
            else
                PlayList([seed], shuffle: false);
        }
        finally
        {
            _djFilling = false;
        }
        _djSongs.Add(seed);
        await FillDjAsync();
    }

    /// <summary>What is queued stays and plays on.</summary>
    internal void StopDj()
    {
        if (_dj is null)
            return;
        _dj = null;
        _djRun++;
        _djFilling = false;
        _djDry = null;
        _djListening?.Cancel();
        _djListening = null;
        _djSongs.Clear();
        _djSeeds.Clear();
        _djHeard.Clear();
        _playback.Blend = null;
        _playback.TransitionsChanged(); // the next song goes back to the usual crossfade
        TellDj("");
    }

    /// <summary>After any change of the queue or the song: more songs when it runs low, off when other music was started.</summary>
    private void KeepDjGoing()
    {
        if (_dj is null || _djFilling)
            return;
        if (!_playback.Queue.Skip(Math.Max(0, _playback.Index)).Any(_djSongs.Contains))
            StopDj();
        else if (_playback.Queue.Count - 1 - _playback.Index < DjLow && !ReferenceEquals(_playback.Queue[^1], _djDry))
            RunAsync(FillDjAsync);
        DjChanged?.Invoke();
    }

    private async Task FillDjAsync()
    {
        if (_dj is not { } dj || _djFilling || _playback.Queue.Count == 0)
            return;
        var run = _djRun;
        _djFilling = true;
        try
        {
            var last = _playback.Queue[^1];
            TellDj($"Looking for songs that follow {last.Title}...");
            if (DjSoundOf(last) is null)
                await Task.WhenAny(MeasureForDjAsync(last), Task.Delay(TimeSpan.FromSeconds(20)));
            // the songs played last count as much as the one it began with, so the mix can wander but does not lose its way
            var seeds = _djSeeds.TakeLast(3).Concat(_playback.Queue.TakeLast(3)).Distinct().ToList();
            var queued = _playback.Queue.Select(SongMix.SongKey).ToHashSet();
            var pool = await PickAsync(seeds, [], queued.Concat(_djHeard).ToHashSet(), DjPool);
            if (pool.Count == 0) // everything close has been played: begin again with what was played longest ago
                pool = await PickAsync(seeds, [], queued.Concat(_djHeard.TakeLast(10)).ToHashSet(), DjPool);
            if (run != _djRun || _playback.Queue.Count == 0)
                return;
            last = _playback.Queue[^1]; // something may have been queued by hand meanwhile
            queued = _playback.Queue.Select(SongMix.SongKey).ToHashSet();
            var picks = dj.Choose(last, pool.Where(p => !queued.Contains(SongMix.SongKey(p.Track)) && !Unmixable(p.Track)).ToList(), DjSoundOf,
                DjAhead - (_playback.Queue.Count - 1 - _playback.Index));
            _playback.Enqueue(picks.Select(p => p.Track).ToList());
            foreach (var pick in picks)
            {
                pick.Track.Why = pick.Why; // after the queue has taken them: a new queue starts with no reasons
                _djSongs.Add(pick.Track);
                _djHeard.Add(SongMix.SongKey(pick.Track));
            }
            if (_djHeard.Count > DjRemembered)
                _djHeard.RemoveRange(0, _djHeard.Count - DjRemembered);
            _djDry = _playback.Queue.Count - 1 - _playback.Index < DjAhead ? _playback.Queue[^1] : null;
            DjSays = picks.Count == 0 && _djDry is not null
                ? $"Nothing else in your library is close enough to {last.Title}. Songs with a genre tag mix best." : "";
            ListenForDj(pool.Select(p => p.Track).ToList());
        }
        finally
        {
            if (run == _djRun) // otherwise a newer one is at work
            {
                _djFilling = false;
                DjChanged?.Invoke();
            }
        }
    }

    // ---- steering ----

    /// <summary>The next song stays, as it may be about to come in; the ones after it are chosen again.</summary>
    internal async Task AimDjAsync(DjAim aim)
    {
        DjAim = aim;
        if (_dj is not { } dj)
            return;
        dj.Aim = aim;
        await RedoDjAsync(_playback.Index + 2);
    }

    /// <summary>Takes one song out; what follows moves up and one more is added at the end.</summary>
    internal async Task SkipInDjAsync(Track song)
    {
        var at = _playback.Queue.ToList().FindIndex(_playback.Index + 1, t => ReferenceEquals(t, song));
        if (at < 0)
            return;
        _djFilling = true; // one change, not two
        try
        {
            await _playback.RemoveAtAsync(at);
        }
        finally
        {
            _djFilling = false;
        }
        await FillDjAsync();
    }

    /// <summary>Goes on from this song: everything after it is chosen again to be more like it.</summary>
    internal async Task FollowInDjAsync(Track song)
    {
        var at = _playback.Queue.ToList().FindIndex(Math.Max(0, _playback.Index), t => ReferenceEquals(t, song));
        if (at < 0 || _dj is null)
            return;
        _djSeeds.Add(song);
        _djSeeds.Add(song); // twice: it pulls harder than one seed among many
        await RedoDjAsync(at + 1);
    }

    private async Task RedoDjAsync(int from)
    {
        _djRun++; // what is being chosen now, if anything, is out of date
        _djDry = null;
        var drop = _playback.Queue.Skip(from).Where(_djSongs.Contains).ToHashSet<Track>(ReferenceEqualityComparer.Instance);
        foreach (var t in drop)
        {
            _djHeard.Remove(SongMix.SongKey(t));
            _djSongs.Remove(t);
        }
        _djFilling = true;
        try
        {
            _playback.ReplaceUpcoming(drop.Contains, []);
        }
        finally
        {
            _djFilling = false;
        }
        await FillDjAsync();
    }

    // ---- what is known about each song ----

    /// <summary>The name the song's measures are kept under: the file that would play, or its id on the server.</summary>
    private string DjKey(Track t) => _playback.ResolveUri!(t) is var uri && !uri.StartsWith("http", StringComparison.OrdinalIgnoreCase) && uri.Length > 0
        ? uri : SoundCache.ServerKey(t.Id);

    internal DjSound? DjSoundOf(Track t) => Sounds.Dj(DjKey(t));

    /// <summary>Not a song to mix: over a quarter of an hour, or no decoder can open it.</summary>
    private bool Unmixable(Track t) => t.Duration > TimeSpan.FromMinutes(15) || Sounds.Unreadable(DjKey(t));

    private Track? DjFollower(Track from)
    {
        var next = _transitions.Follower(from, Random.Shared) is { } made ? _transitions.Resolve(made.To) : null;
        return next is not null && !_djHeard.Contains(SongMix.SongKey(next)) && _service.Weights()(next) != LibraryService.Never ? next : null;
    }

    private (Cue Cue, TimeSpan Fade)? BlendOf(Track from, Track to)
    {
        var plan = PlanOf(from, to);
        return (plan.Cue, plan.Fade);
    }

    private DjBlend PlanOf(Track from, Track to) => DjBlend.Plan(DjSoundOf(from), DjSoundOf(to), from.Duration, to.Duration, App.Settings.CrossfadeSeconds);

    private async Task MeasureForDjAsync(Track t, CancellationToken stop = default)
    {
        var (key, uri) = (DjKey(t), _playback.ResolveUri!(t));
        if (uri.Length == 0 || Sounds.Has(key))
            return;
        await Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.Lowest;
            try
            {
                var (sound, dj) = SoundAnalysis.Measure(uri, stop);
                Sounds.Put(key, sound, dj);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception) when (!key.StartsWith("server:", StringComparison.Ordinal))
            {
                Sounds.Put(key, null);
            }
            catch (InvalidDataException)
            {
                Sounds.Put(key, null);
            }
            catch (Exception) // the server may only be busy or away: left for another time
            {
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Measures the songs in question that are not yet, the queued ones first, one at a time while Auto DJ is on.
    /// This is how songs that are only on the server get measured.</summary>
    private async void ListenForDj(IReadOnlyList<Track> pool)
    {
        _djListening?.Cancel();
        var stop = _djListening = new CancellationTokenSource();
        var measured = false;
        foreach (var t in _playback.Queue.Skip(Math.Max(0, _playback.Index)).Concat(pool.Take(40)).ToList())
        {
            if (t.Duration > TimeSpan.FromMinutes(15) || Sounds.Has(DjKey(t)))
                continue;
            await MeasureForDjAsync(t, stop.Token);
            if (stop.IsCancellationRequested)
                break;
            measured = true;
            if (_playback.Queue.Any(q => ReferenceEquals(q, t)))
            {
                _playback.TransitionsChanged(); // the blend can be planned now
                DjChanged?.Invoke();
            }
        }
        if (measured)
            _ = Task.Run(Sounds.Save);
    }

    // ---- for the page ----

    internal IReadOnlyList<DjRow> DjRows()
    {
        var rows = new List<DjRow>();
        for (var i = Math.Max(0, _playback.Index); i < _playback.Queue.Count; i++)
        {
            var (t, now) = (_playback.Queue[i], i == _playback.Index);
            var into = now || i == 0 ? "" : _transitions.Find(_playback.Queue[i - 1], t) is not null ? "Your transition"
                : PlanOf(_playback.Queue[i - 1], t).Text;
            rows.Add(new DjRow(t, DjSoundOf(t), into, now));
        }
        return rows;
    }

    /// <summary>How many of this PC's songs are measured, how many could not be, and how many there are.</summary>
    internal (int Known, int Unreadable, int All) DjCounts()
    {
        var songs = _service.LocalTracks;
        return (songs.Count(t => Sounds.Dj(t.PlaybackUri) is not null), songs.Count(t => Sounds.Unreadable(t.PlaybackUri)), songs.Count);
    }

    internal void RunFromPage(Func<Task> step) => RunAsync(step);
}
