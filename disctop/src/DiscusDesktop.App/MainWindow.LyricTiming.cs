using System.IO;
using System.Windows;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// What the lyric timing editor (LyricTimingWindow) needs from the player and the lyrics panel.
public partial class MainWindow
{
    private HandLyrics? _hand;
    private LyricTimingWindow? _timing;

    internal HandLyrics Hand => _hand ??= new HandLyrics(Path.Combine(App.SettingsDir, "lyrics-timed"));

    internal PlaybackController Player => _playback;

    /// <summary>The song time being heard now, as the lyrics are shown: the output's delay and the Lyrics page's offset taken off.</summary>
    internal double HeardMs => _playback.Position.TotalMilliseconds - App.Settings.Lyrics.OffsetMs
        - AudioLevels.LatencySeconds * 600 * _player.Speed
        - (_player.Speed == 1 ? 0 : 58); // the speed change reads that far ahead of what comes out

    internal void TimePlayingSong()
    {
        if (_playback.Current is { } track)
            RunAsync(() => ShowLyricTimingAsync(track));
        else
            SayInList("Play the song you want to time first.");
    }

    internal async Task ShowLyricTimingAsync(Track track)
    {
        if (_timing is { } open)
        {
            // an unsaved timing is never thrown away for another song
            if (PlaybackController.Same(open.Song, track) || open.Unsaved)
            {
                ShowPage(open);
                if (!PlaybackController.Same(open.Song, track))
                    open.Warn($"Save or close {open.Song.Title} first, then time {track.Title}.");
                return;
            }
            open.Close();
        }
        var lyrics = Hand.Load(track) ?? await OriginalLyricsAsync(track);
        if (lyrics is null || lyrics.Lines.All(l => string.IsNullOrWhiteSpace(l.Text)))
        {
            var none = $"There are no words for {track.Title} yet, so there is nothing to time.";
            if (_shownPage?.Source is LyricsPassWindow pass)
                pass.StatusText.Text = none; // the list is behind this page
            else
                SayInList(none);
            return;
        }
        if (_timing is not null)
            return; // opened while this one was loading
        _timing = new LyricTimingWindow(this, track, lyrics);
        _timing.Closed += (_, _) => _timing = null;
        ShowPage(_timing);
    }

    /// <summary>What the panel would show without a hand timing.</summary>
    internal async Task<Lyrics?> OriginalLyricsAsync(Track track)
    {
        Lyrics? own = null;
        try
        {
            own = await _service.LyricsAsync(track);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // none of its own
        }
        if (own is { HasWords: true })
            return own;
        var found = Online.Kept(track) ?? (App.Settings.OnlineLyrics ? await TryFindAsync(Online, track) : null);
        return own is null || own.Synced && found is { HasWords: true, Unsure: false } || !own.Synced && found is { Synced: true }
            ? found ?? own : own;
    }

    /// <summary>Shows the draft with the real lyric animation: in the full player where there is one, else in the side panel.</summary>
    internal void PreviewLyrics(Track track, Lyrics draft)
    {
        _lyricsFor = track;
        ++_lyricsToken; // a lookup still under way must not replace the draft
        if (ThemeManager.Profile.Effects && !App.Settings.AnalogMode)
        {
            _fullLyrics = true;
            SetLyrics(draft, "");
            OpenFullPlayer();
        }
        else
        {
            HidePage();
            LyricsTab.IsChecked = true;
            SetLyrics(draft, "");
        }
    }

    /// <summary>After a preview, a save or a restore: the panel reads the song's lyrics again.</summary>
    internal void ReloadShownLyrics()
    {
        _lyricsFor = null;
        if (LyricsTab.IsChecked == true)
            EnsureLyrics(_playback.Current);
    }

    /// <summary>Back to the found lyrics on the phone too.</summary>
    internal void RemoveHandTiming(Track track)
    {
        Hand.Remove(track);
        _ = Task.Run(Online.ShareKept);
    }
}
