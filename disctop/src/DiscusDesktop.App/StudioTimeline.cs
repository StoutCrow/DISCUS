using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The studio's timeline, drawn by hand: a ruler, the lanes, the clips with their waveforms and the playhead.
/// Click the ruler to move the playhead, double-click anywhere to play from there; drag a clip to move it, or its edge to
/// trim it. Keys are the window's.</summary>
internal sealed class StudioTimeline : FrameworkElement
{
    public const double RulerHeight = 24;
    private const double Ruler = RulerHeight, ShortestLane = 60, Edge = 8, Snap = 8, Slop = 4, Title = 20;

    private readonly DrawingVisual _line = new(); // the playhead: moving it does not redraw the waveforms
    private ClipDrag? _drag;
    private Point _down;
    private bool _moving, _onRuler;
    private int _lanes = 2; // those in use and one to drag into; held while a clip is dragged
    private double _head, _zoom = 8, _bpm = 120;
    private bool _beatSnap;
    private double _left, _width = 4000, _height;
    private IReadOnlyList<Clip> _clips = [];
    private int _selected = -1;
    public Func<Clip, SongAudio?> Audio { get; set; } = _ => null;
    /// <summary>Why a clip has no audio, shown after its name.</summary>
    public Func<Clip, string> Missing { get; set; } = _ => "not loaded";

    public event Action<int>? Selected;
    public event Action<double>? HeadMoved;
    /// <summary>A double-click: play from this time.</summary>
    public event Action<double>? PlayFrom;
    /// <summary>A drag begins: the moment to keep an undo step.</summary>
    public event Action? Changing;
    public event Action<int, Clip>? Changed;

    public IReadOnlyList<Clip> Clips
    {
        get => _clips;
        set { _clips = value; CountLanes(); InvalidateMeasure(); InvalidateVisual(); DrawHead(); }
    }

