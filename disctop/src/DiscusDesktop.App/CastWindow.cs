using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;
using Microsoft.Win32;

namespace DiscusDesktop.App;

/// <summary>Plays a file of this computer on a TV or speaker on the same network (DLNA). The file is offered to that one device,
/// only while it plays.</summary>
internal sealed class CastWindow : MediaPage
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly StackPanel _devices = new();
    private readonly Button _find, _stop;
    private readonly TextBlock _chosen = Quiet("No file chosen.");
    private string? _file;
    private DlnaDevice? _playing;
    private CastServer? _server;

    public CastWindow() : base("Play on a TV")
    {
        Add("Choose a file...", Pick);
        _find = Add("Find TVs", () => _ = Find());
        _stop = Add("Stop", () => _ = Stop());
        _stop.IsEnabled = false;
        var list = new DockPanel();
        DockPanel.SetDock(_chosen, Dock.Top);
        list.Children.Add(_chosen);
        list.Children.Add(new ScrollViewer { Content = _devices, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0, 10, 0, 0) });
        Body.Children.Add(list);
        Said.Text = "For TVs and speakers with DLNA. Windows may ask to let Disctop through the firewall; allow private networks only.";
        Closed += (_, _) => _server?.Dispose();
    }

    /// <summary>A file sent from elsewhere in Disctop: the TVs are looked for at once.</summary>
    public void Choose(string file)
    {
        _file = file;
        _chosen.Text = $"{Path.GetFileName(file)}. Now press the TV's name.";
        if (_find.IsEnabled)
            _ = Find();
    }

    private void Pick()
    {
        var dialog = new OpenFileDialog { Title = "Play on a TV", Filter = "Video, music and photos|*.mp4;*.m4v;*.mkv;*.mov;*.avi;*.webm;*.mp3;*.flac;*.m4a;*.wav;*.ogg;*.opus;*.jpg;*.jpeg;*.png" };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;
        _file = dialog.FileName;
        _chosen.Text = $"{Path.GetFileName(_file)}. Now press Find TVs, then the TV's name.";
    }

    private async Task Find()
    {
        _find.IsEnabled = false;
        _devices.Children.Clear();
        Said.Text = "Looking";
        try
        {
            var devices = await Dlna.Find(Http, CancellationToken.None);
            foreach (var device in devices)
            {
                var button = new Button { Content = device.Name, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
                button.SetResourceReference(StyleProperty, "Btn");
                button.Click += async (_, _) => await Play(device);
                _devices.Children.Add(button);
            }
            Said.Text = devices.Count == 0 ? "No TV answered. Is it on, on the same network, with DLNA or media sharing turned on?" : $"{devices.Count} found.";
        }
        catch (Exception ex) when (ex is SocketException or HttpRequestException or TaskCanceledException)
        {
            Said.Text = $"Could not look: {ex.Message}";
        }
        _find.IsEnabled = true;
    }

    private async Task Play(DlnaDevice device)
    {
        if (_file is null || !File.Exists(_file))
        {
            Said.Text = "Choose a file first.";
            return;
        }
        try
        {
            _server?.Dispose();
            _server = new CastServer(_file, IPAddress.Parse(device.Control.Host));
            await Dlna.Play(Http, device, _server.Address, CancellationToken.None);
            _playing = device;
            _stop.IsEnabled = true;
            Said.Text = $"Playing on {device.Name}. Keep Disctop open until it ends.";
        }
        catch (Exception ex) when (ex is SocketException or HttpRequestException or TaskCanceledException or IOException or FormatException)
        {
            Said.Text = $"{device.Name} would not play it: {ex.Message}";
        }
    }

    private async Task Stop()
    {
        _stop.IsEnabled = false;
        try
        {
            if (_playing is not null)
                await Dlna.Stop(Http, _playing, CancellationToken.None);
            Said.Text = "Stopped.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Said.Text = $"The TV did not answer: {ex.Message}";
        }
        _server?.Dispose();
        (_server, _playing) = (null, null);
    }
}
