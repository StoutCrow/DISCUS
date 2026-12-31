using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Puts each child at its <see cref="Place"/> on the machine, at whatever size the machine is shown.</summary>
internal sealed class MachinePanel : Panel
{
    public static readonly DependencyProperty PlaceProperty = DependencyProperty.RegisterAttached("Place", typeof(Place), typeof(MachinePanel),
        new FrameworkPropertyMetadata(default(Place), FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static void SetPlace(UIElement child, Place place) => child.SetValue(PlaceProperty, place);

    protected override Size MeasureOverride(Size available)
    {
        var scale = ScaleFor(available);
        foreach (UIElement child in InternalChildren)
        {
            var p = (Place)child.GetValue(PlaceProperty);
            child.Measure(new Size(p.Width * scale, p.Height * scale));
        }
        return new Size(AnalogMachine.Width * scale, AnalogMachine.Height * scale);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var scale = ScaleFor(size);
        foreach (UIElement child in InternalChildren)
        {
            var p = (Place)child.GetValue(PlaceProperty);
            child.Arrange(new Rect(p.X * scale, p.Y * scale, p.Width * scale, p.Height * scale));
        }
        return size;
    }

    public static double ScaleFor(Size size)
    {
        var scale = Math.Min(size.Width / AnalogMachine.Width, size.Height / AnalogMachine.Height);
        return double.IsInfinity(scale) ? 2 : scale;
    }
}

/// <summary>A key of the machine: goes down while pressed, and stays down while <see cref="Down"/>.</summary>
internal sealed class MachineKeyButton : Button
{
    private readonly Dictionary<(AnalogLook, MachineKey, bool), (double Scale, ImageSource Image, Rect Place)> _painted = [];
    private AnalogLook _look = AnalogLook.Vinyl;
    private MachineKey _key;
    private bool _down;
    private string _words = "";

    public MachineKeyButton()
    {
        Template = null; // drawn below
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
    }

    public void Show(AnalogLook look, MachineKey key, bool down, string words)
    {
        if ((_look, _key, _down, _words) == (look, key, down, words))
            return;
        if (_look != look)
            _painted.Clear();
        (_look, _key, _down, _words) = (look, key, down, words);
        MachinePanel.SetPlace(this, AnalogMachine.LayoutOf(look).Of(key));
        InvalidateVisual();
    }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsPressedChanged(e);
        InvalidateVisual();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var place = AnalogMachine.LayoutOf(_look).Of(_key);
        var scale = ActualWidth / place.Width;
        if (scale <= 0)
            return;
        var down = _down || IsPressed;
        var dpi = VisualTreeHelper.GetDpi(this);
        var sharp = scale * dpi.DpiScaleX;
        if (!_painted.TryGetValue((_look, _key, down), out var made) || Math.Abs(made.Scale - sharp) > 0.01)
        {
            var picture = AnalogMachine.Key(_look, _key, down, sharp); // small enough to paint here: a few milliseconds
            _painted[(_look, _key, down)] = made = (sharp, AnalogDeck.ToImage(picture), AnalogDeck.PlaceOf(picture));
        }
        dc.DrawImage(made.Image, new Rect((made.Place.X - place.X) * scale, (made.Place.Y - place.Y) * scale, made.Place.Width * scale, made.Place.Height * scale));

        if (_words.Length > 0)
        {
            var light = AnalogMachine.LightMarks(_look, _key);
            var ink = new SolidColorBrush(light ? Color.FromRgb(0xF2, 0xF4, 0xF7) : Color.FromRgb(0x26, 0x26, 0x2A));
            var text = new FormattedText(_words, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 5 * scale, ink, dpi.PixelsPerDip);
            var fit = Math.Min(1, (ActualWidth - 6 * scale) / text.Width);
            text.SetFontSize(5 * scale * fit);
            var middle = _key == MachineKey.Exit ? 0.5 : 0.65; // a lamp sits over the words of the looks
            dc.DrawText(text, new Point((ActualWidth - text.Width) / 2, ActualHeight * middle - text.Height / 2 + (down ? 0.8 * scale : 0)));
        }
        if (IsKeyboardFocused)
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(0x4C, 0x9B, 0xFF)), Math.Max(2, scale * 0.6)), new Rect(-scale, -scale, ActualWidth + 2 * scale, ActualHeight + 2 * scale), 4 * scale, 4 * scale);
    }
}

/// <summary>What a <see cref="MachineSlider"/> looks like.</summary>
internal enum MachineSliderKind
{
    Volume, // the knob or the fader, whichever the machine has
    Line, // the song's progress on the display
}

/// <summary>A slider drawn as a part of the machine. Being a Slider, it works with the keyboard and a screen reader as one.</summary>
internal sealed class MachineSlider : Slider
{
    private AnalogLook _look = AnalogLook.Vinyl;
    private (AnalogLook Look, double Scale, ImageSource Image, Rect Place)? _painted;
    private (Point At, double Value)? _grip;

    public MachineSlider()
    {
        Template = null; // drawn below
        FocusVisualStyle = null;
        Focusable = true;
        Cursor = Cursors.Hand;
    }

    public MachineSliderKind Kind { get; init; }
    /// <summary>A value the person chose, while they choose it (Volume) or when they let go (Line).</summary>
    public event Action<double>? Chosen;
    public bool Held => _grip is not null;

    public AnalogLook Look
    {
        set
        {
            _look = value;
            InvalidateVisual();
        }
    }

