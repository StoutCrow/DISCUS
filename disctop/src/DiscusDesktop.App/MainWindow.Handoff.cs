using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.App;

// Pick up where you left off: the queue, song and position travel through the server.
// Rules: only a PC that is playing (or has just paused) saves, so an idle one never overwrites what another device left;
// the server is read before the first save, and another device's queue is only ever offered, never loaded unasked.
public partial class MainWindow
{
    private QueueHandoff? _handoff;
    private ServerQueue? _offered;
    private readonly DispatcherTimer _handoffSoon = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _handoffWhilePlaying = new() { Interval = TimeSpan.FromSeconds(20) };
    private (int, int, PlaybackState) _handedOff;
    private bool _handoffRead; // the server's queue has been looked at since this PC last played
    private bool _handoffBusy;
    private bool _handoffAgain;
    private long _handoffReadAt;
    private int _leftOut;

    private void InitHandoff()
    {
        _handoffSoon.Tick += (_, _) => { _handoffSoon.Stop(); _ = SaveHandoffAsync(); };
        _handoffWhilePlaying.Tick += (_, _) => _ = SaveHandoffAsync();
        _playback.Changed += OnQueueToHandOff;
        Activated += (_, _) =>
        {
            // coming back to the PC, perhaps from the phone
            if (_playback.State != PlaybackState.Playing && Environment.TickCount64 - _handoffReadAt > 10_000)
                _ = ReadHandoffAsync();
            if (Environment.TickCount64 - _burnReadAt > 10_000)
                _ = ReadBurnRequestAsync();
        };
        Closing += OnClosingHandoff;
    }

    private void StartHandoff(SubsonicClient client)
    {
        _handoff = new QueueHandoff(client);
        _handoffRead = false;
        _leftOut = 0;
        _handedOff = default;
        OnQueueToHandOff(); // something may be playing already, from before the server answered
        _ = ReadHandoffAsync();
        _ = ReadBurnRequestAsync();
    }

    private void StopHandoff()
    {
        _handoff = null;
        _handoffSoon.Stop();
        _handoffWhilePlaying.Stop();
        ShowOffer(null);
    }

    private static bool IsSameSong(Track a, Track b) =>
        (a.Source == TrackSource.Server && b.Source == TrackSource.Server && a.Id == b.Id)
        || UnifiedLibrary.DedupeKey(a) == UnifiedLibrary.DedupeKey(b);

    private void OnQueueToHandOff()
    {
        if (_playback.Opening)
            return;
        if (_offered is { } offered && _playback.Current is { } current && IsSameSong(current, offered.Tracks[offered.Index]))
            ShowOffer(null);
        var now = (_playback.QueueVersion, _playback.Index, _playback.State);
        if (now == _handedOff)
            return;
        var wasPlaying = _handedOff.Item3 == PlaybackState.Playing;
        _handedOff = now;
        _handoffWhilePlaying.IsEnabled = _handoff is not null && now.State == PlaybackState.Playing;
        _handoffSoon.Stop();
        // Stopped saves nothing; a paused queue is saved when it is paused and when it is edited
        if (_handoff is null || now.State == PlaybackState.Stopped)
            return;
        if (!wasPlaying && now.State == PlaybackState.Playing)
            _handoffRead = false; // another device may have played meanwhile: look before writing over it
        _handoffSoon.Start();
    }

    private static bool IsServerTrouble(Exception ex) => ex is HttpRequestException or SubsonicException or TaskCanceledException;

    private async Task<bool> ReadHandoffAsync()
    {
        if (_handoff is null || _client is not { } client)
            return false;
        _handoffReadAt = Environment.TickCount64;
        ServerQueue? saved;
        try
        {
            saved = await client.GetPlayQueueAsync();
        }
        catch (Exception ex) when (IsServerTrouble(ex))
        {
            return false; // a server without the call, or out of reach: nothing to offer
        }
        if (client != _client)
            return false;
        _handoffRead = true;
        if (QueueHandoff.ShouldOffer(saved, App.Settings.HandoffSeen, _playback.Current, _playback.Position))
            ShowOffer(saved);
        else if (saved?.ChangedBy != SubsonicClient.ClientName)
            ShowOffer(null); // while the queue there is this PC's own, an offer already on screen stays
        return true;
    }

