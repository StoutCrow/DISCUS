using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The mouse wheel and the touchpad, the same on every page and list. WPF on its own moves 48 px for each event however
/// small, so a touchpad flies, and a list inside a page keeps the wheel even when it has nowhere to go.</summary>
internal static class WheelScroll
{
    private static ScrollViewer? _viewer;
    private static double _target, _at;
    private static bool _glide;
    private static TimeSpan _last;
    private static int _rest; // frames since it got there

    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new MouseWheelEventHandler(Wheel));
        // a click (the scroll bar) or a key takes over from a glide that is still going
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => Stop()));
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, _) => Stop()));
    }

    private static void Wheel(object sender, MouseWheelEventArgs e)
    {
        // Ctrl and Shift with the wheel mean something else
        if (e.Handled || e.Delta == 0 || Keyboard.Modifiers != ModifierKeys.None)
            return;
        // the nearest one that can move that way, from the one under the pointer outwards
        for (DependencyObject? d = (DependencyObject)sender; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is not ScrollViewer viewer || viewer.ScrollableHeight <= 0)
                continue;
            if (!InPixels(viewer))
                return; // counted in rows (a drop-down list): WPF's own handling
            var from = viewer == _viewer ? _target : viewer.VerticalOffset;
            var to = Math.Clamp(from + WheelMath.Distance(e.Delta, SystemParameters.WheelScrollLines, viewer.ViewportHeight, App.Settings.ScrollSpeed),
                0, viewer.ScrollableHeight);
            if (Math.Abs(to - from) < 0.01)
                continue; // at its end
            Start(viewer, to, WheelMath.Glides(e.Delta) && ThemeManager.Profile.Animations && SystemParameters.ClientAreaAnimation);
            e.Handled = true;
            return;
        }
    }

    private static bool InPixels(ScrollViewer viewer) =>
        !viewer.CanContentScroll
        || VirtualizingPanel.GetScrollUnit(viewer.TemplatedParent ?? viewer) == ScrollUnit.Pixel;

    private static void Start(ScrollViewer viewer, double to, bool glide)
    {
        if (_viewer is null)
        {
            CompositionTarget.Rendering += Frame;
            _last = TimeSpan.Zero;
        }
        if (_viewer != viewer)
        {
            (_viewer, _at) = (viewer, viewer.VerticalOffset);
            SmoothScroll.To(viewer, _at, false); // ends a glide of the page's own (the lyrics) without it jumping to the top
        }
        (_target, _glide, _rest) = (to, glide, 0);
    }

    private static void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last || _viewer is not { } viewer)
            return;
        var passed = _last == TimeSpan.Zero ? 16 : (now - _last).TotalMilliseconds;
        var to = Math.Min(_target, viewer.ScrollableHeight);
        _at = _glide ? WheelMath.Step(_at, to, passed) : to;
        viewer.ScrollToVerticalOffset(_at);
        // a list that builds its rows as they come only takes the new place at its next layout: until then its old one must
        // not be read for the next turn of the wheel
        if (Math.Abs(_at - to) < 0.01 && (Math.Abs(viewer.VerticalOffset - to) < 1 || ++_rest > 5))
            Stop();
    }

    private static void Stop()
    {
        if (_viewer is null)
            return;
        CompositionTarget.Rendering -= Frame;
        _viewer = null;
    }
}
