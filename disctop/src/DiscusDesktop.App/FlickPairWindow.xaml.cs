using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.App;

/// <summary>The pairing code: shown for two minutes, closed by itself once a phone has paired.</summary>
public partial class FlickPairWindow : Window
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private HashSet<string> _known = [];
    private DateTime _until;
    private string? _link;

    internal FlickPairWindow(MainWindow main, Window owner)
    {
        InitializeComponent();
        _main = main;
        Owner = owner.IsVisible ? owner : Application.Current.MainWindow;
        _known = [.. main.PairedPhones().Select(p => p.Device)];
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        _tick.Tick += (_, _) => Count();
        main.FlickChanged += Paired;
        Closed += (_, _) =>
        {
            _tick.Stop();
            _main.FlickChanged -= Paired;
            _main.CancelPhoneInvite();
        };
        NewCode();
    }

    private void Paired()
    {
        if (_main.PairedPhones().Any(p => !_known.Contains(p.Device)))
            Close();
    }

    private void NewCode()
    {
        _link = _main.InvitePhone();
        if (_link is null)
        {
            Time.Text = _main.FlickStatus;
            CopyButton.IsEnabled = false;
            return;
        }
        var modules = QrCode.Encode(_link);
        var size = modules.GetLength(0) + 8; // the quiet zone
        var pixels = new byte[size * size];
        Array.Fill(pixels, (byte)255);
        for (var row = 0; row < size - 8; row++)
            for (var column = 0; column < size - 8; column++)
                if (modules[row, column])
                    pixels[(row + 4) * size + column + 4] = 0;
        Code.Source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
        Code.Width = Code.Height = size * Math.Max(1, 320 / size); // whole units a module, so the edges stay sharp
        _until = DateTime.UtcNow + TimeSpan.FromMinutes(2);
        NewButton.Visibility = Visibility.Collapsed;
        Code.Opacity = 1;
        CopyButton.IsEnabled = true;
        CopyButton.Content = "Copy link";
        Count();
        _tick.Start();
#if DEBUG
        if (Environment.GetEnvironmentVariable("DISCUS_FLICK_LINK_FILE") is { Length: > 0 } file)
            File.WriteAllText(file, _link); // for automated checks, instead of the clipboard
#endif
    }

    private void Count()
    {
        var left = _until - DateTime.UtcNow;
        if (left > TimeSpan.Zero)
        {
            Time.Text = $"Works once, for {(int)left.TotalMinutes}:{left.Seconds:00}";
            return;
        }
        _tick.Stop();
        _link = null;
        Time.Text = "This code has run out.";
        Code.Opacity = 0.1;
        CopyButton.IsEnabled = false;
        NewButton.Visibility = Visibility.Visible;
    }

    private void New_Click(object sender, RoutedEventArgs e) => NewCode();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_link is null)
            return;
        try
        {
            Clipboard.SetText(_link);
            CopyButton.Content = "Copied";
        }
        catch (ExternalException)
        {
            CopyButton.Content = "Copy failed";
        }
    }
}
