using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Every album as a record, CD or tape on a shelf, facing out or edge-on. Picking one plays it on that Analog mode
/// machine, or, while marking, notes that the user owns it in that format.</summary>
public partial class CollectionWindow : Window
{
    internal enum ShelfLighting { Warm, Studio, Darkroom }

    private sealed class Disc(LibraryGroup group, AnalogLook look, ShelfSort sort, OwnedFormats owned, bool missing, OwnedFormats wanted) : INotifyPropertyChanged
    {
        private OwnedFormats _owned = owned, _wanted = wanted;
        private bool _isSelected;

        public LibraryGroup Group => group;
        public AnalogLook Look => look;
        public bool Missing => missing;
        /// <summary>The person's own photo of it, or the front of the release when the album is not in the library.</summary>
        public string? Picture { get; init; }
        public string? Kept { get; init; }
        public DiscDetail? Detail { get; init; }
        public bool PulledToday { get; init; }
        public string? Sticker { get; init; }
        public bool Dusty { get; init; }
        public double Wear { get; init; }
        public string Name => group.Name;
        public Track? Cover => group.Cover;
        public string Byline => sort == ShelfSort.Year && group.Year > 0
            ? group.Artist is { Length: > 0 } ? $"{group.Year} \u00b7 {group.Artist}" : $"{group.Year}"
            : group.Artist ?? "";
        public string Spine => group.Artist is { Length: > 0 } ? $"{Name}  \u00b7  {group.Artist}" : Name;
        public double SpineWidth => look switch { AnalogLook.Cd => 22, AnalogLook.Cassette => 30, _ => 26 };
        public double SpineHeight => look switch { AnalogLook.Cd => 128, AnalogLook.Cassette => 120, _ => 140 };

        public bool IsBurnedMixtape => IsBurnedMixtapeDisc(group.Name, group.Artist, Detail?.Edition, Detail?.Label, Detail?.Note, Detail?.Genre ?? group.Genre);

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public OwnedFormats Owned
        {
            get => _owned;
            set
            {
                _owned = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            }
        }

        public bool OwnedHere => _owned.HasFlag(FormatOf(look));

        public OwnedFormats Wanted
        {
            get => _wanted;
            set
            {
                _wanted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            }
        }

        public string? OwnedText => string.Join("\n", new[]
        {
            _owned == OwnedFormats.None ? null : "You own: " + Names(_owned),
            _wanted == OwnedFormats.None ? null : "Wanted: " + Names(_wanted),
            missing ? "Not in library" : null,
            Kept is { } place ? $"Kept in {place}" : null,
        }.Where(line => line is not null)) is { Length: > 0 } text ? text : null;

        private static string Names(OwnedFormats formats) => string.Join(", ",
            new[] { (OwnedFormats.Record, "record"), (OwnedFormats.Cd, "CD"), (OwnedFormats.Tape, "tape") }
                .Where(f => formats.HasFlag(f.Item1)).Select(f => f.Item2));

