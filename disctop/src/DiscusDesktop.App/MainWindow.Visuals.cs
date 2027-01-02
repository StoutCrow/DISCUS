using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The full-screen visualizer: a layer over everything else, so whatever was open (library, full player, a machine, full screen) is
// still there when it closes. The player bar is the window's own; it comes and goes with the mouse.
public partial class MainWindow
{
    private readonly ScreenControls _visualPointer = new();
    private Grid? _visualLayer, _visualTop;
    private ScreenVisualView? _visualView;
    private Button? _visualBack, _visualPick, _visualScreen;
    private DispatcherTimer? _visualTick;
    private IInputElement? _visualFocus;
    private Track? _visualSong;
    private bool _visualsOpen, _visualsCover, _visualsWasFull;
    private int _visualFade;

    private ScreenVisualView? _behind;

    /// <summary>The visuals that the graphics chip draws, behind the player: the same ones, softer, over the backdrop's washes.</summary>
    internal void ApplyBehind()
    {
        SpectrumAnalyzer.Gain = VisualizerPresets.Gain(App.Settings.Reactivity);
        if (_stage is not { Running: true } || !App.Settings.VisualizerOn || EffectsReduced || VisualizerPresets.OnChip(App.Settings.Visualizer) is not { } visual)
        {
            _behind?.Stop();
            if (_behind is not null)
                _behind.Visibility = Visibility.Collapsed;
            return;
        }
        if (_behind is null)
        {
            _behind = new ScreenVisualView
            {
                IsHitTestVisible = false,
                Playing = () => _playback.State == PlaybackState.Playing,
                SongSeconds = SongSeconds,
                Calm = () => !SystemParameters.ClientAreaAnimation,
            };
            Grid.SetColumnSpan(_behind, 3);
            Grid.SetRowSpan(_behind, 5);
            var root = (Grid)Stage.Parent;
            root.Children.Insert(root.Children.IndexOf(Stage) + 1, _behind);
        }
        _behind.Opacity = ThemeManager.Dark ? 0.18 : 0.10; // the words over it stay readable
        _behind.Visibility = Visibility.Visible;
        _behind.Show(visual);
        ColourBehind();
        if (StageHidden)
            _behind.Stop();
        else
            _behind.Start();
    }

    private void ColourBehind()
    {
        var cover = CoverImage.Source as System.Windows.Media.Imaging.BitmapSource;
        _behind?.SetSong(cover, ScreenVisuals.Colours(ThemeManager.Palette, Customise.ParseColour(App.Settings.AccentColor)));
    }

    private void OpenVisuals()
    {
        if (_visualsOpen || _playback.Current is null || AirActive)
            return;
        if (_visualLayer is null)
            BuildVisuals();
        _visualsOpen = true;
        _visualsWasFull = _beforeFullScreen is not null;
        _visualFocus = Keyboard.FocusedElement;
        var from = _screen ? "Full screen" : _machineOpen || _full ? "Full player" : _shownPage?.Source.Title ?? "Library";
        _visualBack!.Content = "\u2039 " + from;
        _visualBack.ToolTip = $"Back to {from} (Esc)";
        _visualView!.Show(ScreenVisuals.Parse(App.Settings.ScreenVisual));
        NameVisual();
        _visualSong = null; // the accent may have been changed since
        UpdateVisuals();
        SuspendStage(); // one reader of the sound, one thing drawn
        ApplyFrames();
        UpdateLogo();
        ApplyVisualFrames();
        MiniPlayer.SetResourceReference(Border.BackgroundProperty, "BackdropBrush"); // Complex's own is see-through
        _visualPointer.Reset();
        _visualPointer.Show(_wall.Elapsed);
        ShowVisualControls(true);
        _visualTick!.Start();
        _visualLayer!.Visibility = Visibility.Visible;
        KeepTabInside(true);
        _visualLayer.Focus();
        KeepDisplayOn(_playback.State == PlaybackState.Playing);
        FadeVisuals(1, () =>
        {
            _visualsCover = true;
            CoverTheRest();
            SetFullScreen(true); // only now: the window changes under an opaque picture
            NameVisualScreen();
        });
    }

    /// <summary>Back to what was there before.</summary>
    private void CloseVisuals(bool animate = true)
    {
        if (!_visualsOpen)
            return;
        _visualsOpen = _visualsCover = false;
        _visualTick!.Stop();
        SetFullScreen(_visualsWasFull);
        _visualLayer!.Cursor = null;
        MiniPlayer.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        MiniPlayer.BeginAnimation(OpacityProperty, null);
        MiniPlayer.IsHitTestVisible = true;
        CoverTheRest();
        KeepTabInside(false);
        SuspendStage();
        ApplyFrames();
        UpdateLogo();
        KeepDisplayOn((_screen || Practising) && _playback.State == PlaybackState.Playing);
        FadeVisuals(0, () =>
        {
            _visualLayer.Visibility = Visibility.Collapsed;
            ApplyVisualFrames();
        }, animate);
        if (_visualFocus is UIElement { IsVisible: true } before)
            before.Focus();
        else if (_machineOpen)
            _machineLayer!.Focus();
        _visualFocus = null;
    }

