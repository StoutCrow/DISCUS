using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The one mode abstraction: swaps the Themes/{Mode}.xaml dictionary live (plus Themes/{Mode}.Dark.xaml when Windows
/// apps use the dark theme) and exposes the active <see cref="ModeProfile"/>.</summary>
internal static class ThemeManager
{
    private static ResourceDictionary? _current;
    private static ResourceDictionary? _currentDark;
    private static AppMode _mode;

    public static ModeProfile Profile { get; private set; } = ModeProfile.For(AppMode.Simple);

    public static bool Dark { get; private set; }

    /// <summary>The cover's dominant colours (up to four) while the mode wants them (Complex), else empty. The live backdrop reads this.</summary>
    public static (byte R, byte G, byte B)[] Palette { get; private set; } = [];

    private static SolidColorBrush? _accentBrush;
    private static SolidColorBrush? _progressBrush;
    private static SolidColorBrush? _accentTextBrush;

    private static (byte R, byte G, byte B)? _cover;

    public static event Action? Changed;

    /// <summary>True when Windows says apps use the dark theme (AppsUseLightTheme = 0). Debug builds can force it with
    /// DISCUS_THEME=dark or light, for automated screenshots.</summary>
    public static bool SystemIsDark()
    {
#if DEBUG
        switch (Environment.GetEnvironmentVariable("DISCUS_THEME"))
        {
            case "dark": return true;
            case "light": return false;
        }
#endif
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    /// <summary>Follows the Windows light/dark setting while the app runs.</summary>
    public static void Watch()
    {
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        Application.Current.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
    }

    private static void OnPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (SystemIsDark() != Dark)
                    Apply(_mode);
            });
    }

    public static void Apply(AppMode mode)
    {
        _mode = mode;
        Dark = SystemIsDark();
        var resources = Application.Current.Resources;
        var dict = Load($"Themes/{mode}.xaml");
        var dark = Dark ? Load($"Themes/{mode}.Dark.xaml") : null;
        foreach (var old in new[] { _current, _currentDark })
            if (old is not null)
                resources.MergedDictionaries.Remove(old);
        resources.MergedDictionaries.Add(dict);
        if (dark is not null)
            resources.MergedDictionaries.Add(dark); // later dictionaries win: the dark tokens replace the light ones
        _current = dict;
        _currentDark = dark;
        Profile = ModeProfile.For(mode);
        _accentBrush = _progressBrush = _accentTextBrush = null;
        Palette = [];
        SetAccent(null);
        Changed?.Invoke();
    }

    private static ResourceDictionary Load(string path) =>
        new() { Source = new Uri($"pack://application:,,,/DiscusDesktop.App;component/{path}") };

    public static void SetPalette((byte R, byte G, byte B)[]? palette) =>
        Palette = Profile.Effects && palette is { Length: > 0 } ? palette : [];

    /// <summary>Colours the play button, current-row marker and progress fill from the cover (only when the mode uses it);
    /// null restores the theme's own. A colour chosen on the Customize page wins over both. Nothing else takes the cover colour. On the dark theme the colour is lightened until
    /// it is readable on the surface and carries the dark on-accent text. Where the mode has live visuals the colour glides
    /// to the new one over about 0.7 s instead of cutting.</summary>
    public static void SetAccent((byte R, byte G, byte B)? rgb)
    {
        var resources = Application.Current.Resources;
        string[] keys = ["AccentBrush", "ProgressBrush"];
        _cover = rgb;
        var chosen = Customise.ParseColour(App.Settings.AccentColor);
        if ((chosen ?? (Profile.CoverColour ? rgb : null)) is not { } c)
        {
            _accentBrush = _progressBrush = _accentTextBrush = null;
            resources.Remove("AccentTextBrush");
            foreach (var k in keys)
                resources.Remove(k);
            return;
        }

        if (chosen is not null)
            c = Customise.Readable(c, Dark, Under("BackdropBrush"), Under("SurfaceBrush"), Rgb("OnAccentFg"));
        else if (Dark)
        {
            c = CoverColour.LightenForDark(c, Rgb("SurfaceBrush"), Rgb("OnAccentFg"));
            // Desaturated covers can stop at a dull mid-grey; lift slightly more for a crisp Play button fill.
            if (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 18)
                c = LiftToContrast(c, 7.0, Rgb("SurfaceBrush"), Rgb("OnAccentFg"));
        }
        var colour = Color.FromRgb(c.R, c.G, c.B);
        if (!Profile.Effects)
        {
            var solid = new SolidColorBrush(colour);
            solid.Freeze();
            foreach (var k in keys)
                resources[k] = solid;
            return;
        }

        var towards = Dark ? Colors.White : Colors.Black;
        byte Mix(byte from, byte to) => (byte)((from + to) / 2);
        var textColour = Color.FromRgb(Mix(c.R, towards.R), Mix(c.G, towards.G), Mix(c.B, towards.B));

        // One live brush per key, shared by every DynamicResource user; animating its Color updates them all.
        var fresh = _accentBrush is null || _progressBrush is null || _accentTextBrush is null
            || !ReferenceEquals(resources["AccentBrush"], _accentBrush);
        if (fresh)
        {
            var start = Application.Current.TryFindResource("AccentBrush") is SolidColorBrush { Color: var current } ? current : colour;
            var textStart = Application.Current.TryFindResource("AccentTextBrush") is SolidColorBrush { Color: var textCurrent } ? textCurrent : textColour;
            _accentBrush = new SolidColorBrush(start);
            _progressBrush = new SolidColorBrush(start);
            _accentTextBrush = new SolidColorBrush(textStart);
        }
        var glide = new CubicEase { EasingMode = EasingMode.EaseOut };
        var glideDuration = TimeSpan.FromMilliseconds(700);
        foreach (var brush in new[] { _accentBrush!, _progressBrush! })
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(colour, glideDuration) { EasingFunction = glide });
        _accentTextBrush!.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(textColour, glideDuration) { EasingFunction = glide });
        if (fresh)
        {
            // Only after the animation is on: application resources freeze a brush that can be frozen, and a frozen one cannot animate.
            resources["AccentBrush"] = _accentBrush;
            resources["ProgressBrush"] = _progressBrush;
            resources["AccentTextBrush"] = _accentTextBrush;
        }
    }

    private static (byte R, byte G, byte B) LiftToContrast((byte R, byte G, byte B) c, double target, params (byte R, byte G, byte B)[] against)
    {
        static byte Lift(byte v) => (byte)Math.Min(255, v + (255 - v) * 0.14 + 2);
        for (var i = 0; i < 30 && against.Any(bg => CoverColour.Contrast(c, bg) < target); i++)
            c = (Lift(c.R), Lift(c.G), Lift(c.B));
        return c;
    }

    /// <summary>After the chosen accent changed.</summary>
    public static void RefreshAccent() => SetAccent(_cover);

    /// <summary>A surface as it is seen: the see-through ones of Complex mixed with the backdrop.</summary>
    private static (byte, byte, byte) Under(string key)
    {
        var top = ((SolidColorBrush)Application.Current.FindResource(key)).Color;
        var back = ((SolidColorBrush)Application.Current.FindResource("BackdropBrush")).Color;
        byte Over(byte a, byte b) => (byte)((a * top.A + b * (255 - top.A)) / 255);
        return (Over(top.R, back.R), Over(top.G, back.G), Over(top.B, back.B));
    }

    private static (byte, byte, byte) Rgb(string key) =>
        Application.Current.FindResource(key) is SolidColorBrush { Color: var c } ? (c.R, c.G, c.B) : ((byte)255, (byte)255, (byte)255);

    /// <summary>Dark or light title bar to match the theme.</summary>
    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        var on = Dark ? 1 : 0;
        DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}