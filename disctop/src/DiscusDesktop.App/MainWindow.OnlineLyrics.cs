using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Lyrics from the lyric sites: for the song that plays, for the next few, and slowly for the whole library.
public partial class MainWindow
{
    private const int LyricsAhead = 3;
    private OnlineLyrics? _onlineLyrics;
    private LyricsRun? _lyricsRun;
    private CancellationTokenSource? _lyricsRunStop;
    private DateTime _lyricsRunNext;

    private OnlineLyrics Online => _onlineLyrics ??= new OnlineLyrics(Path.Combine(App.SettingsDir, "lyrics"), _http);

    /// <summary>The word times found here go to the phone through the same shared folder as the history.</summary>
    private void ShareLyrics(string? folder)
    {
        Online.ShareFolder = Hand.ShareFolder = folder is null ? null : HistoryFiles.FolderIn(folder, "lyrics");
        _ = Task.Run(() =>
        {
            Hand.ShareKept(); // first: found lyrics never replace a hand-timed copy
            Online.ShareKept();
        });
    }

    private void SetUpLyricsRun()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += (_, _) => RunLyrics();
        timer.Start();
    }

    /// <summary>Starts the run when it is wanted, and again some hours after it ended, for new songs.</summary>
    private async void RunLyrics()
    {
        if (!App.Settings.OnlineLyrics || App.Settings.LyricsRunPaused || _lyricsRunStop is not null || DateTime.UtcNow < _lyricsRunNext)
            return;
        var stop = _lyricsRunStop = new CancellationTokenSource();
        _lyricsRunNext = DateTime.UtcNow.AddMinutes(5);
        try
        {
            var (songs, all) = await Task.Run(() => EverySongAsync(stop.Token));
            if (songs.Count == 0)
                return;
            var run = _lyricsRun = new LyricsRun(Online, _service.LyricsAsync, () => App.Settings.OnlineLyrics && !App.Settings.LyricsRunPaused
                && SystemParameters.PowerLineStatus != PowerLineStatus.Offline);
            await Task.Run(() => run.RunAsync(songs, stop.Token));
            _lyricsRunNext = DateTime.UtcNow.AddMinutes(all ? 6 * 60 : 10);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or HttpRequestException)
        {
            // closing, or tried again in some minutes
        }
        finally
        {
            _lyricsRunStop = null;
        }
    }

    /// <summary>The songs on this PC and the server's. All is false when the server could not be read to the end.</summary>
    private async Task<(IReadOnlyList<Track> Songs, bool All)> EverySongAsync(CancellationToken ct)
    {
        var songs = new List<Track>();
        var seen = new HashSet<string>();
        for (var page = 0; ; page++)
        {
            var result = await _service.SongsAsync(page, seen, ct);
            songs.AddRange(result.Tracks);
            if (!result.HasMore || result.Message is not null)
                return (songs.DistinctBy(UnifiedLibrary.DedupeKey).ToList(), result.Message is null);
            await Task.Delay(500, ct);
        }
    }

    /// <summary>For Settings.</summary>
    internal string LyricsRunStatus()
    {
        if (!App.Settings.OnlineLyrics)
            return "Off.";
        if (_lyricsRun is not { } run)
            return App.Settings.LyricsRunPaused ? "Paused." : "Starts in a moment.";
        var far = $"{run.Done:N0} of {run.Total:N0} songs looked at, {run.Words:N0} with word timing.";
        return run.Finished ? $"Done: {far}"
            : App.Settings.LyricsRunPaused ? $"Paused: {far}"
            : SystemParameters.PowerLineStatus == PowerLineStatus.Offline ? $"Waiting for the charger: {far}"
            : run.Waiting ? $"The lyric sites are busy, so it is waiting: {far}"
            : far;
    }

    private static async Task<Lyrics?> TryFindAsync(OnlineLyrics online, Track track)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45)); // each site has its own, shorter limit
            return await Task.Run(() => online.FindAsync(track, limit.Token));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException or IOException)
        {
            return null; // could not be asked: tried again the next time the song plays
        }
    }

    private async Task FindOnlineLyricsAsync(Track track, Lyrics? have, int token)
    {
        if (have is null)
            SetLyrics(null, "Looking for lyrics online...");
        var found = await TryFindAsync(Online, track);
        // lyrics the song already has give way only to word times that surely belong to it
        if (token == _lyricsToken && (have is null || (have.Synced ? found is { HasWords: true, Unsure: false } : found is { Synced: true })))
            SetLyrics(found ?? have, "No lyrics for this song");
    }

    /// <summary>The next few songs in the queue are looked up while this one plays.</summary>
    private async Task LookAheadAsync(int token)
    {
        foreach (var track in _playback.Queue.Skip(_playback.Index + 1).Take(LyricsAhead).Append(_playback.UpNext).OfType<Track>().Distinct().ToList())
        {
            if (token != _lyricsToken || !App.Settings.OnlineLyrics)
                return;
            if (Online.Look(track).Settled)
                continue;
            try
            {
                if (await _service.LyricsAsync(track) is { HasWords: true })
                    continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                continue;
            }
            await TryFindAsync(Online, track);
            await Task.Delay(1000);
        }
    }
}
