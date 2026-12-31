using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DiscusDesktop.Core;
using DiscusDesktop.Core.AmLyrics;

namespace DiscusDesktop.App;

/// <summary>A lyric line while it is sung, drawn over its TextBlock, which is see-through meanwhile. A soft edge runs through the words, each word springs up as it
/// begins, and the letters of a held one swell and glow in turn. A break shows three breathing dots. The drawing is made once; a
/// frame only moves its brushes and transforms.</summary>
internal sealed class SungText : FrameworkElement
{
    private const double Rise = 0.11, Lift = 0.15, Swell = 0.14; // how far a word rises, how much further a letter at the top of its wave, in font sizes; its extra size
    private const double Steady = 0.4;                     // how much of the glow stays on a display
    private const int MostLetters = 14;
    private const double EaseIn = 0.25, EaseOut = 0.35;    // s from the quiet look to this one, and back

    private sealed class Letter
    {
        public required int Index;
        public required double Aside; // px from the middle of its word
        public required TranslateTransform Move;
        public required ScaleTransform Size;
        public required DrawingGroup Halo;
    }

    private sealed class Word
    {
        public double From, To;       // ms
        public double Emphasis;
        public readonly TranslateTransform Up = new();
        public readonly List<Letter> Letters = [];
        public readonly DrawingGroup Halo = new() { Opacity = 0 };
    }

    private readonly DrawingGroup _drawing = new();
    private readonly List<Word> _words = [];
    private readonly List<(LinearGradientBrush Brush, int Part)> _edges = [];
    private readonly GradientStop[] _stops = [new(Colors.White, 0), new(Colors.Gray, 1)];
    private readonly SolidColorBrush[] _dots = [new(Colors.White), new(Colors.White), new(Colors.White)];
    private readonly ScaleTransform _breath = new();
    private readonly SolidColorBrush _halo = new(Colors.White);
    private LyricSweep? _sweep;
    private TextBlock? _text;
    private double _breakFrom, _breakLength, _width;
    private double _there; // 0 the quiet look, 1 this one

    public SungText()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Whether it is standing in for its TextBlock.</summary>
    public bool Showing => _text is not null;

    /// <summary>The line was laid out anew since <see cref="Begin"/>.</summary>
    public bool Stale => _text is { } text && text.ActualWidth != _width;

