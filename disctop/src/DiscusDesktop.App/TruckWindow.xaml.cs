using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>The truck list: what the phones download, and what they last said about it.</summary>
public partial class TruckWindow : Window
{
    private readonly MainWindow _main;
    private readonly CancellationTokenSource _closed = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly Dictionary<(string Kind, string Id), IReadOnlyList<Track>?> _server = []; // null: the server does not have it
    private readonly HashSet<(string Kind, string Id)> _open = []; // picks showing their failed songs
    private string? _drawn;
    private bool _reading, _asking;

    internal TruckWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        _timer.Tick += async (_, _) => await ReadAsync();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _closed.Cancel();
        };
        SetUp.Visibility = main.Truck.Shared ? Visibility.Collapsed : Visibility.Visible;
        Draw();
        _timer.Start();
        _ = ReadAsync();
        _ = AskServerAsync();
    }

    private async Task ReadAsync()
    {
        if (_reading)
            return;
        _reading = true;
        var truck = _main.Truck;
        await Task.Run(truck.Read);
        _reading = false;
        if (!_closed.IsCancellationRequested)
            Draw();
    }

    /// <summary>Looks up each pick on the server: whether it is still there, how many songs it has now, and its cover.</summary>
    private async Task AskServerAsync()
    {
        if (_asking || _main.TruckServer is not { } client)
            return;
        _asking = true;
        try
        {
            foreach (var pick in _main.Truck.All().Where(p => !_server.ContainsKey(p.Key)))
            {
                try
                {
                    _server[pick.Key] = await client.GetTruckTracksAsync(pick.Kind, pick.Id, _closed.Token);
                }
                catch (SubsonicException ex) when (ex.NotFound)
                {
                    _server[pick.Key] = null;
                }
                Draw();
            }
        }
        catch (Exception ex) when (MainWindow.IsServerProblem(ex))
        {
            // away: what the phone said still shows
        }
        finally
        {
            _asking = false;
        }
    }

    // ---- drawing ----

    private void Draw()
    {
        var now = DateTimeOffset.UtcNow;
        var truck = _main.Truck;
        var (picks, phones, remains) = (truck.All(), truck.Phones(now), truck.Remains(now));
        var lines = picks.Select(p => (Pick: p, Says: Says(p, phones))).ToList();
        var there = picks.Where(p => !Gone(p)).ToList();
        // drawn again only when something reads differently, so the focus and the scroll place stay
        var looks = string.Join("\n", phones.Select(p => string.Join("|", p.Device, p.Name, TruckSays.Seen(p, now), TruckSays.State(p), TruckSays.Space(p), TruckSays.OtherServer(p, there)))
            .Concat(lines.Select(l => $"{l.Pick}|{NameOf(l.Pick, phones)}|{string.Join("|", l.Says)}|{_open.Contains(l.Pick.Key)}|{_server.GetValueOrDefault(l.Pick.Key)?.Count}"))
            .Concat(phones.SelectMany(p => p.Items).Select(i => $"{i.Key}|{i.SkippedCount}|{string.Join("|", i.Failed ?? [])}"))
            .Concat(remains.Select(r => $"{r}")));
        if (looks == _drawn)
            return;
        _drawn = looks;
        var focused = (System.Windows.Input.Keyboard.FocusedElement as FrameworkElement) is { } f && Rows.IsAncestorOf(f) ? f.Tag as string : null;

        Phones.Children.Clear();
        foreach (var phone in phones)
            Phones.Children.Add(PhoneCard(phone, now, there));
        if (phones.Count == 0 && picks.Count > 0 && truck.Shared)
            Phones.Children.Add(Subtle("No phone has reported yet. Open Discus on your phone while it is on Wi-Fi.", new Thickness(0, 0, 0, 16)));

        Rows.Children.Clear();
        if (picks.Count == 0 && remains.Count == 0)
            Rows.Children.Add(Subtle("Nothing is on the list yet. Pick the playlists and albums you want to hear on the road."));
        foreach (var (pick, says) in lines)
            Rows.Children.Add(Row(pick, NameOf(pick, phones), says, phones));
        foreach (var (pick, leaving) in remains)
            Rows.Children.Add(leaving
                ? Row(pick, pick.Name, ["Taken off. It leaves the phone when Discus next checks in"], phones, ("Keep it", () => Put(pick)))
                : Row(pick, pick.Name, ["Still on the phone, though it is on no list"], phones, ("Take off", () => TakeOff(pick))));
        if (focused is not null)
            ((UIElement?)Buttons(Rows).FirstOrDefault(b => b.Tag as string == focused) ?? AddButton).Focus();
    }

    /// <summary>The server's name for it now, when a phone has seen it; a playlist can be renamed.</summary>
    private static string NameOf(TruckPick pick, IReadOnlyList<TruckPhone> phones) =>
        phones.Select(p => p.Find(pick.Key)?.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? pick.Name;

    /// <summary>The server was asked and does not have it.</summary>
    private bool Gone(TruckPick pick) => _server.TryGetValue(pick.Key, out var songs) && songs is null;

    private List<string> Says(TruckPick pick, IReadOnlyList<TruckPhone> phones)
    {
        var gone = Gone(pick);
        if (gone)
            phones = [.. phones.Where(p => p.Find(pick.Key) is not null)]; // no use in asking a phone to fetch it
        List<string> lines = gone && phones.Count == 0 ? [] : phones.Count == 0 ? [TruckSays.Pick(pick, null)]
            : phones.Select(p => (phones.Count > 1 ? $"{p.Name}: " : "") + TruckSays.Pick(pick, p, _server.GetValueOrDefault(pick.Key)?.Count)).ToList();
        if (gone)
            lines.Insert(0, "Not on your music server any more, so the phone cannot download it");
        return lines;
    }

    private UIElement PhoneCard(TruckPhone phone, DateTimeOffset now, IReadOnlyList<TruckPick> there)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = phone.Name, FontWeight = FontWeights.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap });
        if (TruckSays.IsQuiet(phone, now))
        {
            text.Children.Add(new TextBlock { Text = TruckSays.Seen(phone, now) + ".", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            text.Children.Add(Subtle(TruckSays.Space(phone) + "."));
        }
        else
        {
            text.Children.Add(new TextBlock { Text = TruckSays.State(phone) + ".", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            text.Children.Add(Subtle($"{TruckSays.Space(phone)}. {TruckSays.Seen(phone, now)}."));
        }
        if (TruckSays.OtherServer(phone, there))
            text.Children.Add(new TextBlock { Text = "The phone found none of these. It may be using another music server than this PC.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        var card = new Border { Child = text, Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 16), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
        return card;
    }

    private UIElement Row(TruckPick pick, string name, IReadOnlyList<string> says, IReadOnlyList<TruckPhone> phones, (string Text, Action Run)? only = null)
    {
        var art = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        art.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");
        var note = new TextBlock { Text = "\u266A", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        note.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        var picture = new Grid();
        picture.Children.Add(note);
        if (_server.GetValueOrDefault(pick.Key) is { Count: > 0 } songs)
            picture.Children.Add(new CoverImage { Pixels = 96, Stretch = Stretch.UniformToFill, Subject = songs[0], Clip = new RectangleGeometry(new Rect(0, 0, 44, 44), 6, 6) });
        art.Child = picture;

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(Subtle(pick.Kind == "playlist" ? "Playlist" : string.IsNullOrWhiteSpace(pick.Artist) ? "Album" : $"Album \u00B7 {pick.Artist}"));
        foreach (var line in says)
            text.Children.Add(new TextBlock { Text = line + ".", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var items = phones.Select(p => p.Find(pick.Key)).OfType<TruckItem>().Where(i => i.ChangedAt >= pick.ChangedAt).ToList();
        if (only is { } button)
            buttons.Children.Add(Button(button.Text, pick, name, button.Run));
        else
        {
            if (items.Any(i => i.SkippedCount > 0))
                buttons.Children.Add(Button("Download all again", pick, name, () => Put(pick)));
            var failed = items.SelectMany(i => i.Failed ?? []).Distinct().ToList();
            if (failed.Count > 0)
            {
                buttons.Children.Add(Button(_open.Contains(pick.Key) ? "Hide failed" : "Show failed", pick, name, () =>
                {
                    if (!_open.Remove(pick.Key))
                        _open.Add(pick.Key);
                    Draw();
                }));
                if (_open.Contains(pick.Key))
                    foreach (var song in failed)
                        text.Children.Add(Subtle($"{song.Title ?? "A song"}{(string.IsNullOrWhiteSpace(song.Artist) ? "" : $" \u00B7 {song.Artist}")}: {TruckSays.Reason(song.Reason)}"));
            }
            buttons.Children.Add(Button("Take off", pick, name, () => TakeOff(pick)));
        }

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(art, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(art);
        row.Children.Add(buttons);
        row.Children.Add(text);
        return row;
    }

    private static TextBlock Subtle(string text, Thickness margin = default)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return t;
    }

    private static Button Button(string text, TruckPick pick, string name, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), Tag = $"{pick.Kind} {pick.Id}" };
        b.SetResourceReference(StyleProperty, "Btn");
        AutomationProperties.SetName(b, $"{text}: {name}");
        b.Click += (_, _) => click();
        return b;
    }

    private static IEnumerable<Button> Buttons(DependencyObject parent) => LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
        .SelectMany(c => c is Button b ? [b] : Buttons(c));

    // ---- changing it ----

    private void Say(string? text)
    {
        StatusText.Text = text ?? "";
        StatusText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TakeOff(TruckPick pick)
    {
        Say(_main.ChangeTruck(t => t.Remove(pick)));
        Draw();
    }

    private void Put(TruckPick pick)
    {
        Say(_main.ChangeTruck(t => t.Add(pick.Kind, pick.Id, pick.Name, pick.Artist)));
        Draw();
        _ = AskServerAsync();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_main.TruckServer is null)
        {
            Say(MainWindow.TruckSignIn);
            return;
        }
        var (lists, problem) = await _main.TruckPlaylistsAsync();
        if (_closed.IsCancellationRequested)
            return;
        if (problem)
        {
            Say(MainWindow.TruckNoAnswer);
            return;
        }
        Say(null);
        var open = lists.Where(l => l.ServerId is null || !_main.Truck.Has("playlist", l.ServerId)).ToList();
        var items = open.Where(l => TruckSays.WhyNot(l) is null)
            .Select(l => (l.Name, (Action)(() => Put(new TruckPick("playlist", l.ServerId!, l.Name))))).ToList();
        // shown too, so it is clear why one is missing
        items.AddRange(open.Where(l => TruckSays.WhyNot(l) is not null).Select(l => ($"{l.Name}  (not on your server)", (Action)(() => Say(TruckSays.WhyNot(l))))));
        if (items.Count == 0)
            Say(lists.Count == 0 ? "Your music server has no playlists." : "Every playlist is on the list already.");
        else
            _main.ShowTapeMenu(AddButton, items);
    }

    private void SetUp_Click(object sender, RoutedEventArgs e) => _main.OpenSharedFolderSetting();
}