using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DiscusDesktop.App;

/// <summary>The waveform drawn behind the Complex mode's seek slider: thin bars, the played part in the progress colour.
/// The slider on top does the seeking, so drag, keyboard and screen readers work as on any slider.</summary>
internal sealed class WaveformBar : FrameworkElement
{
    /// <summary>Bar heights 0 to 1, set on the slider and read by the bar in its template.</summary>
    public static readonly DependencyProperty LevelsProperty = DependencyProperty.RegisterAttached(
        "Levels", typeof(float[]), typeof(WaveformBar), new FrameworkPropertyMetadata(null, (d, _) => Redraw(d)));

    /// <summary>The levels sit on the slider; the bar that draws them is inside its template and is told here.</summary>
    private static void Redraw(DependencyObject d)
    {
        (d as WaveformBar)?.InvalidateVisual();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            Redraw(VisualTreeHelper.GetChild(d, i));
    }

    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), 0.0);
    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), 1.0);
    public static readonly DependencyProperty PlayedProperty = Register<Brush?>(nameof(Played), null);
    public static readonly DependencyProperty RestProperty = Register<Brush?>(nameof(Rest), null);

    private static DependencyProperty Register<T>(string name, T fallback) => DependencyProperty.Register(
        name, typeof(T), typeof(WaveformBar), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    public static void SetLevels(DependencyObject d, float[]? value) => d.SetValue(LevelsProperty, value);
    public static float[]? GetLevels(DependencyObject d) => (float[]?)d.GetValue(LevelsProperty);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public Brush? Played { get => (Brush?)GetValue(PlayedProperty); set => SetValue(PlayedProperty, value); }
    public Brush? Rest { get => (Brush?)GetValue(RestProperty); set => SetValue(RestProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4)
            return;
        var levels = TemplatedParent is Slider slider ? GetLevels(slider) : null;
        var count = Math.Max(1, (int)(w / 3)); // a bar every 3 px: 2 px of bar, 1 of space
        var played = Maximum > 0 ? Math.Clamp(Value / Maximum, 0, 1) * w : 0;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (var i = 0; i < count; i++)
            {
                var level = levels is { Length: > 0 } ? Peak(levels, i, count) : 0.06f;
                var bar = Math.Max(2, level * h);
                var x = i * w / count;
                g.BeginFigure(new Point(x, (h - bar) / 2), true, true);
                g.PolyLineTo([new Point(x + 2, (h - bar) / 2), new Point(x + 2, (h + bar) / 2), new Point(x, (h + bar) / 2)], false, false);
            }
        }
        geometry.Freeze();
        dc.PushClip(new RectangleGeometry(new Rect(played, 0, Math.Max(0, w - played), h)));
        dc.PushOpacity(0.85); // bright enough to read clearly while played stands out in ProgressBrush
        dc.DrawGeometry(Rest, null, geometry);
        dc.Pop();
        dc.Pop();
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, played, h)));
        dc.DrawGeometry(Played, null, geometry);
        dc.Pop();
    }

    private static float Peak(float[] levels, int i, int count)
    {
        var from = i * levels.Length / count;
        var to = Math.Max(from + 1, (i + 1) * levels.Length / count);
        var max = 0f;
        for (var j = from; j < to && j < levels.Length; j++)
            max = Math.Max(max, levels[j]);
        return max;
    }
}
