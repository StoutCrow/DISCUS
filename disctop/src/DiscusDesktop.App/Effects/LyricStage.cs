using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DiscusDesktop.Core;
using DiscusDesktop.Core.AmLyrics;

namespace DiscusDesktop.App;

/// <summary>Complex-mode lyrics, driven every frame: the list sets off for the next line a moment before it is sung and its lines follow one
/// after the other (<see cref="LineCascade"/>), each line scales, fades and blurs by its distance from the one in focus, and the line being
/// sung lights up word by word (<see cref="SungText"/>).
/// Only render properties change (transform, opacity, effect, brushes), so the lines never re-wrap or jump.</summary>
internal sealed class LyricStage
{
    private sealed class Row
    {
        public required FrameworkElement Item;
        public required TextBlock Text;
        public required FrameworkElement Moved; // the text and what is drawn over it
        public required ScaleTransform Scale;
        public required TranslateTransform Shift;
        public required SungText Sung;
        public required bool Joined;     // letters that join are not drawn apart: the line is lit as a whole
        public SolidColorBrush Solid = new(Colors.Gray);
        public double Center;
        public int Kind = -1; // 0 sung, 1 current, 2 coming
        public int Level;     // how blurred
        public bool Far;      // styled while far from the focus, so it need not be again
        public double Top;    // how far the cascade has it from its place
    }

    private const double BlurPerLine = 2; // the phone app's number, at 28 px
    private const int MostAway = 4;

    private readonly ListBox _list;
    private readonly List<Row> _rows = [];
    private ScrollViewer? _viewer;
    private readonly LineCascade _cascade = new();
    private SungLine[] _times = [];
    private IReadOnlyList<LyricLine>? _timed; // the lines _times was made for
    private int _goal = -1;     // the line the list was last sent to
    private double _clock, _fade = 1, _focus, _focusV;
    private bool _byHand;
    private bool _dirty = true, _snap = true;
    private DateTime _manualUntil;
    private LyricLook? _look;
    private Color _lit = Colors.White, _quiet = Colors.Gray, _halo = Colors.White;

    public LyricStage(ListBox list)
    {
        _list = list;
        list.PreviewMouseWheel += (_, _) => _manualUntil = DateTime.UtcNow.AddSeconds(3); // the reader is looking around: stop steering for a moment
    }

    /// <summary>A line was chosen: follow the song again at once.</summary>
    public void Follow() => _manualUntil = default;

    /// <summary>The colours, size, font, motion and so on. Colours may change on every frame; anything that moves the lines makes them
    /// settle anew.</summary>
    public LyricLook Look
    {
        set
        {
            var before = _look;
            if (value == before)
                return;
            _look = value;
            (_lit, _quiet, _halo) = (LyricDress.Rgb(value.Lit), LyricDress.Rgb(value.Quiet), LyricDress.Rgb(value.Halo));
            if (before is null || (before.FontSize, before.Align, before.Font, before.Words) != (value.FontSize, value.Align, value.Font, value.Words))
            {
                LyricDress.Apply(_list, value);
                Invalidate();
            }
            else if (before.Lit != value.Lit || before.Quiet != value.Quiet)
                foreach (var row in _rows)
                    (row.Kind, row.Far) = (-1, false); // coloured again on the next frame
        }
    }

    /// <summary>Whether the lines away from the current one may be blurred.</summary>
    public bool Blur { get; set; } = true;

    /// <summary>Whether what is being sung may glow.</summary>
    public bool Glow { get; set; } = true;

    /// <summary>Where the current line is held, as a fraction of the list's height.</summary>
    public double Anchor { get; set; } = 0.3;

    /// <summary>The lines, the size or the colours changed: collect the rows again before the next frame.</summary>
    public void Invalidate()
    {
        _dirty = true;
        _snap = true;
    }

    /// <summary>Forgets everything (new lyrics, or the mode ended and the list is rebuilt from its template).</summary>
    public void Reset()
    {
        LeaveAll();
        _rows.Clear();
        _cascade.Clear();
        _viewer = null;
        _look = null; // Simple dresses the list too
        _dirty = true;
        _snap = true;
    }

