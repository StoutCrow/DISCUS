using System.Windows.Media;
using System.Windows.Shell;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

public partial class MainWindow
{
    private ThumbButtonInfo? _taskbarPlayButton;
    private DrawingImage? _taskbarPlayIcon;
    private DrawingImage? _taskbarPauseIcon;

    private void InitTaskbarControls()
    {
        _taskbarPlayIcon = MakeTaskbarIcon("M 4,2 L 14,8 L 4,14 Z");
        _taskbarPauseIcon = MakeTaskbarIcon("M 3,2 L 6.5,2 L 6.5,14 L 3,14 Z M 9.5,2 L 13,2 L 13,14 L 9.5,14 Z");

        var prev = new ThumbButtonInfo
        {
            Description = "Previous",
            ImageSource = MakeTaskbarIcon("M 2,2 L 4,2 L 4,14 L 2,14 Z M 14,2 L 5,8 L 14,14 Z")
        };
        prev.Click += (_, _) => StepBack();

        _taskbarPlayButton = new ThumbButtonInfo
        {
            Description = "Play",
            ImageSource = _taskbarPlayIcon
        };
        _taskbarPlayButton.Click += (_, _) => TogglePlayPause();

        var next = new ThumbButtonInfo
        {
            Description = "Next",
            ImageSource = MakeTaskbarIcon("M 2,2 L 11,8 L 2,14 Z M 12,2 L 14,2 L 14,14 L 12,14 Z")
        };
        next.Click += (_, _) => StepAhead();

        var info = new TaskbarItemInfo();
        info.ThumbButtonInfos.Add(prev);
        info.ThumbButtonInfos.Add(_taskbarPlayButton);
        info.ThumbButtonInfos.Add(next);
        TaskbarItemInfo = info;

        UpdateTaskbarState();
    }

    private void UpdateTaskbarState()
    {
        if (TaskbarItemInfo is null || _taskbarPlayButton is null)
            return;

        var state = _playback.State;
        var playing = state == PlaybackState.Playing;
        _taskbarPlayButton.ImageSource = playing ? _taskbarPauseIcon : _taskbarPlayIcon;
        _taskbarPlayButton.Description = playing ? "Pause" : "Play";

        TaskbarItemInfo.ProgressState = state switch
        {
            PlaybackState.Playing => TaskbarItemProgressState.Normal,
            PlaybackState.Paused => TaskbarItemProgressState.Paused,
            _ => TaskbarItemProgressState.None
        };

        var duration = _playback.Duration.TotalSeconds;
        TaskbarItemInfo.ProgressValue = state != PlaybackState.Stopped && duration > 0
            ? Math.Clamp(_playback.Position.TotalSeconds / duration, 0, 1)
            : 0;
    }

    private static DrawingImage MakeTaskbarIcon(string pathData)
    {
        var geometry = Geometry.Parse(pathData);
        var drawing = new GeometryDrawing(Brushes.White, null, geometry);
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
