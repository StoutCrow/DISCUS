using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

internal enum TactileKind
{
    None,
    Button,
    Transport,
    Card,
    Nav,
}

/// <summary>Shared 60 fps GPU-friendly UI motion helpers and tactile hover/press micro-animations,
/// always respecting <see cref="AppSettings.ReducedEffects"/>, <see cref="SystemParameters.ClientAreaAnimation"/>,
/// and window visibility/minimized state.</summary>
internal static class Motion
{
    public static readonly CubicEase CubicOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    public static readonly CubicEase CubicInOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut });
    public static readonly QuinticEase QuintOut = Freeze(new QuinticEase { EasingMode = EasingMode.EaseOut });

    private static T Freeze<T>(T ease) where T : Freezable
    {
        ease.Freeze();
        return ease;
    }

    public static bool ShouldAnimate(DependencyObject? target = null, bool requireActive = false)
    {
        if (!SystemParameters.ClientAreaAnimation || App.Settings.ReducedEffects)
            return false;
        var w = target is not null ? Window.GetWindow(target) : Application.Current?.MainWindow;
        if (w is null)
            return true;
        if (!w.IsVisible || w.WindowState == WindowState.Minimized)
            return false;
        return !requireActive || w.IsActive;
    }

    public static DoubleAnimation CreateDouble(double from, double to, int ms, IEasingFunction? ease = null)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = ease ?? CubicOut,
        };
        Timeline.SetDesiredFrameRate(anim, 60);
        return anim;
    }

    private static readonly DependencyProperty CacheGenProperty = DependencyProperty.RegisterAttached(
        "CacheGen", typeof(int), typeof(Motion), new PropertyMetadata(0));

    private static readonly DependencyProperty CacheOwnedProperty = DependencyProperty.RegisterAttached(
        "CacheOwned", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    /// <summary>Temporarily enables a DPI-aware GPU <see cref="BitmapCache"/> on <paramref name="element"/>
    /// for the duration of <paramref name="timeline"/> so WPF animates a cached texture instead of re-rasterizing.</summary>
    public static void CacheDuring(FrameworkElement element, Timeline timeline)
    {
        var gen = (int)element.GetValue(CacheGenProperty) + 1;
        element.SetValue(CacheGenProperty, gen);
        if (element.CacheMode is null)
        {
            element.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(element).DpiScaleX);
            element.SetValue(CacheOwnedProperty, true);
        }
        timeline.Completed += (_, _) =>
        {
            if ((int)element.GetValue(CacheGenProperty) == gen
                && (bool)element.GetValue(CacheOwnedProperty)
                && element.CacheMode is BitmapCache)
            {
                element.CacheMode = null;
                element.SetValue(CacheOwnedProperty, false);
            }
        };
    }

    /// <summary>Smooth 60 fps fade + GPU translate entrance on a framework element.</summary>
    public static void Enter(FrameworkElement element, double fromX = 0, double fromY = 10, int ms = 200, bool quintic = true)
    {
        if (!ShouldAnimate(element))
        {
            ClearEnter(element);
            return;
        }
        var shift = EnsureTranslate(element);
        var ease = (IEasingFunction)(quintic ? QuintOut : CubicOut);
        var fade = CreateDouble(0, 1, ms, ease);
        CacheDuring(element, fade);
        element.Opacity = 0;
        element.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);

        if (fromX != 0)
        {
            shift.X = fromX;
            shift.BeginAnimation(TranslateTransform.XProperty, CreateDouble(fromX, 0, ms, ease), HandoffBehavior.SnapshotAndReplace);
        }
        if (fromY != 0)
        {
            shift.Y = fromY;
            shift.BeginAnimation(TranslateTransform.YProperty, CreateDouble(fromY, 0, ms, ease), HandoffBehavior.SnapshotAndReplace);
        }
    }

    /// <summary>Fades in from a little below after <paramref name="delayMs"/>; nothing is held on the element afterwards.</summary>
    public static void Rise(FrameworkElement element, int delayMs)
    {
        if (!ShouldAnimate(element))
            return;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        DoubleAnimationUsingKeyFrames Wait(double from, double to)
        {
            var path = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delayMs))));
            path.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delayMs + 260)), QuintOut));
            return path;
        }
        element.BeginAnimation(UIElement.OpacityProperty, Wait(0, 1));
        shift.BeginAnimation(TranslateTransform.YProperty, Wait(14, 0));
    }

    public static void ClearEnter(FrameworkElement element)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1;
        if (FindTranslate(element) is { } shift)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            shift.X = shift.Y = 0;
        }
    }

    private static TranslateTransform? FindTranslate(FrameworkElement element) => element.RenderTransform switch
    {
        TranslateTransform t => t,
        TransformGroup g => g.Children.OfType<TranslateTransform>().FirstOrDefault(),
        _ => null,
    };

    private static TranslateTransform EnsureTranslate(FrameworkElement element)
    {
        if (FindTranslate(element) is { } existing && !existing.IsFrozen)
            return existing;
        var created = new TranslateTransform();
        if (element.RenderTransform is null || element.RenderTransform == Transform.Identity)
            element.RenderTransform = created;
        else if (element.RenderTransform is TransformGroup group && !group.IsFrozen)
            group.Children.Add(created);
        else
        {
            var next = new TransformGroup();
            next.Children.Add(element.RenderTransform);
            next.Children.Add(created);
            element.RenderTransform = next;
        }
        return created;
    }

    /// <summary>Animates a disc/case lifting off the shelf and flying smoothly toward the player
    /// using GPU-cached <see cref="TranslateTransform"/>, <see cref="ScaleTransform"/>, and <see cref="UIElement.Opacity"/>.</summary>
    public static void FlyToPlayer(
        FrameworkElement element,
        double liftY = -18,
        double flyY = 150,
        double endScale = 0.62,
        int ms = 240,
        Action? onCompleted = null)
    {
        if (!ShouldAnimate(element))
        {
            onCompleted?.Invoke();
            return;
        }

        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var (scale, shift) = EnsureScaleAndTranslate(element);

        const int liftMs = 70;
        var liftScale = CreateDouble(1.0, 1.06, liftMs, CubicOut);
        var liftMove = CreateDouble(0, liftY, liftMs, CubicOut);
        var fade = CreateDouble(1.0, 0.0, ms, CubicOut);
        fade.BeginTime = TimeSpan.FromMilliseconds(liftMs * 0.6);
        CacheDuring(element, fade);

        liftMove.Completed += (_, _) =>
        {
            var flyMove = CreateDouble(liftY, flyY, ms, QuintOut);
            var flyScale = CreateDouble(1.06, endScale, ms, QuintOut);
            flyMove.Completed += (_, _) => onCompleted?.Invoke();
            shift.BeginAnimation(TranslateTransform.YProperty, flyMove, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, flyScale, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, flyScale.Clone(), HandoffBehavior.SnapshotAndReplace);
        };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, liftScale, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, liftScale.Clone(), HandoffBehavior.SnapshotAndReplace);
        shift.BeginAnimation(TranslateTransform.YProperty, liftMove, HandoffBehavior.SnapshotAndReplace);
        element.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Restores a shelf element cleanly after <see cref="FlyToPlayer"/> completes.</summary>
    public static void ResetFly(FrameworkElement element, bool fadeIn = true)
    {
        var (scale, shift) = EnsureScaleAndTranslate(element);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        shift.BeginAnimation(TranslateTransform.XProperty, null);
        shift.BeginAnimation(TranslateTransform.YProperty, null);
        scale.ScaleX = scale.ScaleY = 1.0;
        shift.X = shift.Y = 0;

        if (fadeIn && ShouldAnimate(element))
        {
            var restore = CreateDouble(0, 1, 180, CubicOut);
            CacheDuring(element, restore);
            element.BeginAnimation(UIElement.OpacityProperty, restore, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
        }
    }

    private static (ScaleTransform Scale, TranslateTransform Translate) EnsureScaleAndTranslate(FrameworkElement element)
    {
        ScaleTransform? scale = null;
        TranslateTransform? shift = null;

        if (element.RenderTransform is TransformGroup group && !group.IsFrozen)
        {
            scale = group.Children.OfType<ScaleTransform>().FirstOrDefault(s => !s.IsFrozen);
            shift = group.Children.OfType<TranslateTransform>().FirstOrDefault(t => !t.IsFrozen);
            if (scale is null)
            {
                scale = new ScaleTransform();
                group.Children.Add(scale);
            }
            if (shift is null)
            {
                shift = new TranslateTransform();
                group.Children.Add(shift);
            }
            return (scale, shift);
        }

        scale = element.RenderTransform as ScaleTransform is { IsFrozen: false } s ? s : new ScaleTransform();
        shift = element.RenderTransform as TranslateTransform is { IsFrozen: false } t ? t : new TranslateTransform();
        var next = new TransformGroup();
        if (element.RenderTransform is not null
            && element.RenderTransform != Transform.Identity
            && !ReferenceEquals(element.RenderTransform, scale)
            && !ReferenceEquals(element.RenderTransform, shift))
            next.Children.Add(element.RenderTransform);
        next.Children.Add(scale);
        next.Children.Add(shift);
        element.RenderTransform = next;
        return (scale, shift);
    }

    public static readonly DependencyProperty TactileProperty = DependencyProperty.RegisterAttached(
        "Tactile", typeof(TactileKind), typeof(Motion), new PropertyMetadata(TactileKind.None, OnTactileChanged));

    public static TactileKind GetTactile(DependencyObject d) => (TactileKind)d.GetValue(TactileProperty);
    public static void SetTactile(DependencyObject d, TactileKind value) => d.SetValue(TactileProperty, value);

    private static void OnTactileChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el)
            return;
        el.MouseEnter -= OnTactileEnter;
        el.MouseLeave -= OnTactileLeave;
        el.PreviewMouseLeftButtonDown -= OnTactileDown;
        el.PreviewMouseLeftButtonUp -= OnTactileUp;
        el.IsEnabledChanged -= OnTactileEnabledChanged;

        if ((TactileKind)e.NewValue == TactileKind.None)
            return;

        el.MouseEnter += OnTactileEnter;
        el.MouseLeave += OnTactileLeave;
        el.PreviewMouseLeftButtonDown += OnTactileDown;
        el.PreviewMouseLeftButtonUp += OnTactileUp;
        el.IsEnabledChanged += OnTactileEnabledChanged;
    }

    private static void OnTactileEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement el && el.IsEnabled)
            ApplyTactileState(el, hover: true, pressed: false);
    }

    private static void OnTactileLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement el)
            ApplyTactileState(el, hover: false, pressed: false);
    }

    private static void OnTactileDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement el && el.IsEnabled)
            ApplyTactileState(el, hover: true, pressed: true);
    }

    private static void OnTactileUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement el && el.IsEnabled)
            ApplyTactileState(el, hover: el.IsMouseOver, pressed: false);
    }

    private static void OnTactileEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement el && !el.IsEnabled)
            ApplyTactileState(el, hover: false, pressed: false);
    }

    private static void ApplyTactileState(FrameworkElement el, bool hover, bool pressed)
    {
        var kind = GetTactile(el);
        if (kind == TactileKind.None)
            return;

        if (kind == TactileKind.Nav)
        {
            var shift = EnsureTranslate(el);
            var targetX = pressed ? 1.0 : hover ? 2.5 : 0.0;
            if (!ShouldAnimate(el))
            {
                shift.BeginAnimation(TranslateTransform.XProperty, null);
                shift.X = targetX;
                return;
            }
            shift.BeginAnimation(TranslateTransform.XProperty, CreateDouble(shift.X, targetX, 130, CubicOut), HandoffBehavior.SnapshotAndReplace);
            return;
        }

        el.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = EnsureScale(el);
        var target = (kind, hover, pressed) switch
        {
            (_, _, true) when kind == TactileKind.Card => 0.98,
            (_, _, true) when kind == TactileKind.Transport => 0.93,
            (_, _, true) => 0.96,
            (TactileKind.Card, true, false) => 1.02,
            (TactileKind.Transport, true, false) => 1.06,
            (TactileKind.Button, true, false) => 1.02,
            _ => 1.0,
        };
        var ms = pressed ? 100 : 140;
        if (!ShouldAnimate(el))
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = target;
            return;
        }
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, CreateDouble(scale.ScaleX, target, ms, CubicOut), HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateDouble(scale.ScaleY, target, ms, CubicOut), HandoffBehavior.SnapshotAndReplace);
    }

    private static ScaleTransform EnsureScale(FrameworkElement element)
    {
        if (element.RenderTransform is ScaleTransform s && !s.IsFrozen)
            return s;
        if (element.RenderTransform is TransformGroup g && g.Children.OfType<ScaleTransform>().FirstOrDefault() is { IsFrozen: false } existing)
            return existing;
        var created = new ScaleTransform(1, 1);
        if (element.RenderTransform is null || element.RenderTransform == Transform.Identity)
            element.RenderTransform = created;
        else if (element.RenderTransform is TransformGroup group && !group.IsFrozen)
            group.Children.Add(created);
        else
        {
            var next = new TransformGroup();
            next.Children.Add(element.RenderTransform);
            next.Children.Add(created);
            element.RenderTransform = next;
        }
        return created;
    }

    public static void PulseScale(FrameworkElement element, double peakScale = 1.12, double restScale = 1.0, int upMs = 90, int downMs = 150)
    {
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = EnsureScale(element);
        if (!ShouldAnimate(element))
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = restScale;
            return;
        }

        DoubleAnimationUsingKeyFrames Build(double start)
        {
            var kf = new DoubleAnimationUsingKeyFrames();
            kf.KeyFrames.Add(new EasingDoubleKeyFrame(start, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            kf.KeyFrames.Add(new EasingDoubleKeyFrame(peakScale, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(upMs)), CubicOut));
            kf.KeyFrames.Add(new EasingDoubleKeyFrame(restScale, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(upMs + downMs)), CubicOut));
            Timeline.SetDesiredFrameRate(kf, 60);
            return kf;
        }

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Build(scale.ScaleX), HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Build(scale.ScaleY), HandoffBehavior.SnapshotAndReplace);
    }

    public static void AnimateScale(FrameworkElement element, double targetScale, int ms = 220, IEasingFunction? ease = null)
    {
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = EnsureScale(element);
        if (!ShouldAnimate(element))
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = targetScale;
            return;
        }
        var easing = ease ?? CubicOut;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, CreateDouble(scale.ScaleX, targetScale, ms, easing), HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateDouble(scale.ScaleY, targetScale, ms, easing), HandoffBehavior.SnapshotAndReplace);
    }

    public static void AnimateScaleY(FrameworkElement element, double targetScaleY, int ms = 200, IEasingFunction? ease = null)
    {
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = EnsureScale(element);
        if (!ShouldAnimate(element))
        {
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleY = targetScaleY;
            return;
        }
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateDouble(scale.ScaleY, targetScaleY, ms, ease ?? CubicOut), HandoffBehavior.SnapshotAndReplace);
    }

    public static void AnimateOpacity(FrameworkElement element, double targetOpacity, int ms = 200, IEasingFunction? ease = null)
    {
        if (!ShouldAnimate(element))
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = targetOpacity;
            return;
        }
        element.BeginAnimation(UIElement.OpacityProperty, CreateDouble(element.Opacity, targetOpacity, ms, ease ?? CubicOut), HandoffBehavior.SnapshotAndReplace);
    }

    public static void CrossfadeSlide(FrameworkElement incoming, FrameworkElement? outgoing, double offsetX, int ms = MotionTimings.CoverSwapMs, double fromScale = 0.96, int outgoingMs = 0)
    {
        incoming.RenderTransformOrigin = new Point(0.5, 0.5);
        var shift = EnsureTranslate(incoming);
        var scale = EnsureScale(incoming);

        if (!ShouldAnimate(incoming))
        {
            incoming.BeginAnimation(UIElement.OpacityProperty, null);
            incoming.Opacity = 1;
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = 0;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = 1;
            if (outgoing is not null)
            {
                outgoing.BeginAnimation(UIElement.OpacityProperty, null);
                outgoing.Opacity = 0;
            }
            return;
        }

        if (outgoing is not null)
        {
            outgoing.RenderTransformOrigin = new Point(0.5, 0.5);
            var outShift = EnsureTranslate(outgoing);
            var outScale = EnsureScale(outgoing);
            var fadeOutMs = outgoingMs > 0 ? outgoingMs : ms;
            var fadeOut = CreateDouble(1, 0, fadeOutMs, CubicInOut);
            CacheDuring(outgoing, fadeOut);
            fadeOut.Completed += (_, _) =>
            {
                outShift.BeginAnimation(TranslateTransform.XProperty, null);
                outShift.X = 0;
                outScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                outScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                outScale.ScaleX = outScale.ScaleY = 1;
            };
            outgoing.BeginAnimation(UIElement.OpacityProperty, fadeOut, HandoffBehavior.SnapshotAndReplace);

            if (offsetX != 0)
            {
                outShift.X = 0;
                outShift.BeginAnimation(TranslateTransform.XProperty, CreateDouble(0, -offsetX * 0.45, fadeOutMs, QuintOut), HandoffBehavior.SnapshotAndReplace);
            }
            if (Math.Abs(fromScale - 1.0) > 0.001)
            {
                outScale.ScaleX = outScale.ScaleY = 1;
                outScale.BeginAnimation(ScaleTransform.ScaleXProperty, CreateDouble(1, fromScale, fadeOutMs, CubicOut), HandoffBehavior.SnapshotAndReplace);
                outScale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateDouble(1, fromScale, fadeOutMs, CubicOut), HandoffBehavior.SnapshotAndReplace);
            }
        }

        var fadeIn = CreateDouble(0, 1, ms, CubicInOut);
        CacheDuring(incoming, fadeIn);
        incoming.Opacity = 0;
        incoming.BeginAnimation(UIElement.OpacityProperty, fadeIn, HandoffBehavior.SnapshotAndReplace);

        if (offsetX != 0)
        {
            shift.X = offsetX;
            var slideIn = CreateDouble(offsetX, 0, ms, QuintOut);
            shift.BeginAnimation(TranslateTransform.XProperty, slideIn, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = 0;
        }

        if (Math.Abs(fromScale - 1.0) > 0.001)
        {
            scale.ScaleX = scale.ScaleY = fromScale;
            var scaleX = CreateDouble(fromScale, 1, ms, QuintOut);
            var scaleY = CreateDouble(fromScale, 1, ms, QuintOut);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = 1;
        }
    }

    public static void PulseRowHighlight(ListBox list, object? item)
    {
        if (item is null || list.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement container)
            return;
        if (!ShouldAnimate(container))
            return;

        var shift = EnsureTranslate(container);
        shift.X = -6;
        shift.BeginAnimation(TranslateTransform.XProperty, CreateDouble(-6, 0, 220, QuintOut), HandoffBehavior.SnapshotAndReplace);

        container.Opacity = 0.55;
        container.BeginAnimation(UIElement.OpacityProperty, CreateDouble(0.55, 1.0, 260, CubicOut), HandoffBehavior.SnapshotAndReplace);
    }

    public static void SetActiveGlow(FrameworkElement element, bool active, Color glowColor, int ms = 220)
    {
        if (element.Effect is not DropShadowEffect glow || glow.IsFrozen)
        {
            glow = new DropShadowEffect
            {
                BlurRadius = 14,
                ShadowDepth = 0,
                Opacity = 0,
                Color = glowColor,
                RenderingBias = RenderingBias.Performance,
            };
            element.Effect = glow;
        }
        else
        {
            glow.Color = glowColor;
        }

        var target = active ? 0.45 : 0.0;
        if (!ShouldAnimate(element))
        {
            glow.BeginAnimation(DropShadowEffect.OpacityProperty, null);
            glow.Opacity = target;
            return;
        }
        glow.BeginAnimation(DropShadowEffect.OpacityProperty, CreateDouble(glow.Opacity, target, ms, CubicOut), HandoffBehavior.SnapshotAndReplace);
    }
}
