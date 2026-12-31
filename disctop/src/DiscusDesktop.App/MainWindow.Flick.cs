using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// Flick to send: a paired phone on the same network can send what it plays here, and the other way round.
// Off until turned on in Settings. Nothing about the server, the files or the pairing secrets is shown or logged.
public partial class MainWindow
{
    private sealed record Before(List<Track> Queue, int Index, TimeSpan Position, PlaybackState State, bool Shuffle, RepeatMode Repeat);

    private FlickStore? _flickStore;
    private FlickServer? _flick;
    private FlickAnnouncement? _flickNews;
    private IReadOnlyList<FlickLan> _flickLans = [];
    private IReadOnlyList<Guid> _blockedNetworks = [];
    private IReadOnlyList<Guid> _allowedNetworks = [];
    private int _networkAsks; // times Windows had not yet said what kind of network it is
    private Before? _beforeFlick;
    private (string Id, Track Song, string Phone)? _flickSent;
    private readonly DispatcherTimer _networkSettled = new() { Interval = TimeSpan.FromSeconds(2) };
    private Point _coverPressed;
    private bool _coverDown;

    /// <summary>Why the phone cannot reach this PC, or what to do next; for the Settings page.</summary>
    internal string FlickStatus { get; private set; } = "Off.";

    internal event Action? FlickChanged;

