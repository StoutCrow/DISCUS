using System.Net.Http;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// "Keep playing", sharing links, and hooks for the settings in SettingsWindow.Extras.cs.
public partial class MainWindow
{
    private const int KeptSongs = 25; // as on the phone
    private int _mixesBuilding;
    private bool _keepingOn;
    private Track? _keptFor; // asked once per song, also when nothing was close

    /// <summary>The last song of the queue is on: similar songs are put behind it.</summary>
    internal void KeepPlayingIfOut()
    {
        if (!App.Settings.KeepPlaying || _keepingOn || _mixesBuilding > 0 || DjOn || TapeAt(default) is not null || !_playback.RunsOut
            || _playback.Current is not { } seed || ReferenceEquals(seed, _keptFor))
            return;
        _keptFor = seed;
        RunAsync(() => KeepPlayingFromAsync(seed));
    }

    private async Task KeepPlayingFromAsync(Track seed)
    {
        _keepingOn = true;
        try
        {
            var run = _mixRun;
            var queued = _playback.Queue.Select(SongMix.SongKey).ToHashSet();
            var picks = await PickAsync([seed], [], queued, KeptSongs);
            // meanwhile something else may have been picked, queued or asked for
            if (picks.Count == 0 || run != _mixRun || _mixesBuilding > 0 || !App.Settings.KeepPlaying
                || !_playback.RunsOut || !ReferenceEquals(_playback.Current, seed))
                return;
            _mixSeeds = [seed];
            _mixDisliked = [];
            _playback.Enqueue(picks.Select(p => p.Track).ToList());
            Explain(picks);
        }
        finally
        {
            _keepingOn = false;
        }
    }

    // ---- speed ----

    internal float Speed => _player.Speed;

    /// <summary>Until the app is closed, as on the phone.</summary>
    internal void SetSpeed(float speed)
    {
        if (_rooms.Count > 0 && speed != 1)
        {
            SayInList("Speed stays at 1× while other rooms play along.");
            return;
        }
        _player.Speed = speed;
        SpeedText.Text = $"Playing at {speed}×";
        SpeedText.Visibility = speed == 1 ? Visibility.Collapsed : Visibility.Visible;
        if (_media is not null)
        {
            _media.Speed = speed;
            _media.UpdateTimeline(_playback.Position, _playback.Duration, _playback.State == PlaybackState.Playing);
        }
    }

    // ---- sharing ----

    /// <summary>A server song is shared as a link; one only on this PC as its name, album and artist.</summary>
    private void AddShare(List<(string Text, Action Run)> items, Track song)
    {
        if (song.Source == TrackSource.Server && _client is not null)
            items.Add(("Share a link...", () => RunAsync(() => ShareLinkAsync(song.Id, song.Title))));
        else
            items.Add(("Copy song details", () => CopyText(
                string.Join("\n", new[] { song.Title, song.Artist, song.Album }.Where(s => !string.IsNullOrWhiteSpace(s))),
                "Copied the song's details.")));
    }

    private void AddShare(List<(string Text, Action Run)> items, LibraryGroup group)
    {
        if (_client is not null && group is { ServerId: { } id, IsOwn: false, Kind: GroupKind.Album or GroupKind.Playlist })
            items.Add(("Share a link...", () => RunAsync(() => ShareLinkAsync(id, group.Name))));
    }

    private async Task ShareLinkAsync(string id, string name)
    {
        if (_client is not { } client)
            return;
        var host = new Uri(Core.Subsonic.SubsonicClient.NormalizeUrl(App.Settings.ServerUrl!)).Authority;
        // asked first: making the link is what publishes it
        if (!PromptWindow.Confirm(this, "Share a link",
                $"Make a link to \"{name}\"?\n\nThe link shows your server's address ({host}). Anyone who has it can play the music "
                + "without signing in. It does not contain your user name or password.", "Make link"))
            return;
        try
        {
            var url = await client.CreateShareAsync(id);
            CopyText(url, $"Link copied: {url}");
        }
        catch (Exception ex) when (ex is Core.Subsonic.SubsonicException or HttpRequestException or OperationCanceledException)
        {
            SayInList($"Could not make a link. {ex.Message}");
        }
    }

    private void CopyText(string text, string done)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            SayInList(done);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            SayInList($"The clipboard is busy. Try again. {text}");
        }
    }

    /// <summary>After the online lyrics switch changed: the current song is looked at again.</summary>
    internal void ReloadLyrics()
    {
        if (_lyricsFor is null)
            return;
        _lyricsFor = null;
        EnsureLyrics(_playback.Current);
    }
}
