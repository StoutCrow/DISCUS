using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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

    public MilkDropView()
    {
        Background = Brushes.Black;
        Children.Add(_web);
        Loaded += async (_, _) => await Start();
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
            web.NavigationCompleted += (_, e) => _ready = e.IsSuccess;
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