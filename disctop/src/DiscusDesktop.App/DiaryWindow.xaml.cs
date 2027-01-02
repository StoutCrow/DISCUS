using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Concerts and other events (docs/diary.md): the list, or one event. What is typed is saved on the way out of each
/// field and of the page, so there is no Save button to forget.</summary>
public partial class DiaryWindow : Window
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly Dictionary<DiarySong, Track?> _found = [];
    private string? _id; // of the event on show; a new one has its id before it is saved
    private DiaryLine _loaded = Blank(""); // as the fields were filled, so only a change of the person's is saved
    private string _kind = "concert";
    private int _rating;
    private int _shown; // counts what is on show, so a late search result is dropped
    private string? _warned; // what was typed when the page last refused to go back

    internal DiaryWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        foreach (var box in new[] { ArtistBox, TitleBox, DateBox, EndBox, VenueBox, CityBox, SeatBox, PriceBox, WithBox, NotesBox })
            box.LostKeyboardFocus += (_, _) => Flush();
        _typing.Tick += async (_, _) => await SuggestAsync();
        main.Closing += OnMainClosing;
        Closed += (_, _) =>
        {
            Flush();
            _typing.Stop();
            _shown++;
            main.Closing -= OnMainClosing;
        };
        main.Diary.Read(); // the phone may have added some
        main.Diary.Tidy();
        DrawList();
    }

    internal bool InEvent => _id is not null;

    private void Media_Click(object sender, RoutedEventArgs e)
    {
        if (!Flush() || _id is not { } id)
            return;
        if (_main.Diary.Find(id) is { } concert)
            _main.ShowConcertPhotos(concert);
        else
            Say("Give the event a title or artist first.");
    }

    /// <summary>Something typed is not saved: the page is then kept when it is left, not closed.</summary>
    internal bool Unsaved => !Flush();

    private string AllTyped => string.Join("\n", new[] { ArtistBox, TitleBox, DateBox, EndBox, VenueBox, CityBox, SeatBox, PriceBox, WithBox, NotesBox }
        .Select(b => b.Text).Append($"{_kind} {_rating}"));

    private void OnMainClosing(object? sender, System.ComponentModel.CancelEventArgs e) => Flush();

    private static DiaryLine Blank(string id) => new(DiaryLine.EventLine, id, Kind: "concert");

    private void Say(string? text)
    {
        StatusText.Text = text ?? "";
        StatusText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Makes a change to the diary; false, and the reason on the page, when it could not be saved.</summary>
    private bool Change(Action<Diary> change)
    {
        try
        {
            change(_main.Diary);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"The diary could not be saved. {ex.Message}");
            return false;
        }
    }

    // ---- the list ----

    internal void ShowList()
    {
        if (!Flush() && _warned != AllTyped)
        {
            // the first time it stays and says why; going back again leaves without what could not be saved
            _warned = AllTyped;
            Say($"{StatusText.Text} Go back again to leave without it.");
            Scroller.ScrollToTop();
            return;
        }
        _id = null;
        Title = "Concerts and events";
        _shown++;
        _typing.Stop();
        Say(null);
        DrawList();
        _main.NameBack();
    }

    private void DrawList()
    {
        EventPart.Visibility = Visibility.Collapsed;
        ListPart.Visibility = Visibility.Visible;
        Rows.Children.Clear();
        var events = _main.Diary.Events();
        if (events.Count == 0)
            Rows.Children.Add(Quiet("Nothing here yet. Add a concert you went to, or one you have tickets for, with its photos and the songs they played.",
                new Thickness(0, 16, 0, 0)));
        var today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string Group(DiaryEvent e) => e.Info.Date is not { Length: > 0 } date ? "No date"
            : string.CompareOrdinal(date, today[..Math.Min(date.Length, today.Length)]) > 0 ? "Still to come" : date[..Math.Min(4, date.Length)];
        foreach (var group in events.GroupBy(Group))
        {
            Rows.Children.Add(new TextBlock { Text = group.Key, Style = (Style)FindResource("Section") });
            foreach (var e in group)
                Rows.Children.Add(Row(e));
        }
    }

    private Button Row(DiaryEvent e)
    {
        var art = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 12, 0) };
        art.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");
        var note = Quiet("\u266A");
        (note.HorizontalAlignment, note.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        art.Child = note;
        if (e.Pictures.OrderByDescending(p => p.Role == DiaryLine.Ticket) // the stub stands for the night
            .Select(_main.Diary.PicturePath).OfType<string>().Select(p => Load(p, 88)).FirstOrDefault(i => i is not null) is { } image)
            (art.Background, art.Child) = (new ImageBrush(image) { Stretch = Stretch.UniformToFill }, null);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = e.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var about = string.Join(" \u00B7 ", new[] { e.Info.Title is { Length: > 0 } ? e.Info.Artist : null, Diary.DateText(e.Info.Date), e.Info.Venue, e.Info.City }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        if (about.Length > 0)
            text.Children.Add(Quiet(about));

        var row = new DockPanel();
        DockPanel.SetDock(art, Dock.Left);
        row.Children.Add(art);
        if (e.Info.Rating is >= 1 and <= 10)
        {
            var stars = Quiet(TitleWork.Stars(e.Info.Rating.Value), new Thickness(12, 0, 0, 0));
            stars.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(stars, Dock.Right);
            row.Children.Add(stars);
        }
        row.Children.Add(text);
        var button = new Button { Content = row, Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetName(button, about.Length > 0 ? $"{e.Name}, {about}" : e.Name);
        button.Click += (_, _) => Open(e.Id);
        return button;
    }

    // ---- one event ----

    private void New_Click(object sender, RoutedEventArgs e)
    {
        Open(Guid.NewGuid().ToString("D"));
        Dispatcher.BeginInvoke(() => ArtistBox.Focus(), DispatcherPriority.Input);
    }

    internal void Open(string id)
    {
        _id = id;
        _shown++;
        Say(null);
        _warned = null;
        _found.Clear(); // a match depends on the event's artist
        var found = _main.Diary.Find(id);
        Title = found?.Name ?? "New event";
        var info = _loaded = found?.Info ?? Blank(id);
        (_kind, _rating) = (info.Kind ?? "concert", info.Rating ?? 0);
        (ArtistBox.Text, TitleBox.Text, DateBox.Text, EndBox.Text) = (info.Artist, info.Title, info.Date, info.EndDate);
        (VenueBox.Text, CityBox.Text, SeatBox.Text, PriceBox.Text) = (info.Venue, info.City, info.Seat, info.Price);
        (WithBox.Text, NotesBox.Text) = (info.With, info.Notes);
        (SongBox.Text, SongArtistBox.Text) = ("", "");
        Suggestions.Children.Clear();
        RemoveButton.Content = "Remove this event";
        RemoveButton.Visibility = found is null ? Visibility.Collapsed : Visibility.Visible;
        ListPart.Visibility = Visibility.Collapsed;
        EventPart.Visibility = Visibility.Visible;
        ShowChoicesMade();
        DrawPictures(found);
        DrawSongs(found);
        Scroller.ScrollToTop();
        _main.NameBack();
    }

    private static string? Typed(TextBox box) => box.Text.Trim() is { Length: > 0 } text ? text.ReplaceLineEndings("\n") : null;

    /// <summary>Saves the event on show, when the person changed something and it has an artist or a name.</summary>
    internal bool Flush()
    {
        if (_id is null)
            return true;
        var problem = false;
        string? Date(TextBox box, string? before)
        {
            if (Typed(box) is not { } text)
                return null;
            if (text == before)
                return before;
            if (Diary.ReadDate(text) is { } read)
                return read;
            problem = true;
            Say($"\"{text}\" is not a date Disctop can read. Write it as 2026-05-17, 2026-05 or 2026. It is not saved.");
            return before;
        }
        var date = Date(DateBox, _loaded.Date);
        var endDate = Date(EndBox, _loaded.EndDate);
        if (date is not null && endDate is not null)
        {
            var n = Math.Min(date.Length, endDate.Length);
            if (string.CompareOrdinal(endDate[..n], date[..n]) < 0)
            {
                problem = true;
                Say("The end date cannot be before the start date. It is not saved.");
                endDate = _loaded.EndDate;
            }
        }
        var info = _loaded with
        {
            Kind = _kind, Artist = Typed(ArtistBox), Title = Typed(TitleBox), Date = date, EndDate = endDate,
            Venue = Typed(VenueBox), City = Typed(CityBox), Seat = Typed(SeatBox), Price = Typed(PriceBox), With = Typed(WithBox),
            Notes = Typed(NotesBox), Rating = _rating > 0 ? _rating : null,
        };
        if (info == _loaded)
            return !problem;
        if (info.Artist is null && info.Title is null)
        {
            Say("It needs an artist or a name before it can be saved.");
            return false;
        }
        if (!Change(d => d.Put(info)))
            return false;
        var otherArtist = info.Artist != _loaded.Artist;
        _loaded = info;
        Title = info.Title ?? info.Artist!;
        if (otherArtist)
        {
            _found.Clear();
            DrawSongs(_main.Diary.Find(_id));
        }
        RemoveButton.Visibility = Visibility.Visible;
        if (!problem)
            Say(null);
        return !problem;
    }

    /// <summary>Saved, so songs and pictures have something to belong to.</summary>
    private bool Kept()
    {
        Flush();
        if (_main.Diary.Find(_id!) is not null)
            return true;
        if (Typed(ArtistBox) is null && Typed(TitleBox) is null)
            Say("Give the event an artist or a name first.");
        else
            Change(d => d.Put(_loaded));
        if (_main.Diary.Find(_id!) is not null)
            return true;
        Scroller.ScrollToTop();
        return false;
    }

    private void ShowChoicesMade()
    {
        var kind = Diary.Kinds.FirstOrDefault(k => k.Word == _kind).Name ?? _kind;
        KindButton.Content = $"{kind} \u25BE";
        AutomationProperties.SetName(KindButton, $"Kind of event: {kind}");
        RatingButton.Content = $"{(_rating > 0 ? TitleWork.Stars(_rating) : "Not rated")} \u25BE";
        AutomationProperties.SetName(RatingButton, _rating > 0 ? $"My rating: {_rating / 2.0:0.#} of 5 stars" : "My rating: not rated");
    }

    private void Kind_Click(object sender, RoutedEventArgs e) => _main.ShowChoices(KindButton, Diary.Kinds
        .Select(k => (k.Name, (Action)(() => { _kind = k.Word; ShowChoicesMade(); Flush(); }))).ToList());

    private void Rating_Click(object sender, RoutedEventArgs e) => _main.ShowChoices(RatingButton, Enumerable.Range(0, 11).Reverse()
        .Select(n => (n == 0 ? "Not rated" : TitleWork.Stars(n), (Action)(() => { _rating = n; ShowChoicesMade(); Flush(); }))).ToList());

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (!Asked(RemoveButton, "Click again to remove it and its pictures"))
            return;
        var id = _id!;
        if (!Change(d => d.Remove(id)))
            return;
        _id = null; // nothing left to save
        ShowList();
    }

    /// <summary>Removing takes two clicks: the first changes what the button says.</summary>
    private static bool Asked(Button button, string says)
    {
        if (Equals(button.Content, says))
            return true;
        var was = button.Content;
        button.Content = says;
        button.Focus();
        button.LostKeyboardFocus += Back;
        return false;

        void Back(object sender, KeyboardFocusChangedEventArgs e)
        {
            button.LostKeyboardFocus -= Back;
            button.Content = was;
        }
    }

    // ---- tickets and photos ----

    private static BitmapImage? Load(string path, int width)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // so the file is not held open
            image.DecodePixelWidth = width;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException)
        {
            return null; // half synced, or not a picture
        }
    }

    private void DrawPictures(DiaryEvent? found)
    {
        Pictures.Children.Clear();
        foreach (var picture in found?.Pictures ?? [])
            Pictures.Children.Add(Tile(picture));
    }

    private StackPanel Tile(DiaryLine picture)
    {
        var role = picture.Role == DiaryLine.Ticket ? "Ticket" : "Photo";
        var path = _main.Diary.PicturePath(picture);
        var image = path is null ? null : Load(path, 320);
        var open = new Button
        {
            Width = 176, Height = 132, Style = (Style)FindResource("Card"), IsEnabled = image is not null,
            Content = image is null ? Quiet("Not synced yet") : new Image { Source = image, Stretch = Stretch.Uniform, Height = 110 },
        };
        AutomationProperties.SetName(open, $"Open {role.ToLowerInvariant()} {picture.Caption}");
        open.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(path!) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
            {
                Say($"The picture could not be opened. {ex.Message}");
            }
        };
        var caption = new TextBox { Text = picture.Caption ?? "", ToolTip = "Caption", Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(caption, $"Caption of this {role.ToLowerInvariant()}");
        void Keep() => Change(d => d.SetCaption(picture, Typed(caption)));
        caption.LostKeyboardFocus += (_, _) => Keep();
        caption.Unloaded += (_, _) => Keep();
        var remove = new Button { Content = "Remove", Style = (Style)FindResource("Btn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        var tile = new StackPanel { Width = 176, Margin = new Thickness(0, 0, 12, 12) };
        tile.Children.Add(Quiet(role, new Thickness(0, 0, 0, 4)));
        tile.Children.Add(open);
        tile.Children.Add(caption);
        tile.Children.Add(remove);
        remove.Click += (_, _) =>
        {
            if (Asked(remove, "Remove for good?") && Change(d => d.RemovePicture(picture)))
                Pictures.Children.Remove(tile);
        };
        return tile;
    }

    private async void Ticket_Click(object sender, RoutedEventArgs e) => await AddPicturesAsync(DiaryLine.Ticket);

    private async void Photo_Click(object sender, RoutedEventArgs e) => await AddPicturesAsync(DiaryLine.Photo);

    private async Task AddPicturesAsync(string role)
    {
        if (!Kept())
            return;
        var id = _id!;
        var shown = _shown;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = role == DiaryLine.Ticket ? "Add tickets" : "Add photos", Multiselect = true,
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*",
        };
        if (dialog.ShowDialog(_main) != true)
            return;
        var failed = new List<string>();
        foreach (var file in dialog.FileNames)
        {
            if (shown != _shown || _id != id)
                return;
            Say($"Adding {Path.GetFileName(file)}...");
            var jpeg = await Task.Run(() => DiaryPictures.Shrink(file));
            if (shown != _shown || _id != id)
                return;
            DiaryLine? added = null;
            if (jpeg is not { Length: > 0 } || !Change(d => added = d.AddPicture(id, jpeg, role)))
                failed.Add(Path.GetFileName(file));
            else
                Pictures.Children.Add(Tile(added!)); // the others stay as they are, with what is being typed under them
        }
        if (shown == _shown && _id == id)
            Say(failed.Count == 0 ? null : $"Could not add {string.Join(", ", failed)}.");
    }

    // ---- songs played ----

    private void DrawSongs(DiaryEvent? found)
    {
        var songs = found?.Songs ?? [];
        Songs.Children.Clear();
        for (var i = 0; i < songs.Count; i++)
            Songs.Children.Add(SongRow(songs, i));
        PlayButton.Visibility = songs.Any(s => _found.GetValueOrDefault(s) is not null) ? Visibility.Visible : Visibility.Collapsed;
        if (songs.Any(s => !_found.ContainsKey(s)))
            _ = MatchAsync(found!);
    }

    private async Task MatchAsync(DiaryEvent e)
    {
        var shown = _shown;
        foreach (var song in e.Songs.Where(s => !_found.ContainsKey(s)).ToList())
        {
            var match = await _main.DiaryMatchAsync(song, e.Info.Artist);
            if (shown != _shown || _main.Diary.Find(e.Id)?.Info.Artist != e.Info.Artist)
                return;
            _found[song] = match;
        }
        DrawSongs(_main.Diary.Find(e.Id));
    }

    private DockPanel SongRow(IReadOnlyList<DiarySong> songs, int at)
    {
        var song = songs[at];
        var track = _found.GetValueOrDefault(song);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = song.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        var about = string.Join(" \u00B7 ", new[] { song.Artist, song.Encore == true ? "Encore" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (about.Length > 0)
            text.Children.Add(Quiet(about));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        void Add(string label, string name, Action run)
        {
            var button = new Button { Content = label, Style = (Style)FindResource("Btn"), Margin = new Thickness(4, 0, 0, 0), ToolTip = name };
            AutomationProperties.SetName(button, $"{name}: {song.Title}");
            button.Click += (_, _) => run();
            buttons.Children.Add(button);
        }
        if (track is not null)
            Add("Play", "Play", () => _main.PlaySongs([track]));
        if (at > 0)
            Add("\u2191", "Move up", () => Edit(l => (l[at - 1], l[at]) = (l[at], l[at - 1])));
        if (at < songs.Count - 1)
            Add("\u2193", "Move down", () => Edit(l => (l[at + 1], l[at]) = (l[at], l[at + 1])));
        Add("Encore", song.Encore == true ? "Not an encore" : "Mark as encore",
            () => Edit(l => l[at] = l[at] with { Encore = l[at].Encore == true ? null : true }));
        Add("Remove", "Take off the list", () => Edit(l => l.RemoveAt(at)));

        var number = Quiet($"{at + 1}");
        number.Width = 28;
        number.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(number, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(number);
        row.Children.Add(buttons);
        row.Children.Add(text);
        return row;
    }

    private bool Edit(Action<List<DiarySong>> change)
    {
        var list = _main.Diary.Find(_id!)?.Songs.ToList() ?? [];
        change(list);
        if (!Change(d => d.SetSongs(_id!, list)))
            return false;
        DrawSongs(_main.Diary.Find(_id!));
        return true;
    }

    private void Play_Click(object sender, RoutedEventArgs e) => _main.PlaySongs(
        _main.Diary.Find(_id!)?.Songs.Select(s => _found.GetValueOrDefault(s)).OfType<Track>().ToList() ?? []);

    private void Song_TextChanged(object sender, TextChangedEventArgs e)
    {
        _typing.Stop();
        Suggestions.Children.Clear();
        if (SongBox.Text.Trim().Length > 1)
            _typing.Start();
    }

    private async Task SuggestAsync()
    {
        _typing.Stop();
        var (text, shown) = (SongBox.Text.Trim(), _shown);
        var songs = await _main.DiarySongsAsync(text, null);
        if (shown != _shown || text != SongBox.Text.Trim())
            return;
        // the event's artist first: it is usually their song
        var artist = Typed(ArtistBox);
        Suggestions.Children.Clear();
        foreach (var track in songs.OrderByDescending(t => artist is not null && string.Equals(t.Artist, artist, StringComparison.CurrentCultureIgnoreCase)).Take(6))
        {
            var button = new Button
            {
                Style = (Style)FindResource("MenuBtn"),
                Content = new TextBlock { Text = track.Subtitle.Length == 0 ? track.Title : $"{track.Title} \u00B7 {track.Subtitle}" },
            };
            AutomationProperties.SetName(button, $"Add from your library: {track.Title}, {track.Artist}");
            button.Click += (_, _) =>
            {
                var picked = new DiarySong(track.Title, track.Artist, track.Album, track.Mbid,
                    track.Duration > TimeSpan.Zero ? Math.Round(track.Duration.TotalSeconds) : null,
                    track.Source == TrackSource.Server ? track.Id : null);
                _found[picked] = track;
                AddSong(picked);
            };
            Suggestions.Children.Add(button);
        }
    }

    private void Song_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        AddTyped_Click(sender, e);
    }

    private void AddTyped_Click(object sender, RoutedEventArgs e)
    {
        if (Typed(SongBox) is { } title)
            AddSong(new DiarySong(title, Typed(SongArtistBox)));
    }

    private void AddSong(DiarySong song)
    {
        if (!Kept() || !Edit(l => l.Add(song)))
            return;
        (SongBox.Text, SongArtistBox.Text) = ("", "");
        SongBox.Focus();
    }

    private static TextBlock Quiet(string text, Thickness margin = default)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return t;
    }
}