    /// <summary>One save at a time, so an older one never lands after a newer one.</summary>
    private async Task SaveHandoffAsync()
    {
        if (_handoffBusy)
        {
            _handoffAgain = true;
            return;
        }
        _handoffBusy = true;
        try
        {
            do
            {
                _handoffAgain = false;
                if (_handoff is not { } handoff || _playback.State == PlaybackState.Stopped || _playback.Opening)
                    break;
                if (!_handoffRead && !await ReadHandoffAsync())
                    break; // never write over a queue that could not be read
                if (handoff != _handoff || _playback.State == PlaybackState.Stopped)
                    break;
                var left = await handoff.SaveAsync(_playback.Queue, _playback.Index, _playback.Position);
                if (left != _leftOut && left > 0)
                    SayInList(left == 1 ? "1 song is only on this PC, so your other devices will not see it."
                        : $"{left} songs are only on this PC, so your other devices will not see them.");
                _leftOut = left;
            } while (_handoffAgain);
        }
        catch (Exception ex) when (IsServerTrouble(ex))
        {
            // the next change or tick tries again
        }
        finally
        {
            _handoffBusy = false;
        }
    }

    private bool _handoffClosing;
    private bool _handoffClosingDone;

    /// <summary>The place at the moment of closing, saved asynchronously so the UI thread never blocks.</summary>
    private async void OnClosingHandoff(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (e.Cancel || _handoffClosingDone)
            return;
        // playing, or paused so recently that the pause has not been saved yet
        if (_handoff is not { } handoff || !_handoffRead
            || !(_playback.State == PlaybackState.Playing || _playback.State == PlaybackState.Paused && _handoffSoon.IsEnabled))
            return;
        e.Cancel = true;
        if (_handoffClosing)
            return;
        _handoffClosing = true;
        var (queue, index, position) = (_playback.Queue.ToList(), _playback.Index, _playback.Position);
        Hide();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await handoff.SaveAsync(queue, index, position, limit.Token);
        }
        catch
        {
            // best-effort on close; never block or fail shutdown
        }
        finally
        {
            _handoffClosingDone = true;
            Close();
        }
    }

    private void ShowOffer(ServerQueue? saved)
    {
        _offered = saved;
        if (saved is null)
        {
            HandoffBar.Visibility = Visibility.Collapsed;
            return;
        }
        var song = saved.Tracks[saved.Index];
        if (_playback.Current is { } current && _playback.State is PlaybackState.Playing or PlaybackState.Paused && IsSameSong(current, song))
        {
            HandoffBar.Visibility = Visibility.Collapsed;
            return;
        }
        var from = saved.ChangedBy.Length > 0 ? saved.ChangedBy : "another device";
        var artist = TrackFormat.FormatDisplayArtist(song.Artist);
        var by = string.IsNullOrWhiteSpace(artist) ? "" : $" by {artist}";
        HandoffText.Text = $"Continue from {from}: {song.Title}{by} at {(int)saved.Position.TotalMinutes}:{saved.Position.Seconds:00}, "
            + (saved.Tracks.Count == 1 ? "1 song" : $"{saved.Tracks.Count} songs") + " in the queue";
        HandoffBar.Visibility = Visibility.Visible;
    }

    private void RememberOffer()
    {
        if (_offered is not { } saved)
            return;
        App.Settings.HandoffSeen = saved.Changed;
        ShowOffer(null);
        SavePlayModes();
    }

    private void HandoffContinue_Click(object sender, RoutedEventArgs e)
    {
        if (_offered is not { } saved)
            return;
        RememberOffer();
        RunAsync(() => _playback.ContinueAsync(saved.Tracks, saved.Index, saved.Position));
    }

    private void HandoffDismiss_Click(object sender, RoutedEventArgs e) => RememberOffer();

    // ---- a CD the web app asks for ----

    private BurnRequest? _burn;
    private long _burnReadAt;

    private async Task ReadBurnRequestAsync()
    {
        if (_client is not { } client)
            return;
        _burnReadAt = Environment.TickCount64;
        try
        {
            var asked = await BurnRequest.NextAsync(client);
            if (client != _client)
                return;
            _burn = asked;
        }
        catch (Exception ex) when (IsServerTrouble(ex))
        {
            return; // asked again the next time the window comes to the front
        }
        BurnBar.Visibility = _burn is null ? Visibility.Collapsed : Visibility.Visible;
        if (_burn is not null)
            BurnText.Text = $"The web app asks for a CD: {_burn.Name}, " + (_burn.Songs.Count == 1 ? "1 song" : $"{_burn.Songs.Count} songs");
    }

    private void BurnOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_burn is not { } asked)
            return;
        OpenBurnWindow(asked.Songs);
        AnswerBurn();
    }

    private void BurnDismiss_Click(object sender, RoutedEventArgs e) => AnswerBurn();

    /// <summary>Answered: the playlist that carried it goes, and the next one shows if there is one.</summary>
    private async void AnswerBurn()
    {
        var asked = _burn;
        _burn = null;
        BurnBar.Visibility = Visibility.Collapsed;
        if (asked is null || _client is not { } client)
            return;
        try
        {
            await client.DeletePlaylistAsync(asked.PlaylistId);
        }
        catch (Exception ex) when (IsServerTrouble(ex))
        {
            return;
        }
        await ReadBurnRequestAsync();
    }
}