        public string Spoken
        {
            get
            {
                var text = group.Artist is { Length: > 0 } ? $"{Name} by {group.Artist}" : Name;
                if (group.Year > 0)
                    text += $", {group.Year}";
                if (Sticker is not null)
                    text += Sticker == "Lent" ? ", lent out" : ", never played";
                return OwnedText is { } own ? $"{text}. {own.Replace("\n", ". ")}" : text;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static OwnedFormats FormatOf(AnalogLook look) =>
        look switch { AnalogLook.Cd => OwnedFormats.Cd, AnalogLook.Cassette => OwnedFormats.Tape, _ => OwnedFormats.Record };

    private sealed record Row(string? Heading, IReadOnlyList<object> Discs, DataTemplate Template)
    {
        public Visibility ShelfVisible => Dressed ? Visibility.Visible : Visibility.Collapsed;
        public double PlankOpacity => _lighting == ShelfLighting.Darkroom ? 0.82 : 1.0;
    }

    // kept while Discus runs, as the page is closed when left
    private static AnalogLook? _lastFormat;
    private static bool _spines;
    private static bool _skeuomorphic = true;
    // the planks, discs and walls belong to Complex mode; Simple shows the covers flat, whatever was picked there
    private static bool Dressed => _skeuomorphic && ThemeManager.Profile.Effects;

    /// <summary>The mode was switched with the shelf on show.</summary>
    internal void Redress()
    {
        ApplyDress();
        _perShelf = Fit();
        Fill();
    }

    private void ApplyDress()
    {
        IsShelfMode = Dressed;
        Looks.Visibility = ThemeManager.Profile.Effects ? Visibility.Visible : Visibility.Collapsed;
    }
    private static ShelfSort _sort;
    private static ShelfLighting _lighting = ShelfLighting.Warm;
    private static readonly HashSet<string> _recentlySpun = [];

    // One even wash behind the whole shelf page, coming in over the first strip so it has no edge. Boxes behind each row
    // started and stopped hard.
    private static readonly Brush WarmWall = Wash(Color.FromArgb(0x16, 0xFF, 0xB0, 0x60));
    private static readonly Brush StudioWall = Wash(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF));
    private static readonly Brush DarkroomWall = Wash(Color.FromArgb(0x5C, 0x05, 0x08, 0x14));

    private static Brush Wash(Color colour)
    {
        var brush = new LinearGradientBrush(Color.FromArgb(0, colour.R, colour.G, colour.B), colour, new Point(0, 0), new Point(0, 120))
        {
            MappingMode = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private void ShowWall() => RootGrid.Background = !Dressed ? null
        : _lighting switch { ShelfLighting.Studio => StudioWall, ShelfLighting.Darkroom => DarkroomWall, _ => WarmWall };

    internal static bool IsBurnedMixtapeDisc(string? name, string? artist, string? edition, string? label, string? note, string? genre)
    {
        static bool Has(string? value, params string[] terms) =>
            value is { Length: > 0 } && terms.Any(t => value.Contains(t, StringComparison.OrdinalIgnoreCase));

        return Has(edition, "burn", "cd-r", "cdr", "homemade", "mixtape", "mix tape", "sharpie")
            || Has(label, "burn", "cd-r", "cdr", "homemade", "mixtape", "mix tape", "sharpie")
            || Has(note, "burn", "cd-r", "cdr", "homemade", "mixtape", "mix tape", "sharpie")
            || Has(name, "mixtape", "mix tape", "cd-r", "burned")
            || Has(genre, "mixtape");
    }

    public static readonly DependencyProperty IsShelfModeProperty =
        DependencyProperty.Register(nameof(IsShelfMode), typeof(bool), typeof(CollectionWindow), new PropertyMetadata(true));

    public bool IsShelfMode
    {
        get => (bool)GetValue(IsShelfModeProperty);
        set => SetValue(IsShelfModeProperty, value);
    }

    private readonly MainWindow _main;
    private readonly LibraryService _service;
    private readonly List<LibraryGroup> _albums = [];
    private HashSet<LibraryGroup> _added = []; // owned on a disc only; also in _albums
    private AnalogLook _look;
    private double _width;
    private int _perShelf = 1, _picked;
    private bool _closed, _loaded;
    private string? _problem;

    internal CollectionWindow(MainWindow main, LibraryService service)
    {
        InitializeComponent();
        CaseObjectView.Opened += CaseObject_Opened;
        CaseObjectView.TakenOut += CaseObject_TakenOut;
        CaseObjectView.BookletAsked += ShowBooklet;
        (_main, _service, _look) = (main, service, _lastFormat ?? MainWindow.LastLook);
        ApplyDress();
        Check(Formats, _look.ToString());
        Check(Views, _spines ? "Spines" : "Covers");
        Check(Looks, _skeuomorphic ? "Shelf" : "Clean");
        Check(Lightings, _lighting.ToString());
        Check(Sorts, _sort.ToString());
        (Stickers.IsChecked, Worn.IsChecked) = (App.Settings.ShelfStickers, App.Settings.WornSleeves);
        Check(From, _from);
        _ = main.Airwaves; // it is what reads the pictures of Steam games
        ShowOther();
        Check(Kinds, _kind);
        Closed += (_, _) => _closed = true;
        _ = LoadAsync();

        static void Check(Panel choices, string tag) => choices.Children.OfType<RadioButton>().First(b => (string)b.Tag == tag).IsChecked = true;
    }

    /// <summary>Every page of albums by name, the only order that includes those on this PC alone. The shelf is filled once, when
    /// all are in: those follow the first page, so filling page by page would leave them in the middle.</summary>
    private async Task LoadAsync()
    {
        Loading("Loading your albums...");
        var seen = new HashSet<string>();
        var albums = new List<LibraryGroup>();
        string? problem = null;
        try
        {
            for (var page = 0; !_closed; page++)
            {
                var found = await _service.AlbumsAsync(page, seen, order: AlbumOrder.Name);
                if (found.Superseded is { } keys)
                    albums.RemoveAll(g => g.ServerId is null && keys.Contains(g.Key));
                albums.AddRange(found.Groups);
                problem = found.Message;
                if (!found.HasMore)
                    break;
                Loading($"Loading your albums... {albums.Count}");
            }
        }
        catch (Exception ex)
        {
            problem = $"Could not load all your albums: {ex.Message}";
        }
        if (_closed)
            return;
        _albums.AddRange(albums);
        try
        {
            _main.Discs.Read(); // the phone may have added some
            _main.DiscDetails.Read();
            _main.Discs.Adopt(albums);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem ??= $"Could not save your discs: {ex.Message}";
        }
        (_problem, _loaded) = (problem, true);
        if (_kind.Length == 0) // filling the Movies shelf again would move it under the user
            Fill();
    }

    private void Fill()
    {
        ShowWall();
        PosterCredit.Visibility = Visibility.Collapsed;
        if (_kind.Length > 0)
        {
            FillTitles();
            return;
        }
        if (!_loaded)
        {
            Shelves.ItemsSource = null;
            Status.Text = _loading;
            return;
        }
        // discs that are not in the library stand with the albums, on the shelf of the format owned or wanted
        var of = _main.Discs.Lookup();
        var want = _main.Discs.WantedLookup();
        var wishes = Wished.IsChecked == true;
        _albums.RemoveAll(_added.Contains);
        // after a failed load an album not seen may well be in the library, so it is not called missing
        var unseen = MainWindow.MissingDiscs(wishes ? _main.Discs.Wanted() : _main.Discs.All(), _albums);
        _albums.AddRange(unseen);
        _added = unseen;
        // with no server set up, this PC is the whole library: its note about that is not a failed load
        var whole = _problem is null || App.Settings.ServerUrl is not { Length: > 0 };
        var format = FormatOf(_look);
        var shown = _albums.Where(g => wishes ? want(g).HasFlag(format)
            : unseen.Contains(g) || OnlyMine.IsChecked == true ? of(g).HasFlag(format) : true).ToList();
        var template = (DataTemplate)Resources[_spines ? "Spine" : Dressed ? "Disc" : "DiscClean"]!;
        var details = _main.DiscDetails.Lookup();
        DiscDetail? Of(LibraryGroup g) => details(FormatName, g.Artist, g.Name);
        shown = shown.Where(g => Found(g, Of(g))).ToList();
        if (OnlyDisc.IsChecked == true)
            shown = shown.Where(g => whole && unseen.Contains(g) && of(g).HasFlag(format)).ToList();
        var plays = App.Settings.ShelfStickers || App.Settings.WornSleeves ? _main.AlbumPlays() : [];
        var lent = App.Settings.ShelfStickers
            ? _main.Belongings.Loans().Where(l => l.Kind == Belonging.Disc && l.Format == FormatName)
                .Select(l => OwnedDisc.KeyOf(l.Artist ?? "", l.Title)).ToHashSet()
            : [];
        if (_sort == ShelfSort.Color)
            _ = FindHues(shown);
        var records = _main.Discs.All().Where(d => d.Format == FormatName).ToDictionary(d => d.Key);
        var pulledToday = _main.PulledTodayAlbumKeys();
        Arrive();
        Shelves.ItemsSource = DiscShelves.Arrange(shown, _sort, _perShelf, g => Of(g)?.Place, g => _hues.GetValueOrDefault(g, DiscShelves.NoCover))
            .Select(s => new Row(s.Heading, s.Albums.Select(g =>
            {
                var detail = Of(g);
                var albumKey = PlayHistory.AlbumKey(g.Artist, g.Name);
                return (object)new Disc(g, _look, _sort, of(g), whole && _added.Contains(g), want(g))
                {
                    Picture = _main.Photos.PathOf(detail?.Photo) ?? (g.Cover is null && records.GetValueOrDefault(OwnedDisc.KeyOf(g.Artist, g.Name)) is { } r ? _main.FoundPicture(r) : null),
                    Kept = detail?.Place,
                    Detail = detail,
                    PulledToday = pulledToday.Contains(albumKey),
                    Dusty = App.Settings.WornSleeves && plays.Count > 0 && !plays.ContainsKey(albumKey),
                    Sticker = !App.Settings.ShelfStickers ? null
                        : lent.Contains(OwnedDisc.KeyOf(g.Artist, g.Name)) ? "Lent"
                        : of(g).HasFlag(format) && !_added.Contains(g) && !plays.ContainsKey(albumKey) ? "Never played" : null,
                    // bare at first; fully worn after some sixty songs played
                    Wear = App.Settings.WornSleeves ? Math.Min(1, Math.Sqrt(plays.GetValueOrDefault(albumKey) / 60.0)) : 0,
                };
            }).ToList(), template))
            .ToList();
        Say();
        _main.FindPictures(records.Values.Where(r => unseen.Any(g => OwnedDisc.KeyOf(g.Artist, g.Name) == r.Key)).ToList());
    }

    private void Say()
    {
        var of = _main.Discs.Lookup();
        var mine = _albums.Count(g => of(g).HasFlag(FormatOf(_look)));
        var library = _albums.Count - _added.Count;
        var want = _main.Discs.WantedLookup();
        var wanted = _albums.Count(g => want(g).HasFlag(FormatOf(_look)));
        var count = library == 1 ? "1 album" : $"{library} albums";
        // the shelf opens on records, so say where the other discs are
        var others = string.Join(", ", new[] { (OwnedFormats.Record, "record"), (OwnedFormats.Cd, "CD"), (OwnedFormats.Tape, "tape") }
            .Where(f => f.Item1 != FormatOf(_look)).Select(f => (Count: _albums.Count(g => of(g).HasFlag(f.Item1)), Word: f.Item2))
            .Where(f => f.Count > 0).Select((f, i) => $"{f.Count} {(i > 0 ? "" : mine > 0 && _problem is null ? "more " : "of yours ")}on {f.Word}"));
        others = others.Length > 0 ? $" {others}." : "";
        // what the user is doing comes before what went wrong while loading, which would hide it for good
        Status.Text = Narrowed && Shelves.Items.Count == 0 ? "Nothing here matches. Clear the search or choose Show everything."
            : Marking.IsChecked == true
                ? $"Click an album to mark that you own it on {FormatWord}, or to take the mark off. {mine} marked on {FormatWord}."
            : Wished.IsChecked == true ? wanted == 0 ? $"No {FormatWord}s on your wish list. Right-click an album, or use Add music, Scan a barcode."
                : $"{wanted} on your wish list on {FormatWord}."
            : OnlyMine.IsChecked == true && mine == 0 ? $"Nothing marked on {FormatWord} yet. Turn on \"Mark what I own\" and click the albums you have.{others}"
            : (_problem ?? (mine == 0 ? count : $"{count}, {mine} you own on {FormatWord}")).TrimEnd('.') + "." + others;
    }

    /// <summary>As the files say it.</summary>
    private string FormatName => _look switch { AnalogLook.Cd => "cd", AnalogLook.Cassette => "tape", _ => "record" };

    private string FormatWord => _look switch { AnalogLook.Cd => "CD", AnalogLook.Cassette => "tape", _ => "record" };

    private void Shelves_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _width = e.NewSize.Width;
        var fit = Fit();
        if (fit == _perShelf)
            return;
        _perShelf = fit;
        Fill();
    }

    // the scroll bar and a record slid out of the last sleeve take some of the width
    private int Fit() => Math.Max(1, (int)((_width - 48) / (_kind.Length > 0 ? 128 : !_spines ? 168 : _look switch { AnalogLook.Cd => 26, AnalogLook.Cassette => 34, _ => 30 })));

    private void Format_Checked(object sender, RoutedEventArgs e)
    {
        var look = Enum.Parse<AnalogLook>((string)((RadioButton)sender).Tag);
        if (_main is null || look == _look)
            return;
        _lastFormat = _look = look;
        _perShelf = Fit();
        Fill();
    }

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        var spines = (string)((RadioButton)sender).Tag == "Spines";
        if (_main is null || spines == _spines)
            return;
        _spines = spines;
        _perShelf = Fit();
        Fill();
    }

    private void Look_Checked(object sender, RoutedEventArgs e)
    {
        var skeuomorphic = (string)((RadioButton)sender).Tag == "Shelf";
        if (_main is null || skeuomorphic == _skeuomorphic)
            return;
        _skeuomorphic = skeuomorphic;
        IsShelfMode = skeuomorphic;
        _perShelf = Fit();
        Fill();
    }

    private void Lighting_Checked(object sender, RoutedEventArgs e)
    {
        var mood = Enum.Parse<ShelfLighting>((string)((RadioButton)sender).Tag);
        if (_main is null || mood == _lighting)
            return;
        _lighting = mood;
        Fill();
    }

    private void Sort_Checked(object sender, RoutedEventArgs e)
    {
        var sort = Enum.Parse<ShelfSort>((string)((RadioButton)sender).Tag);
        if (_main is null || sort == _sort)
            return;
        _sort = sort;
        Fill();
    }

    private void Fill_Changed(object sender, RoutedEventArgs e) => Fill();

    private void Looks_Changed(object sender, RoutedEventArgs e)
    {
        var (stickers, worn) = (Stickers.IsChecked == true, Worn.IsChecked == true);
        if (stickers == App.Settings.ShelfStickers && worn == App.Settings.WornSleeves)
            return; // being set as the page opens
        (App.Settings.ShelfStickers, App.Settings.WornSleeves) = (stickers, worn);
        App.Settings.Save(App.SettingsPath);
        Fill();
    }

    // each cover's colour, worked out once and kept while the page is open; the shelf is set again when all are in
    private readonly Dictionary<LibraryGroup, double> _hues = [];
    private bool _findingHues;

    private async Task FindHues(IReadOnlyList<LibraryGroup> albums)
    {
        var wanted = albums.Where(g => g.Cover is not null && !_hues.ContainsKey(g)).ToList();
        if (wanted.Count == 0 || _findingHues)
            return;
        _findingHues = true;
        foreach (var group in wanted)
        {
            var image = await CoverCache.LargeAsync(group.Cover!, 64);
            if (_closed)
                return;
            _hues[group] = image is null ? DiscShelves.NoCover
                : CoverCache.AccentOf(image) is { } c ? DiscShelves.Hue(c.R, c.G, c.B) : DiscShelves.Grey;
        }
        _findingHues = false;
        Fill();
    }

    private void Marking_Changed(object sender, RoutedEventArgs e)
    {
        if (_loaded)
            Say();
    }

    // "Only mine" and "Wish list" are two different shelves, so one turns the other off
    private void OnlyMine_Changed(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (box.IsChecked == true)
        {
            var other = box == Wished ? OnlyMine : Wished;
            if (other.IsChecked == true)
            {
                other.IsChecked = false; // fills
                return;
            }
        }
        Fill();
    }

    private void OwnMenu_Opened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        if ((menu.PlacementTarget as FrameworkElement)?.DataContext is not Disc disc)
            return;
        foreach (var item in menu.Items.OfType<MenuItem>().Where(i => i.Header is "Play" or "Liner notes"))
            item.Visibility = disc.Missing ? Visibility.Collapsed : Visibility.Visible;
        var real = menu.Items.OfType<MenuItem>().First(i => i.Header is string h && h.StartsWith("Play my own", StringComparison.Ordinal));
        real.Header = $"Play my own {disc.Look switch { AnalogLook.Cd => "CD", AnalogLook.Cassette => "tape", _ => "record" }}";
        real.Visibility = disc.OwnedHere ? Visibility.Visible : Visibility.Collapsed;
        menu.Items.OfType<Separator>().First().Visibility = disc.Missing && !disc.OwnedHere ? Visibility.Collapsed : Visibility.Visible;
        foreach (var item in menu.Items.OfType<MenuItem>().Where(i => i.Tag is not null))
            item.IsChecked = disc.Owned.HasFlag(Enum.Parse<OwnedFormats>((string)item.Tag));
        var wish = menu.Items.OfType<MenuItem>().First(i => i.Header is string h && h.StartsWith("I want it", StringComparison.Ordinal));
        wish.Header = $"I want it on {FormatWord}";
        wish.IsChecked = disc.Wanted.HasFlag(FormatOf(disc.Look));
        wish.Visibility = disc.OwnedHere ? Visibility.Collapsed : Visibility.Visible;
        // about a disc the person owns
        foreach (var item in menu.Items.OfType<MenuItem>().Where(i => i.Header is DetailsHeader))
            item.Visibility = Record(disc) is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private const string DetailsHeader = "Details...";

    private OwnedDisc? Record(Disc disc) =>
        _main.Discs.Find(disc.Look switch { AnalogLook.Cd => "cd", AnalogLook.Cassette => "tape", _ => "record" }, disc.Group.Artist, disc.Group.Name);

    private void Correct_Click(object sender, RoutedEventArgs e)
    {
        if (((ContextMenu)((MenuItem)sender).Parent).PlacementTarget is FrameworkElement { DataContext: Disc disc } && Record(disc) is { } record)
            _main.ShowDiscPage(record, disc.Group.Cover, disc.Missing);
    }

    private async void ExportPreservationBundle_Click(object sender, RoutedEventArgs e)
    {
        if (((ContextMenu)((MenuItem)sender).Parent).PlacementTarget is not FrameworkElement { DataContext: Disc disc })
            return;
        var detail = disc.Detail ?? _main.DiscDetails.Lookup()(FormatName, disc.Group.Artist, disc.Group.Name);
        var record = Record(disc);
        Status.Text = "Building preservation bundle...";
        try
        {
            var msg = await _main.ExportPreservationBundleAsync(
                FormatName,
                disc.Group.Artist ?? "",
                disc.Group.Name,
                disc.Group.Year > 0 ? disc.Group.Year : record?.Year,
                detail?.Genre ?? disc.Group.Genre,
                record?.Barcode,
                record?.ReleaseId,
                detail,
                coverPictureUrl: disc.Picture,
                owner: this);
            if (msg is not null)
                Status.Text = msg;
        }
        catch (Exception ex)
        {
            Status.Text = $"Export failed: {ex.Message}";
        }
    }

    private void LendingButton_Click(object sender, RoutedEventArgs e) => _main.ShowChoices(ActionsButton,
    [
        ("Lent out...", _main.ShowLent),
        ("Save a catalogue with pictures...", SaveCatalogue),
        ("Save insurance list...", () =>
        {
            // discs marked long ago get their lines while the albums load, and the list needs them
            if (!_loaded)
                Status.Text = "Still loading your albums. Try again in a moment.";
            else if (_main.SaveInsuranceList() is { } said)
                // discs marked long ago are only listed once their album has loaded
                Status.Text = _problem is null || App.Settings.ServerUrl is not { Length: > 0 } ? said
                    : $"{said} Some albums did not load, so discs you marked long ago may be missing from it.";
        }),
    ]);

    private void Want_Click(object sender, RoutedEventArgs e)
    {
        var item = (MenuItem)sender;
        if (((ContextMenu)item.Parent).PlacementTarget is not FrameworkElement { DataContext: Disc disc })
            return;
        try
        {
            var group = disc.Group;
            _main.Discs.Wish(new OwnedDisc(disc.Look switch { AnalogLook.Cd => "cd", AnalogLook.Cassette => "tape", _ => "record" },
                group.Artist ?? "", group.Name, group.Year > 0 ? group.Year : null), item.IsChecked);
            disc.Wanted = _main.Discs.WantedLookup()(group);
            if (Wished.IsChecked == true)
                Fill();
            else
                Say();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not save the wish: {ex.Message}";
        }
    }

    private void Liner_Click(object sender, RoutedEventArgs e)
    {
        if (((ContextMenu)((MenuItem)sender).Parent).PlacementTarget is FrameworkElement { DataContext: Disc disc } shown)
            _main.OpenLinerNotes(disc.Group, shown, disc.Look);
    }

    private void RealDisc_Click(object sender, RoutedEventArgs e)
    {
        if (((ContextMenu)((MenuItem)sender).Parent).PlacementTarget is FrameworkElement { DataContext: Disc disc })
            _main.PlayRealDisc(disc.Look switch { AnalogLook.Cd => "cd", AnalogLook.Cassette => "tape", _ => "record" }, disc.Group, disc.Missing);
    }

    private void Own_Click(object sender, RoutedEventArgs e)
    {
        var item = (MenuItem)sender;
        // one menu serves every album, so ask it which one it was opened on
        if (((ContextMenu)item.Parent).PlacementTarget is FrameworkElement { DataContext: Disc disc })
            Toggle(disc, Enum.Parse<OwnedFormats>((string)item.Tag));
    }

    private void Toggle(Disc disc, OwnedFormats format)
    {
        try
        {
            disc.Owned = _main.Discs.Toggle(disc.Group, format);
            disc.Wanted = _main.Discs.WantedLookup()(disc.Group);
            Say();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not save the mark: {ex.Message}";
        }
    }

    /// <summary>Pointed at or tabbed to: a record comes out of its sleeve, a spine lifts off the shelf.</summary>
    private void Disc_Out(object sender, RoutedEventArgs e) => Move((Button)sender, true);

    private void Disc_Back(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        if (!button.IsMouseOver && !button.IsKeyboardFocused && button.DataContext is not Disc { IsSelected: true })
            Move(button, false);
    }

    private static void Move(Button button, bool away)
    {
        var content = (FrameworkElement)button.Content;
        Lean(content, away);
        Turn(content, "RecordLabel", away, 1.8);
        Turn(content, "ReelLeft", away, 1.2);
        Turn(content, "ReelRight", away, 1.2);
        var record = LogicalTreeHelper.FindLogicalNode(content, "Record") as FrameworkElement;
        var part = record ?? LogicalTreeHelper.FindLogicalNode(content, "Edge") as FrameworkElement;
        if (part is null)
            return;
        if (part.RenderTransform is not TranslateTransform { IsFrozen: false } shift)
            part.RenderTransform = shift = new TranslateTransform();
        // the neighbour is drawn later, so would otherwise cover the record or spine
        if (VisualTreeHelper.GetParent(button) is UIElement tile)
            Panel.SetZIndex(tile, away ? 1 : 0);
        var spineRestY = button.DataContext is Disc { PulledToday: true } ? -8.0 : 0.0;
        var (property, to) = record is not null ? (TranslateTransform.XProperty, away ? 36.0 : 0) : (TranslateTransform.YProperty, away ? -14.0 : spineRestY);
        var time = SystemParameters.ClientAreaAnimation ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero;
        shift.BeginAnimation(property, new DoubleAnimation(to, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        if (record is null && LogicalTreeHelper.FindLogicalNode(content, "SpineShadow") is FrameworkElement shadow)
            shadow.BeginAnimation(OpacityProperty, new DoubleAnimation(away ? 0.65 : button.DataContext is Disc { PulledToday: true } ? 0.35 : 0.0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static void Lean(FrameworkElement content, bool on)
    {
        if (LogicalTreeHelper.FindLogicalNode(content, "Vinyl") is not FrameworkElement { IsVisible: true } sleeve || !Motion.ShouldAnimate(sleeve))
            return;
        if (sleeve.RenderTransform is not TransformGroup { IsFrozen: false } moved)
        {
            sleeve.RenderTransformOrigin = new Point(0.5, 1);
            sleeve.RenderTransform = moved = new TransformGroup { Children = { new SkewTransform(), new TranslateTransform() } };
        }
        var lean = (SkewTransform)moved.Children[0];
        var up = (TranslateTransform)moved.Children[1];
        lean.BeginAnimation(SkewTransform.AngleXProperty, Motion.CreateDouble(lean.AngleX, on ? -7 : 0, 220));
        up.BeginAnimation(TranslateTransform.YProperty, Motion.CreateDouble(up.Y, on ? -12 : 0, 220));
    }

    // round and round while pointed at; it stops where it is
    private static void Turn(FrameworkElement content, string name, bool on, double seconds)
    {
        if (LogicalTreeHelper.FindLogicalNode(content, name) is not FrameworkElement part)
            return;
        if (part.RenderTransform is not RotateTransform { IsFrozen: false } spin)
            part.RenderTransform = spin = new RotateTransform();
        var angle = spin.Angle % 360;
        spin.BeginAnimation(RotateTransform.AngleProperty, null);
        spin.Angle = angle;
        if (on && Motion.ShouldAnimate(part))
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, angle + 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    private string _risen = "";

    // a shelf newly turned to arrives one thing after another; refilling the same one does not
    private void Arrive()
    {
        var shelf = $"{_kind}|{_collection}|{_look}|{_spines}";
        if (shelf == _risen)
            return;
        _risen = shelf;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            var next = 0;
            Walk(Shelves);

            void Walk(DependencyObject at)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at) && next < 30; i++)
                {
                    var child = VisualTreeHelper.GetChild(at, i);
                    if (child is Button { DataContext: Disc or TitleItem } tile)
                        Motion.Rise(tile, next++ * 24);
                    else
                        Walk(child);
                }
            }
        });
    }

    /// <summary>A click opens the jewel-case / digipak detail view, or marks it while marking.</summary>
    private void Disc_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Disc disc)
            return;
        if (Marking.IsChecked == true)
            Toggle(disc, FormatOf(disc.Look));
        else
            OpenCase(disc, (Button)sender);
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (((ContextMenu)((MenuItem)sender).Parent).PlacementTarget is not FrameworkElement { DataContext: Disc disc } target)
            return;
        await PlayDiscFromShelfAsync(disc, target);
    }

