using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The machine Analog mode plays on, with its turning parts: the whole of it, or just the part that plays
/// (<see cref="Small"/>). Its keys, volume and words are <see cref="AnalogPlayer"/>'s. The parts are painted once, off the window's thread and at the size they
/// are shown (<see cref="AnalogPaint"/>); after that only transforms change, so a frame costs no drawing and no layout. Whoever shows
/// it calls <see cref="At"/> on every screen refresh, as the player's own disc does, and sets <see cref="Progress"/> now and then.</summary>
internal sealed class AnalogDeck : FrameworkElement
{
    private const double Cx = AnalogDecks.RecordX, Cy = AnalogDecks.RecordY, CdX = AnalogDecks.CdX, CdY = AnalogDecks.CdY;
    private const double LeftX = AnalogDecks.LeftReelX, RightX = AnalogDecks.RightReelX, ReelY = AnalogDecks.ReelY;

    private readonly ContainerVisual _root = new();
    private readonly ContainerVisual _deck = new(); // the turning parts, in their own units
    private readonly ScaleTransform _fit = new(), _deckSize = new();
    private readonly TranslateTransform _corner = new(), _deckPlace = new();
    private readonly RotateTransform _leftNeedle = new(-40, AnalogMachine.LeftMeterX, AnalogMachine.MeterPivotY), _rightNeedle = new(-40, AnalogMachine.RightMeterX, AnalogMachine.MeterPivotY);
    private readonly RotateTransform _turn = new(), _cdPrismTurn = new(), _leftTurn = new(), _rightTurn = new();
    private readonly RotateTransform _arm = new(EraAnalog.TonearmRestAngle, AnalogDecks.PivotX, AnalogDecks.PivotY);
    private readonly ScaleTransform _armLift = new(1, 1, AnalogDecks.PivotX, AnalogDecks.PivotY);
    private readonly TranslateTransform _armShadowShift = new(4, 5);
    private readonly ScaleTransform _leftPack = new(), _rightPack = new();
    private readonly TranslateTransform _clackShift = new();
    private readonly ScaleTransform _clackScale = new(1, 1, AnalogDecks.Width / 2, AnalogDecks.Height / 2);
    private readonly TranslateTransform _cdSwapShift = new();
    private readonly ScaleTransform _cdSwapScale = new(1, 1, CdX, CdY);
    private readonly ScaleTransform _platterSettle = new(1, 1, Cx, Cy);
    private readonly Dictionary<(AnalogLook Look, bool Small), (double Scale, ImageSource[] Parts, Rect[] Places)> _painted = [];

    private AnalogLook _look = AnalogLook.Vinyl;
    private ImageSource? _cover;
    private Color _accent = Color.FromRgb(0x5F, 0x5E, 0x5A);
    private string _title = "", _artist = "";
    private double _progress;
    private bool _small;
    private bool _isPlaying;
    private bool _isStopped = true;
    private double _seekSpinVelocity;
    private double _seekSpinAngle;
    private double _lastAtSeconds;
    private int _painting;

