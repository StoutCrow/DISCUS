using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The feature tour: the window dims, one control at a time is ringed, and a small label says what it does. Nothing under it can
// be pressed meanwhile, and the music plays on. The steps and their words are in Core\FeatureTour.cs.
public partial class MainWindow
{
    private Tour? _tour;

    private sealed class Tour
    {
        public required IReadOnlyList<TourStep> Steps { get; init; }
        public int At { get; set; }
        public Rect Shown { get; set; } = Rect.Empty;
        public IInputElement? Opener { get; init; }
        public Grid Layer { get; } = new() { Background = Brushes.Transparent };
        public Path Shade { get; } = new() { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)) };
        public Border Ring { get; } = new() { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        public Border Card { get; } = new() { Width = 320, Padding = new Thickness(16, 12, 16, 12), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        public TextBlock Title { get; } = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        public TextBlock Text { get; } = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) };
        public TextBlock Count { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
        public Button Skip { get; } = new() { Content = "Skip" };
        public Button Back { get; } = new() { Content = "Back" };
        public Button Next { get; } = new() { Content = "Next", Margin = new Thickness(0) };
    }

    private void InitTour() => ContentRendered += (_, _) => Dispatcher.BeginInvoke(() =>
    {
        if (!App.Settings.TourSeen)
            StartTour();
    }, DispatcherPriority.ApplicationIdle);

    /// <summary>From Settings, or the first time this version opens.</summary>
    internal void StartTour()
    {
        if (_tour is not null)
            return;
        var opener = Keyboard.FocusedElement;
        ShowHome();
        _paneOnPage = true; // the lyrics and Analog are in the column
        ApplyNowPane();
        UpdateLayout();
        var steps = FeatureTour.Pick(key => TourTarget(key) is not null);
        if (steps.Count == 0)
            return;
        var t = _tour = new Tour { Steps = steps, Opener = opener };
        foreach (var button in new[] { t.Skip, t.Back, t.Next })
            button.Style = (Style)FindResource("Btn");
        t.Next.SetResourceReference(BackgroundProperty, "AccentBrush");
        t.Next.SetResourceReference(ForegroundProperty, "OnAccentFg");
        t.Ring.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        t.Card.SetResourceReference(Border.BackgroundProperty, "BackdropBrush");
        t.Card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        t.Card.SetResourceReference(Border.CornerRadiusProperty, "ControlRadius");
        t.Count.SetResourceReference(ForegroundProperty, "SubtleFg");
        AutomationProperties.SetLiveSetting(t.Text, AutomationLiveSetting.Polite);
        t.Skip.Click += (_, _) => EndTour();
        t.Back.Click += (_, _) => TourTo(t.At - 1);
        t.Next.Click += (_, _) => TourTo(t.At + 1);

        var moves = new StackPanel { Orientation = Orientation.Horizontal, Children = { t.Skip, t.Back, t.Next } };
        DockPanel.SetDock(moves, Dock.Right);
        t.Card.Child = new StackPanel { Children = { t.Title, t.Text, new DockPanel { LastChildFill = true, Children = { moves, t.Count } } } };
        t.Layer.Children.Add(t.Shade);
        t.Layer.Children.Add(t.Ring);
        t.Layer.Children.Add(t.Card);
        KeyboardNavigation.SetTabNavigation(t.Layer, KeyboardNavigationMode.Cycle);
        Panel.SetZIndex(t.Layer, 1000);
        Grid.SetRowSpan(t.Layer, 5);
        Grid.SetColumnSpan(t.Layer, 3);
        ((Grid)Content).Children.Add(t.Layer);
        LayoutUpdated += TourFollow; // the library arrives, or the window changes size, while a label is up
        TourTo(0);
    }

    private void TourTo(int step)
    {
        if (_tour is not { } t)
            return;
        if (step >= t.Steps.Count)
        {
            EndTour();
            return;
        }
        t.At = Math.Max(0, step);
        var (_, title, text) = t.Steps[t.At];
        (t.Title.Text, t.Text.Text, t.Count.Text) = (title, text, $"{t.At + 1} of {t.Steps.Count}");
        t.Back.Visibility = t.At == 0 ? Visibility.Collapsed : Visibility.Visible;
        t.Next.Content = t.At == t.Steps.Count - 1 ? "Done" : "Next";
        AutomationProperties.SetHelpText(t.Next, $"{title}. {text}");
        TourTarget(t.Steps[t.At].Key)?.BringIntoView();
        t.Shown = Rect.Empty;
        UpdateLayout();
        TourFollow(null, EventArgs.Empty);
        t.Next.Focus();
    }

    /// <summary>Puts the ring and the label at their control, when it is somewhere else than last time.</summary>
    private void TourFollow(object? sender, EventArgs e)
    {
        if (_tour is not { } t || t.Layer.ActualWidth == 0)
            return;
        if (TourTarget(t.Steps[t.At].Key) is not { } target)
        {
            if (t.Shown != Rect.Empty)
                Dispatcher.BeginInvoke(() => TourTo(t.At + 1)); // it went away, as in a window made narrow
            t.Shown = Rect.Empty;
            return;
        }
        var window = new Rect(0, 0, t.Layer.ActualWidth, t.Layer.ActualHeight);
        var at = target.TransformToVisual(t.Layer).TransformBounds(new Rect(target.RenderSize));
        at.Inflate(4, 4);
        at.Intersect(window);
        if (at.IsEmpty || at == t.Shown)
            return;
        t.Shown = at;
        t.Shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(window), new RectangleGeometry(at, 8, 8));
        t.Ring.Margin = new Thickness(at.X, at.Y, 0, 0);
        (t.Ring.Width, t.Ring.Height) = (at.Width, at.Height);
        t.Card.Margin = new Thickness(0); // the last place would count as part of its size
        t.Card.Measure(new Size(t.Card.Width, double.PositiveInfinity));
        var (x, y) = FeatureTour.Place(at.X, at.Y, at.Width, at.Height, t.Card.Width, t.Card.DesiredSize.Height, window.Width, window.Height);
        t.Card.Margin = new Thickness(x, y, 0, 0);
    }

    /// <summary>What a step points at: the first of its controls that is on the screen, or nothing.</summary>
    private FrameworkElement? TourTarget(string key)
    {
        FrameworkElement?[] found = key switch
        {
            "modes" => [(FrameworkElement)SimpleMode.Parent],
            "visualizer" when ThemeManager.Profile.Effects => [BarFullButton, ViewButton],
            "lyrics" => [BarLyricsButton, LyricsTab],
            "analog" when ThemeManager.Profile.Effects => [AnalogOn, ViewButton],
            "labels" => [NowLabels],
            "collection" => [CollectionButton],
            "burn" => [BurnCdButton, MixingGroup],
            "settings" => [SettingsButton],
            _ => [],
        };
        return found.FirstOrDefault(f => f is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 });
    }

    /// <summary>Skip, Done and Esc: it does not open by itself again.</summary>
    private void EndTour()
    {
        if (_tour is not { } t)
            return;
        _tour = null;
        LayoutUpdated -= TourFollow;
        ((Grid)Content).Children.Remove(t.Layer);
        if (!InLibrary)
            _paneOnPage = false;
        ApplyNowPane();
        GiveBackFocus(t.Opener);
        App.Settings.TourSeen = true;
        if (App.SaveSettings() is { } error)
            ConnectionStatus.Text = error;
    }

    /// <summary>While the tour is up the keys are its own: nothing under it hears them.</summary>
    private bool TourKey(Key key)
    {
        if (_tour is not { } t)
            return false;
        if (key == Key.Escape)
            EndTour();
        else if (key == Key.Right)
            TourTo(t.At + 1);
        else if (key == Key.Left)
            TourTo(t.At - 1);
        else if (!t.Layer.IsKeyboardFocusWithin)
            t.Next.Focus();
        else
            return key is not (Key.Tab or Key.Enter or Key.Space or Key.System or Key.LeftShift or Key.RightShift);
        return true;
    }
}
