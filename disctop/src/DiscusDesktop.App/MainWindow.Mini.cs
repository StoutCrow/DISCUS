using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The mini player: opening it minimises the main window, and either going back or restoring the main window closes it.
public partial class MainWindow
{
    private MiniPlayerWindow? _mini;
    private WindowState _beforeMini;
    private bool _updatingMiniSeek;
    private bool _draggingMiniSeek;

    private void InitMini()
    {
        InputBindings.Add(new KeyBinding(new KeyCommand(OpenMini), Key.M, ModifierKeys.Control));
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized)
                _mini?.Close();
        };
        Closing += (_, e) =>
        {
            if (!e.Cancel)
                _mini?.Close(); // it has no owner, so it would otherwise keep the app running
        };
    }

    private void MiniPlayerButton_Click(object sender, RoutedEventArgs e) => OpenMini();

    private void OpenMini()
    {
        if (_mini is not null)
        {
            _mini.Activate();
            return;
        }
        var mini = new MiniPlayerWindow();
        _mini = mini;

        mini.PrevButton.Click += PrevButton_Click;
        mini.PlayButton.Click += PlayButton_Click;
        mini.NextButton.Click += NextButton_Click;
        mini.ExpandButton.Click += (_, _) => mini.Close();
        mini.Volume.SetBinding(RangeBase.ValueProperty, new Binding(nameof(Slider.Value)) { Source = VolumeSlider, Mode = BindingMode.TwoWay });
        mini.Seek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _draggingMiniSeek = true));
        mini.Seek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            _draggingMiniSeek = false;
            SeekTo(TimeSpan.FromSeconds(mini.Seek.Value));
            UpdateProgress();
        }));
        mini.Seek.ValueChanged += (_, e) =>
        {
            if (_updatingMiniSeek || _draggingMiniSeek)
                return;
            SeekTo(TimeSpan.FromSeconds(e.NewValue));
            UpdateProgress();
        };
        mini.InputBindings.Add(new KeyBinding(new KeyCommand(TogglePlayPause), Key.Space, ModifierKeys.None));
        mini.InputBindings.Add(new KeyBinding(new KeyCommand(StepBack), Key.Left, ModifierKeys.Control));
        mini.InputBindings.Add(new KeyBinding(new KeyCommand(StepAhead), Key.Right, ModifierKeys.Control));
        mini.InputBindings.Add(new KeyBinding(new KeyCommand(mini.Close), Key.M, ModifierKeys.Control));
        mini.InputBindings.Add(new KeyBinding(new KeyCommand(mini.Close), Key.Escape, ModifierKeys.None));

        mini.Closing += (_, _) =>
        {
            App.Settings.MiniLeft = mini.Left;
            App.Settings.MiniTop = mini.Top;
            App.SaveSettings();
        };
        mini.Closed += (_, _) =>
        {
            _mini = null;
            if (IsLoaded && WindowState == WindowState.Minimized)
            {
                WindowState = _beforeMini;
                Activate();
            }
        };

        // where it was left, pulled back on screen if that monitor is gone; first time, the bottom right corner
        mini.WindowStartupLocation = WindowStartupLocation.Manual;
        var area = SystemParameters.WorkArea;
        var left = App.Settings.MiniLeft ?? area.Right - mini.Width - 16;
        var top = App.Settings.MiniTop ?? area.Bottom - 160;
        mini.Left = Math.Clamp(left, SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - mini.Width);
        mini.Top = Math.Clamp(top, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 140);

        UpdateMini();
        mini.Show();
        if (WindowState != WindowState.Minimized)
            _beforeMini = WindowState;
        WindowState = WindowState.Minimized;
        mini.Activate();
    }

    private void UpdateMini()
    {
        if (_mini is not { } mini)
            return;
        if (AirActive)
        {
            ShowAirInMini(mini);
            return;
        }
        var current = _playback.Current;
        var playing = _playback.State == PlaybackState.Playing;
        mini.SongTitle.Text = current?.Title ?? "Nothing playing";
        mini.Artist.Text = current?.Artist ?? "";
        mini.SongTitle.ToolTip = current?.Title;
        mini.PlayButton.Content = PlayButton.Content;
        AutomationProperties.SetName(mini.PlayButton, playing ? "Pause" : "Play");
        mini.PlayButton.ToolTip = playing ? "Pause (Space)" : "Play (Space)";
        mini.Seek.IsEnabled = _playback.State != PlaybackState.Stopped;
        mini.Cover.ImageSource = CoverImage.Source;
        UpdateMiniProgress();
    }

    private void UpdateMiniProgress()
    {
        if (_mini is not { } mini || _draggingMiniSeek)
            return;
        var (length, at) = AirActive ? (AirLength, AirAt) : (_playback.Duration, _playback.Position);
        _updatingMiniSeek = true;
        mini.Seek.Maximum = Math.Max(1, length.TotalSeconds);
        mini.Seek.Value = Math.Min(at.TotalSeconds, mini.Seek.Maximum);
        _updatingMiniSeek = false;
    }
}
