using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Full screen: the big player (MainWindow.Analog.cs) over the whole screen, asked for or after a while without a key or the mouse.
public partial class MainWindow
{
    private readonly ScreenControls _pointer = new();
    private DispatcherTimer? _idleWatch;
    private bool _screen, _screenOpenedPlayer, _screenOverFull, _awake, _renderWatchHooked;

    private bool CanRender => IsActive && IsVisible && WindowState != WindowState.Minimized;

    private void EnsureRenderWatch()
    {
        if (_renderWatchHooked)
            return;
        _renderWatchHooked = true;
        Activated += (_, _) => ApplyRenderActivity();
        Deactivated += (_, _) => ApplyRenderActivity();
        StateChanged += (_, _) => ApplyRenderActivity();
        IsVisibleChanged += (_, _) => ApplyRenderActivity();
    }

    /// <summary>Stops rendering loops when the window is unfocused, hidden, or minimized while keeping audio playing; resumes immediately when active and visible.</summary>
    private void ApplyRenderActivity()
    {
        var canRender = CanRender;
        _stage?.Suspend(!canRender || _visualsOpen);
        ApplyBehind(); // the visualizer behind the player stops and goes on with the stage
        if (_visualView is not null)
        {
            if (canRender && (_visualsOpen || _visualLayer?.Visibility == Visibility.Visible))
                _visualView.Start();
            else
                _visualView.Stop();
        }
        if (!canRender)
        {
            if (_logoTurning)
            {
                _logoTurning = false;
                System.Windows.Media.CompositionTarget.Rendering -= OnLogoFrame;
            }
            Logo.StopRollOut();
            if (_framing)
            {
                _framing = false;
                System.Windows.Media.CompositionTarget.Rendering -= OnMachineFrame;
            }
            AudioLevels.Enabled = false;
        }
        else
        {
            UpdateLogo();
            ApplyFrames();
        }
    }

    /// <summary>The PC is only watched while music plays.</summary>
    private void WatchStandby()
    {
        EnsureRenderWatch();
        ApplyRenderActivity();
        if (!CanRender)
            Dispatcher.BeginInvoke(ApplyRenderActivity, DispatcherPriority.Background);
        if (_idleWatch is null)
        {
            _idleWatch = new() { Interval = TimeSpan.FromSeconds(5) };
            _idleWatch.Tick += (_, _) =>
            {
                if (!_screen && Standby.ShouldStart(App.Settings.StandbyMinutes, Idle(), _playback.State == PlaybackState.Playing, Busy))
                    EnterScreen();
            };
        }
        _idleWatch.IsEnabled = _playback.State == PlaybackState.Playing;
        if (_screen || _visualsOpen || Practising)
            KeepDisplayOn(_playback.State == PlaybackState.Playing);
    }

    /// <summary>It never comes up by itself over another program, a page, a dialog, an open menu or a drag, nor over somebody who
    /// is singing along and has no hand on the keys.</summary>
    private bool Busy => !IsActive || Practising || _visualsOpen || _find is { IsVisible: true } || _shownPage is { Source: not HomeWindow } || Mouse.Captured is not null || ArtistHost.Visibility == Visibility.Visible
        || Application.Current.Windows.OfType<Window>().Any(w => w != this && w.IsVisible);

    private void ToggleScreen()
    {
        if (_video is not null && !_full)
            _video.ToggleFull();
        else if (_visualsOpen)
            ToggleVisualScreen();
        else if (_screen)
            LeaveScreen();
        else
            EnterScreen();
    }

    private void EnterScreen()
    {
        if (_screen || _playback.Current is null || AirActive)
            return;
        _screenOverFull = _full;
        _screenOpenedPlayer = !_machineOpen;
        if (_shownPage is null or { Source: HomeWindow })
            OpenMachine(); // over Home too, so leaving lands back there
        if (!_machineOpen)
            return;
        _screen = true;
        Focus(); // off whatever button opened it
        _pointer.Reset();
        SetFullScreen(true);
        Grid.SetRowSpan(_machineLayer!, 5);
        _machineClose!.Visibility = Visibility.Collapsed;
        _machine!.FullScreen = true;
        _machineLayer!.Cursor = Cursors.None;
        CoverTheRest();
        ApplyAnalog();
        KeepDisplayOn(_playback.State == PlaybackState.Playing);
    }

    /// <summary>Back to what was there before.</summary>
    private void LeaveScreen(bool close = true)
    {
        if (!_screen)
            return;
        _screen = false;
        SetFullScreen(false);
        KeepAwakeForDisc();
        (_machineShift.X, _machineShift.Y) = (0, 0);
        Grid.SetRowSpan(_machineLayer!, 3);
        _machineClose!.Visibility = Visibility.Visible;
        _machine!.FullScreen = false;
        _machineLayer!.Cursor = null;
        CoverTheRest();
        ApplyAnalog();
        if (!close || !_screenOpenedPlayer)
            return;
        CloseMachine();
        if (_screenOverFull)
            OpenFullPlayer();
    }

    /// <summary>Esc leaves full screen, then the big player.</summary>
    private bool MachineKeyPressed(Key key)
    {
        if (!_machineOpen || key != Key.Escape)
            return false;
        if (_screen)
            LeaveScreen();
        else
            CloseMachine();
        return true;
    }

    /// <summary>Moving the mouse brings the pointer back; it never leaves full screen.</summary>
    private void PointerMoved(Point at)
    {
        if (!_screen)
            return;
        _pointer.Pointer(at.X, at.Y, _wall.Elapsed);
        if (_pointer.Shown)
            _machineLayer!.Cursor = null;
    }

    private void TickMachine()
    {
        ShowRoomLight(); // the evening comes while it is open
        UpdateAnalogPosition(); // the clock goes on while the music is paused
        if (!_screen)
            return;
        if (_pointer.Tick(_wall.Elapsed, _machine!.Held))
            _machineLayer!.Cursor = Cursors.None;
        // nothing sits on the same spot for hours
        var step = (int)(_wall.Elapsed.TotalSeconds / 45);
        (_machineShift.X, _machineShift.Y) = ((step % 5 - 2) * 2, (step % 3 - 1) * 2);
    }

    // ---- what Windows knows ----

    /// <summary>Only while the screen shows music that is playing; otherwise Windows sleeps as it always does.</summary>
    private void KeepDisplayOn(bool on)
    {
        on |= _realDisc is { Following: true } || _video is { Playing: true };
        if (on == _awake)
            return;
        _awake = on;
        const uint continuous = 0x80000000, system = 1, display = 2;
        SetThreadExecutionState(on ? continuous | system | display : continuous);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size, Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private static TimeSpan Idle()
    {
        var info = new LastInputInfo { Size = 8 };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
    }
}