    public void Frame(double dt, Lyrics lyrics, TimeSpan heard)
    {
        var lines = lyrics.Lines;
        if (lines.Count == 0)
            return;
        if ((_dirty || _rows.Count != lines.Count) && !Build(lines.Count))
            return;

        if (!ReferenceEquals(_timed, lines))
            (_timed, _times) = (lines, LyricPieces.Times(lines));
        heard = _look is { } l ? heard - l.Offset : heard;
        _clock += dt;
        var now = heard.TotalMilliseconds;
        var idx = LyricLookup.IndexAt(lines, heard);
        var focusTarget = Math.Max(LyricFocus.At(_times, now), 0);

        if (_snap)
        {
            _focus = focusTarget;
            _focusV = 0;
        }
        else
            Spring(ref _focus, ref _focusV, focusTarget, dt, 70);
        if (_viewer is { } viewer)
            Steer(viewer, focusTarget);
        _snap = false;
        if (_fade < 1)
            _list.Opacity = _fade = Math.Min(1, _fade + dt / 0.25);

        var calm = _look is { Motion: not LyricMotionLevel.Full };
        var glow = (Glow ? _look?.GlowStrength ?? 0.6 : 0, _look is { Steady: true });
        var blurring = Blur && _look is not { Blur: false };
        var words = _look is not { Words: false };
        var reading = DateTime.UtcNow < _manualUntil; // someone who looks for a line wants to see them all
        var unsung = Color.FromArgb(0xA0, _quiet.R, _quiet.G, _quiet.B); // not yet sung: clearly dimmer than sung

        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var dist = Math.Abs(i - _focus);
            var kind = i < idx ? 0 : i == idx ? 1 : 2;

            var top = _cascade.Offset(i, _clock);
            if (Math.Abs(top - row.Top) > 0.05 || (top == 0 && row.Top != 0))
                row.Shift.Y = row.Top = top;

            double scale;
            // two voices can be heard at once: the line before stays lit until it is over
            var lit = kind == 1 || (i == idx - 1 && _times[i].End > now) || (i == focusTarget && i > idx);
            Soften(row, blurring && !reading && !lit ? (int)Math.Min(MostAway, Math.Round(dist)) : 0);
            if (dist >= 4.5 && row.Far && row.Kind == kind && !row.Sung.Showing)
                continue; // far away and already styled
            row.Far = dist >= 4.5;
            if (dist < 1.5)
                scale = 1 - 0.16 * (dist / 1.5);
            else
                scale = 0.84 - 0.02 * Math.Min(dist - 1.5, 2);
            var opacity = LyricMotion.Opacity(i - _focus) * (reading ? 1 : _look?.Shown(i - _focus) ?? 1);

            row.Scale.ScaleX = row.Scale.ScaleY = scale;
            row.Moved.Opacity = opacity;

            if (kind != row.Kind)
            {
                row.Kind = kind;
                row.Solid.Color = kind == 1 && (!words || row.Joined) ? _lit : _quiet;
                if (!row.Sung.Showing)
                    row.Text.Foreground = row.Solid;
            }
            var next = i + 1 < lines.Count ? lines[i + 1].Time : null;
            if ((!words || row.Joined) && !lines[i].IsBreak)
                continue; // the whole line is lit from its start
            if (lit && !row.Sung.Showing)
                row.Sung.Begin(row.Text, lines[i], next, now);
            if (row.Sung.Showing && !row.Sung.Frame(now, dt, lit, _lit, unsung, _quiet, _halo, glow, calm))
            {
                row.Sung.Leave();
                row.Text.Foreground = row.Solid;
            }
        }
    }

    // The line is kept as a picture, so a blur is worked out once and not on every frame.
    private static void Soften(Row row, int level)
    {
        if (level == row.Level)
            return;
        row.Level = level;
        row.Text.Effect = level == 0 ? null : new BlurEffect { Radius = level * BlurPerLine * row.Text.FontSize / 28, KernelType = KernelType.Gaussian };
        row.Moved.CacheMode = level == 0 ? null : new BitmapCache(VisualTreeHelper.GetDpi(row.Moved).DpiScaleX);
    }

    /// <summary>Puts the list where line <paramref name="goal"/> is held and lets the lines follow to their new places.</summary>
    private void Steer(ScrollViewer viewer, int goal)
    {
        if (DateTime.UtcNow < _manualUntil)
        {
            (_goal, _byHand) = (-1, true); // the reader is looking around; the list glides back afterwards
            return;
        }
        if (goal == _goal && !_snap)
            return;
        var target = Math.Clamp(_rows[goal].Center - viewer.ViewportHeight * Anchor, 0, Math.Max(0, viewer.ScrollableHeight));
        var delta = target - viewer.VerticalOffset;
        if (_snap || _look is { Motion: LyricMotionLevel.Off })
            _cascade.Clear();
        else if (Math.Abs(delta) > viewer.ViewportHeight)
        {
            _cascade.Clear(); // too far to glide: the list comes up again at its new place
            _list.Opacity = _fade = 0;
        }
        else
        {
            var steady = _goal >= 0 && goal == _goal + 1 && _times[goal].Words;
            var spring = steady ? LyricMotion.LineSpring(Math.Max(0, _times[goal].Start - _times[_goal].End) / 1000) : (10, 9);
            _cascade.Retarget(_rows.Count, goal, delta, spring, _clock, _byHand, together: _look is { Motion: LyricMotionLevel.Calm });
        }
        if (Math.Abs(delta) > 0.3)
            viewer.ScrollToVerticalOffset(target);
        (_goal, _byHand) = (goal, false);
    }

    private void LeaveAll()
    {
        foreach (var row in _rows)
        {
            Soften(row, 0);
            row.Sung.Leave();
            row.Text.Foreground = row.Solid;
            row.Shift.Y = row.Top = 0;
        }
        if (_fade < 1)
            _list.Opacity = _fade = 1;
        _goal = -1;
    }

    private bool Build(int count)
    {
        _list.UpdateLayout();
        _viewer = FindScrollViewer(_list);
        if (_viewer is null)
            return false;
        LeaveAll(); // cut again at the new size
        _cascade.Clear();
        _rows.Clear();
        for (var i = 0; i < count; i++)
        {
            if (_list.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement item || FindText(item) is not { } text)
            {
                _rows.Clear();
                return false; // not generated yet: try again next frame
            }
            if (text.Parent is not Panel moved || moved.Children.OfType<SungText>().FirstOrDefault() is not { } sung)
                return false;
            var scale = new ScaleTransform(1, 1);
            var shift = new TranslateTransform();
            var side = text.TextAlignment switch
            {
                TextAlignment.Center => HorizontalAlignment.Center,
                TextAlignment.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Left,
            };
            moved.RenderTransformOrigin = new Point(side == HorizontalAlignment.Left ? 0 : side == HorizontalAlignment.Right ? 1 : 0.5, 0.5); // lines scale from the edge they stand on
            moved.RenderTransform = new TransformGroup { Children = { scale, shift } };
            moved.HorizontalAlignment = side;
            var centre = item.TransformToAncestor(_viewer).Transform(new Point(0, item.ActualHeight / 2)).Y + _viewer.VerticalOffset;
            _rows.Add(new Row
            {
                Item = item, Text = text, Moved = moved, Scale = scale, Shift = shift, Sung = sung, Center = centre,
                Joined = !SungText.Draws(text.Text),
            });
        }
        _list.UpdateLayout(); // centred and right-aligned lines are only as wide as their words now
        _dirty = false;
        return true;
    }

    /// <summary>Critically damped spring: no overshoot, settles in a fraction of a second. <paramref name="k"/> is the stiffness.</summary>
    private static void Spring(ref double x, ref double v, double target, double dt, double k)
    {
        var c = 2 * Math.Sqrt(k);
        var steps = Math.Max(1, (int)Math.Ceiling(dt / 0.008));
        var h = dt / steps;
        for (var s = 0; s < steps; s++)
        {
            v += (k * (target - x) - c * v) * h;
            x += v * h;
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject d)
    {
        if (d is ScrollViewer sv)
            return sv;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(d, i)) is { } found)
                return found;
        return null;
    }

    private static TextBlock? FindText(DependencyObject d)
    {
        if (d is TextBlock tb)
            return tb;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindText(VisualTreeHelper.GetChild(d, i)) is { } found)
                return found;
        return null;
    }
}
