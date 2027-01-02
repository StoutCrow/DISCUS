using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Microsoft.Win32;

namespace DiscusDesktop.App;

/// <summary>Photos and videos, from a folder or from the person's Immich server, one at a time large or as a slideshow, and tied
/// to songs and concerts. It only reads them; nothing is moved, changed or uploaded.</summary>
internal sealed class PhotosWindow : MediaPage
{
    private const int Most = 600; // of one folder: more small copies than that is slow to build
    private const string KeyName = "immich";
    private static string Remembered => Path.Combine(App.SettingsDir, "photos-folder.txt");
    private static string Server => Path.Combine(App.SettingsDir, "immich-server.txt");
    private static string Cache => Path.Combine(App.SettingsDir, "immich-cache");

    private sealed record Item(string Asset, bool Video, string Name, DateTimeOffset? Taken)
    {
        public string? Id => Asset.StartsWith(MediaLink.Immich, StringComparison.Ordinal) ? Asset[MediaLink.Immich.Length..] : null;
    }

    private readonly MainWindow _main;
    private readonly WrapPanel _grid = new();
    private readonly ScrollViewer _scroll;
    private readonly Image _image = new();
    private readonly MediaElement _video = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true };
    private readonly Grid _large = new() { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
    private readonly StackPanel _connect = new() { Visibility = Visibility.Collapsed, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _address = new() { Margin = new Thickness(0, 4, 0, 10) };
    private readonly PasswordBox _key = new() { Margin = new Thickness(0, 4, 0, 10) };
    private readonly Button _up, _albums, _back, _on, _play, _all, _link, _tv;
    private static string ForTv => Path.Combine(App.SettingsDir, "cast-cache");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly List<Item> _items = [];
    private ImmichClient? _immich;
    private string? _root, _folder;
    private bool _paused;
    private int _at, _load;

    public PhotosWindow(MainWindow main) : base("Photos and videos")
    {
        _main = main;
        Add("Folder...", Pick);
        Add("Immich", ShowImmich);
        _albums = Add("Albums", () => _ = Albums());
        _up = Add("Up", () => Open(Path.GetDirectoryName(_folder)!));
        _all = Add("Back to all", () => Large(false));
        _back = Add("\u2039 Previous", () => Step(-1));
        _on = Add("Next \u203A", () => Step(1));
        _play = Add("Slideshow", () =>
        {
            if (_timer.IsEnabled)
                _timer.Stop();
            else
            {
                Large(true);
                _timer.Start();
            }
            Sync();
        });
        _link = Add("Link to...", LinkMenu);
        _tv = Add("Play on a TV", () => _ = SendToTv());

        _scroll = new ScrollViewer { Content = _grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        _large.Children.Add(_image);
        _large.Children.Add(_video);
        _large.MouseLeftButtonUp += (_, _) => PauseOrPlay();
        _video.MediaEnded += (_, _) =>
        {
            if (_timer.IsEnabled)
                Step(1);
        };
        _video.MediaFailed += (_, _) => Said.Text = "Windows cannot play this video.";
        BuildConnect();
        Body.Children.Add(_scroll);
        Body.Children.Add(_large);
        Body.Children.Add(_connect);

        _timer.Tick += (_, _) =>
        {
            if (!_items[_at].Video) // a video moves on when it ends
                Step(1);
        };
        Closed += (_, _) =>
        {
            Quiet_();
            _immich?.Dispose();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                Quiet_();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (_large.Visibility != Visibility.Visible)
                return;
            if (e.Key is Key.Left or Key.Right)
                Step(e.Key == Key.Left ? -1 : 1);
            else if (e.Key == Key.Escape)
                Large(false);
            else if (e.Key == Key.Space && _items[_at].Video)
                PauseOrPlay();
            else
                return;
            e.Handled = true;
        };
        Connected();
        Sync();
    }

    /// <summary>What was last looked at: the server if one is connected and no folder was chosen since, else the folder.</summary>
    public void Start()
    {
        if (_immich is not null && !File.Exists(Remembered))
        {
            _ = Recent(null, "Immich, newest first");
            return;
        }
        _root = File.Exists(Remembered) ? File.ReadAllText(Remembered).Trim() : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        Open(_root);
    }

    // ---- where they come from ----

    private void BuildConnect()
    {
        _connect.Children.Add(new TextBlock
        {
            Text = "Connect your own Immich server. In Immich, make an API key under Account Settings, API Keys, with the permissions asset.read, asset.view and album.read. "
                 + "The key is kept in Windows' credential store. Over the internet, use an https address.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
        });
        _connect.Children.Add(new TextBlock { Text = "Server address, such as 192.168.1.5:2283" });
        _connect.Children.Add(_address);
        _connect.Children.Add(new TextBlock { Text = "API key" });
        _connect.Children.Add(_key);
        System.Windows.Automation.AutomationProperties.SetName(_address, "Immich server address");
        System.Windows.Automation.AutomationProperties.SetName(_key, "Immich API key");
        var row = new WrapPanel();
        foreach (var (text, click) in new (string, Action)[] { ("Connect", () => _ = Connect()), ("Disconnect", Disconnect) })
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            button.SetResourceReference(StyleProperty, "Btn");
            button.Click += (_, _) => click();
            row.Children.Add(button);
        }
        _connect.Children.Add(row);
    }

    private void Connected()
    {
        if (File.Exists(Server) && ImmichClient.Address(File.ReadAllText(Server)) is { } address
            && CredentialStore.Read(address.AbsoluteUri, KeyName) is { } key)
        {
            _immich = new ImmichClient(address, key);
            _address.Text = address.AbsoluteUri.TrimEnd('/');
        }
    }

    private void ShowImmich()
    {
        if (_immich is not null && _connect.Visibility != Visibility.Visible)
        {
            Forget();
            _ = Recent(null, "Immich, newest first. Press Immich again for the connection.");
            return;
        }
        Reset();
        _scroll.Visibility = Visibility.Collapsed;
        _connect.Visibility = Visibility.Visible;
        Said.Text = _immich is null ? "" : "Connected.";
    }

    private async Task Connect()
    {
        if (ImmichClient.Address(_address.Text) is not { } address || _key.Password.Trim().Length == 0)
        {
            Said.Text = "Give the server's address and an API key.";
            return;
        }
        var client = new ImmichClient(address, _key.Password.Trim());
        Said.Text = "Connecting\u2026";
        try
        {
            await client.Search();
            CredentialStore.Save(address.AbsoluteUri, KeyName, _key.Password.Trim());
            File.WriteAllText(Server, address.AbsoluteUri);
        }
        catch (Exception ex) when (IsTrouble(ex))
        {
            client.Dispose();
            Said.Text = $"Could not connect: {ex.Message}";
            return;
        }
        _key.Clear();
        _immich?.Dispose();
        _immich = client;
        Forget();
        await Recent(null, "Immich, newest first");
    }

    private void Disconnect()
    {
        if (File.Exists(Server) && ImmichClient.Address(File.ReadAllText(Server)) is { } address)
            CredentialStore.Delete(address.AbsoluteUri);
        File.Delete(Server);
        _immich?.Dispose();
        _immich = null;
        _key.Clear();
        Said.Text = "Disconnected. The key is forgotten here; delete it in Immich too if it should stop working.";
        Sync();
    }

    /// <summary>The server is what opens from now on.</summary>
    private static void Forget()
    {
        try
        {
            File.Delete(Remembered);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsTrouble(Exception ex) => ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException
        or System.Text.Json.JsonException or KeyNotFoundException or InvalidDataException or InvalidOperationException;

    private async Task Albums()
    {
        if (_immich is null)
            return;
        try
        {
            var albums = await _immich.Albums();
            _main.ShowPageMenu(_albums, [("All, newest first", () => _ = Recent(null, "Immich, newest first")),
                .. albums.Select(a => ($"{a.Name} ({a.Count})", (Action)(() => _ = Recent(a.Id, a.Name))))], "Albums");
        }
        catch (Exception ex) when (IsTrouble(ex))
        {
            Said.Text = $"Could not get the albums: {ex.Message}";
        }
    }

    private async Task Recent(string? album, string title)
    {
        var load = Reset();
        await More(null, album, title, load);
    }

    private async Task More(string? cursor, string? album, string title, int load)
    {
        try
        {
            Said.Text = "Getting them\u2026";
            var (found, after) = await _immich!.Search(cursor, album);
            if (load != _load)
                return;
            Said.Text = title;
            await Fill(found.Select(Of), load);
            if (after is null || load != _load)
                return;
            Button next = null!;
            next = Tile(new TextBlock { Text = "Show more", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, "Show more", () =>
            {
                _grid.Children.Remove(next);
                _ = More(after, album, title, load);
            });
            _grid.Children.Add(next);
        }
        catch (Exception ex) when (IsTrouble(ex))
        {
            Said.Text = $"Immich: {ex.Message}";
        }
    }

    private static Item Of(ImmichItem i) => new(MediaLink.Immich + i.Id, i.Video, i.Name, i.Taken);

    private static bool IsVideo(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".avi" or ".wmv" or ".mkv";

    private void Pick()
    {
        var dialog = new OpenFolderDialog { Title = "Photos and videos in" };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;
        _root = dialog.FolderName;
        try
        {
            File.WriteAllText(Remembered, _root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // asked again next time
        Open(_root);
    }

    private async void Open(string folder)
    {
        var load = Reset();
        _folder = folder;
        string[] folders;
        List<string> files;
        try
        {
            if (!Directory.Exists(folder))
            {
                Said.Text = "Choose a folder of photos and videos, or connect Immich.";
                Sync();
                return;
            }
            folders = [.. Directory.EnumerateDirectories(folder).Where(d => (File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) == 0).Order(StringComparer.CurrentCultureIgnoreCase)];
            files = [.. Directory.EnumerateFiles(folder).Where(f => BookFile.IsPicture(f) || IsVideo(f)).Order(StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Said.Text = $"Could not read it: {ex.Message}";
            return;
        }
        Said.Text = $"{folder} \u00B7 {files.Count} photos and videos{(files.Count > Most ? $", the first {Most} shown" : "")}";
        foreach (var inner in folders)
            _grid.Children.Add(Tile(new TextBlock { Text = Path.GetFileName(inner), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Path.GetFileName(inner), () => Open(inner)));
        await Fill(files.Take(Most).Select(OfFile), load);
    }

    private static Item OfFile(string file) => new(file, IsVideo(file), Path.GetFileName(file), File.GetLastWriteTime(file));

    // ---- what is tied to a song or a concert ----

    /// <summary>What is linked to a song, and what belongs to the concerts it was played at.</summary>
    public async Task ShowSong(string title, string? artist)
    {
        var load = Reset();
        var linked = _main.Links.For(MediaLink.Song, MediaLinks.SongKey(title, artist)).Select(OfLink).ToList();
        _main.Diary.Read();
        var concerts = _main.Diary.FindConcertsForSong(title, artist);
        Said.Text = $"Linked to {title}" + (concerts.Count > 0 ? $", and from {concerts.Count} concerts where it was played" : "");
        foreach (var concert in concerts.Take(5))
            linked.AddRange(await OfConcert(concert));
        if (load == _load)
            await ShowLinked(linked, load, $"Nothing is linked to {title} yet. Open a photo or video and press \"Link to...\".");
    }

    /// <summary>What is linked to a concert, and what Immich has from its days.</summary>
    public async Task ShowConcert(DiaryEvent concert)
    {
        var load = Reset();
        Said.Text = $"{concert.Name} {concert.Info.Date}: linked, and taken that day";
        var found = await OfConcert(concert);
        if (load == _load)
            await ShowLinked(found, load, $"Nothing for {concert.Name} yet. Open a photo or video and press \"Link to...\".");
    }

    private async Task<List<Item>> OfConcert(DiaryEvent concert)
    {
        var found = _main.Links.For(MediaLink.Concert, concert.Id).Select(OfLink).ToList();
        if (_immich is null || MediaLinks.Days(concert.Info.Date, concert.Info.EndDate) is not { } days)
            return found;
        try
        {
            found.AddRange((await _immich.Search(null, null, days.From, days.To)).Items.Select(Of));
        }
        catch (Exception ex) when (IsTrouble(ex))
        {
            Said.Text = $"Immich: {ex.Message}";
        }
        return found;
    }

    private static Item OfLink(MediaLink l) => new(l.Asset, l.Video, l.Name, null);

    private async Task ShowLinked(List<Item> items, int load, string none)
    {
        var there = items.DistinctBy(i => i.Asset).Where(i => i.Id is not null ? _immich is not null : File.Exists(i.Asset)).ToList();
        if (there.Count == 0)
            Said.Text = none;
        await Fill(there, load);
    }

    private void LinkMenu()
    {
        if (_large.Visibility != Visibility.Visible)
            return;
        var item = _items[_at];
        var choices = new List<(string Text, Action Run)>();
        void Link(string text, string kind, string target, string name) =>
            choices.Add((text, () => Change(() => _main.Links.Add(new MediaLink(item.Asset, item.Video, item.Name, kind, target, name)))));
        foreach (var link in _main.Links.Of(item.Asset))
            choices.Add(($"Unlink from {link.TargetName}", () => Change(() => _main.Links.Remove(link))));
        if (_main.PlayingSong is { } song)
            Link($"The song playing: {song.Title}", MediaLink.Song, MediaLinks.SongKey(song.Title, song.Artist), song.Title);
        _main.Diary.Read();
        // the concerts of the day it was taken come first
        bool ThatDay(DiaryEvent e) => item.Taken is { } at && MediaLinks.Days(e.Info.Date, e.Info.EndDate) is { } days && at >= days.From && at < days.To;
        foreach (var concert in _main.Diary.Events().OrderByDescending(ThatDay).Take(15))
        {
            var name = $"{concert.Name} {concert.Info.Date}".Trim();
            Link(name, MediaLink.Concert, concert.Id, name);
        }
        if (choices.Count == 0)
            Said.Text = "Play a song, or add a concert under \"Concerts and events\", then link it here.";
        else
            _main.ShowPageMenu(_link, choices, "Link to");

        void Change(Action change)
        {
            try
            {
                change();
                Caption_();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Said.Text = $"Could not save the link: {ex.Message}";
            }
        }
    }

    // ---- showing them ----

    /// <summary>Empties the page for something else; the number says which filling is current.</summary>
    private int Reset()
    {
        Large(false);
        _connect.Visibility = Visibility.Collapsed;
        _scroll.Visibility = Visibility.Visible;
        _grid.Children.Clear();
        _items.Clear();
        _folder = null;
        Sync();
        return ++_load;
    }

    /// <summary>Every tile at once, then their small pictures, several at a time: one by one is slow from a server far off.</summary>
    private async Task Fill(IEnumerable<Item> items, int load)
    {
        using var gate = new SemaphoreSlim(8);
        var waiting = items.ToList().Select(item =>
        {
            var index = _items.Count;
            _items.Add(item);
            var face = new Grid();
            if (item.Video)
                face.Children.Add(Mark(item));
            _grid.Children.Add(Tile(face, item.Name, () =>
            {
                _at = index;
                Large(true);
            }));
            return (item, face);
        }).ToList();
        Sync();
        await Task.WhenAll(waiting.Select(async tile =>
        {
            await gate.WaitAsync();
            try
            {
                if (load != _load)
                    return;
                if (await Read(tile.item, large: false) is { } small)
                {
                    var picture = new Image { Source = small, Stretch = Stretch.UniformToFill };
                    tile.face.Children.Insert(0, picture);
                    Motion.Rise(picture, 0);
                }
                else if (!tile.item.Video)
                    tile.face.Children.Add(Mark(tile.item));
            }
            finally
            {
                gate.Release();
            }
        }));
    }

    /// <summary>The name across the foot of a tile, for a video or one with no picture.</summary>
    private static Border Mark(Item item) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(6, 3, 6, 3),
        Child = new TextBlock { Text = (item.Video ? "\u25B6 " : "") + item.Name, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
    };

    private static Button Tile(UIElement content, string name, Action click)
    {
        var button = new Button
        {
            Content = content, Width = 150, Height = 130, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(0), ToolTip = name, ClipToBounds = true,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        button.SetResourceReference(StyleProperty, "Btn");
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private void Large(bool large)
    {
        large &= _items.Count > 0;
        _video.Stop();
        _video.Source = null;
        _image.Source = null;
        _large.Visibility = large ? Visibility.Visible : Visibility.Collapsed;
        _scroll.Visibility = large ? Visibility.Collapsed : Visibility.Visible;
        if (large)
        {
            _at = (_at % _items.Count + _items.Count) % _items.Count;
            _ = ShowLarge(_items[_at]);
        }
        else
            _timer.Stop();
        Sync();
    }

    private async Task ShowLarge(Item item)
    {
        bool Still() => _large.Visibility == Visibility.Visible && _at < _items.Count && _items[_at] == item;
        Caption_();
        if (!item.Video)
        {
            var picture = await Read(item, large: true);
            if (Still())
            {
                _image.Source = picture;
                if (!_timer.IsEnabled)
                    Moments.Develop(_large);
            }
            return;
        }
        try
        {
            var file = item.Asset;
            if (item.Id is { } id)
            {
                Said.Text = $"Getting {item.Name}\u2026";
                Directory.CreateDirectory(Cache);
                Sweep();
                file = Path.Combine(Cache, $"{Guid.NewGuid():N}.mp4");
                await _immich!.Video(id, file);
                if (!Still())
                    return;
                Caption_();
            }
            _main.PauseMusic();
            _video.Source = new Uri(file);
            _video.Play();
            _paused = false;
        }
        catch (Exception ex) when (IsTrouble(ex))
        {
            Said.Text = $"Could not get the video: {ex.Message}";
        }
    }

    private void PauseOrPlay()
    {
        if (_video.Source is null)
            return;
        if (_paused)
            _video.Play();
        else
            _video.Pause();
        _paused = !_paused;
    }

    private void Caption_()
    {
        var item = _items[_at];
        var links = _main.Links.Of(item.Asset).Select(l => l.TargetName).ToList();
        Said.Text = item.Name + (item.Taken is { } at ? $" \u00B7 {at.LocalDateTime:d MMM yyyy}" : "")
            + (links.Count > 0 ? $" \u00B7 linked to {string.Join(", ", links)}" : "");
    }

    // a file on this PC goes as it is; one from Immich is fetched first, into a place that is emptied for the next one
    private async Task SendToTv()
    {
        var item = _items[_at];
        var file = item.Asset;
        try
        {
            if (item.Id is { } id)
            {
                Said.Text = $"Getting {item.Name}\u2026";
                if (Directory.Exists(ForTv))
                    Directory.Delete(ForTv, true);
                Directory.CreateDirectory(ForTv);
                file = Path.Combine(ForTv, Guid.NewGuid().ToString("N") + (item.Video ? ".mp4" : ".jpg"));
                if (item.Video)
                    await _immich!.Video(id, file);
                else
                    await File.WriteAllBytesAsync(file, await _immich!.Picture(id, true));
            }
            _main.PlayOnTv(file);
        }
        catch (Exception ex) when (IsTrouble(ex))
        {
            Said.Text = $"Could not get it: {ex.Message}";
        }
    }

    private void Quiet_()
    {
        _timer.Stop();
        if (_large.Visibility == Visibility.Visible)
            Large(false);
        Sweep();
    }

    private static void Sweep()
    {
        try
        {
            if (Directory.Exists(Cache))
                foreach (var file in Directory.EnumerateFiles(Cache))
                    File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // still held; next time
    }

    private void Step(int by)
    {
        _at += by;
        Large(true);
    }

    private void Sync()
    {
        var large = _large.Visibility == Visibility.Visible;
        _albums.IsEnabled = _immich is not null;
        _up.IsEnabled = _folder is not null && _root is not null && !string.Equals(_folder, _root, StringComparison.OrdinalIgnoreCase);
        _all.IsEnabled = _back.IsEnabled = _on.IsEnabled = _link.IsEnabled = _tv.IsEnabled = large;
        _play.IsEnabled = _items.Count > 1;
        _play.Content = _timer.IsEnabled ? "Stop slideshow" : "Slideshow";
    }

    /// <summary>A linked photo, small or large, from disk or the connected server; null when there is none.</summary>
    internal static async Task<BitmapSource?> Picture(string asset, bool large)
    {
        try
        {
            if (!asset.StartsWith(MediaLink.Immich, StringComparison.Ordinal))
            {
                return await Task.Run(() =>
                {
                    using var stream = File.OpenRead(asset);
                    return Decode(stream, large ? 2560 : 240);
                });
            }
            if (!File.Exists(Server) || ImmichClient.Address(File.ReadAllText(Server)) is not { } address
                || CredentialStore.Read(address.AbsoluteUri, KeyName) is not { } key)
                return null;
            using var immich = new ImmichClient(address, key);
            var bytes = await immich.Picture(asset[MediaLink.Immich.Length..], large);
            return await Task.Run(() => Decode(new MemoryStream(bytes), large ? 2560 : 240));
        }
        catch (Exception ex) when (IsTrouble(ex))
        {
            return null;
        }
    }

    private async Task<BitmapSource?> Read(Item item, bool large)
    {
        var width = large ? 2560 : 240;
        if (item.Id is { } id)
        {
            try
            {
                if (_immich is null)
                    return null;
                var bytes = await _immich.Picture(id, large);
                return await Task.Run(() => Decode(new MemoryStream(bytes), width));
            }
            catch (Exception ex) when (IsTrouble(ex))
            {
                return null;
            }
        }
        if (item.Video)
            return null;
        return await Task.Run(() =>
        {
            try
            {
                using var stream = File.OpenRead(item.Asset);
                return Decode(stream, width);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
    }

    /// <summary>A picture no wider than <paramref name="width"/>, the right way up; null for one that cannot be read.</summary>
    private static BitmapSource? Decode(Stream stream, int width)
    {
        try
        {
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var turn = frame.Metadata is BitmapMetadata data && data.Format == "jpg" && data.GetQuery("/app1/ifd/{ushort=274}") is ushort o
                ? o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0;
            var wide = frame.PixelWidth;
            stream.Position = 0;
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = stream;
            if (wide > width)
                picture.DecodePixelWidth = width;
            picture.EndInit();
            BitmapSource shown = turn == 0 ? picture : new TransformedBitmap(picture, new RotateTransform(turn));
            shown.Freeze();
            return shown;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException or OverflowException or FileFormatException)
        {
            return null;
        }
    }
}
