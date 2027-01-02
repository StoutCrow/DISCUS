using System.Globalization;
using System.IO;
using System.Windows;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Documents;
using DiscusDesktop.Core;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DiscusDesktop.App;

/// <summary>MilkDrop, drawn by Butterchurn (MIT, in Assets\milkdrop) inside a browser view that sees nothing but those files.
/// The composition kind of view is drawn like any other part of the window, so the bar and the buttons can lie over it.</summary>
internal sealed class MilkDropView : Grid
{
    private const string Host = "milkdrop.disctop";
    private static Task<CoreWebView2Environment>? _environment;
    private readonly WebView2CompositionControl _web = new() { Focusable = false, IsHitTestVisible = false, DefaultBackgroundColor = System.Drawing.Color.Black };
    private readonly float[] _mono = new float[1024], _side = new float[1024];
    private readonly byte[] _sound = new byte[3 * 1024];
    private bool _starting, _ready;

    private readonly TextBlock _none = new()
    {
        Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
    };
    private readonly bool _hint;

    /// <summary>Raised when presets have been installed, so a view already running takes them up.</summary>
    internal static event Action? PresetsChanged;
    internal static void Changed() => PresetsChanged?.Invoke();

    /// <param name="hint">Says how to get presets when there are none; not wanted faintly behind the app.</param>
    public MilkDropView(bool hint)
    {
        _hint = hint;
        Background = Brushes.Black;
        Children.Add(_web);
        _none.Inlines.Add(new Run("MilkDrop has no presets yet. Disctop ships none, as most have no stated licence.\n\n"));
        _none.Inlines.Add(Link("Get the preset pack", MilkDropPresets.PackFile));
        _none.Inlines.Add(new Run(", save it (Ctrl+S), then drop the file on Disctop.\n\n"));
        _none.Inlines.Add(Link("About the pack", MilkDropPresets.PackPage));
        Children.Add(_none);
        Loaded += async (_, _) => await Start();
        PresetsChanged += async () => await LoadPresets();

        static Hyperlink Link(string text, string address)
        {
            var link = new Hyperlink(new Run(text)) { Foreground = Brushes.LightSkyBlue };
            link.Click += (_, _) => OpenInBrowser(address);
            return link;
        }
    }

    internal static void OpenInBrowser(string address) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true });

    private async Task LoadPresets()
    {
        if (!_ready)
            return;
        var files = MilkDropPresets.Installed(App.SettingsDir);
        _none.Visibility = _hint && files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            // a pack is a script: it runs in this view only, which can reach neither the network nor the disk
            foreach (var file in files)
            {
                var text = await File.ReadAllTextAsync(file);
                await _web.CoreWebView2.ExecuteScriptAsync(file.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                    ? text + "\n;addPacks();"
                    : $"addPreset({JsonSerializer.Serialize(Path.GetFileNameWithoutExtension(file))}, {JsonSerializer.Serialize(JsonDocument.Parse(text).RootElement)});");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Fail($"A preset could not be read: {ex.Message}");
        }
    }

    private async Task Start()
    {
        if (_starting)
            return;
        _starting = true;
        try
        {
            _environment ??= CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(App.SettingsDir, "webview2"));
            await _web.EnsureCoreWebView2Async(await _environment);
            var web = _web.CoreWebView2;
            web.Settings.AreDevToolsEnabled = web.Settings.AreDefaultContextMenusEnabled = web.Settings.AreBrowserAcceleratorKeysEnabled = false;
            web.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "milkdrop"), CoreWebView2HostResourceAccessKind.Deny);
            web.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith($"https://{Host}/", StringComparison.Ordinal);
            web.NewWindowRequested += (_, e) => e.Handled = true;
            web.NavigationCompleted += async (_, e) =>
            {
                _ready = e.IsSuccess;
                await LoadPresets();
            };
            web.ProcessFailed += (_, _) => Fail("MilkDrop stopped. Restart Disctop to try again.");
            web.Navigate($"https://{Host}/index.html");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or IOException
                                       or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            _environment = null;
            Fail($"MilkDrop could not start: {ex.Message}");
        }
    }

    private void Fail(string why)
    {
        _ready = false;
        Children.Clear();
        Children.Add(new TextBlock
        {
            Text = why, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(40),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
    }

    public void NextPreset()
    {
        if (_ready)
            _web.CoreWebView2.PostWebMessageAsString("next");
    }

    /// <summary>One frame: the sound being heard now, or silence while paused.</summary>
    public void Draw(double dt, bool playing)
    {
        if (!_ready)
            return;
        if (playing)
            AudioLevels.Snapshot(_mono, _side);
        else
        {
            Array.Clear(_mono);
            Array.Clear(_side);
        }
        for (var i = 0; i < 1024; i++)
        {
            _sound[i] = Byte(_mono[i]);
            _sound[1024 + i] = Byte(_mono[i] + _side[i]);
            _sound[2048 + i] = Byte(_mono[i] - _side[i]);
        }
        _web.CoreWebView2.PostWebMessageAsString(string.Create(CultureInfo.InvariantCulture, $"{dt:0.####}:{Convert.ToBase64String(_sound)}"));

        static byte Byte(float sample) => (byte)Math.Clamp(128 + sample * 128, 0, 255);
    }
}