    private void InitFlick()
    {
        _networkSettled.Tick += (_, _) =>
        {
            _networkSettled.Stop();
            if (App.Settings.FlickEnabled)
                OfferFlick();
        };
        NetworkAddressChangedEventHandler changed = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _networkAsks = 0;
            _networkSettled.Stop();
            _networkSettled.Start();
        });
        NetworkChange.NetworkAddressChanged += changed;
        Closed += (_, _) =>
        {
            NetworkChange.NetworkAddressChanged -= changed;
            StopFlick();
        };
        foreach (var cover in new FrameworkElement[] { CoverHost, MiniCoverHost })
        {
            cover.PreviewMouseLeftButtonDown += (s, e) => (_coverDown, _coverPressed) = (true, e.GetPosition(this));
            cover.PreviewMouseLeftButtonUp += (s, e) => _coverDown = false;
            cover.MouseMove += Cover_MouseMove;
        }
        Activated += (_, _) => RecheckFlick();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => SetFlick(App.Settings.FlickEnabled));
    }

    /// <summary>Looks again while there is nothing to offer: Windows says nothing when a network is changed to Private.</summary>
    internal void RecheckFlick()
    {
        if (App.Settings.FlickEnabled && (_flick is null || _flickLans.Count == 0))
            OfferFlick();
    }

    internal void SetFlick(bool on)
    {
        if (App.Settings.FlickEnabled != on)
        {
            App.Settings.FlickEnabled = on;
            if (App.SaveSettings() is { } error)
                ConnectionStatus.Text = error;
        }
        SendToPhoneButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on)
            OfferFlick();
        else
        {
            StopFlick();
            FlickStatus = "Off.";
            FlickChanged?.Invoke();
        }
    }

    /// <summary>Starts listening and announcing, or brings both up to date after the network changed.</summary>
    private void OfferFlick()
    {
        var bind = IPAddress.Any;
#if DEBUG
        // tests stay on this machine: nothing is opened to the network, so Windows asks nothing
        if (IPAddress.TryParse(Environment.GetEnvironmentVariable("DISCUS_FLICK_BIND"), out var only))
            bind = only;
#endif
        var local = IPAddress.IsLoopback(bind);
        var (lans, blocked, allowed, unknown) = local
            ? ([new FlickLan(IPAddress.Loopback, 8, false)], [], [], false)
            : FlickNetwork.Find(App.Settings.FlickSharedNetworks);
        if (unknown && ++_networkAsks <= 5)
            _networkSettled.Start(); // a network just joined: ask again in a moment
        (_flickLans, _blockedNetworks, _allowedNetworks) = (lans, blocked, allowed);
        _flickNews?.Dispose();
        _flickNews = null;
        try
        {
            if (lans.Count == 0)
                FlickStatus = blocked.Count > 0
                    ? "Windows marks this network as public, so Disctop does not offer itself on it unless you allow it below."
                    : unknown ? "Windows has not said yet what kind of network this is."
                    : "This PC is not on a network a phone can reach it on.";
            else
            {
                _flickStore ??= new FlickStore(App.SettingsDir);
                if (_flick is null)
                {
                    _flick = new FlickServer(_flickStore, Environment.MachineName, bind)
                    {
                        Admits = (from, to) => FlickNetwork.Accepts(_flickLans, from, to),
                        ConfirmPair = name => Dispatcher.InvokeAsync(() => ConfirmPhone(name)).Task,
                        ConfirmTv = (name, number) => Dispatcher.InvokeAsync(() => ConfirmTv(name, number)).Task,
                        Received = (phone, handoff, ct) => Dispatcher.InvokeAsync(() => ReceiveFlickAsync(phone, handoff, ct)).Task.Unwrap(),
                        GetManifests = (phone, _) => Dispatcher.InvokeAsync(() => BuildManifests(phone)).Task,
                        MergeManifests = (phone, incoming, _) => Dispatcher.InvokeAsync(() => MergePhoneManifests(phone, incoming)).Task,
                    };
                    _flick.Changed += () => Dispatcher.BeginInvoke(() => FlickChanged?.Invoke());
                    _flick.RoomSaid += (phone, message) => Dispatcher.BeginInvoke(() => OnRoomSaid(phone, message));
                    _flick.RemoteSaid += (phone, message) => Dispatcher.BeginInvoke(() => OnRemoteSaid(phone, message));
                    _flick.LateResult += (id, result) => Dispatcher.BeginInvoke(() => LateFlickResult(id, result));
                    _flick.Start();
                }
                if (!local)
                    _flickNews = new FlickAnnouncement(Environment.MachineName, _flickStore.Id, lans[0].Address, _flick.Port);
                FlickStatus = "On. Your phone finds this PC while both are on the same network.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SocketException or CryptographicException)
        {
            StopFlick();
            FlickStatus = "Could not start. Turn it off and on to try again.";
        }
        FlickChanged?.Invoke();
    }

    private void StopFlick()
    {
        _flickNews?.Dispose();
        _flickNews = null;
        _flick?.Dispose();
        _flick = null;
    }

    /// <summary>For the Settings page: null when no public network is connected, else whether it is allowed.</summary>
    internal bool? SharedNetworkAllowed => !App.Settings.FlickEnabled ? null : _allowedNetworks.Count > 0 ? true : _blockedNetworks.Count > 0 ? false : null;

    internal void AllowSharedNetwork(bool allow)
    {
        if (allow)
            App.Settings.FlickSharedNetworks = [.. App.Settings.FlickSharedNetworks.Union(_blockedNetworks)];
        else
        {
            App.Settings.FlickSharedNetworks = [.. App.Settings.FlickSharedNetworks.Except(_allowedNetworks)];
            StopFlick(); // drops the phones connected over it
        }
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
        OfferFlick();
    }

    private bool ConfirmPhone(string name)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
            ?? Application.Current.Windows.OfType<Window>().LastOrDefault(w => w.IsVisible) ?? this;
        return PromptWindow.ConfirmRemoval(owner, "Pair a phone",
            $"Pair with {name}? It will be able to play music on this PC and receive what you send it.", "Pair");
    }

    private bool ConfirmTv(string name, string number)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
            ?? Application.Current.Windows.OfType<Window>().LastOrDefault(w => w.IsVisible) ?? this;
        return PromptWindow.ConfirmRemoval(owner, "Pair a TV",
            $"Pair with {name}? Say yes only if the TV shows this number:\n\n{number[..3]} {number[3..]}", "Same number, pair");
    }

    // ---- for the Settings page ----

    internal IReadOnlyList<(string Device, string Name, bool Connected)> PairedPhones()
    {
        if (_flickStore is null)
            return [];
        var here = _flick?.ConnectedPhones.Select(p => p.Device).ToHashSet() ?? [];
        return [.. _flickStore.Phones.Select(p => (p.Device, p.Name, here.Contains(p.Device)))];
    }

    internal void UnpairPhone(string device)
    {
        if (_flick is not null)
            _flick.Unpair(device);
        else
            _flickStore?.Unpair(device);
        FlickChanged?.Invoke();
    }

    internal bool CanPair => _flick is not null && _flickLans.Count > 0;

    /// <summary>A link for one phone, good for two minutes; null when this PC cannot be reached now.</summary>
    internal string? InvitePhone() => CanPair ? _flick!.Invite(_flickLans[0].Address.ToString()) : null;

    internal void CancelPhoneInvite() => _flick?.CancelInvite();

    internal void OpenTvPairing() => _flick?.OpenTvPairing();

    // ---- phone to PC ----

    private async Task<FlickResult> ReceiveFlickAsync(FlickPhone phone, FlickHandoff handoff, CancellationToken ct)
    {
        var sinceArrival = Stopwatch.StartNew();
        var found = await FlickSongs.FindAsync(handoff, _service.LocalTracks, _client, TimeSpan.FromSeconds(10), ct);
        if (found is not { } songs)
            return FlickResult.Failed("song-not-found");
        ct.ThrowIfCancellationRequested();
        LeaveRoom(phone.Device); // it hands its own queue over instead of following this one
        var before = new Before([.. _playback.Queue], _playback.Index, _playback.Position, _playback.State, _playback.Shuffle, _playback.Repeat);
        _playback.Shuffle = false; // the order sent is the order played
        _playback.Repeat = handoff.Repeat;
        var song = songs.Tracks[songs.Index];
        TimeSpan Place()
        {
            var at = TimeSpan.FromMilliseconds(handoff.PositionMs) + (handoff.Playing ? sinceArrival.Elapsed : TimeSpan.Zero);
            var last = song.Duration - TimeSpan.FromSeconds(1);
            return song.Duration > TimeSpan.Zero && at > last ? (last > TimeSpan.Zero ? last : TimeSpan.Zero) : at;
        }
        if (handoff.Playing)
        {
            try
            {
                await _playback.ContinueAsync(songs.Tracks, songs.Index, Place());
            }
            catch
            {
                await RestoreAsync(before);
                throw;
            }
            var playing = _playback.State == PlaybackState.Playing && _playback.Current is { } now && PlaybackController.Same(now, song);
            if (ct.IsCancellationRequested || !playing)
            {
                await RestoreAsync(before);
                ct.ThrowIfCancellationRequested();
                return FlickResult.Failed("error");
            }
            if (Place() - _playback.Position > TimeSpan.FromSeconds(2))
                _playback.Seek(Place()); // opening took a while: catch up with where the phone is
        }
        else
            _playback.Load(songs.Tracks, songs.Index, Place());
        ShowPlayModes();
        ShowOffer(null); // an older queue from the server is beside the point now
        _handoffRead = true;
        _beforeFlick = before;
        ShowFlick($"{(handoff.Playing ? "Playing" : "Ready to play")} what {phone.Name} sent."
            + LeftOut(songs.Skipped - songs.Unchecked, songs.Unchecked), undo: true);
        return new FlickResult(true, songs.Skipped);
    }

    private static string LeftOut(int missing, int unchecked_) =>
        (missing == 0 ? "" : missing == 1 ? " 1 song is not on this PC." : $" {missing} songs are not on this PC.")
        + (unchecked_ == 0 ? "" : unchecked_ == 1 ? " 1 song was left out because the server was too slow to check it."
            : $" {unchecked_} songs were left out because the server was too slow to check them.");

    /// <summary>Puts back the queue, the place in it and the modes from before a phone's queue arrived.</summary>
    private async Task RestoreAsync(Before before)
    {
        _playback.Stop();
        _playback.Shuffle = before.Shuffle;
        _playback.Repeat = before.Repeat;
        if (before.State == PlaybackState.Playing && before.Index >= 0 && before.Index < before.Queue.Count)
            await _playback.ContinueAsync(before.Queue, before.Index, before.Position);
        else
            _playback.Load(before.Queue, before.Index, before.Position);
        ShowPlayModes();
    }

    private void FlickUndo_Click(object sender, RoutedEventArgs e)
    {
        if (_beforeFlick is not { } before)
            return;
        ShowFlick(null);
        RunAsync(() => RestoreAsync(before));
    }

    private void FlickDismiss_Click(object sender, RoutedEventArgs e) => ShowFlick(null);

    private void ShowFlick(string? text, bool undo = false)
    {
        if (!undo)
            _beforeFlick = null;
        FlickBar.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        FlickText.Text = text ?? "";
        FlickUndo.Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- PC to phone ----

    private IReadOnlyList<FlickPhone> PhonesHere => _flick?.ConnectedPhones ?? [];

    private string NoPhone => _flick is null ? FlickStatus
        : PairedPhones().Count == 0 ? "Pair a phone first, in Settings, under Phone."
        : "Open Discus on your phone, on the same network, to send music to it.";

    private void SendToPhoneButton_Click(object sender, RoutedEventArgs e)
    {
        var phones = PhonesHere;
        if (phones.Count == 0)
            ShowFlick(NoPhone);
        else if (phones.Count == 1)
            RunAsync(() => FlickToAsync(phones[0]));
        else
            // the app's own dark menu; a WPF ContextMenu shows white
            ShowMenu(SendToPhoneButton, phones.Select(phone => (phone.Name, (Action)(() => RunAsync(() => FlickToAsync(phone))))).ToList());
    }

    private async Task FlickToAsync(FlickPhone phone)
    {
        if (_flick is not { } flick || _playback.Current is not { } song)
            return;
        LeaveRoom(phone.Device); // it takes over instead of playing along
        var handoff = FlickSongs.FromQueue(Guid.NewGuid().ToString(), _playback.Queue, _playback.Index, _playback.Position,
            _playback.State == PlaybackState.Playing, _playback.Repeat);
        _flickSent = (handoff.Id, song, phone.Name);
        ShowFlick($"Sending to {phone.Name}...");
        if (SystemParameters.ClientAreaAnimation && !App.Settings.ReducedEffects)
        {
            var nudge = new TranslateTransform();
            SendToPhoneButton.RenderTransform = nudge;
            var anim = new DoubleAnimation(0, -4, TimeSpan.FromMilliseconds(120))
            {
                AutoReverse = true,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Timeline.SetDesiredFrameRate(anim, 60);
            nudge.BeginAnimation(TranslateTransform.YProperty, anim);
        }
        var result = await flick.SendAsync(phone.Device, handoff);
        if (result is null)
            ShowFlick($"{phone.Name} did not answer, so this PC carries on.");
        else
            FlickAnswered(song, phone.Name, result);
    }

    private void LateFlickResult(string id, FlickResult result)
    {
        if (_flickSent is { } sent && sent.Id == id && result.Ok)
            FlickAnswered(sent.Song, sent.Phone, result);
    }

    /// <summary>This PC pauses only once the phone says it plays, and only if it is still on the song that was sent.</summary>
    private void FlickAnswered(Track song, string phone, FlickResult result)
    {
        if (!result.Ok)
        {
            ShowFlick(result.Reason switch
            {
                "song-not-found" => $"{phone} does not have this song, so it stays here.",
                "busy" => $"{phone} is busy. Try again in a moment.",
                _ => $"{phone} could not play it, so it stays here.",
            });
            return;
        }
        if (_playback.State == PlaybackState.Playing && _playback.Current is { } now && PlaybackController.Same(now, song))
        {
            _playback.Pause();
            _handoffSoon.Stop(); // the phone has the newer queue: do not save this one over it
        }
        ShowFlick($"Sent to {phone}."
            + (result.Skipped == 0 ? "" : result.Skipped == 1 ? " 1 song is not on it." : $" {result.Skipped} songs are not on it."));
        if (SystemParameters.ClientAreaAnimation && !App.Settings.ReducedEffects)
        {
            var scale = new ScaleTransform(1, 1);
            SendToPhoneButton.RenderTransformOrigin = new Point(0.5, 0.5);
            SendToPhoneButton.RenderTransform = scale;
            var pop = new DoubleAnimation(1, 1.18, TimeSpan.FromMilliseconds(120))
            {
                AutoReverse = true,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Timeline.SetDesiredFrameRate(pop, 60);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
    }

    // ---- dragging the cover onto a phone ----

    private void Cover_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_coverDown || e.LeftButton != MouseButtonState.Pressed)
        {
            _coverDown = false;
            return;
        }
        var moved = e.GetPosition(this) - _coverPressed;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        _coverDown = false;
        if (!App.Settings.FlickEnabled || _playback.Current is null)
            return;
        ShowDropTargets();
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(FlickPhone), "cover"), DragDropEffects.Move);
        }
        finally
        {
            FlickDrop.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowDropTargets()
    {
        FlickTargets.Children.Clear();
        var phones = PhonesHere;
        FlickDropTitle.Text = phones.Count == 0 ? NoPhone : "Drop the cover on a phone";
        foreach (var phone in phones)
        {
            var target = new Button
            {
                Content = new TextBlock { Text = phone.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                Style = (Style)FindResource("Btn"), MinWidth = 180, MinHeight = 96, FontSize = 16,
                Margin = new Thickness(8), AllowDrop = true,
            };
            target.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(typeof(FlickPhone)) ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            target.Drop += (_, e) =>
            {
                e.Handled = true;
                if (e.Data.GetDataPresent(typeof(FlickPhone)))
                    Dispatcher.BeginInvoke(() => RunAsync(() => FlickToAsync(phone))); // after the drag has ended
            };
            FlickTargets.Children.Add(target);
        }
        FlickDrop.Visibility = Visibility.Visible;
    }

    private ManifestBundle BuildManifests(FlickPhone phone)
    {
        var job = Syncs.Start("phone-manifests", $"Sharing mixtapes & diary with {phone.Name}");
        try
        {
            Diary.Read();
            var bundle = new ManifestBundle(
                Version: 1,
                ExportedAt: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Mixtapes: Tapes.All,
                DiaryEvents: Diary.Events());
            job.Finish($"Shared {bundle.Mixtapes?.Count ?? 0} mixtapes & {bundle.DiaryEvents?.Count ?? 0} diary events with {phone.Name}");
            return bundle;
        }
        catch (Exception ex)
        {
            job.Fail($"Could not share with {phone.Name}: {ex.Message}");
            throw;
        }
    }

    private ManifestBundle MergePhoneManifests(FlickPhone phone, ManifestBundle incoming)
    {
        var job = Syncs.Start("phone-manifests", $"Syncing mixtapes & diary with {phone.Name}");
        try
        {
            Diary.Read();
            var currentTapes = Tapes.All;
            var currentEvents = Diary.Events();
            var current = new ManifestBundle(
                Version: 1,
                ExportedAt: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Mixtapes: currentTapes,
                DiaryEvents: currentEvents);
            var merged = ManifestSync.Merge(current, incoming);

            var existingTapes = currentTapes.ToDictionary(t => t.Id, StringComparer.Ordinal);
            var tapeUpdates = 0;
            foreach (var tape in merged.Mixtapes ?? [])
            {
                if (!existingTapes.TryGetValue(tape.Id, out var prev) || tape.ChangedAt > prev.ChangedAt)
                {
                    Tapes.Put(tape);
                    tapeUpdates++;
                }
            }

            var existingEvents = currentEvents.ToDictionary(e => e.Id, StringComparer.Ordinal);
            var eventUpdates = 0;
            foreach (var ev in merged.DiaryEvents ?? [])
            {
                var prev = existingEvents.GetValueOrDefault(ev.Id);
                var infoChanged = prev is null || ev.Info.ChangedAt > prev.Info.ChangedAt;
                var songsChanged = ev.Songs.Count > 0 && (prev is null || !ev.Songs.SequenceEqual(prev.Songs));
                if (infoChanged && (ev.Info.Removed == true || !string.IsNullOrWhiteSpace(ev.Info.Title) || !string.IsNullOrWhiteSpace(ev.Info.Artist)))
                    Diary.Put(ev.Info);
                if (songsChanged)
                    Diary.SetSongs(ev.Id, ev.Songs);
                if (infoChanged || songsChanged)
                    eventUpdates++;
            }

            var summary = tapeUpdates == 0 && eventUpdates == 0
                ? $"Up to date with {phone.Name}"
                : $"Synced with {phone.Name}: {tapeUpdates} mixtapes, {eventUpdates} diary events";
            job.Finish(summary);
            return merged with { Mixtapes = Tapes.All, DiaryEvents = Diary.Events() };
        }
        catch (Exception ex)
        {
            job.Fail($"Sync with {phone.Name} failed: {ex.Message}");
            throw;
        }
    }
}