    private async Task PlayDiscFromShelfAsync(Disc disc, FrameworkElement? source = null)
    {
        var pick = ++_picked;
        try
        {
            if (source is not null && Motion.ShouldAnimate(source))
            {
                if (source is FrameworkElement { DataContext: Disc taken })
                {
                    if (taken.Dusty)
                        Moments.BlowDust(source);
                    if (_look == AnalogLook.Vinyl && !_spines)
                        Moments.RecordToPlayer(source, _main.MiniArt, _main.MiniArtSource(taken.Picture));
                }
                Motion.FlyToPlayer(source, liftY: -20, flyY: 160, endScale: 0.58, ms: 240,
                    onCompleted: () => Motion.ResetFly(source, fadeIn: true));
            }
            var seen = Motion.ShouldAnimate(Shelves) ? Task.Delay(240) : Task.CompletedTask; // let the record be seen flying off the shelf
            var result = await _service.GroupTracksAsync(disc.Group);
            await seen;
            if (_closed || pick != _picked)
                return; // the shelf was left, or another disc was taken
            if (result.Tracks.Count == 0)
                Status.Text = result.Message ?? $"No songs found for {disc.Name}.";
            else
                await _main.PlayDiscAsync(result.Tracks, disc.Look);
        }
        catch (Exception ex)
        {
            Status.Text = $"Could not play {disc.Name}: {ex.Message}";
        }
    }

