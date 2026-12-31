using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Animated conic/arc burn &amp; rip progress ring with a spinning iridescent CD-R disc,
/// laser-write shimmer during active phases, and a crisp completion settle.</summary>
internal sealed class OpticalDiscRing : Grid
{
    private const double RingSize = 84.0;
    private const double RingCenter = RingSize / 2.0;
    private const double RingRadius = 39.0;
    private const double DiscSize = 64.0;

    private readonly Path _progressArc;
    private readonly PathFigure _arcFigure;
    private readonly ArcSegment _arcSegment;
    private readonly Ellipse _laserTip;
    private readonly TranslateTransform _laserTipShift = new();

    private readonly Grid _discHost;
    private readonly RotateTransform _discSpin = new();
    private readonly ScaleTransform _discSettle = new(1, 1);
    private readonly RotateTransform _sheenSpin = new();
    private readonly Border _laserShimmer;
    private readonly RotateTransform _laserSweep = new();

    private BurnPhase _phase = BurnPhase.Idle;
    private double _targetFraction;
    private double _displayFraction;
    private double _spinVelocity;
    private double _spinAngle;
    private double _sheenAngle;
    private double _laserAngle;
    private TimeSpan _lastFrame;
    private bool _renderingHooked;

    private static readonly Brush TrackBrushFallback = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ActiveArcBrush = CreateConicArcBrush(
        Color.FromRgb(0x38, 0xBD, 0xF8),
        Color.FromRgb(0xA8, 0x55, 0xF7),
        Color.FromRgb(0xF5, 0x9E, 0x0B));
    private static readonly Brush CompleteArcBrush = CreateConicArcBrush(
        Color.FromRgb(0x34, 0xD3, 0x99),
        Color.FromRgb(0x10, 0xB9, 0x81),
        Color.FromRgb(0x6E, 0xE7, 0xB7));
    private static readonly Brush FailedArcBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE0, 0x5A, 0x47)));

    public OpticalDiscRing()
    {
        Width = RingSize;
        Height = RingSize;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;

        // Background track ring
        var trackRing = new Ellipse
        {
            Width = RingRadius * 2,
            Height = RingRadius * 2,
            StrokeThickness = 3.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        trackRing.SetResourceReference(Shape.StrokeProperty, "TrackBrush");
        if (trackRing.Stroke is null)
            trackRing.Stroke = TrackBrushFallback;
        Children.Add(trackRing);

        // Conic-style progress arc
        var startPt = DiscBurnPlan.ArcPoint(RingCenter, RingCenter, RingRadius, 0);
        _arcSegment = new ArcSegment(new Point(startPt.X, startPt.Y), new Size(RingRadius, RingRadius), 0, false, SweepDirection.Clockwise, true);
        _arcFigure = new PathFigure(new Point(startPt.X, startPt.Y), [_arcSegment], false);
        var geometry = new PathGeometry([_arcFigure]);
        _progressArc = new Path
        {
            Data = geometry,
            Stroke = ActiveArcBrush,
            StrokeThickness = 3.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Visibility = Visibility.Collapsed,
        };
        Children.Add(_progressArc);

        // Spinning iridescent CD-R disc
        _discHost = new Grid
        {
            Width = DiscSize,
            Height = DiscSize,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup { Children = [_discSpin, _discSettle] },
            CacheMode = new BitmapCache(),
        };

        var discBase = new Ellipse
        {
            Width = DiscSize,
            Height = DiscSize,
            Fill = CreateIridescentDiscBrush(),
            Stroke = Freeze(new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF))),
            StrokeThickness = 1.0,
        };
        _discHost.Children.Add(discBase);

        // Counter-rotating holographic diffraction sheen clipped to disc
        var diffraction = new Ellipse
        {
            Width = DiscSize - 2,
            Height = DiscSize - 2,
            Fill = CreateDiffractionBrush(),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _sheenSpin,
            Opacity = 0.72,
        };
        _discHost.Children.Add(diffraction);

        // Subtle concentric data track grooves
        _discHost.Children.Add(new Ellipse
        {
            Width = DiscSize * 0.78,
            Height = DiscSize * 0.78,
            Stroke = Freeze(new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF))),
            StrokeThickness = 0.7,
        });
        _discHost.Children.Add(new Ellipse
        {
            Width = DiscSize * 0.52,
            Height = DiscSize * 0.52,
            Stroke = Freeze(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF))),
            StrokeThickness = 0.7,
        });

        // Inner clamping ring & spindle hole
        _discHost.Children.Add(new Ellipse
        {
            Width = 22,
            Height = 22,
            Fill = Freeze(new SolidColorBrush(Color.FromArgb(0x55, 0xE2, 0xE8, 0xF0))),
            Stroke = Freeze(new SolidColorBrush(Color.FromArgb(0x88, 0x94, 0xA3, 0xB8))),
            StrokeThickness = 1.0,
        });
        _discHost.Children.Add(new Ellipse
        {
            Width = 11,
            Height = 11,
            Fill = Freeze(new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1D))),
            Stroke = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF))),
            StrokeThickness = 0.8,
        });

        // Laser-write shimmer wedge overlay
        _laserShimmer = new Border
        {
            Width = DiscSize,
            Height = DiscSize,
            CornerRadius = new CornerRadius(DiscSize / 2),
            Clip = Freeze(new EllipseGeometry(new Point(DiscSize / 2, DiscSize / 2), DiscSize / 2, DiscSize / 2)),
            Background = CreateLaserShimmerBrush(),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _laserSweep,
            Opacity = 0,
            IsHitTestVisible = false,
        };
        _discHost.Children.Add(_laserShimmer);

        Children.Add(_discHost);

        // Glowing laser tip dot tracking the arc endpoint
        _laserTip = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xF7, 0xED))),
            Stroke = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B))),
            StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-3.5, -3.5, 0, 0),
            RenderTransform = _laserTipShift,
            Visibility = Visibility.Collapsed,
        };
        Children.Add(_laserTip);

        Unloaded += (_, _) => UnhookRendering();
    }

    public void SetState(BurnPhase phase, double fraction)
    {
        var prevPhase = _phase;
        _phase = phase;
        _targetFraction = Math.Clamp(fraction, 0.0, 1.0);

        _progressArc.Stroke = phase switch
        {
            BurnPhase.Complete => CompleteArcBrush,
            BurnPhase.Failed => FailedArcBrush,
            _ => ActiveArcBrush,
        };

        if (phase == BurnPhase.Idle)
        {
            _displayFraction = 0;
            _spinVelocity = 0;
            _laserShimmer.Opacity = 0;
            _laserTip.Visibility = Visibility.Collapsed;
            _progressArc.Visibility = Visibility.Collapsed;
            UnhookRendering();
            return;
        }

        if (!Motion.ShouldAnimate(this))
        {
            _displayFraction = _targetFraction;
            _laserShimmer.Opacity = 0;
            UpdateArcGeometry(_displayFraction);
            UnhookRendering();
            if (phase == BurnPhase.Complete && prevPhase != BurnPhase.Complete)
            {
                _discSettle.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _discSettle.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _discSettle.ScaleX = _discSettle.ScaleY = 1.0;
            }
            return;
        }

        if (phase == BurnPhase.Complete && prevPhase != BurnPhase.Complete)
        {
            TriggerCompletionSettle();
        }

        HookRendering();
    }

    private void TriggerCompletionSettle()
    {
        if (!Motion.ShouldAnimate(this))
            return;

        var pulseUp = Motion.CreateDouble(1.0, 1.07, 130, Motion.CubicOut);
        pulseUp.Completed += (_, _) =>
        {
            var settle = Motion.CreateDouble(1.07, 1.0, 220, Motion.QuintOut);
            _discSettle.BeginAnimation(ScaleTransform.ScaleXProperty, settle, HandoffBehavior.SnapshotAndReplace);
            _discSettle.BeginAnimation(ScaleTransform.ScaleYProperty, settle.Clone(), HandoffBehavior.SnapshotAndReplace);
        };
        _discSettle.BeginAnimation(ScaleTransform.ScaleXProperty, pulseUp, HandoffBehavior.SnapshotAndReplace);
        _discSettle.BeginAnimation(ScaleTransform.ScaleYProperty, pulseUp.Clone(), HandoffBehavior.SnapshotAndReplace);
    }

    private void HookRendering()
    {
        if (_renderingHooked)
            return;
        _renderingHooked = true;
        _lastFrame = default;
        CompositionTarget.Rendering += OnFrame;
    }

    private void UnhookRendering()
    {
        if (!_renderingHooked)
            return;
        _renderingHooked = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var raw = (e as RenderingEventArgs)?.RenderingTime ?? TimeSpan.Zero;
        if (raw == _lastFrame)
            return;
        var dt = _lastFrame == default ? 1.0 / 60.0 : Math.Clamp((raw - _lastFrame).TotalSeconds, 0.001, 0.05);
        _lastFrame = raw;

        if (!Motion.ShouldAnimate(this))
        {
            _displayFraction = _targetFraction;
            UpdateArcGeometry(_displayFraction);
            _laserShimmer.Opacity = 0;
            UnhookRendering();
            return;
        }

        // Smoothly interpolate arc progress
        _displayFraction = PlaybackMotionMath.Approach(_displayFraction, _targetFraction, dt, 10.0);
        if (Math.Abs(_targetFraction - _displayFraction) < 0.0015)
            _displayFraction = _targetFraction;
        UpdateArcGeometry(_displayFraction);

        // Target spin speed per phase (deg/sec)
        var targetSpin = _phase switch
        {
            BurnPhase.Verifying => 120.0,
            BurnPhase.Writing => 300.0,
            BurnPhase.Finalizing => 190.0,
            _ => 0.0,
        };
        _spinVelocity = PlaybackMotionMath.Approach(_spinVelocity, targetSpin, dt, targetSpin > _spinVelocity ? 5.0 : 3.8);
        _spinAngle = (_spinAngle + _spinVelocity * dt) % 360.0;
        _discSpin.Angle = _spinAngle;

        // Counter-phase holographic sheen
        _sheenAngle = (_sheenAngle - _spinVelocity * 0.42 * dt) % 360.0;
        _sheenSpin.Angle = _sheenAngle;

        // Subtle laser-write shimmer during Writing & Finalizing
        var targetLaserOpacity = _phase switch
        {
            BurnPhase.Writing => 0.75 + 0.15 * Math.Sin(raw.TotalSeconds * 9.0),
            BurnPhase.Finalizing => 0.45 + 0.10 * Math.Sin(raw.TotalSeconds * 6.0),
            BurnPhase.Verifying => 0.25,
            _ => 0.0,
        };
        _laserShimmer.Opacity = PlaybackMotionMath.Approach(_laserShimmer.Opacity, targetLaserOpacity, dt, 9.0);
        _laserAngle = (_laserAngle + (_phase == BurnPhase.Writing ? 140.0 : 65.0) * dt) % 360.0;
        _laserSweep.Angle = _laserAngle;

        // Stop rendering loop once settled at Complete/Failed/Idle
        if (_phase is BurnPhase.Complete or BurnPhase.Failed
            && Math.Abs(_displayFraction - _targetFraction) < 0.002
            && _spinVelocity < 1.5
            && _laserShimmer.Opacity < 0.02)
        {
            _spinVelocity = 0;
            _laserShimmer.Opacity = 0;
            UnhookRendering();
        }
    }

    private void UpdateArcGeometry(double fraction)
    {
        var sweep = DiscBurnPlan.ArcSweepDegrees(fraction);
        if (sweep <= 0.5)
        {
            _progressArc.Visibility = Visibility.Collapsed;
            _laserTip.Visibility = Visibility.Collapsed;
            return;
        }

        _progressArc.Visibility = Visibility.Visible;
        var endPt = DiscBurnPlan.ArcPoint(RingCenter, RingCenter, RingRadius, sweep);
        _arcSegment.Point = new Point(endPt.X, endPt.Y);
        _arcSegment.IsLargeArc = sweep > 180.0;

        if (_phase is BurnPhase.Verifying or BurnPhase.Writing or BurnPhase.Finalizing)
        {
            _laserTip.Visibility = Visibility.Visible;
            _laserTipShift.X = endPt.X;
            _laserTipShift.Y = endPt.Y;
        }
        else
        {
            _laserTip.Visibility = Visibility.Collapsed;
        }
    }

    private static LinearGradientBrush CreateConicArcBrush(Color c1, Color c2, Color c3)
    {
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(c1, 0.0),
                new(c2, 0.5),
                new(c3, 1.0),
            },
            new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateIridescentDiscBrush()
    {
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromRgb(0xD8, 0xE4, 0xEC), 0.0),
                new(Color.FromRgb(0xB9, 0xD7, 0xE8), 0.28),
                new(Color.FromRgb(0xF1, 0xF5, 0xF9), 0.50),
                new(Color.FromRgb(0xC9, 0xD2, 0xEA), 0.74),
                new(Color.FromRgb(0xA8, 0xC4, 0xD6), 1.0),
            },
            new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateDiffractionBrush()
    {
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.0),
                new(Color.FromArgb(0x40, 0x38, 0xBD, 0xF8), 0.22),
                new(Color.FromArgb(0x44, 0xEC, 0x48, 0x99), 0.38),
                new(Color.FromArgb(0x28, 0xFA, 0xCC, 0x15), 0.50),
                new(Color.FromArgb(0x44, 0x34, 0xD3, 0x99), 0.64),
                new(Color.FromArgb(0x3C, 0x81, 0x8C, 0xF8), 0.80),
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0),
            },
            new Point(0.1, 0.0), new Point(0.9, 1.0));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateLaserShimmerBrush()
    {
        var brush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.0),
                new(Color.FromArgb(0x00, 0xF5, 0x9E, 0x0B), 0.40),
                new(Color.FromArgb(0x66, 0xFB, 0x92, 0x3C), 0.48),
                new(Color.FromArgb(0x99, 0xFF, 0xF7, 0xED), 0.50),
                new(Color.FromArgb(0x55, 0x38, 0xBD, 0xF8), 0.53),
                new(Color.FromArgb(0x00, 0x38, 0xBD, 0xF8), 0.62),
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0),
            },
            new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static T Freeze<T>(T value) where T : Freezable
    {
        value.Freeze();
        return value;
    }
}