    private void CountLanes()
    {
        if (_drag is null)
            _lanes = Math.Clamp((_clips.Count == 0 ? 0 : _clips.Max(c => c.Lane)) + 2, 4, Core.Clip.Lanes);
    }

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            _selected = value;
            _drag = null; // a key pressed during a drag picked another clip: the drag must not write over it
            InvalidateVisual();
        }
    }

    public double Head
    {
        get => _head;
        set { _head = value; DrawHead(); }
    }

    /// <summary>Pixels per second.</summary>
    public double Zoom
    {
        get => _zoom;
        set { _zoom = value; InvalidateMeasure(); InvalidateVisual(); DrawHead(); }
    }

    /// <summary>Beats per minute for the beat grid (0 = off).</summary>
    public double Bpm
    {
        get => _bpm;
        set { _bpm = value > 0 && double.IsFinite(value) ? value : 0; InvalidateVisual(); }
    }

    /// <summary>When true and <see cref="Bpm"/> &gt; 0, dragged clips snap to the beat grid.</summary>
    public bool BeatSnap
    {
        get => _beatSnap;
        set => _beatSnap = value;
    }

    /// <summary>The part of the timeline that can be seen: only that is drawn, and the lanes share its height.</summary>
    public void SetView(double left, double width, double height)
    {
        if ((left, width, height) == (_left, _width, _height))
            return;
        (_left, _width, _height) = (left, width, height);
        InvalidateMeasure();
        InvalidateVisual();
        DrawHead();
    }

    public StudioTimeline()
    {
        Focusable = true;
        ClipToBounds = true;
        AddVisualChild(_line);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _line;

    public int LaneCount => _lanes;
    public double LaneHeight => Lane;

    private double Lane => Math.Max(ShortestLane, Math.Floor((_height - Ruler) / _lanes));

    private void DrawHead()
    {
        using var dc = _line.RenderOpen();
        dc.DrawLine(new Pen(Theme("TextFg"), 1.5), new Point(_head * _zoom, 0), new Point(_head * _zoom, Ruler + Lane * _lanes));
    }

    protected override Size MeasureOverride(Size available) =>
        new(Math.Max(600, ((_clips.Count == 0 ? 0 : _clips.Max(c => c.End)) + 60) * _zoom), Ruler + Lane * _lanes);

    private Brush Theme(string key) => (Brush)FindResource(key);

    private FormattedText Words(string text, Brush brush, double width) => new(text, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource("UiFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        12, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
    { MaxTextWidth = Math.Max(1, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    private Rect Box(Clip c) => new(c.Start * _zoom, Ruler + c.Lane * Lane + 2, Math.Max(2, c.Length * _zoom), Lane - 4);

    protected override void OnRender(DrawingContext dc)
    {
        var (text, subtle, line) = (Theme("TextFg"), Theme("SubtleFg"), Theme("DividerBrush"));
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so empty space takes clicks
        var pen = new Pen(line, 1);
        var (from, to) = (Math.Max(0, _left - 100), Math.Min(ActualWidth, _left + _width + 100));
        for (var i = 0; i <= _lanes; i += _clips.Count == 0 ? _lanes : 1) // an empty timeline has words where the lanes would be
            dc.DrawLine(pen, new Point(from, Ruler + i * Lane), new Point(to, Ruler + i * Lane));
        var step = new[] { 1, 2, 5, 10, 15, 30, 60, 120, 300 }.FirstOrDefault(s => s * _zoom >= 60, 600);
        for (var s = (int)(from / _zoom) / step * step; s * _zoom < to; s += step)
        {
            dc.DrawLine(pen, new Point(s * _zoom, 14), new Point(s * _zoom, Ruler));
            dc.DrawText(Words($"{s / 60}:{s % 60:00}", subtle, 60), new Point(s * _zoom + 4, 3));
        }
        if (_bpm > 0)
            DrawBeatGrid(dc, line, from, to);
        var seen = Enumerable.Range(0, _clips.Count).Where(i => Box(_clips[i]) is var b && b.Right >= from && b.Left <= to).ToList();
        // all the boxes first, so that where two cross, both waveforms show
        foreach (var i in seen)
            dc.DrawRoundedRectangle(Theme("ButtonBg"), null, Box(_clips[i]), 6, 6);
        foreach (var i in seen)
        {
            var clip = _clips[i];
            var box = Box(clip);
            var audio = Audio(clip);
            if (audio is not null)
                Waveform.Draw(dc, audio, Math.Max(from, box.Left), Math.Min(to, box.Right), box.Top + Title + (box.Height - Title) / 2,
                    (box.Height - Title) / 2 - 3, x => clip.In + (x - box.Left) / _zoom, x => clip.GainAt((x - box.Left) / _zoom),
                    Theme(i == _selected ? "ProgressBrush" : "SubtleFg"));
            var ramp = new Pen(text, 1);
            if (clip.FadeIn > 0)
                DrawFade(dc, ramp, box.Left, box.Left + Math.Min(clip.FadeIn, clip.Length) * _zoom, box.Bottom, box.Top + Title, clip.FadeCurve, true);
            if (clip.FadeOut > 0)
                DrawFade(dc, ramp, box.Right - Math.Min(clip.FadeOut, clip.Length) * _zoom, box.Right, box.Bottom, box.Top + Title, clip.FadeCurve, false);
            var left = Math.Max(box.Left, _left) + 8; // the name stays in sight while its clip does
            if (box.Right - left > 24)
                dc.DrawText(Words(audio is null ? $"{clip.Song.Title} ({Missing(clip)})" : clip.Song.Title, text, box.Right - left - 8),
                    new Point(left, box.Top + 3));
        }
        if (_selected >= 0 && _selected < _clips.Count) // on top, with a grip at each edge
        {
            var box = Box(_clips[_selected]);
            dc.DrawRoundedRectangle(null, new Pen(text, 1.5), box, 6, 6);
            if (box.Width > 3 * Edge)
                foreach (var x in new[] { box.Left + 2, box.Right - 6 })
                    dc.DrawRoundedRectangle(text, null, new Rect(x, box.Top + box.Height / 2 - 12, 4, 24), 2, 2);
        }
        DrawHead();
    }

    private void DrawBeatGrid(DrawingContext dc, Brush line, double from, double to)
    {
        var beat = 60.0 / _bpm;
        var stride = beat * _zoom >= 8 ? 1 : beat * 4 * _zoom >= 8 ? 4 : beat * 16 * _zoom >= 8 ? 16 : 0;
        if (stride == 0)
            return;
        var beatBrush = line.Clone();
        beatBrush.Opacity = 0.22;
        var barBrush = line.Clone();
        barBrush.Opacity = 0.45;
        var beatPen = new Pen(beatBrush, 1);
        var barPen = new Pen(barBrush, 1);
        var bottom = Ruler + _lanes * Lane;
        var first = Math.Max(0, (long)Math.Floor(from / _zoom / beat / stride) * stride);
        for (var b = first; b * beat * _zoom <= to; b += stride)
        {
            var x = b * beat * _zoom;
            dc.DrawLine(b % 4 == 0 ? barPen : beatPen, new Point(x, Ruler), new Point(x, bottom));
        }
    }

    private static void DrawFade(DrawingContext dc, Pen pen, double x0, double x1, double bottom, double top, FadeCurve curve, bool fadeIn)
    {
        if (curve == FadeCurve.Linear || x1 - x0 <= 2)
        {
            dc.DrawLine(pen, new Point(x0, fadeIn ? bottom : top), new Point(x1, fadeIn ? top : bottom));
            return;
        }
        const int segments = 8;
        var height = bottom - top;
        var prev = new Point(x0, fadeIn ? bottom : top);
        for (var s = 1; s <= segments; s++)
        {
            var u = s / (double)segments;
            var g = Core.Clip.Curve(fadeIn ? u : 1 - u, curve);
            var next = new Point(x0 + (x1 - x0) * u, bottom - height * g);
            dc.DrawLine(pen, prev, next);
            prev = next;
        }
    }

    private (int Index, ClipPart Part) Hit(Point p)
    {
        // an edge wins over a body, so the edge of the clip underneath can be taken where two cross
        for (var i = _clips.Count - 1; i >= 0; i--)
        {
            var box = Box(_clips[i]);
            if (!box.Contains(p))
                continue;
            var edge = Math.Min(Edge, box.Width / 3);
            if (p.X - box.Left < edge)
                return (i, ClipPart.Start);
            if (box.Right - p.X < edge)
                return (i, ClipPart.End);
        }
        for (var i = _clips.Count - 1; i >= 0; i--)
            if (Box(_clips[i]).Contains(p))
                return (i, ClipPart.Body);
        return (-1, ClipPart.Body);
    }

    /// <summary>A time pulled onto a beat (when beat snap is on) or a nearby clip edge, the playhead or zero.</summary>
    private double Snapped(double time)
    {
        if (_beatSnap && _bpm > 0)
            return Core.Clip.SnapToBeat(time, _bpm);
        var near = _clips.Where((_, i) => i != _selected).SelectMany(c => new[] { c.Start, c.End }).Append(0).Append(_head)
            .OrderBy(t => Math.Abs(t - time)).First();
        return Math.Abs(near - time) * _zoom <= Snap ? near : time;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var p = e.GetPosition(this);
        _down = p;
        _moving = false;
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            PlayFrom?.Invoke(Math.Max(0, p.X / _zoom));
            return;
        }
        if (p.Y < Ruler)
        {
            _onRuler = true;
            MoveHead(p);
        }
        else
        {
            var (index, part) = Hit(p);
            SelectedIndex = index;
            Selected?.Invoke(index);
            if (index >= 0)
                _drag = ClipDrag.From(_clips[index], part, p.X / _zoom);
        }
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_onRuler)
            MoveHead(p);
        else if (_drag is { } drag && _selected >= 0)
        {
            // a click only picks the clip: it starts to move once the pointer really has
            if (!_moving && (p - _down).Length < Slop)
                return;
            var moved = drag.To(p.X / _zoom, (int)Math.Clamp((p.Y - Ruler) / Lane, 0, _lanes - 1), Snapped);
            if (!_moving)
            {
                if (moved == _clips[_selected])
                    return;
                Changing?.Invoke();
                _moving = true;
            }
            Changed?.Invoke(_selected, moved);
        }
        else
            Cursor = Hit(p) switch
            {
                (< 0, _) => null,
                (_, ClipPart.Body) => Cursors.SizeAll,
                _ => Cursors.SizeWE,
            };
    }

    private void MoveHead(Point p)
    {
        Head = Math.Max(0, p.X / _zoom);
        HeadMoved?.Invoke(Head);
    }

    private void Release()
    {
        _onRuler = _moving = false;
        if (_drag is null)
            return;
        _drag = null;
        Clips = _clips; // the lanes may be counted again
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        Release();
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => Release();
}
