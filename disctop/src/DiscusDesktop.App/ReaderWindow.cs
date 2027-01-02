using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace DiscusDesktop.App;

/// <summary>Reads PDF (with Edge's own viewer), EPUB and CBZ files. An EPUB is shown with its scripts off and nothing from the
/// network. The place in a book or comic is kept.</summary>
internal sealed class ReaderWindow : MediaPage
{
    private const string Host = "book.disctop";
    private readonly Button _back, _on;
    private readonly Image _comic = new();
    private WebView2CompositionControl? _web;
    private ZipArchive? _zip;
    private IReadOnlyList<string> _pages = [];
    private string? _file;
    private int _at;

    private static string Places => Path.Combine(App.SettingsDir, "reader.json");

    public ReaderWindow() : base("Read")
    {
        Add("Open a book or comic...", Pick);
        _back = Add("\u2039 Previous", () => Turn(-1));
        _on = Add("Next \u203A", () => Turn(1));
        Said.Text = "PDF, EPUB and CBZ files. You can also drop one on Disctop.";
        _back.IsEnabled = _on.IsEnabled = false;
        PreviewKeyDown += (_, e) => Key_(e);
        Body.KeyDown += (_, e) => Key_(e);
        Closed += (_, _) => Shut();

        void Key_(KeyEventArgs e)
        {
            if (e.Key is Key.Left or Key.Right && _pages.Count > 0)
            {
                Turn(e.Key == Key.Left ? -1 : 1);
                e.Handled = true;
            }
        }
    }

    private void Pick()
    {
        var dialog = new OpenFileDialog { Title = "Open a book or comic", Filter = "Books and comics|*.pdf;*.epub;*.cbz" };
        if (dialog.ShowDialog(this.Shown()) == true)
            _ = Open(dialog.FileName);
    }

    private void Shut()
    {
        _zip?.Dispose();
        (_zip, _pages, _file) = (null, [], null);
        Body.Children.Clear();
        _web?.Dispose();
        _web = null;
    }

    public async Task Open(string file)
    {
        Shut();
        try
        {
            var kind = Path.GetExtension(file).ToLowerInvariant();
            _file = file;
            _at = LoadPlaces().GetValueOrDefault(file);
            if (kind == ".cbz")
            {
                _zip = ZipFile.OpenRead(file);
                _pages = BookFile.ComicPages(_zip);
                if (_pages.Count == 0)
                    throw new InvalidDataException("There are no pictures in it.");
                Body.Children.Add(_comic);
            }
            else
            {
                _web = new WebView2CompositionControl();
                Body.Children.Add(_web);
                var cache = Path.Combine(App.SettingsDir, "reader-cache");
                _pages = kind == ".epub" ? await Task.Run(() => BookFile.Unpack(file, cache)) : [];
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(App.SettingsDir, "webview2"));
                await _web.EnsureCoreWebView2Async(environment);
                var web = _web.CoreWebView2;
                web.NewWindowRequested += (_, e) => e.Handled = true;
                if (kind == ".epub")
                {
                    web.Settings.IsScriptEnabled = false;
                    web.SetVirtualHostNameToFolderMapping(Host, cache, CoreWebView2HostResourceAccessKind.DenyCors);
                    web.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith($"https://{Host}/", StringComparison.Ordinal);
                    // a book must not be able to tell anyone it was opened
                    web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                    web.WebResourceRequested += (_, e) =>
                    {
                        if (!e.Request.Uri.StartsWith($"https://{Host}/", StringComparison.Ordinal) && !e.Request.Uri.StartsWith("data:", StringComparison.Ordinal))
                            e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                    };
                }
                else
                    web.Navigate(new Uri(file).AbsoluteUri);
            }
            Said.Text = Path.GetFileName(file);
            Show_();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException
                                       or InvalidOperationException or ArgumentException or NotSupportedException
                                       or System.Runtime.InteropServices.COMException or WebView2RuntimeNotFoundException)
        {
            Shut();
            Said.Text = $"Could not open it: {ex.Message}";
            _back.IsEnabled = _on.IsEnabled = false;
        }
    }

    private void Turn(int by)
    {
        _at += by;
        Show_();
        if (_file is null)
            return;
        var places = LoadPlaces();
        places[_file] = _at;
        try
        {
            File.WriteAllText(Places, JsonSerializer.Serialize(places));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Said.Text = $"Could not keep your place: {ex.Message}";
        }
    }

    private void Show_()
    {
        _at = Math.Clamp(_at, 0, Math.Max(0, _pages.Count - 1));
        _back.IsEnabled = _at > 0;
        _on.IsEnabled = _at < _pages.Count - 1;
        if (_pages.Count == 0)
            return;
        Said.Text = $"{Path.GetFileName(_file)} \u00B7 {(_zip is null ? "part" : "page")} {_at + 1} of {_pages.Count}";
        if (_zip is null)
        {
            _web!.CoreWebView2.Navigate($"https://{Host}/{string.Join('/', _pages[_at].Split('/').Select(Uri.EscapeDataString))}");
            return;
        }
        var bytes = new MemoryStream();
        using (var entry = _zip.GetEntry(_pages[_at])!.Open())
            entry.CopyTo(bytes);
        bytes.Position = 0;
        var page = new BitmapImage();
        page.BeginInit();
        page.CacheOption = BitmapCacheOption.OnLoad;
        page.StreamSource = bytes;
        page.EndInit();
        _comic.Source = page;
    }

    private static Dictionary<string, int> LoadPlaces()
    {
        try
        {
            return File.Exists(Places) ? JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(Places)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}