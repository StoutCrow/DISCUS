using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The two songs of a transition on one time line, the first song's. Drag the second song to move where it comes in,
/// its left edge to trim its start, the first song's right edge to set the overlap, and anywhere else to look along.</summary>
internal sealed class TransitionTimeline : FrameworkElement
{
    private const double Ruler = 24, Edge = 9;

    private readonly DrawingVisual _head = new();
    private SongAudio? _from, _to;
    private double _fromSeconds, _toSeconds;
    private string _fromName = "", _toName = "";
    private Splice _splice;
    private double _viewStart, _span = 30;
    private bool _placed;
    private SplicePart? _part;
    private bool _panning, _moved;
    private Point _down;
    private Splice _held;
    private double _heldView;

    /// <summary>Raised while dragging, with the new values.</summary>
    public event Action<Splice>? Changed;
    /// <summary>A drag that changed something was let go.</summary>
    public event Action? Released;

    public TransitionTimeline()
    {
        Focusable = true;
        ClipToBounds = true;
        AddVisualChild(_head);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _head;

    public void SetSongs(string from, double fromSeconds, string to, double toSeconds)
    {
        (_fromName, _fromSeconds, _toName, _toSeconds) = (from, fromSeconds, to, toSeconds);
        InvalidateVisual();
    }

    public void SetAudio(SongAudio? from, SongAudio? to)
    {
        (_from, _to) = (from, to);
        InvalidateVisual();
    }

    public Splice Splice
    {
        get => _splice;
        set
        {
            _splice = value;
            // keep the join in sight; a drag leaves the view alone so what is held stays under the pointer
            if (_part is null && (!_placed || value.OutAt < _viewStart || value.OutAt + value.Length > _viewStart + _span))
                Centre();
            InvalidateVisual();
        }
    }

    private void Centre()
    {
        _placed = true;
        _span = Math.Clamp(Math.Max(_span, _splice.Length * 2.5), 8, Longest);
        _viewStart = _splice.OutAt + _splice.Length / 2 - _span / 2;
    }

    private double Longest => Math.Max(30, _fromSeconds + _toSeconds);

    /// <summary>Where the preview is, on the first song's time line; null hides the line.</summary>
    public double? Head
    {
        set
        {
            using var dc = _head.RenderOpen();
            if (value is { } at && ActualWidth > 0)
                dc.DrawLine(new Pen(Theme("TextFg"), 1.5), new Point(X(at), Ruler), new Point(X(at), ActualHeight));
        }
    }

    private Brush Theme(string key) => (Brush)FindResource(key);

    private double Scale => ActualWidth / _span;

    private double X(double time) => (time - _viewStart) * Scale;

    private double TimeAt(double x) => _viewStart + x / Scale;

    private double LaneHeight => Math.Max(1, (ActualHeight - Ruler) / 2);

    private Rect Lane(int lane, double from, double to)
    {
        var (left, right) = (Math.Clamp(X(from), -20, ActualWidth + 20), Math.Clamp(X(to), -20, ActualWidth + 20));
        return new Rect(left, Ruler + lane * LaneHeight + 4, Math.Max(0, right - left), Math.Max(0, LaneHeight - 8));
    }

    private FormattedText Words(string text, Brush brush, double width) => new(text, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource("UiFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        12, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
    { MaxTextWidth = Math.Max(1, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < Ruler + 20)
            return;
        var (text, subtle, line, wave) = (Theme("TextFg"), Theme("SubtleFg"), Theme("DividerBrush"), Theme("ProgressBrush"));
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var pen = new Pen(line, 1);
        var step = new[] { 1, 2, 5, 10, 15, 30, 60, 120 }.FirstOrDefault(s => s * Scale >= 70, 300);
        for (var s = Math.Ceiling(_viewStart / step) * step; s < _viewStart + _span; s += step)
        {
            dc.DrawLine(pen, new Point(X(s), 16), new Point(X(s), Ruler));
            if (s >= 0)
                dc.DrawText(Words(Core.Clip.Time(s)[..^2], subtle, 60), new Point(X(s) + 4, 2));
        }
        dc.DrawLine(pen, new Point(0, Ruler), new Point(w, Ruler));

        var (outAt, inAt, length) = _splice;
        var bStart = outAt - inAt; // where the second song's own zero falls on this line
        var end = outAt + length;
        Song(0, _from, 0, _fromSeconds, 0, end, x => Fade(x, false), _fromName);
        Song(1, _to, outAt, bStart + _toSeconds, bStart, double.MaxValue, x => Fade(x, true), _toName);
        // what is cut off stays in sight, faintly, so it can be dragged back
        dc.PushOpacity(0.2);
        Trimmed(0, _from, end, _fromSeconds, 0);
        Trimmed(1, _to, bStart, outAt, bStart);
        dc.Pop();

        if (length > 0) // the overlap, over the boxes so it shows
        {
            dc.PushOpacity(0.09);
            dc.DrawRectangle(text, null, new Rect(X(outAt), Ruler, Math.Max(0, X(end) - X(outAt)), h - Ruler));
            dc.Pop();
        }

        var handle = new Pen(text, 2);
        var a = Lane(0, 0, end);
        dc.DrawLine(handle, new Point(X(end), a.Top), new Point(X(end), a.Bottom));
        dc.DrawRoundedRectangle(text, null, new Rect(X(end) - 4, a.Top + a.Height / 2 - 12, 8, 24), 4, 4);
        var b = Lane(1, outAt, outAt);
        dc.DrawLine(handle, new Point(X(outAt), b.Top), new Point(X(outAt), b.Bottom));
        dc.DrawRoundedRectangle(text, null, new Rect(X(outAt) - 4, b.Top + b.Height / 2 - 12, 8, 24), 4, 4);

        double Fade(double x, bool incoming)
        {
            if (length <= 0)
                return 1;
            var t = Math.Clamp((TimeAt(x) - outAt) / length, 0, 1);
            return incoming ? Math.Sin(t * Math.PI / 2) : Math.Cos(t * Math.PI / 2); // as the player mixes them
        }

        void Song(int lane, SongAudio? audio, double from, double to, double zero, double until, Func<double, double> gain, string name)
        {
            var box = Lane(lane, from, Math.Min(to, until));
            if (box.Width <= 0)
                return;
            dc.DrawRoundedRectangle(Theme("ButtonBg"), null, box, 6, 6);
            if (audio is not null)
                Waveform.Draw(dc, audio, Math.Max(0, box.Left), Math.Min(w, box.Right), box.Top + box.Height / 2 + 8,
                    box.Height / 2 - 12, x => TimeAt(x) - zero, gain, wave);
            var left = Math.Max(0, box.Left) + 8;
            if (box.Right - left > 24)
                dc.DrawText(Words(audio is null ? name + " (reading)" : name, text, box.Right - left - 8), new Point(left, box.Top + 4));
        }

        void Trimmed(int lane, SongAudio? audio, double from, double to, double zero)
        {
            var box = Lane(lane, from, to);
            if (audio is not null)
                Waveform.Draw(dc, audio, Math.Max(0, box.Left), Math.Min(w, box.Right), box.Top + box.Height / 2 + 8,
                    box.Height / 2 - 12, x => TimeAt(x) - zero, _ => 1, subtle);
        }
    }

    private SplicePart? Hit(Point p)
    {
        if (p.Y < Ruler)
            return null;
        if (p.Y < Ruler + LaneHeight)
            return Math.Abs(p.X - X(_splice.OutAt + _splice.Length)) <= Edge ? SplicePart.FirstEnd : null;
        if (Math.Abs(p.X - X(_splice.OutAt)) <= Edge)
            return SplicePart.SecondStart;
        return p.X >= X(_splice.OutAt - _splice.InAt) && p.X <= X(_splice.OutAt - _splice.InAt + _toSeconds) ? SplicePart.Second : null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _down = e.GetPosition(this);
        _part = Hit(_down);
        _panning = _part is null;
        _moved = false;
        (_held, _heldView) = (_splice, _viewStart);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_panning)
        {
            _viewStart = _heldView - (p.X - _down.X) / Scale;
            InvalidateVisual();
        }
        else if (_part is { } part)
        {
            if (!_moved && Math.Abs(p.X - _down.X) < 4) // a click moves nothing
                return;
            _moved = true;
            var moved = _held.Dragged(part, (p.X - _down.X) / Scale, _fromSeconds, _toSeconds);
            if (moved != _splice)
                Changed?.Invoke(moved);
        }
        else
            Cursor = Hit(p) switch
            {
                SplicePart.FirstEnd or SplicePart.SecondStart => Cursors.SizeWE,
                SplicePart.Second => Cursors.SizeAll,
                _ => null,
            };
    }

    private void Release()
    {
        var changed = _part is not null && _splice != _held;
        _part = null;
        _panning = false;
        if (changed)
        {
            Splice = _splice; // bring the join back into view
            Released?.Invoke();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        Release();
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => Release();

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            var at = e.GetPosition(this).X;
            var time = TimeAt(at);
            _span = Math.Clamp(_span * (e.Delta > 0 ? 0.8 : 1.25), 4, Longest);
            _viewStart = time - at / Scale;
        }
        else
            _viewStart -= e.Delta / Scale;
        InvalidateVisual();
        e.Handled = true;
    }
}