    private bool Flat => Kind == MachineSliderKind.Line || _look == AnalogLook.Cover;
    private bool Knob => !Flat && _look != AnalogLook.Cassette;
    private double Share => Maximum <= Minimum ? 0 : (Value - Minimum) / (Maximum - Minimum);

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        CaptureMouse();
        _grip = (e.GetPosition(this), Value);
        if (!Knob)
            Follow(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (_grip is not null)
            Follow(e.GetPosition(this));
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_grip is null)
            return;
        _grip = null;
        ReleaseMouseCapture();
        if (Kind == MachineSliderKind.Line)
            Chosen?.Invoke(Value);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _grip = null;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Kind != MachineSliderKind.Volume)
            return;
        Pick(Value + Math.Sign(e.Delta) * SmallChange);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var before = Value;
        base.OnKeyDown(e);
        if (Value != before)
            Chosen?.Invoke(Value);
    }

    /// <summary>The knob turns with a pull up or to the right, a whole turn for 200 pixels; the others go to the pointer.</summary>
    private void Follow(Point p)
    {
        if (Knob)
        {
            var (at, value) = _grip!.Value;
            Pick(value + (p.X - at.X + at.Y - p.Y) / 200 * (Maximum - Minimum));
            return;
        }
        var edge = Flat ? 0 : ActualWidth * 6 / AnalogMachine.LayoutOf(_look).Volume.Width;
        var value2 = Minimum + (Maximum - Minimum) * (p.X - edge) / Math.Max(1, ActualWidth - 2 * edge);
        if (Kind == MachineSliderKind.Line)
            Value = Math.Clamp(value2, Minimum, Maximum); // sought when let go
        else
            Pick(value2);
    }

    private void Pick(double value)
    {
        Value = Math.Clamp(value, Minimum, Maximum);
        Chosen?.Invoke(Value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the whole of it can be pressed
        if (Flat)
        {
            var high = Math.Max(3, ActualHeight * 0.2);
            var line = new Rect(0, (ActualHeight - high) / 2, ActualWidth, high);
            var back = Foreground.Clone();
            back.Opacity = 0.3;
            dc.DrawRoundedRectangle(back, null, line, high / 2, high / 2);
            dc.DrawRoundedRectangle(Foreground, null, line with { Width = ActualWidth * Share }, high / 2, high / 2);
            if (IsMouseOver || Held || IsKeyboardFocused)
                dc.DrawEllipse(Foreground, null, new Point(ActualWidth * Share, ActualHeight / 2), high * 1.6, high * 1.6);
            return;
        }
        var place = AnalogMachine.LayoutOf(_look).Volume;
        var scale = ActualWidth / place.Width;
        if (scale <= 0)
            return;
        var sharp = scale * VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (_painted is not { } made || made.Look != _look || Math.Abs(made.Scale - sharp) > 0.01)
        {
            var picture = AnalogMachine.VolumeMark(_look, sharp);
            _painted = made = (_look, sharp, AnalogDeck.ToImage(picture), AnalogDeck.PlaceOf(picture));
        }
        if (_look == AnalogLook.Cassette)
            dc.PushTransform(new TranslateTransform(AnalogMachine.FaderTravel(place, Share) * scale, 0));
        else
            dc.PushTransform(new RotateTransform(AnalogMachine.KnobAngle(Share), ActualWidth / 2, ActualHeight / 2));
        dc.DrawImage(made.Image, new Rect((made.Place.X - place.X) * scale, (made.Place.Y - place.Y) * scale, made.Place.Width * scale, made.Place.Height * scale));
        dc.Pop();
        if (IsKeyboardFocused)
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(0x4C, 0x9B, 0xFF)), Math.Max(2, scale * 0.6)), new Rect(RenderSize), 4 * scale, 4 * scale);
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();

    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }
}

/// <summary>The rocker that turns Analog mode on and off: painted on the machine, or by itself in the plain player.</summary>
internal sealed class AnalogSwitch : System.Windows.Controls.Primitives.ToggleButton
{
    private (bool On, double Scale, ImageSource Image)? _painted;

    public AnalogSwitch()
    {
        Template = null; // drawn below
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        ToolTip = "Analog mode";
        System.Windows.Automation.AutomationProperties.SetName(this, "Analog mode");
    }

    protected override Size MeasureOverride(Size available) =>
        double.IsInfinity(available.Width) || double.IsInfinity(available.Height) ? new Size(48, 40.8) : available;

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        InvalidateVisual();
    }

    protected override void OnUnchecked(RoutedEventArgs e)
    {
        base.OnUnchecked(e);
        InvalidateVisual();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var scale = Math.Min(ActualWidth / 40, ActualHeight / 34);
        if (scale <= 0)
            return;
        var (on, sharp) = (IsChecked == true, scale * VisualTreeHelper.GetDpi(this).DpiScaleX);
        if (_painted is not { } made || made.On != on || Math.Abs(made.Scale - sharp) > 0.01)
            _painted = made = (on, sharp, AnalogDeck.ToImage(AnalogMachine.Switch(on, sharp)));
        dc.DrawImage(made.Image, new Rect(0, 0, 40 * scale, 34 * scale));
        if (IsKeyboardFocused)
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(0x4C, 0x9B, 0xFF)), 2), new Rect(1, 1, 40 * scale - 2, 34 * scale - 2), 6 * scale, 6 * scale);
    }
}