    private void SpinTonight_Click(object sender, RoutedEventArgs e)
    {
        if (!_loaded)
        {
            Status.Text = "Still loading your albums. Try again in a moment.";
            return;
        }
        var onShelf = (Shelves.ItemsSource as IEnumerable<Row> ?? [])
            .SelectMany(r => r.Discs)
            .OfType<Disc>()
            .Where(d => d.OwnedHere)
            .ToList();
        if (onShelf.Count == 0)
        {
            Status.Text = $"No owned {FormatWord}s on this shelf yet. Turn on \"Mark what I own\" to mark yours.";
            return;
        }

        string SpinKey(Disc d) => $"{FormatName}|{OwnedDisc.KeyOf(d.Group.Artist, d.Group.Name)}";
        List<Disc> PickPicks(HashSet<string>? exclude = null)
        {
            var fresh = onShelf.Where(d => !_recentlySpun.Contains(SpinKey(d)) && (exclude is null || !exclude.Contains(SpinKey(d))))
                .OrderBy(_ => Random.Shared.Next()).ToList();
            if (fresh.Count >= 3)
                return fresh.Take(3).ToList();
            var rest = onShelf.Where(d => !fresh.Contains(d) && (exclude is null || !exclude.Contains(SpinKey(d))))
                .OrderBy(_ => Random.Shared.Next()).ToList();
            var picks = fresh.Concat(rest).Take(3).ToList();
            if (picks.Count < Math.Min(3, onShelf.Count) && exclude is not null)
                picks.AddRange(onShelf.Where(d => !picks.Contains(d)).OrderBy(_ => Random.Shared.Next()).Take(3 - picks.Count));
            return picks;
        }

        var currentPicks = PickPicks();
        var detailsLookup = _main.DiscDetails.Lookup();
        var dialog = new Window
        {
            Title = "Spin tonight",
            Owner = this.Shown(),
            Width = 540,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("BackdropBrush"),
            Foreground = (Brush)FindResource("TextFg"),
            FontFamily = (FontFamily)FindResource("UiFont"),
            FontSize = 13,
        };
        dialog.SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(dialog);

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        root.Children.Add(new TextBlock
        {
            Text = $"Crate-digging picks from your {FormatWord}s",
            Foreground = (Brush)FindResource("SubtleFg"),
            Margin = new Thickness(0, 0, 0, 12),
        });

        var cardsPanel = new StackPanel();
        root.Children.Add(cardsPanel);

        void RenderPicks()
        {
            cardsPanel.Children.Clear();
            foreach (var disc in currentPicks)
            {
                var detail = detailsLookup(FormatName, disc.Group.Artist, disc.Group.Name);
                var formatLabel = disc.Look switch { AnalogLook.Cd => "CD", AnalogLook.Cassette => "Cassette", _ => "Vinyl" };

                var card = new Border
                {
                    Background = (Brush)FindResource("SurfaceBrush"),
                    BorderBrush = (Brush)FindResource("DividerBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = (CornerRadius)FindResource("ControlRadius"),
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, 0, 0, 10),
                };
                var row = new DockPanel();
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                DockPanel.SetDock(actions, Dock.Right);

                var playBtn = new Button
                {
                    Content = disc.Missing ? $"Play my own {FormatWord}" : "Play",
                    Style = (Style)FindResource("Pill"),
                    Margin = new Thickness(0, 0, 8, 0),
                };
                playBtn.Click += (_, _) =>
                {
                    _recentlySpun.Add(SpinKey(disc));
                    dialog.Close();
                    if (disc.Missing)
                        _main.PlayRealDisc(FormatName, disc.Group, disc.Missing);
                    else
                        _ = PlayDiscFromShelfAsync(disc);
                };

                var openBtn = new Button
                {
                    Content = "Open",
                    Style = (Style)FindResource("Btn"),
                };
                openBtn.Click += (_, _) =>
                {
                    _recentlySpun.Add(SpinKey(disc));
                    dialog.Close();
                    if (disc.Missing && Record(disc) is { } record)
                        _main.ShowDiscPage(record, null, missing: true);
                    else
                        _main.OpenFromShelf(disc.Group, SpinTonightButton, disc.Look, disc.Missing);
                };

                actions.Children.Add(playBtn);
                actions.Children.Add(openBtn);
                row.Children.Add(actions);

                var info = new StackPanel();
                var titleText = disc.Group.Year > 0 ? $"{disc.Name} ({disc.Group.Year})" : disc.Name;
                info.Children.Add(new TextBlock { Text = titleText, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                if (disc.Group.Artist is { Length: > 0 } artist)
                    info.Children.Add(new TextBlock { Text = artist, Foreground = (Brush)FindResource("SubtleFg"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });

                var metaParts = new List<string> { formatLabel };
                if (detail?.Condition is { Length: > 0 } cond)
                    metaParts.Add($"Condition: {cond}");
                if ((detail?.Place ?? disc.Kept) is { Length: > 0 } place)
                    metaParts.Add($"Location: {place}");
                info.Children.Add(new TextBlock
                {
                    Text = string.Join("  \u00b7  ", metaParts),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("SubtleFg"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0),
                });
                if (detail?.Note is { Length: > 0 } note)
                    info.Children.Add(new TextBlock
                    {
                        Text = $"Notes: {note}",
                        FontSize = 12,
                        Foreground = (Brush)FindResource("SubtleFg"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0),
                    });

                row.Children.Add(info);
                card.Child = row;
                cardsPanel.Children.Add(card);
            }
        }

        RenderPicks();

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        if (onShelf.Count > 1)
        {
            var reroll = new Button { Content = "Pick again", Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 8, 0) };
            reroll.Click += (_, _) =>
            {
                var shown = currentPicks.Select(SpinKey).ToHashSet();
                currentPicks = PickPicks(shown);
                RenderPicks();
            };
            footer.Children.Add(reroll);
        }
        var close = new Button { Content = "Close", Style = (Style)FindResource("Btn"), IsCancel = true };
        close.Click += (_, _) => dialog.Close();
        footer.Children.Add(close);
        root.Children.Add(footer);

        dialog.Content = root;
        dialog.ShowDialog();
    }
}