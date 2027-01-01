using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace DiscusDesktop.App;

/// <summary>A stereo scope: every sample is a dot, mono standing upright, the left channel leaning left and the right
/// leaning right. A wide mix spreads sideways; one channel out of step with the other lies flat.</summary>
internal sealed class StereoScope : FrameworkElement
{
    private readonly float[] _mid = new float[1600], _side = new float[1600];
    private static readonly Brush Dot = Frozen(Color.FromArgb(0xC0, 0x7C, 0xFF, 0xB2));
    private static readonly Brush Back = Frozen(Color.FromArgb(0xB0, 0, 0, 0));
    private static readonly Pen Line = new(Frozen(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), 1);
    private bool _running;

    public StereoScope()
    {
        (Width, Height, IsHitTestVisible) = (360, 360, false);
        AutomationProperties.SetName(this, "Stereo scope");
        IsVisibleChanged += (_, e) => Run((bool)e.NewValue);
        Unloaded += (_, _) => Run(false);
    }

    private void Run(bool run)
    {
        if (run == _running)
            return;
        _running = run;
        if (run)
            CompositionTarget.Rendering += Frame;
        else
            CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var radius = Math.Min(ActualWidth, ActualHeight) / 2;
        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(Back, Line, centre, radius, radius);
        var arm = radius * 0.707;
        dc.DrawLine(Line, new Point(centre.X - arm, centre.Y - arm), new Point(centre.X + arm, centre.Y + arm));
        dc.DrawLine(Line, new Point(centre.X + arm, centre.Y - arm), new Point(centre.X - arm, centre.Y + arm));
        Letter("L", centre.X - arm, centre.Y - arm);
        Letter("R", centre.X + arm - 8, centre.Y - arm);

        AudioLevels.Snapshot(_mid, _side);
        var peak = 0.1f; // quiet songs are drawn larger, silence stays a dot
        for (var i = 0; i < _mid.Length; i++)
            peak = Math.Max(peak, Math.Abs(_mid[i]) + Math.Abs(_side[i]));
        var size = (radius - 6) / peak;
        for (var i = 0; i < _mid.Length; i++) // side is left less right, so left is toward -x
            dc.DrawRectangle(Dot, null, new Rect(centre.X - _side[i] * size, centre.Y - _mid[i] * size, 1.6, 1.6));

        void Letter(string letter, double x, double y) => dc.DrawText(new FormattedText(letter, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
    }

    private static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}