    /// <summary>Whether the letters keep their shape when drawn apart; right-to-left and joined scripts do not.</summary>
    public static bool Draws(string text) => !text.Any(c => c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC');

    protected override Size MeasureOverride(Size availableSize) => default; // the TextBlock decides how much room the line takes

    protected override void OnRender(DrawingContext dc) => dc.DrawDrawing(_drawing);

    /// <summary>Takes over from <paramref name="text"/>. <paramref name="at"/> is where the song is, in ms: a line begun in the middle does not fade in.</summary>
    public void Begin(TextBlock text, LyricLine line, TimeSpan? next, double at)
    {
        Leave();
        (_text, _width) = (text, text.ActualWidth);
        _there = at > (line.Time?.TotalMilliseconds ?? 0) + 200 ? 1 : 0;
        using (var dc = _drawing.Open())
        {
            if (line.IsBreak)
                DrawDots(dc, line, next);
            else
                DrawWords(dc, line, next);
        }
        text.Foreground = Brushes.Transparent;
        Visibility = Visibility.Visible;
    }

    /// <summary>Gives the line back to its TextBlock, which gets its colour from the stage.</summary>
    public void Leave()
    {
        if (_text is null)
            return;
        _text = null;
        _words.Clear();
        _edges.Clear();
        _sweep = null;
        _breakLength = 0;
        _drawing.Children.Clear();
        Visibility = Visibility.Collapsed;
    }

    /// <summary>One frame. <paramref name="quiet"/> is the colour the line had before; <paramref name="lit"/>: it is this line's turn. False once
    /// a line that is over has settled. <paramref name="calm"/>: only the edge runs, nothing springs. <paramref name="glow"/>: how strong (0 to 1) and whether it stays on
    /// what was sung.</summary>
    public bool Frame(double now, double dt, bool lit, Color sung, Color unsung, Color quiet, Color halo, (double Strength, bool Steady) glow, bool calm)
    {
        _there = Math.Clamp(_there + (lit ? dt / EaseIn : -dt / EaseOut), 0, 1);
        if (!lit && _there <= 0)
            return false;
        var there = _there * _there * (3 - 2 * _there);
        if (_breakLength > 0)
        {
            Breathe(now - _breakFrom, sung, there);
            return true;
        }
        _halo.Color = halo;
        _stops[0].Color = sung;
        _stops[1].Color = Mix(quiet, unsung, there);
        foreach (var (brush, part) in _edges)
        {
            var tip = _sweep!.Tip(part, now);
            brush.StartPoint = new Point(tip - _sweep.FeatherOf(part), 0);
            brush.EndPoint = new Point(tip, 0);
        }
        var (rise, lift) = calm ? (0, 0) : (Rise * _text!.FontSize, Lift * _text.FontSize);
        var swell = calm ? 0 : Swell;
        foreach (var word in _words)
        {
            var time = (now - word.From) / 1000;
            if (word.Letters.Count == 0)
            {
                word.Up.Y = -rise * LyricMotion.WordRise(time) * there;
                word.Halo.Opacity = glow.Strength * there * Halo(time * 1000, word.To - word.From, glow.Steady);
                continue;
            }
            var length = (word.To - word.From) / 1000;
            var held = LyricMotion.Glow(length, time) * word.Emphasis;
            foreach (var letter in word.Letters)
            {
                var (wave, risen) = LyricMotion.Letter(length, word.Letters.Count, letter.Index, time);
                wave *= word.Emphasis * there;
                letter.Move.X = letter.Aside * swell * wave;
                letter.Move.Y = -(rise * risen * there + lift * wave);
                letter.Size.ScaleX = letter.Size.ScaleY = 1 + swell * wave;
                // the halo is under the letter as the edge gets to it, strongest at the top of its wave
                letter.Halo.Opacity = glow.Strength * Math.Max(held * (0.35 * Math.Min(1, risen * 2) + 0.65 * wave), glow.Steady ? Steady * there * Math.Min(1, risen) : 0);
            }
        }
        return true;
    }

    /// <summary>The faint glow of an ordinary word while it is sung.</summary>
    private static double Halo(double time, double length, bool steady)
    {
        if (time <= 0)
            return 0;
        var passing = 0.45 * Math.Sin(Math.PI * Math.Min(1, time / Math.Max(280, length + 160)));
        return steady ? Math.Max(passing, Steady * Math.Min(1, time / 160)) : passing;
    }

    private void DrawDots(DrawingContext dc, LyricLine line, TimeSpan? next)
    {
        _breakFrom = line.Time!.Value.TotalMilliseconds;
        _breakLength = Math.Max(1, (next?.TotalMilliseconds ?? _breakFrom + LyricBreak.Shortest) - _breakFrom);
        var size = _text!.FontSize * 0.4;
        var middle = _text.ActualHeight / 2;
        var width = size * (LyricBreak.Dots * 1.7 - 0.7);
        var left = _text.TextAlignment switch
        {
            TextAlignment.Center => (_text.ActualWidth - width) / 2,
            TextAlignment.Right => _text.ActualWidth - width - _text.Padding.Right,
            _ => _text.Padding.Left,
        };
        (_breath.CenterX, _breath.CenterY) = (left + width / 2, middle);
        dc.PushTransform(_breath);
        for (var i = 0; i < LyricBreak.Dots; i++)
            dc.DrawEllipse(_dots[i], null, new Point(left + size * (0.5 + 1.7 * i), middle), size / 2, size / 2);
        dc.Pop();
    }

    private void Breathe(double time, Color colour, double there)
    {
        _breath.ScaleX = _breath.ScaleY = LyricBreak.Scale(time, _breakLength);
        var seen = LyricBreak.Opacity(time, _breakLength) * there;
        for (var i = 0; i < _dots.Length; i++)
            _dots[i].Color = Color.FromArgb((byte)(255 * seen * LyricBreak.Fill(i, time, _breakLength)), colour.R, colour.G, colour.B);
    }

    // The places come from a second layout of the line: asking the TextBlock itself (ContentStart) turns its text into a Run.
    private void DrawWords(DrawingContext dc, LyricLine line, TimeSpan? next)
    {
        var text = line.Text;
        var face = new Typeface(_text!.FontFamily, _text.FontStyle, _text.FontWeight, _text.FontStretch);
        var dpi = VisualTreeHelper.GetDpi(_text).PixelsPerDip;
        FormattedText Lay(string s, Brush brush) => new(s, CultureInfo.CurrentUICulture, _text.FlowDirection, face, _text.FontSize, brush, null,
            TextOptions.GetTextFormattingMode(_text), dpi);
        var whole = Lay(text, Brushes.White);
        whole.MaxTextWidth = Math.Max(1, _text.ActualWidth - _text.Padding.Left - _text.Padding.Right + 0.5); // rounding must not wrap it
        whole.TextAlignment = _text.TextAlignment;
        var origin = new Point(_text.Padding.Left, _text.Padding.Top);
        var glyphs = StringInfo.ParseCombiningCharacters(text); // never split an accent or emoji from its letter
        var boxes = new Rect[glyphs.Length];
        for (var i = 0; i < glyphs.Length; i++)
        {
            var end = i + 1 < glyphs.Length ? glyphs[i + 1] : text.Length;
            boxes[i] = whole.BuildHighlightGeometry(origin, glyphs[i], end - glyphs[i])?.Bounds ?? Rect.Empty;
        }

        // pieces cut at the ends of the visual rows, then the words they make up
        var parts = new List<(int First, int Last, SweepPart Part)>(); // glyphs from First to Last
        var words = new List<(int First, int Last, double From, double To, bool Real)>();
        var row = 0;
        var rowTop = double.NaN;
        foreach (var piece in LyricPieces.Cut(line, next))
        {
            var first = Array.FindIndex(glyphs, g => g >= piece.Start);
            var last = Array.FindLastIndex(glyphs, g => g < piece.End);
            while (last >= first && first >= 0 && (boxes[last].IsEmpty || string.IsNullOrWhiteSpace(Glyph(last))))
                last--;
            if (first < 0 || last < first)
                continue;
            var letters = last - first + 1;
            for (var i = first; i <= last;)
            {
                if (boxes[i].IsEmpty)
                {
                    i++;
                    continue;
                }
                if (double.IsNaN(rowTop) || Math.Abs(boxes[i].Top - rowTop) > 1)
                    (row, rowTop) = (row + 1, boxes[i].Top);
                var to = i;
                while (to < last && !boxes[to + 1].IsEmpty && Math.Abs(boxes[to + 1].Top - rowTop) <= 1)
                    to++;
                double Share(int glyph) => piece.From + (piece.To - piece.From) * (glyph - first) / letters;
                parts.Add((i, to, new SweepPart(row, boxes[i].Left, boxes[to].Right, Share(i), Share(to + 1), letters)));
                i = to + 1;
            }
            // a piece that goes on without a space belongs to the word before, in scripts that put spaces between words
            if (words.Count > 0 && text[glyphs[first] - 1] is var before && !char.IsWhiteSpace(before) && before < '\u3040')
                words[^1] = (words[^1].First, last, words[^1].From, piece.To, words[^1].Real && piece.Real);
            else
                words.Add((first, last, piece.From, piece.To, piece.Real));
        }
        _sweep = new LyricSweep(parts.Select(p => p.Part).ToList(), _text.FontSize);

        foreach (var (first, last, from, to, real) in words)
        {
            var emphasis = real && last - first < MostLetters && StandsAlone(first, last) ? LyricMotion.Emphasis((to - from) / 1000) : 0;
            var word = new Word { From = from, To = to, Emphasis = emphasis };
            _words.Add(word);
            var middle = (boxes[first].Left + boxes[last].Right) / 2;
            dc.PushTransform(word.Up);
            dc.DrawDrawing(word.Halo); // empty for a word whose letters have their own
            for (var p = 0; p < parts.Count; p++)
            {
                var (partFirst, partLast, _) = parts[p];
                if (partFirst > last || partLast < first)
                    continue;
                var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, GradientStops = [.. _stops] };
                _edges.Add((brush, p));
                if (emphasis <= 0)
                {
                    var end = partLast + 1 < glyphs.Length ? glyphs[partLast + 1] : text.Length;
                    var run = Lay(text[glyphs[partFirst]..end], brush);
                    Outline(word.Halo, run, boxes[partFirst].TopLeft);
                    dc.DrawText(run, boxes[partFirst].TopLeft);
                    continue;
                }
                for (var i = partFirst; i <= partLast; i++)
                {
                    var glyph = Lay(Glyph(i), brush);
                    var letter = new Letter
                    {
                        Index = i - first,
                        Aside = (boxes[i].Left + boxes[i].Right) / 2 - middle,
                        Move = new TranslateTransform(),
                        Size = new ScaleTransform(1, 1, (boxes[i].Left + boxes[i].Right) / 2, boxes[i].Top + glyph.Baseline),
                        Halo = new DrawingGroup { Opacity = 0 },
                    };
                    word.Letters.Add(letter);
                    dc.PushTransform(letter.Move);
                    dc.PushTransform(letter.Size);
                    Outline(letter.Halo, glyph, boxes[i].TopLeft);
                    dc.DrawDrawing(letter.Halo);
                    dc.DrawText(glyph, boxes[i].TopLeft);
                    dc.Pop();
                    dc.Pop();
                }
            }
            dc.Pop();
        }

        // the glow is soft outlines, so it needs no shader
        void Outline(DrawingGroup halo, FormattedText of, Point at)
        {
            var shape = of.BuildGeometry(at);
            shape.Freeze();
            foreach (var (strength, width) in new[] { (0.10, 0.52), (0.13, 0.38), (0.18, 0.25), (0.28, 0.12) })
                halo.Children.Add(new DrawingGroup
                {
                    Opacity = strength,
                    Children = { new GeometryDrawing(null, new Pen(_halo, width * _text!.FontSize) { LineJoin = PenLineJoin.Round }, shape) },
                });
        }

        string Glyph(int i) => text[glyphs[i]..(i + 1 < glyphs.Length ? glyphs[i + 1] : text.Length)];

        // Latin, Greek, Cyrillic and East Asian letters keep their shape drawn one at a time.
        bool StandsAlone(int a, int b)
        {
            for (var i = glyphs[a]; i <= glyphs[b]; i++)
                if (text[i] is >= '\u0300' and not (>= '\u0370' and <= '\u0482') and not (>= '\u3040' and <= '\uD7A3'))
                    return false;
            return true;
        }
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(Mix(a.A, b.A, t), Mix(a.R, b.R, t), Mix(a.G, b.G, t), Mix(a.B, b.B, t));

    private static byte Mix(byte a, byte b, double t) => (byte)(a + (b - a) * t);
}
