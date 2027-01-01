using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

internal sealed record TapeRow(string Id, string Name, string Facts, ImageSource? Cover)
{
    public string Says => $"{Name}, {Facts}";
}

internal sealed record TapeSongRow(int Number, Track Song, bool Missing)
{
    public string Below => Missing ? "Not found, left out when it plays" : Song.Artist ?? "";
    public string Says => $"{Number}. {Song.Description}{(Missing ? ", not found" : "")}";
}

/// <summary>The Mixtapes page. Everything is kept by itself a moment after it is changed, so there is nothing to save and
/// leaving the page loses nothing.</summary>
public partial class MixtapeWindow : Window
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _findSoon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stack<Mixtape> _before = new(); // the songs as they were, for Undo
    private readonly HashSet<QueueStore.Entry> _missing = new(ReferenceEqualityComparer.Instance);
    private Mixtape? _tape;
    private BitmapSource? _card; // drawn whole, so it may be saved
    private CancellationTokenSource _drawing = new(), _finding = new();
    private bool _changed, _filling, _saving;
    private bool _cardOwed; // the tape was kept while its card was still being drawn

    internal MixtapeWindow(MainWindow main, string? id = null)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        foreach (var minutes in Mixtape.Lengths)
        {
            var choice = new RadioButton { Content = $"C{minutes}", Tag = minutes, GroupName = "TapeLength", Style = (Style)FindResource("Segment"),
                ToolTip = $"{minutes / 2} minutes a side" };
            AutomationProperties.SetName(choice, $"C{minutes}, {minutes / 2} minutes a side");
            choice.Checked += (_, _) =>
            {
                if (!_filling)
                    Says.Text = ""; // it may tell of room there was
                Change(t => t with { Minutes = minutes });
            };
            LengthChoice.Children.Add(choice);
        }
        foreach (var (name, hex) in Customise.Accents)
        {
            var dot = new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(TapeArt.ColourOf(hex)) };
            var choice = new RadioButton { GroupName = "TapeColour", Tag = hex, ToolTip = name, Padding = new Thickness(8, 0, 8, 0), Style = (Style)FindResource("Segment"),
                Content = dot };
            AutomationProperties.SetName(choice, $"Colour: {name}");
            choice.Checked += (_, _) => Change(t => t with { Color = hex });
            ColourChoice.Children.Add(choice);
        }
        SetUp(ListA, false);
        SetUp(ListB, true);
        _saveSoon.Tick += (_, _) => Flush();
        _findSoon.Tick += (_, _) => Find();
        main.Tapes.Saved += OnSaved;
        main.Closing += OnMainClosing;
        Closed += (_, _) =>
        {
            Flush();
            _findSoon.Stop();
            _drawing.Cancel();
            _finding.Cancel();
            main.Tapes.Saved -= OnSaved;
            main.Closing -= OnMainClosing;
        };
        ListTapes();
        Open((id is null ? null : main.Tapes.Find(id)) ?? main.Tapes.All.FirstOrDefault());
        if (!main.Tapes.Readable)
            Says.Text = "Your mixtapes could not be read, so changes will not be kept. Restart Disctop and try again.";
    }

    private void OnMainClosing(object? sender, System.ComponentModel.CancelEventArgs e) => Flush();

    // ---- the tape that is open ----

    private void Open(Mixtape? tape)
    {
        Flush();
        _cardOwed = false;
        _tape = tape;
        _before.Clear();
        _missing.Clear();
        Says.Text = "";
        Work.Visibility = tape is null ? Visibility.Collapsed : Visibility.Visible;
        Nothing.Visibility = tape is null ? Visibility.Visible : Visibility.Collapsed;
        ShowTape();
        if (tape is null)
            return;
        Pick(tape.Id);
        _ = FindMissingAsync(tape);
    }

    /// <summary>Changes the open tape, shows it and keeps it a moment later.</summary>
    private void Change(Func<Mixtape, Mixtape> how, bool songs = false)
    {
        if (_filling || _tape is not { } was)
            return;
        var now = how(was);
        if (ReferenceEquals(now, was))
            return;
        if (songs)
            _before.Push(was);
        _tape = now;
        _changed = true;
        ShowTape();
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    /// <summary>Keeps what was changed, now.</summary>
    internal void Flush()
    {
        _saveSoon.Stop();
        if (!_changed || _tape is not { } tape)
            return;
        _changed = false;
        _cardOwed = _card is null;
        _saving = true;
        var kept = _main.SaveTape(tape, _card);
        _saving = false;
        if (!kept)
            Says.Text = "This mixtape could not be saved, so the change will be gone after a restart.";
        _tape = _main.Tapes.Find(tape.Id) ?? tape;
        ListTapes();
        Pick(tape.Id);
    }

    /// <summary>A song was put on from a menu elsewhere while the page was open.</summary>
    private void OnSaved()
    {
        if (_saving || _changed)
            return;
        ListTapes();
        if (_tape is not null)
            Open(_main.Tapes.Find(_tape.Id) ?? _main.Tapes.All.FirstOrDefault());
    }

    private void ShowTape()
    {
        if (_tape is not { } tape)
            return;
        _filling = true;
        if (!NameBox.IsKeyboardFocused)
            NameBox.Text = tape.Name;
        if (!NoteBox.IsKeyboardFocused)
            NoteBox.Text = tape.Note;
        NoteHint.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (RadioButton choice in LengthChoice.Children)
            choice.IsChecked = (int)choice.Tag == tape.Minutes;
        foreach (RadioButton choice in ColourChoice.Children)
            choice.IsChecked = string.Equals((string)choice.Tag, tape.Color, StringComparison.OrdinalIgnoreCase);
        (tape.Look switch { TapeCover.Songs => SongsLook, TapeCover.Picture => PictureLook, _ => StripesLook }).IsChecked = true;
        PickPicture.Visibility = tape.Look == TapeCover.Picture ? Visibility.Visible : Visibility.Collapsed;
        var hasSongs = tape.SideA.Count + tape.SideB.Count > 0;
        PlayButton.IsEnabled = hasSongs;
        PlayBButton.IsEnabled = tape.SideB.Count > 0;
        SavePlaylistButton.IsEnabled = hasSongs;
        BurnButton.IsEnabled = hasSongs;
        UndoButton.IsEnabled = _before.Count > 0;
        ShowSide(tape, false);
        ShowSide(tape, true);
        _filling = false;
        _ = DrawCardAsync(tape);
    }

    private async Task DrawCardAsync(Mixtape tape)
    {
        _drawing.Cancel();
        var stop = _drawing = new CancellationTokenSource();
        _card = null;
        try
        {
            var (card, whole) = await TapeArt.DrawAsync(tape, _main.Tapes.Pictures, stop.Token);
            if (stop.IsCancellationRequested)
                return;
            if (whole || tape.Cover is null)
                _card = card;
            Card.Source = card;
            if (!_changed && _card is not null && _tape is { } now && (_cardOwed || now.Cover is null))
            {
                _changed = true; // so that the card is kept too
                _saveSoon.Start();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ShowSide(Mixtape tape, bool b)
    {
        var (head, list) = b ? (HeadB, ListB) : (HeadA, ListA);
        var at = list.SelectedIndex;
        list.ItemsSource = tape.Side(b).Select((e, i) => new TapeSongRow(i + 1, e.ToTrack(), _missing.Contains(e))).ToList();
        list.SelectedIndex = Math.Min(at, list.Items.Count - 1);

        var used = Math.Round(tape.SideSeconds - tape.Left(b)); // so that the two times add up
        var left = tape.SideSeconds - used;
        head.Children.Clear();
        var name = new TextBlock { Text = b ? "Side B" : "Side A", FontSize = 15, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level2);
        var time = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0), FontSize = 12,
            FontWeight = left < 0 ? FontWeights.SemiBold : FontWeights.Normal,
            Text = $"{MainWindow.TapeTime(used)} of {MainWindow.TapeTime(tape.SideSeconds)}, {MainWindow.TapeTime(left)} {(left < 0 ? "over" : "left")}" };
        time.SetResourceReference(TextBlock.ForegroundProperty, left < 0 ? "TextFg" : "SubtleFg");
        if (left < 0)
            time.ToolTip = "Longer than a real tape. It still plays to its end.";
        var bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 26, 0, 0), Maximum = Math.Max(1, tape.SideSeconds), Value = Math.Clamp(used, 0, Math.Max(1, tape.SideSeconds)), BorderThickness = new Thickness(0) };
        bar.SetResourceReference(ForegroundProperty, "SubtleFg");
        bar.SetResourceReference(BackgroundProperty, "TrackBrush");
        AutomationProperties.SetName(bar, $"{name.Text}, {time.Text}");
        head.Children.Add(name);
        head.Children.Add(time);
        head.Children.Add(bar);
        if (tape.Side(b).Count == 0)
        {
            var hint = new TextBlock { Text = b ? "Side A runs over to here when it is full." : "Find songs above, or fill the tape.", Margin = new Thickness(0, 42, 0, 0), TextWrapping = TextWrapping.Wrap };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
            head.Children.Add(hint);
        }
    }

    private async Task FindMissingAsync(Mixtape tape)
    {
        foreach (var side in new[] { tape.SideA, tape.SideB })
        {
            var found = await _main.FindForTapeAsync(side);
            for (var i = 0; i < side.Count; i++)
                if (found[i] is null)
                    _missing.Add(side[i]);
        }
        if (_tape?.Id == tape.Id && _missing.Count > 0)
        {
            ShowSide(_tape, false);
            ShowSide(_tape, true);
        }
    }

    // ---- the list of tapes ----

    private void ListTapes()
    {
        _filling = true;
        TapeList.ItemsSource = _main.Tapes.All.Select(t =>
        {
            var count = t.SideA.Count + t.SideB.Count;
            return new TapeRow(t.Id, t.Name, $"C{t.Minutes} \u00B7 {(count == 1 ? "1 song" : $"{count} songs")}",
                t.Cover is null ? null : TapeArt.Load(System.IO.Path.Combine(_main.Tapes.Pictures, t.Cover), 100));
        }).ToList();
        _filling = false;
    }

    private void Pick(string id)
    {
        _filling = true;
        TapeList.SelectedItem = TapeList.Items.OfType<TapeRow>().FirstOrDefault(r => r.Id == id);
        _filling = false;
    }

    private void TapeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && TapeList.SelectedItem is TapeRow row && row.Id != _tape?.Id)
            Open(_main.Tapes.Find(row.Id));
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        Flush();
        var tape = _main.NewTape();
        _saving = true;
        var kept = _main.SaveTape(tape, null);
        _saving = false;
        ListTapes();
        Open(_main.Tapes.Find(tape.Id));
        if (!kept)
            Says.Text = "This mixtape could not be saved, so it will be gone after a restart.";
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_tape is not { } tape || !PromptWindow.ConfirmRemoval(_main, "Delete mixtape", $"Delete {tape.Name}? The songs stay in your library.", "Delete"))
            return;
        _changed = false;
        _saveSoon.Stop();
        _tape = null;
        _saving = true;
        var gone = _main.Tapes.Remove(tape.Id);
        _saving = false;
        ListTapes();
        Open(_main.Tapes.All.FirstOrDefault());
        if (!gone)
            Says.Text = $"{tape.Name} could not be deleted from disk.";
    }

    private void ExportJCard_Click(object sender, RoutedEventArgs e)
    {
        Flush();
        if (_tape is not { } tape)
            return;
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var safeName = new string(tape.Name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray()).Trim();
        if (safeName.Length == 0)
            safeName = "mixtape";
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export cassette J-Card",
            FileName = $"{safeName}-jcard.html",
            Filter = "HTML file|*.html|All files|*.*",
            DefaultExt = ".html",
        };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;
        try
        {
            File.WriteAllText(dialog.FileName, tape.ToJCardHtml(), System.Text.Encoding.UTF8);
            Says.Text = $"Exported J-Card to {System.IO.Path.GetFileName(dialog.FileName)}.";
            var open = MessageBox.Show(this, $"Saved J-Card to {System.IO.Path.GetFileName(dialog.FileName)}.\n\nOpen it in your browser now to print?",
                "Export J-Card", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (open == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Says.Text = $"Could not export J-Card: {ex.Message}";
        }
    }

    private void ImportPlaylist_Click(object sender, RoutedEventArgs e)
    {
        var anchor = sender as FrameworkElement ?? ImportPlaylistButton;
        _main.RunFromPage(async () =>
        {
            var lists = await _main.AllPlaylistsAsync();
            if (lists.Count == 0)
            {
                if (Work.Visibility == Visibility.Visible)
                    Says.Text = "There are no playlists yet.";
                else
                    MessageBox.Show(this, "There are no playlists yet.", "Import Playlist", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _main.ShowTapeMenu(anchor, lists.Select(l => (l.Name, (Action)(() => ImportPlaylist(l)))).ToList());
        });
    }

    private void ImportPlaylist(LibraryGroup playlist) => _main.RunFromPage(async () =>
    {
        var songs = await _main.SongsOfAsync(playlist);
        if (songs.Count == 0)
        {
            Says.Text = $"\"{playlist.Name}\" has no songs.";
            return;
        }
        Flush();
        var tape = Mixtape.FromPlaylist(playlist.Name, songs);
        _saving = true;
        var kept = _main.SaveTape(tape, null);
        _saving = false;
        ListTapes();
        Open(_main.Tapes.Find(tape.Id));
        var fitted = tape.SideA.Count + tape.SideB.Count;
        var dropped = songs.Count - fitted;
        Says.Text = !kept
            ? "This mixtape could not be saved, so it will be gone after a restart."
            : dropped > 0
                ? $"Imported {fitted} of {songs.Count} songs from \"{playlist.Name}\" (C{tape.Minutes} limit)."
                : $"Imported {fitted} {(fitted == 1 ? "song" : "songs")} from \"{playlist.Name}\".";
    });

    private void SavePlaylist_Click(object sender, RoutedEventArgs e)
    {
        Flush();
        if (_tape is not { } tape)
            return;
        var entries = tape.AllEntries();
        if (entries.Count == 0)
            return;
        var name = PromptWindow.AskName(this, "Save as Playlist", "Name of the new playlist", tape.Name, "Save");
        if (string.IsNullOrWhiteSpace(name))
            return;
        var trimmed = name.Trim();
        var own = new OwnPlaylists(App.SettingsDir);
        var saved = own.Put(new OwnPlaylist(Guid.NewGuid().ToString("N"), trimmed, 0, entries));
        if (saved)
            _ = _main.ShowNewPlaylistAsync();
        Says.Text = saved
            ? $"Saved {entries.Count} {(entries.Count == 1 ? "song" : "songs")} as playlist \"{trimmed}\"."
            : "Could not save the playlist.";
    }

    private void Burn_Click(object sender, RoutedEventArgs e)
    {
        Flush();
        var songs = _tape is { } tape ? tape.AllEntries().Select(e => e.ToTrack()).ToList() : [];
        try
        {
            var win = new BurnWindow(this, songs, ResolveLocalPaths);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open Burn CD window:\n{ex.Message}", "Burn to CD", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private IReadOnlyList<BurnTrack> ResolveLocalPaths(IReadOnlyList<Track> songs)
    {
        var result = new List<BurnTrack>(songs.Count);
        foreach (var song in songs)
        {
            string? path = null;
            if (song.Source == TrackSource.Local)
            {
                if (File.Exists(song.PlaybackUri))
                    path = song.PlaybackUri;
            }
            else if (_main.LocalCopy(song) is { } copy && File.Exists(copy.PlaybackUri))
            {
                path = copy.PlaybackUri;
            }

            var bytes = path is not null ? new FileInfo(path).Length : 0L;
            result.Add(new BurnTrack(song, path, bytes));
        }
        return result;
    }

    // ---- the cover ----

    private void Words_Changed(object sender, TextChangedEventArgs e)
    {
        NoteHint.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Change(t => t with { Name = NameBox.Text.Trim() is { Length: > 0 } name ? name : "Mixtape", Note = NoteBox.Text.Trim() });
    }

    private void Look_Checked(object sender, RoutedEventArgs e)
    {
        var look = sender == SongsLook ? TapeCover.Songs : sender == PictureLook ? TapeCover.Picture : TapeCover.Stripes;
        Change(t => t with { Look = look });
        if (!_filling && look == TapeCover.Picture && _tape is { Picture: null })
            Dispatcher.BeginInvoke(ChoosePicture); // after the button has finished with the click
    }

    private void PickPicture_Click(object sender, RoutedEventArgs e) => ChoosePicture();

    private void ChoosePicture()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a picture for the cover", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic" };
        if (dialog.ShowDialog(_main) != true || _tape is not { } tape)
            return;
        try
        {
            var picture = TapeArt.Import(dialog.FileName, tape.Id, _main.Tapes.Pictures);
            Change(t => t with { Picture = picture, Look = TapeCover.Picture });
            Flush(); // a picture no saved tape names is cleared away
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or InvalidOperationException
            or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            Says.Text = "Windows could not read that picture. Try a JPG or PNG.";
        }
    }

    // ---- playing ----

    private void Play_Click(object sender, RoutedEventArgs e) => Play(false, 0);

    private void PlayB_Click(object sender, RoutedEventArgs e) => Play(true, 0);

    private void Play(bool b, int at)
    {
        Flush();
        if (_tape is { } tape)
            _main.RunFromPage(async () =>
            {
                var left = await _main.PlayTapeAsync(tape, b, at);
                Says.Text = left switch
                {
                    null => "None of these songs can be found right now. Connect to the server, or add the music folder they are in.",
                    0 => "",
                    1 => "1 song could not be found and was left out.",
                    _ => $"{left} songs could not be found and were left out.",
                };
            });
    }

    // ---- putting songs on ----

    private void Add(IReadOnlyList<Track> songs)
    {
        if (_tape is not { } tape)
            return;
        var (made, added, noRoom, already) = tape.Add(songs);
        if (added > 0)
            Change(_ => made, songs: true);
        Says.Text = MainWindow.TapeSays(made, songs, added, noRoom, already);
    }

    private void Fill_Click(object sender, RoutedEventArgs e) => _main.ShowTapeMenu(FillButton,
    [
        ("From the queue", () => Fill(() => Task.FromResult(_main.QueuedSongs))),
        ("From favorites", () => Fill(_main.FavoriteSongsAsync)),
        ("From all songs, shuffled", () => Fill(_main.AnySongsAsync)),
        ("From a playlist  \u25B8", () => _main.RunFromPage(async () =>
        {
            var lists = await _main.AllPlaylistsAsync();
            if (lists.Count == 0)
                Says.Text = "There are no playlists yet.";
            else
                _main.ShowTapeMenu(FillButton, lists.Select(l => (l.Name, (Action)(() => Fill(() => _main.SongsOfAsync(l))))).ToList());
        })),
        ("Take all songs off", () => Change(t => t.SideA.Count + t.SideB.Count == 0 ? t : t with { SideA = [], SideB = [] }, songs: true)),
    ]);

    private void Fill(Func<Task<IReadOnlyList<Track>>> from) => _main.RunFromPage(async () =>
    {
        var id = _tape?.Id;
        Says.Text = "Looking for songs that fit...";
        var songs = await from();
        if (_tape is not { } tape || tape.Id != id)
            return;
        var made = tape.Fill(songs);
        var added = made.SideA.Count + made.SideB.Count - tape.SideA.Count - tape.SideB.Count;
        if (added > 0)
            Change(_ => made, songs: true);
        var free = Math.Max(0, made.Left(false)) + Math.Max(0, made.Left(true));
        Says.Text = songs.Count == 0 ? "There are no songs there."
            : added == 0 ? "Nothing more from there fits."
            : $"Added {(added == 1 ? "1 song" : $"{added} songs")}." + (free > 120 ? " There were not enough songs to fill the rest." : "");
    });

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (!_before.TryPop(out var was))
            return;
        Change(t => t with { SideA = was.SideA, SideB = was.SideB });
        Says.Text = "";
    }

    private void Find_Changed(object sender, TextChangedEventArgs e)
    {
        FindHint.Visibility = FindBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _findSoon.Stop();
        _findSoon.Start();
    }

    private async void Find()
    {
        _findSoon.Stop();
        _finding.Cancel();
        var stop = _finding = new CancellationTokenSource();
        var query = FindBox.Text.Trim();
        if (query.Length == 0)
        {
            FoundList.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            var found = await _main.SearchSongsAsync(query, stop.Token);
            if (stop.IsCancellationRequested)
                return;
            FoundList.ItemsSource = found.Take(50).ToList();
            FoundList.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Says.Text = found.Count == 0 ? $"No songs found for \u201C{query}\u201D." : "";
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Find_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && FindBox.Text.Length > 0)
            FindBox.Text = "";
        else if (e.Key == Key.Down && FoundList is { IsVisible: true, Items.Count: > 0 })
            Focus(FoundList, 0);
        else
            return;
        e.Handled = true;
    }

    private void Found_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && FoundList.SelectedItem is Track song)
            Add([song]);
        else if (e.Key == Key.Escape || e.Key == Key.Up && FoundList.SelectedIndex == 0)
            FindBox.Focus();
        else
            return;
        e.Handled = true;
    }

    private void Found_Click(object sender, MouseButtonEventArgs e)
    {
        if (Under(FoundList, e) is { DataContext: Track song })
            Add([song]);
    }

    // ---- the songs on a side ----

    private void SetUp(ListBox list, bool b)
    {
        list.MouseDoubleClick += (_, e) =>
        {
            if (Under(list, e) is { } item && !Pressed(e))
                Play(b, list.ItemContainerGenerator.IndexFromContainer(item));
        };
        list.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (Under(list, e) is not { } item)
                return;
            item.IsSelected = true;
            e.Handled = true;
            Menu(item, list, b);
        };
        list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is Button { Tag: "more" } more && ItemsControl.ContainerFromElement(list, more) is ListBoxItem item)
            {
                item.IsSelected = true;
                e.Handled = true;
                Menu(more, list, b);
            }
        }));
        list.PreviewKeyDown += (_, e) =>
        {
            var at = list.SelectedIndex;
            if (at < 0)
                return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var alt = Keyboard.Modifiers == ModifierKeys.Alt;
            if (key == Key.Enter)
                Play(b, at);
            else if (key == Key.Delete)
                Remove(list, b, at);
            else if (alt && key is Key.Up or Key.Down)
                Move(list, b, at, key == Key.Up ? -1 : 1);
            else if (alt && key == (b ? Key.Left : Key.Right))
                Turn(b, at);
            else if (key == Key.Apps || key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                if (list.ItemContainerGenerator.ContainerFromIndex(at) is ListBoxItem item)
                    Menu(item, list, b);
            }
            else
                return;
            e.Handled = true;
        };
    }

    private void Menu(FrameworkElement anchor, ListBox list, bool b)
    {
        var at = list.SelectedIndex;
        if (_tape?.Side(b) is not { } side || at < 0 || at >= side.Count)
            return;
        _main.ShowSongMenu(anchor, [side[at].ToTrack()], new() { First =
        [
            ("Play from here", () => Play(b, at)),
            ("Move up  (Alt+Up)", () => Move(list, b, at, -1)),
            ("Move down  (Alt+Down)", () => Move(list, b, at, 1)),
            (b ? "Move to side A  (Alt+Left)" : "Move to side B  (Alt+Right)", () => Turn(b, at)),
            ("Take off the tape  (Delete)", () => Remove(list, b, at)),
        ] });
    }

    private void Move(ListBox list, bool b, int at, int by)
    {
        if (_tape is not { } tape || ReferenceEquals(tape.Move(b, at, by), tape))
            return;
        Change(t => t.Move(b, at, by), songs: true);
        Focus(list, at + by);
    }

    private void Remove(ListBox list, bool b, int at)
    {
        Change(t => t.Remove(b, at), songs: true);
        Says.Text = "";
        Focus(list, Math.Min(at, list.Items.Count - 1));
    }

    private void Turn(bool b, int at)
    {
        if (_tape is not { } tape)
            return;
        if (tape.Turn(b, at) is not { } turned)
        {
            Says.Text = $"{tape.Side(b)[at].Title} does not fit on side {(b ? "A" : "B")}: {MainWindow.TapeTime(Math.Max(0, tape.Left(!b)))} is left there.";
            return;
        }
        Change(_ => turned, songs: true);
        Says.Text = "";
        Focus(b ? ListA : ListB, turned.Side(!b).Count - 1);
    }

    private static void Focus(ListBox list, int at)
    {
        if (at < 0)
            return;
        list.SelectedIndex = at;
        list.ScrollIntoView(list.Items[at]);
        list.UpdateLayout();
        (list.ItemContainerGenerator.ContainerFromIndex(at) as ListBoxItem)?.Focus();
    }

    private static ListBoxItem? Under(ListBox list, MouseButtonEventArgs e) =>
        e.OriginalSource is DependencyObject d ? ItemsControl.ContainerFromElement(list, d) as ListBoxItem : null;

    /// <summary>The row's own button was pressed twice, not the row.</summary>
    private static bool Pressed(MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is Visual and not ListBoxItem; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase)
                return true;
        return false;
    }
}