    /// <summary>Tab goes round the visualizer and the bar, not through what lies behind.</summary>
    private void KeepTabInside(bool inside)
    {
        foreach (UIElement part in ((Grid)Stage.Parent).Children)
            if (part != _visualLayer && part != MiniPlayer && part != FlickDrop)
                KeyboardNavigation.SetTabNavigation(part, inside ? KeyboardNavigationMode.None
                    : part == _machineLayer ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Continue);
    }

    private void FadeVisuals(double to, Action done, bool animate = true)
    {
        var token = ++_visualFade;
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            _visualLayer!.BeginAnimation(OpacityProperty, null);
            _visualLayer.Opacity = to;
            done();
            return;
        }
        var fade = new DoubleAnimation(to, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) =>
        {
            if (token == _visualFade)
                done();
        };
        _visualLayer!.BeginAnimation(OpacityProperty, fade);
    }

    private void BuildVisuals()
    {
        _visualView = new ScreenVisualView
        {
            Photos = MemoryPhotos,
            Playing = () => _playback.State == PlaybackState.Playing,
            SongSeconds = SongSeconds,
            Calm = () => App.Settings.ReducedEffects || !SystemParameters.ClientAreaAnimation,
        };
        _visualBack = TopButton("", "Back");
        _visualBack.Click += (_, _) => CloseVisuals();
        _visualPick = TopButton("", "Visualizer");
        _visualPick.ToolTip = "Choose a visual ([ and ] step through them)";
        _visualPick.Click += (_, _) => ShowMenu(_visualPick, Enum.GetValues<ScreenVisual>()
            .Select(v => (Ticked(v == _visualView.Visual, ScreenVisuals.Name(v)), (Action)(() => PickVisual(v))))
            .Concat(_visualView.Visual == ScreenVisual.MilkDrop ? [("Next MilkDrop preset (N)", (Action)_visualView.NextPreset), ("Get MilkDrop presets...", (Action)(() => MilkDropView.OpenInBrowser(MilkDropPresets.PackFile)))] : []).ToList());
        var scope = new StereoScope { Visibility = Visibility.Collapsed };
        var scopeButton = TopButton("Stereo scope", "Stereo scope");
        scopeButton.ToolTip = "Show left against right over the visual";
        scopeButton.Click += (_, _) =>
        {
            scope.Visibility = scope.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            scopeButton.Content = scope.Visibility == Visibility.Visible ? "\u2713 Stereo scope" : "Stereo scope";
        };
        _visualScreen = TopButton("", "Full screen");
        _visualScreen.Click += (_, _) => ToggleVisualScreen();
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { scopeButton, _visualPick, _visualScreen } };
        _visualBack.HorizontalAlignment = HorizontalAlignment.Left;
        _visualTop = new Grid { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16), Children = { _visualBack, right } };
        _visualLayer = new Grid
        {
            Background = Brushes.Black, Focusable = true, FocusVisualStyle = null, Visibility = Visibility.Collapsed, Opacity = 0,
            Children = { _visualView, scope, _visualTop },
        };
        AutomationProperties.SetName(_visualLayer, "Visualizer");
        Grid.SetColumnSpan(_visualLayer, 3); // the queue column too
        Grid.SetRowSpan(_visualLayer, 5);
        var root = (Grid)Stage.Parent;
        root.Children.Insert(root.Children.IndexOf(MiniPlayer), _visualLayer); // under the bar, over the rest
        root.PreviewMouseMove += (_, e) => VisualPointerMoved(e.GetPosition(root));
        root.PreviewGotKeyboardFocus += (_, e) =>
        {
            if (!_visualsOpen || e.NewFocus == _visualLayer)
                return;
            if (e.NewFocus is DependencyObject to && !Within(to, _visualLayer) && !Within(to, MiniPlayer))
            {
                // the menu it was opened from gives the focus back to its button, which now lies behind the picture
                _visualFocus = e.NewFocus;
                e.Handled = true;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_visualsOpen)
                        _visualLayer.Focus();
                }, DispatcherPriority.Input);
                return;
            }
            ShowVisualControls(true); // reached with Tab
        };
        _visualTick = new() { Interval = TimeSpan.FromMilliseconds(500) };
        _visualTick.Tick += (_, _) =>
        {
            var held = _menu is { IsOpen: true } || Mouse.Captured is not null;
            if (_visualPointer.Tick(_wall.Elapsed, held))
            {
                ShowVisualControls(false);
                _visualLayer.Focus(); // not left on a button nobody can see
            }
        };
        Activated += (_, _) => ApplyVisualFrames();
        Deactivated += (_, _) => ApplyVisualFrames();
        IsVisibleChanged += (_, _) => ApplyVisualFrames();
        StateChanged += (_, _) => ApplyVisualFrames();

        static bool Within(DependencyObject? part, DependencyObject whole)
        {
            for (; part is not null; part = part is Visual ? VisualTreeHelper.GetParent(part) : LogicalTreeHelper.GetParent(part))
                if (part == whole)
                    return true;
            return false;
        }

        Button TopButton(string text, string name)
        {
            var button = new Button { Content = text, Style = (Style)FindResource("Btn"), Margin = new Thickness(8, 0, 0, 0) };
            button.SetResourceReference(BackgroundProperty, "BackdropBrush");
            AutomationProperties.SetName(button, name);
            return button;
        }
    }

    /// <summary>Drawn only where somebody can see it.</summary>
    private void ApplyVisualFrames()
    {
        if ((_visualsOpen || _visualLayer!.Visibility == Visibility.Visible) && IsVisible && WindowState != WindowState.Minimized)
        {
            AudioLevels.Enabled = true;
            _visualView!.Start();
        }
        else
            _visualView!.Stop();
    }

    private void ShowVisualControls(bool show)
    {
        if (show)
            _visualPointer.Show(_wall.Elapsed);
        _visualLayer!.Cursor = show ? null : Cursors.None;
        _visualTop!.IsHitTestVisible = MiniPlayer.IsHitTestVisible = show;
        var time = SystemParameters.ClientAreaAnimation ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero;
        foreach (var part in new UIElement[] { _visualTop, MiniPlayer })
            part.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, time));
    }

    private void VisualPointerMoved(Point at)
    {
        if (!_visualsOpen)
            return;
        var shown = _visualPointer.Shown;
        _visualPointer.Pointer(at.X, at.Y, _wall.Elapsed);
        if (_visualPointer.Shown && !shown)
            ShowVisualControls(true);
    }

    private void PickVisual(ScreenVisual visual)
    {
        App.Settings.ScreenVisual = visual.ToString();
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
        _visualView!.Show(visual);
        NameVisual();
        ShowVisualControls(true); // its name is on the button
    }

    private void NameVisual()
    {
        _visualPick!.Content = $"{ScreenVisuals.Name(_visualView!.Visual)} \u25BE";
        AutomationProperties.SetName(_visualPick, $"Visualizer: {ScreenVisuals.Name(_visualView.Visual)}");
    }

    private void ToggleVisualScreen()
    {
        SetFullScreen(_beforeFullScreen is null);
        NameVisualScreen();
    }

    private void NameVisualScreen()
    {
        var name = _beforeFullScreen is null ? "Full screen" : "Leave full screen";
        _visualScreen!.Content = name;
        _visualScreen.ToolTip = $"{name} (F11)";
        AutomationProperties.SetName(_visualScreen, name);
    }

    /// <summary>The song's cover and colours; also after the song changed.</summary>
    private async void UpdateVisuals()
    {
        if (_visualsOpen && (_playback.Current is null || AirActive))
            CloseVisuals(); // the queue was emptied, or the radio took over
        if (!_visualsOpen || _playback.Current is not { } track || (_visualSong is { } shown && PlaybackController.Same(shown, track)))
            return;
        var changed = _visualSong is not null;
        _visualSong = track;
        if (changed)
            ShowVisualControls(true); // what is playing now stands in the bar
        var cover = await CoverCache.LargeAsync(track, 600);
        if (_visualSong != track)
            return;
        _visualView!.SetSong(cover, ScreenVisuals.Colours(cover is null ? [] : CoverCache.PaletteOf(cover), Customise.ParseColour(App.Settings.AccentColor)));
    }

    /// <summary>V opens it from the big players; inside, Esc goes back and [ and ] change the visual.</summary>
    private bool VisualKey(Key key)
    {
        var plain = Keyboard.Modifiers == ModifierKeys.None && !TypingInField;
        if (!_visualsOpen)
        {
            if (key != Key.V || !plain || !(_machineOpen || _full))
                return false;
            OpenVisuals();
            return true;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && key is Key.F or Key.K or Key.L)
            CloseVisuals(); // search and lyrics are behind it; the key goes on to them
        if (!plain)
            return false;
        switch (key)
        {
            case Key.Escape or Key.V:
                CloseVisuals();
                return true;
            case Key.OemOpenBrackets:
                PickVisual(ScreenVisuals.Step(_visualView!.Visual, -1));
                return true;
            case Key.OemCloseBrackets:
                PickVisual(ScreenVisuals.Step(_visualView!.Visual, 1));
                return true;
            case Key.N when _visualView!.Visual == ScreenVisual.MilkDrop:
                _visualView.NextPreset();
                return true;
            case Key.OemPipe or Key.OemBackslash:
                return true; // the backdrop's key
            default:
                return false;
        }
    }
}