    public AnalogDeck()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(_root, BitmapScalingMode.Linear); // the parts are already at the right size
        _root.Transform = new TransformGroup { Children = [_corner, _fit] };
        _deck.Transform = new TransformGroup { Children = [_clackScale, _clackShift, _deckSize, _deckPlace] };
        AddVisualChild(_root);
    }

    public AnalogLook Look
    {
        get => _look;
        set
        {
            if (_look == value)
                return;
            _look = value;
            Build();
            _ = PaintAsync();
        }
    }

    /// <summary>Only the part that plays, for the panel beside the lists.</summary>
    public bool Small
    {
        get => _small;
        set
        {
            if (_small == value)
                return;
            _small = value;
            InvalidateMeasure();
            InvalidateArrange();
            Build();
        }
    }

    /// <summary>The units of the machine that are shown.</summary>
    public Place Shown => _small ? AnalogMachine.Small : new(0, 0, AnalogMachine.Width, AnalogMachine.Height);

    /// <summary>The loudness of each side from 0 to 1, for the tape deck's meters. They fall more slowly than they rise, as real ones do.</summary>
    public void SetLevels(double left, double right, double seconds)
    {
        void Lean(RotateTransform needle, double level)
        {
            var to = AnalogMachine.MeterAngle(level);
            needle.Angle += (to - needle.Angle) * (1 - Math.Exp(-Math.Clamp(seconds, 0, 0.25) * (to > needle.Angle ? 14 : 5)));
        }
        Lean(_leftNeedle, left);
        Lean(_rightNeedle, right);
    }

    /// <summary>The song on the deck: its cover at full size (null for none), the cover's colour, and the names for the cassette's label.</summary>
    public void SetSong(ImageSource? cover, Color accent, string title, string artist)
    {
        if (ReferenceEquals(_cover, cover) && _accent == accent && _title == title && _artist == artist)
            return;
        (_cover, _accent, _title, _artist) = (cover, accent, title, artist);
        Build();
    }

    /// <summary>How far through the song, 0 to 1: moves the needle or winds the tape.</summary>
    public double Progress
    {
        get => _progress;
        set
        {
            var prev = _progress;
            _progress = value;
            UpdateTonearm(animate: false);
            var (leftScale, rightScale, _, _) = EraAnalog.ReelTransfer(value);
            _leftPack.ScaleX = _leftPack.ScaleY = leftScale;
            _rightPack.ScaleX = _rightPack.ScaleY = rightScale;
            if (_look == AnalogLook.Cassette && Math.Abs(value - prev) > 0.035)
                TriggerSeekSpin(value > prev ? 1 : -1);
        }
    }

    /// <summary>Updates tonearm lift/rest and cassette clack when playback starts, pauses, or stops.</summary>
    public void SetPlaybackState(bool isPlaying, bool isStopped)
    {
        if (_isPlaying == isPlaying && _isStopped == isStopped)
            return;
        _isPlaying = isPlaying;
        _isStopped = isStopped;
        UpdateTonearm(animate: true);
        if (_look == AnalogLook.Cassette)
            TriggerMechanicalClack();
    }

    /// <summary>Triggers the deck's song-switch animation: tonearm return/drop, CD eject/insert, or cassette clack + spin.</summary>
    public void NotifyTrackSwitch(int direction = 1)
    {
        switch (_look)
        {
            case AnalogLook.Cd:
                TriggerDiscSwap(direction);
                break;
            case AnalogLook.Cassette:
                TriggerMechanicalClack();
                TriggerSeekSpin(direction >= 0 ? 1 : -1);
                break;
            case AnalogLook.Vinyl:
                SwingTonearmOnSwitch();
                break;
        }
    }

    /// <summary>Turns everything to where it is at this moment of the song (SongClock's), so it stops, seeks and speeds up with it.</summary>
    public void At(double seconds)
    {
        var dt = _lastAtSeconds == 0 ? 0 : Math.Clamp(seconds - _lastAtSeconds, 0, 0.25);
        _lastAtSeconds = seconds;
        if (_look == AnalogLook.Cassette)
        {
            if (Math.Abs(_seekSpinVelocity) > 1.0 && dt > 0)
            {
                _seekSpinAngle = (_seekSpinAngle + _seekSpinVelocity * dt) % 360;
                _seekSpinVelocity *= Math.Exp(-dt * 7.5);
            }
            else
            {
                _seekSpinVelocity = 0;
            }
            _leftTurn.Angle = _rightTurn.Angle = (seconds * AnalogDecks.ReelDegrees + _seekSpinAngle) % 360;
        }
        else
        {
            _turn.Angle = seconds * (_look == AnalogLook.Cd ? AnalogDecks.CdDegrees : AnalogDecks.VinylDegrees) % 360;
            if (_look == AnalogLook.Cd)
                _cdPrismTurn.Angle = -(seconds * AnalogDecks.CdDegrees * 0.38) % 360;
        }
    }

    /// <summary>Paints again after the turntable's finish or the record's colour was changed.</summary>
    public void Repaint()
    {
        _painted.Clear();
        _ = PaintAsync();
    }

    /// <summary>Gives the painted parts'' memory back while the plain cover is used.</summary>
    public void Release()
    {
        _painting++;
        _painted.Clear();
        _root.Children.Clear();
        _deck.Children.Clear();
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _root;

    protected override Size MeasureOverride(Size available)
    {
        const double inset = 4.0;
        var availW = double.IsInfinity(available.Width) ? double.PositiveInfinity : Math.Max(0, available.Width - inset * 2);
        var availH = double.IsInfinity(available.Height) ? double.PositiveInfinity : Math.Max(0, available.Height - inset * 2);
        var scale = Math.Min(availW / Shown.Width, availH / Shown.Height);
        return double.IsInfinity(scale)
            ? new Size(Shown.Width + inset * 2, Shown.Height + inset * 2)
            : new Size(Shown.Width * scale + inset * 2, Shown.Height * scale + inset * 2);
    }

    protected override Size ArrangeOverride(Size size)
    {
        const double inset = 4.0;
        var availW = Math.Max(0, size.Width - inset * 2);
        var availH = Math.Max(0, size.Height - inset * 2);
        var scale = Math.Min(availW / Shown.Width, availH / Shown.Height);
        _fit.ScaleX = _fit.ScaleY = scale;
        var xPad = (size.Width - Shown.Width * scale) / 2;
        var yPad = (size.Height - Shown.Height * scale) / 2;
        var inv = scale > 0.0001 ? 1.0 / scale : 0;
        (_corner.X, _corner.Y) = (-Shown.X + xPad * inv, -Shown.Y + yPad * inv);
        _ = PaintAsync();
        return size;
    }

    // ---- painting ----

    /// <summary>Screen pixels to a unit of the machine.</summary>
    private double Sharpness => Math.Min(_fit.ScaleX * VisualTreeHelper.GetDpi(this).DpiScaleX, AnalogPaint.MaxScale);

    /// <summary>The turning parts, then the housing, then what lies over the turning parts.</summary>
    private static AnalogPicture[] Paint(AnalogLook look, bool small, double scale, DeckFinish finish, RecordColour vinyl)
    {
        var deck = scale * AnalogMachine.LayoutOf(look).DeckScale;
        Func<double, AnalogPicture>[] parts = look switch
        {
            AnalogLook.Cd => [AnalogPaint.CdWell, AnalogPaint.CdTurning, AnalogPaint.CdHub],
            AnalogLook.Cassette => [AnalogPaint.CassetteInside, AnalogPaint.TapePack, AnalogPaint.CassetteGlass, AnalogPaint.CassetteShell, AnalogPaint.ReelHub],
            _ => [s => AnalogPaint.Platter(s, vinyl), AnalogPaint.RecordTurning, AnalogPaint.ArmShadow, AnalogPaint.Arm],
        };
        var made = parts.Select(p => p(deck)).Append(AnalogMachine.Draw(look, small, scale, finish));
        return [.. AnalogMachine.DrawCover(look, small, scale) is { } cover ? made.Append(cover) : made];
    }

    /// <summary>Paints the machine that is showing, then the other two so that switching is instant. A picture of the wrong size stays
    /// up, stretched, until the new one is ready.</summary>
    private async Task PaintAsync()
    {
        var token = ++_painting;
        await Task.Delay(60); // a window being sized asks many times
        var window = Window.GetWindow(this);
        if (window is not null && (!window.IsVisible || window.WindowState == WindowState.Minimized))
            return;
        foreach (var look in new[] { _look }.Concat([AnalogLook.Vinyl, AnalogLook.Cd, AnalogLook.Cassette]).Distinct().ToArray())
        {
            if (token != _painting)
                return;
            var (small, scale) = (_small, Sharpness);
            if (scale <= 0 || _look == AnalogLook.Cover || look == AnalogLook.Cover || _painted.TryGetValue((look, small), out var have) && Math.Abs(have.Scale - scale) < 0.01)
                continue;
            var (finish, vinyl) = (Customise.Finish(App.Settings.DeckFinish), Customise.Record(App.Settings.RecordColour));
            var parts = await Task.Run(() => Paint(look, small, scale, finish, vinyl).Select(p => (Image: ToImage(p), Place: PlaceOf(p))).ToArray());
            if (token != _painting)
                return;
            _painted[(look, small)] = (scale, [.. parts.Select(p => p.Image)], [.. parts.Select(p => p.Place)]);
            if (look == _look && small == _small)
                Build();
        }
    }

    internal static ImageSource ToImage(AnalogPicture p) =>
        Frozen(BitmapSource.Create(p.PixelWidth, p.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, p.Bgra, p.PixelWidth * 4));

    internal static Rect PlaceOf(AnalogPicture p) => new(p.X, p.Y, p.Width, p.Height);

    // ---- putting the parts together ----

    private void Build()
    {
        _root.Children.Clear();
        _deck.Children.Clear();
        if (!_painted.TryGetValue((_look, _small), out var made))
            return;
        var (_, parts, places) = made;
        var at = AnalogMachine.LayoutOf(_look);
        _deckSize.ScaleX = _deckSize.ScaleY = at.DeckScale;
        (_deckPlace.X, _deckPlace.Y) = (at.DeckX, at.DeckY);
        void Part(int i, params Transform[] moves) => Add(dc => dc.DrawImage(parts[i], places[i]), moves);

        switch (_look)
        {
            case AnalogLook.Cd:
                (_turn.CenterX, _turn.CenterY) = (CdX, CdY);
                (_cdPrismTurn.CenterX, _cdPrismTurn.CenterY) = (CdX, CdY);
                Part(0);
                var cdDisc = new ContainerVisual
                {
                    Clip = Frozen(new EllipseGeometry(new Point(CdX, CdY), 116, 116)),
                    Transform = new TransformGroup { Children = [_cdSwapScale, _cdSwapShift] },
                };
                cdDisc.Children.Add(Drawn(dc => dc.DrawImage(parts[1], places[1]), _turn));
                cdDisc.Children.Add(Drawn(DrawCdRainbowSheen, _turn));
                cdDisc.Children.Add(Drawn(DrawCdPrismSheen, _cdPrismTurn));
                DrawCover(CdX, CdY, AnalogDecks.CdLabelRadius, cdDisc);
                cdDisc.Children.Add(Drawn(dc => dc.DrawImage(parts[2], places[2]), _turn));
                _deck.Children.Add(cdDisc);
                break;

            case AnalogLook.Cassette:
                Add(dc => dc.DrawRectangle(Solid(_accent), null, new Rect(17, 42, 256, 126)));
                Part(0);
                var window = new ContainerVisual { Clip = Frozen(new RectangleGeometry(new Rect(46, 89, 198, 68), 34, 34)) };
                window.Children.Add(Drawn(dc => dc.DrawImage(parts[1], places[1]), _leftPack, new TranslateTransform(LeftX, ReelY)));
                window.Children.Add(Drawn(dc => dc.DrawImage(parts[1], places[1]), _rightPack, new TranslateTransform(RightX, ReelY)));
                _deck.Children.Add(window);
                Part(2);
                Part(3);
                Add(DrawLabel);
                Part(4, _leftTurn, new TranslateTransform(LeftX, ReelY));
                Part(4, _rightTurn, new TranslateTransform(RightX, ReelY));
                break;

            default:
                (_turn.CenterX, _turn.CenterY) = (Cx, Cy);
                Part(0);
                Part(1, _turn, _platterSettle);
                Add(DrawVinylSheen, _turn, _platterSettle);
                DrawCover(Cx, Cy, AnalogDecks.LabelRadius - 1.5);
                Add(DrawVinylCenterLabelTint, _turn, _platterSettle);
                Add(dc => dc.DrawEllipse(Solid(Color.FromRgb(0xD8, 0xD8, 0xDC)), null, new Point(Cx, Cy), 2.6, 2.6));
                Part(2, _arm, _armLift, _armShadowShift);
                Part(3, _arm, _armLift);
                break;
        }
        var housing = _look == AnalogLook.Cd ? 3 : _look == AnalogLook.Cassette ? 5 : 4;
        _root.Children.Add(Drawn(dc => dc.DrawImage(parts[housing], places[housing])));
        _root.Children.Add(_deck);
        if (parts.Length > housing + 1)
            _root.Children.Add(Drawn(dc => dc.DrawImage(parts[housing + 1], places[housing + 1])));
        if (_look == AnalogLook.Cassette && !_small)
        {
            var needle = Frozen(new Pen(Solid(Color.FromRgb(0x1B, 0x14, 0x10)), 0.65));
            foreach (var turn in new[] { _leftNeedle, _rightNeedle })
                _root.Children.Add(Drawn(dc => dc.DrawLine(needle, new Point(turn.CenterX, turn.CenterY - AnalogMachine.NeedleFrom), new Point(turn.CenterX, turn.CenterY - AnalogMachine.NeedleTo)), turn));
        }
        Progress = _progress;
    }

    /// <summary>The cover cut round once at its final size: turning a finished picture is smooth, scaling a big one down each frame is not.</summary>
    private void DrawCover(double x, double y, double radius, ContainerVisual? target = null)
    {
        var dest = target ?? _deck;
        var place = new Rect(x - radius, y - radius, radius * 2, radius * 2);
        if (_cover is null)
        {
            dest.Children.Add(Drawn(dc => dc.DrawEllipse(Solid(_accent), null, new Point(x, y), radius, radius), _turn));
            return;
        }
        var sharpness = Sharpness;
        if (sharpness <= 0 || double.IsNaN(sharpness) || double.IsInfinity(sharpness))
            return;
        var pixels = Math.Clamp((int)Math.Round(radius * 2 * sharpness * _deckSize.ScaleX), 1, 1024);
        var brush = new ImageBrush(_cover) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        var round = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        round.Render(Drawn(dc => dc.DrawEllipse(brush, null, new Point(pixels / 2.0, pixels / 2.0), pixels / 2.0, pixels / 2.0)));
        round.Freeze();
        dest.Children.Add(Drawn(dc => dc.DrawImage(round, place), _turn));
    }

    /// <summary>Subtle rotating groove sheen across the vinyl record surface.</summary>
    private void DrawVinylSheen(DrawingContext dc)
    {
        var ring = Frozen(new CombinedGeometry(
            GeometryCombineMode.Exclude,
            Frozen(new EllipseGeometry(new Point(Cx, Cy), AnalogDecks.RecordRadius - 1, AnalogDecks.RecordRadius - 1)),
            Frozen(new EllipseGeometry(new Point(Cx, Cy), AnalogDecks.LabelRadius + 2, AnalogDecks.LabelRadius + 2))));
        var sheen = Frozen(new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(0, 255, 255, 255), 0.0),
                new(Color.FromArgb(24, 255, 255, 255), 0.22),
                new(Color.FromArgb(0, 255, 255, 255), 0.45),
                new(Color.FromArgb(18, 255, 255, 255), 0.72),
                new(Color.FromArgb(0, 255, 255, 255), 1.0),
            },
            new Point(0, 0), new Point(1, 1)));
        dc.PushClip(ring);
        dc.DrawEllipse(sheen, null, new Point(Cx, Cy), AnalogDecks.RecordRadius - 1, AnalogDecks.RecordRadius - 1);
        dc.Pop();
    }

    /// <summary>Cover-tinted wash and outer ring on the vinyl center label.</summary>
    private void DrawVinylCenterLabelTint(DrawingContext dc)
    {
        var r = AnalogDecks.LabelRadius - 1.5;
        var tint = Solid(Color.FromArgb(38, _accent.R, _accent.G, _accent.B));
        var rim = Frozen(new Pen(Solid(Color.FromArgb(150, _accent.R, _accent.G, _accent.B)), 1.4));
        dc.DrawEllipse(tint, rim, new Point(Cx, Cy), r, r);
    }

    /// <summary>Subtle holographic rainbow sheen rotating with the compact disc.</summary>
    private void DrawCdRainbowSheen(DrawingContext dc)
    {
        var disc = Frozen(new CombinedGeometry(
            GeometryCombineMode.Exclude,
            Frozen(new EllipseGeometry(new Point(CdX, CdY), 105, 105)),
            Frozen(new EllipseGeometry(new Point(CdX, CdY), 22, 22))));
        var rainbow = Frozen(new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(0, 255, 255, 255), 0.0),
                new(Color.FromArgb(26, 90, 225, 255), 0.20),
                new(Color.FromArgb(28, 255, 110, 215), 0.36),
                new(Color.FromArgb(24, 255, 228, 105), 0.52),
                new(Color.FromArgb(26, 130, 255, 180), 0.68),
                new(Color.FromArgb(24, 155, 135, 255), 0.84),
                new(Color.FromArgb(0, 255, 255, 255), 1.0),
            },
            new Point(0, 0), new Point(1, 1)));
        dc.PushClip(disc);
        dc.DrawEllipse(rainbow, null, new Point(CdX, CdY), 105, 105);
        dc.Pop();
    }

    /// <summary>Counter-rotating secondary holographic prism wedge for optical disc diffraction shimmer.</summary>
    private void DrawCdPrismSheen(DrawingContext dc)
    {
        var disc = Frozen(new CombinedGeometry(
            GeometryCombineMode.Exclude,
            Frozen(new EllipseGeometry(new Point(CdX, CdY), 105, 105)),
            Frozen(new EllipseGeometry(new Point(CdX, CdY), 22, 22))));
        var prism = Frozen(new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(0, 255, 255, 255), 0.0),
                new(Color.FromArgb(24, 56, 189, 248), 0.30),
                new(Color.FromArgb(30, 255, 255, 255), 0.48),
                new(Color.FromArgb(22, 244, 114, 182), 0.66),
                new(Color.FromArgb(0, 255, 255, 255), 1.0),
            },
            new Point(1, 0), new Point(0, 1)));
        dc.PushClip(disc);
        dc.DrawEllipse(prism, null, new Point(CdX, CdY), 105, 105);
        dc.Pop();
    }

    /// <summary>J-card style cassette label: accent header stripe, ruled lines, bold song title, and uppercase artist.</summary>
    private void DrawLabel(DrawingContext dc)
    {
        dc.DrawRectangle(Solid(_accent), null, new Rect(24, 43, 242, 4));
        var rule = Frozen(new Pen(Solid(Color.FromArgb(36, 0x24, 0x22, 0x20)), 0.5));
        dc.DrawLine(rule, new Point(34, 67), new Point(256, 67));
        dc.DrawLine(rule, new Point(34, 80.5), new Point(256, 80.5));

        Line(_title, 12.5, FontWeights.SemiBold, 58.5, Color.FromRgb(0x20, 0x1E, 0x1C));
        Line(_artist.ToUpperInvariant(), 8.5, FontWeights.Medium, 74, Color.FromRgb(0x4E, 0x4A, 0x44));

        void Line(string what, double size, FontWeight weight, double middle, Color ink)
        {
            if (what.Length == 0)
                return;
            var face = new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, weight, FontStretches.Normal);
            var text = new FormattedText(what, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size,
                Solid(ink), VisualTreeHelper.GetDpi(this).PixelsPerDip)
            {
                MaxTextWidth = 220,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(text, new Point(35, middle - text.Height / 2));
        }
    }

    // ---- deck animations ----

    private void UpdateTonearm(bool animate)
    {
        var target = EraAnalog.TonearmAngle(_progress, _isPlaying, _isStopped);
        var lifted = !_isPlaying || _isStopped;
        var liftScale = lifted ? 1.028 : 1.0;
        var sx = lifted ? 6.5 : 4.0;
        var sy = lifted ? 8.5 : 5.0;

        if (!animate || !Motion.ShouldAnimate(this))
        {
            _arm.BeginAnimation(RotateTransform.AngleProperty, null);
            _arm.Angle = target;
            _armLift.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _armLift.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _armLift.ScaleX = _armLift.ScaleY = liftScale;
            _armShadowShift.BeginAnimation(TranslateTransform.XProperty, null);
            _armShadowShift.BeginAnimation(TranslateTransform.YProperty, null);
            (_armShadowShift.X, _armShadowShift.Y) = (sx, sy);
            return;
        }

        _arm.BeginAnimation(RotateTransform.AngleProperty, Motion.CreateDouble(_arm.Angle, target, 240, Motion.CubicOut), HandoffBehavior.SnapshotAndReplace);
        _armLift.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.CreateDouble(_armLift.ScaleX, liftScale, 160, Motion.CubicOut), HandoffBehavior.SnapshotAndReplace);
        _armLift.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.CreateDouble(_armLift.ScaleY, liftScale, 160, Motion.CubicOut), HandoffBehavior.SnapshotAndReplace);
        _armShadowShift.BeginAnimation(TranslateTransform.XProperty, Motion.CreateDouble(_armShadowShift.X, sx, 160, Motion.CubicOut), HandoffBehavior.SnapshotAndReplace);
        _armShadowShift.BeginAnimation(TranslateTransform.YProperty, Motion.CreateDouble(_armShadowShift.Y, sy, 160, Motion.CubicOut), HandoffBehavior.SnapshotAndReplace);
    }

    private void SwingTonearmOnSwitch()
    {
        if (!Motion.ShouldAnimate(this))
        {
            UpdateTonearm(animate: false);
            return;
        }
        var outAnim = Motion.CreateDouble(_arm.Angle, EraAnalog.TonearmRestAngle, 145, Motion.CubicOut);
        outAnim.Completed += (_, _) =>
        {
            UpdateTonearm(animate: true);
            var settle = Motion.CreateDouble(0.986, 1.0, 180, Motion.QuintOut);
            _platterSettle.BeginAnimation(ScaleTransform.ScaleXProperty, settle, HandoffBehavior.SnapshotAndReplace);
            _platterSettle.BeginAnimation(ScaleTransform.ScaleYProperty, settle.Clone(), HandoffBehavior.SnapshotAndReplace);
        };
        _arm.BeginAnimation(RotateTransform.AngleProperty, outAnim, HandoffBehavior.SnapshotAndReplace);
    }

    private void TriggerMechanicalClack()
    {
        if (!Motion.ShouldAnimate(this))
            return;
        var yAnim = Motion.CreateDouble(0, 2.4, 65, Motion.CubicOut);
        yAnim.AutoReverse = true;
        _clackShift.BeginAnimation(TranslateTransform.YProperty, yAnim, HandoffBehavior.SnapshotAndReplace);

        var sAnim = Motion.CreateDouble(1.0, 0.984, 65, Motion.CubicOut);
        sAnim.AutoReverse = true;
        _clackScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim, HandoffBehavior.SnapshotAndReplace);
        _clackScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim.Clone(), HandoffBehavior.SnapshotAndReplace);
    }

    private void TriggerSeekSpin(double direction)
    {
        _seekSpinVelocity = (direction >= 0 ? 1 : -1) * 760.0;
        if (!Motion.ShouldAnimate(this))
            return;
        var hop = Motion.CreateDouble(_armLift.ScaleX, 1.07, 170, Motion.CubicOut);
        hop.AutoReverse = true;
        hop.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        _armLift.BeginAnimation(ScaleTransform.ScaleXProperty, hop);
        _armLift.BeginAnimation(ScaleTransform.ScaleYProperty, hop);
    }

    private void TriggerDiscSwap(int direction)
    {
        if (!Motion.ShouldAnimate(this))
            return;
        var dir = direction >= 0 ? 1 : -1;
        var outX = Motion.CreateDouble(0, 42 * dir, 115, Motion.CubicOut);
        var outScale = Motion.CreateDouble(1.0, 0.88, 115, Motion.CubicOut);
        outX.Completed += (_, _) =>
        {
            _cdSwapShift.BeginAnimation(TranslateTransform.XProperty, Motion.CreateDouble(-42 * dir, 0, 200, Motion.QuintOut), HandoffBehavior.SnapshotAndReplace);
            var inScale = Motion.CreateDouble(0.88, 1.028, 180, Motion.QuintOut);
            inScale.Completed += (_, _) =>
            {
                var settle = Motion.CreateDouble(1.028, 1.0, 140, Motion.CubicOut);
                _cdSwapScale.BeginAnimation(ScaleTransform.ScaleXProperty, settle, HandoffBehavior.SnapshotAndReplace);
                _cdSwapScale.BeginAnimation(ScaleTransform.ScaleYProperty, settle.Clone(), HandoffBehavior.SnapshotAndReplace);
            };
            _cdSwapScale.BeginAnimation(ScaleTransform.ScaleXProperty, inScale, HandoffBehavior.SnapshotAndReplace);
            _cdSwapScale.BeginAnimation(ScaleTransform.ScaleYProperty, inScale.Clone(), HandoffBehavior.SnapshotAndReplace);
        };
        _cdSwapShift.BeginAnimation(TranslateTransform.XProperty, outX, HandoffBehavior.SnapshotAndReplace);
        _cdSwapScale.BeginAnimation(ScaleTransform.ScaleXProperty, outScale, HandoffBehavior.SnapshotAndReplace);
        _cdSwapScale.BeginAnimation(ScaleTransform.ScaleYProperty, outScale.Clone(), HandoffBehavior.SnapshotAndReplace);
    }

    private void Add(Action<DrawingContext> draw, params Transform[] moves) => _deck.Children.Add(Drawn(draw, moves));

    private static DrawingVisual Drawn(Action<DrawingContext> draw, params Transform[] moves)
    {
        var visual = new DrawingVisual
        {
            Transform = moves.Length switch
            {
                0 => null,
                1 => moves[0],
                _ => new TransformGroup { Children = [.. moves] },
            },
        };
        using var dc = visual.RenderOpen();
        draw(dc);
        return visual;
    }

    private static SolidColorBrush Solid(Color colour) => Frozen(new SolidColorBrush(colour));

    private static T Frozen<T>(T what) where T : Freezable
    {
        what.Freeze();
        return what;
    }
}
