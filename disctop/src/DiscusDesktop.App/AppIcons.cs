using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiscusDesktop.App;

/// <summary>Attached monochrome vector icon (24x24 viewBox) for sidebar items, keeping Button.Content a plain string.</summary>
public static class NavIcon
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.RegisterAttached(
        "Data", typeof(Geometry), typeof(NavIcon), new PropertyMetadata(null));

    public static Geometry? GetData(DependencyObject d) => (Geometry?)d.GetValue(DataProperty);

    public static void SetData(DependencyObject d, Geometry? value) => d.SetValue(DataProperty, value);
}

/// <summary>The icon in the chosen colour, on this app's windows and on the shortcuts that open it.</summary>
internal static class AppIcons
{
    public const string Default = "copper";
    public static readonly string[] Colours = [Default, "blue", "red", "gold", "pink", "green", "gray", "orange"];

    private static readonly Dictionary<(string, int), IntPtr> Loaded = [];
    private static readonly ConditionalWeakTable<Window, object> Done = [];

    public static string Current => Colours.Contains(App.Settings.IconColor) ? App.Settings.IconColor! : Default;

    private static Uri Resource(string colour) => new($"pack://application:,,,/Assets/icons/{colour}.ico");

    /// <summary>The picture for the choice in Settings.</summary>
    public static BitmapSource Preview(string colour) =>
        BitmapDecoder.Create(Resource(colour), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.OrderBy(f => f.PixelWidth).First(f => f.PixelWidth >= 64);

    /// <summary>Gives every window the icon as it first lays out. Nothing to do for the default: the exe carries it.</summary>
    public static void Watch() => EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent,
        new RoutedEventHandler((sender, e) =>
        {
            var window = (Window)sender;
            if (Current == Default || Done.TryGetValue(window, out _))
                return;
            Done.Add(window, window);
            SetWindow(window);
        }));

    /// <summary>Puts the chosen colour on the open windows and the shortcuts, at once.</summary>
    public static void Apply()
    {
        foreach (Window window in Application.Current.Windows)
            SetWindow(window);
        ApplyShortcuts();
    }

    // Windows reads icons from files. Kept beside the settings, so a chosen colour outlives updates and going back.
    private static string? FileFor(string colour)
    {
        try
        {
            var path = Path.Combine(App.SettingsDir, $"icon-{colour}.ico");
            using var source = Application.GetResourceStream(Resource(colour)).Stream;
            if (!File.Exists(path) || new FileInfo(path).Length != source.Length)
            {
                Directory.CreateDirectory(App.SettingsDir);
                using var file = File.Create(path);
                source.CopyTo(file);
            }
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // the icon stays as it was
        }
    }

    private static void SetWindow(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || FileFor(Current) is not { } path)
            return;
        var dpi = GetDpiForWindow(handle);
        foreach (var (which, metric) in new[] { (1, 11), (0, 49) }) // big: taskbar and Alt+Tab; small: title bar
        {
            var size = GetSystemMetricsForDpi(metric, dpi);
            if (!Loaded.TryGetValue((path, size), out var icon))
                Loaded[(path, size)] = icon = LoadImage(IntPtr.Zero, path, 1, size, size, 0x10); // the frame drawn for this size
            if (icon != IntPtr.Zero)
                SendMessage(handle, 0x80, which, icon); // WM_SETICON
        }
    }

    private static IEnumerable<string> ShortcutFolders()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("DISCUS_SHORTCUT_DIR") is { Length: > 0 } scratch)
            return [scratch];
#endif
        return
        [
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"),
        ];
    }

    /// <summary>Only shortcuts that open this very exe are changed, pinned taskbar ones included.</summary>
    public static void ApplyShortcuts()
    {
        var exe = Environment.ProcessPath!;
        var wanted = Current == Default ? exe + ",0" : FileFor(Current) is { } file ? file + ",0" : null;
        if (wanted is null || Type.GetTypeFromProgID("WScript.Shell") is not { } type)
            return;
        dynamic shell = Activator.CreateInstance(type)!;
        var changed = false;
        foreach (var path in ShortcutFolders().Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.lnk")))
        {
            try
            {
                var link = shell.CreateShortcut(path);
                if (!string.Equals((string)link.TargetPath, exe, StringComparison.OrdinalIgnoreCase))
                    continue;
                var now = (string)link.IconLocation;
                if (string.Equals(now, wanted, StringComparison.OrdinalIgnoreCase) || (Current == Default && now == ",0"))
                    continue;
                link.IconLocation = wanted;
                link.Save();
                SHChangeNotify(0x2000, 5, path, IntPtr.Zero); // this item changed
                changed = true;
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
            {
                // a shortcut that cannot be written keeps its old icon
            }
        }
        if (changed)
            SHChangeNotify(0x08000000, 0, null, IntPtr.Zero); // redraw icons
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint load);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int change, uint flags, string? item, IntPtr item2);
}