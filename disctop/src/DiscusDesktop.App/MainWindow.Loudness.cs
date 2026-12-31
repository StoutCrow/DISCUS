using System.IO;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// "Even volume": songs without loudness values are measured in the background, one at a time.
public partial class MainWindow
{
    private LoudnessCache _loudness = null!;
    private CancellationTokenSource? _loudnessStop;
    private static readonly TimeSpan StreamLimit = TimeSpan.FromMinutes(5);

    private void InitLoudness()
    {
        _loudness = new LoudnessCache(Path.Combine(App.SettingsDir, "loudness.json"));
        _playback.Measured = t => _loudness.Get(LoudnessKey(t, _playback.ResolveUri?.Invoke(t) ?? t.PlaybackUri));
        _playback.TypicalGain = _loudness.TypicalGain;
    }

    private static string LoudnessKey(Track t, string uri) =>
        File.Exists(uri) ? uri : LoudnessCache.ServerKey(App.Settings.ServerUrl, t.Id);

    private void ApplyEvenVolume()
    {
        _playback.ArtistIntentMode = App.Settings.ArtistIntentMode;
        var active = App.Settings.EvenVolume || App.Settings.ArtistIntentMode;
        _playback.GainMode = active ? ReplayGainMode.Auto : ReplayGainMode.Off;
        if (!active)
        {
            _loudnessStop?.Cancel();
            _loudnessStop = null;
        }
        else if (_loudnessStop is null)
        {
            _loudnessStop = new CancellationTokenSource();
            _ = MeasureLoudnessAsync(_loudnessStop.Token);
        }
    }

    /// <summary>The next song to measure: the ones about to play first, then the songs on this PC. A server song is only
    /// read when it is about to play and the server sent no value for it.</summary>
    private (Track Song, string Uri, bool Queued)? NextToMeasure(HashSet<string> tried)
    {
        var at = _playback.Index;
        if (at >= 0)
        {
            var (first, last) = _playback.AlbumRun(at);
            var end = Math.Min(_playback.Queue.Count - 1, Math.Max(at + 3, Math.Min(last, at + 20)));
            for (var i = Math.Max(0, Math.Max(first, at - 20)); i <= end; i++)
            {
                var t = _playback.Queue[i];
                if (t.Gain?.TrackGain is not null)
                    continue;
                var uri = _playback.ResolveUri?.Invoke(t) ?? t.PlaybackUri;
                if (uri.Length == 0)
                    continue;
                var key = LoudnessKey(t, uri);
                if (!tried.Contains(key) && !_loudness.Has(key))
                    return (t, uri, true);
            }
        }
        var looked = 0;
        foreach (var t in _service.LocalTracks)
        {
            if (t.Gain?.TrackGain is not null || tried.Contains(t.PlaybackUri))
                continue;
            if (!_loudness.Has(t.PlaybackUri) && File.Exists(t.PlaybackUri))
                return (t, t.PlaybackUri, false);
            tried.Add(t.PlaybackUri); // looked at once a run, and only so many at a time: this is the window's thread
            if (++looked == 200)
                break;
        }
        return null;
    }

    private async Task MeasureLoudnessAsync(CancellationToken stop)
    {
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // a failed stream is left until next time
        var unsaved = 0;
        try
        {
            while (true)
            {
                await Task.Delay(200, stop);
                if (NextToMeasure(tried) is not var (song, uri, queued))
                {
                    if (unsaved > 0)
                        _loudness.Save();
                    unsaved = 0;
                    await Task.Delay(3000, stop);
                    continue;
                }
                var key = LoudnessKey(song, uri);
                tried.Add(key);
                var file = File.Exists(uri);
                var measuring = LoudnessReader.MeasureAsync(uri, stop, file ? default : song.Duration);
                bool complete;
                Loudness? result;
                try
                {
                    // a dead connection can hold a read for good, and one song must not stop the rest
                    (complete, result) = await measuring.WaitAsync(file ? Timeout.InfiniteTimeSpan : StreamLimit, stop);
                }
                catch (TimeoutException)
                {
                    continue;
                }
                // a stream that broke off is not kept; a file that cannot be read is, so it is not tried every start
                if (complete || file)
                    _loudness.Put(key, result);
                if (++unsaved >= 20 || queued)
                {
                    _loudness.Save();
                    unsaved = 0;
                }
                if (queued && result is not null)
                    _playback.GainsChanged();
            }
        }
        catch (OperationCanceledException)
        {
            _loudness.Save();
        }
    }
}
