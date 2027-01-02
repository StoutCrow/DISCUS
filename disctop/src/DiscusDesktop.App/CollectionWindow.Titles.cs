using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Flick;

namespace DiscusDesktop.App;

// The shelves of everything but music, on the same planks as the albums.
public partial class CollectionWindow
{
    /// <param name="Group">Which choice of the filter shows it: "first", "second" or "third".</param>
    private sealed record TitleItem(OwnedTitle? Owned, SteamGame? Steam, AudioBook? Audio, TitleWork Work, string? Picture, string Group, BelongingNote? Loan = null)
    {
        public Watching? Seen { get; init; } // of a movie or show
        public Geometry Icon => ShelfIcons.Of(Owned?.Kind ?? (Steam is not null ? OwnedTitle.Game : OwnedTitle.Book), Owned?.Format ?? (Audio is not null ? "audiobook" : null), Owned?.Tv == true || Owned?.Comic == true, Owned?.IconCategory);
        /// <summary>A movie, game or book has a picture the shape of its case; that of anything else is shown whole.</summary>
        private bool Whole => Owned is not null && Owned.Kind is not (OwnedTitle.Movie or OwnedTitle.Game or OwnedTitle.Book);
        public Stretch Fit => Whole ? Stretch.Uniform : Stretch.UniformToFill;
        public Brush? Back => Whole && Picture is not null ? Paper : null;
        private static readonly Brush Paper = Frozen(new SolidColorBrush(Color.FromRgb(0xF6, 0xF5, 0xF2)));
        private static Brush Frozen(Brush brush)
        {
            brush.Freeze();
            return brush;
        }
        private int Rating => Owned is null || ShelfKind.HasRating(Owned.Kind) ? Work.Rating : 0;
        public string Name => Owned?.Title ?? Steam?.Title ?? Audio!.Title;
        public string Format => Owned?.FormatName ?? (Steam is not null ? "Steam" : "Audiobook");
        public string? By => Owned is not null ? Owned.By : Audio?.By;
        private int? Percent => Work.Status == "finished" ? null : Work.Reached?.Percent;
        public int ProgressPercent => Percent ?? 0;
        public bool HasProgressBar => (Owned?.Kind == OwnedTitle.Book || Audio is not null) && Percent is > 0;
        public int Year => Owned?.Year ?? 0;
        private string? LoanText => Loan is null ? null
            : DateOnly.TryParseExact(Loan.Due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var due) && due < DateOnly.FromDateTime(DateTime.Today)
                ? $"OVERDUE ({Loan.Who})"
            : $"Lent to {Loan.Who}";
        private string? SeriesText => string.IsNullOrWhiteSpace(Owned?.Series) ? null
            : string.IsNullOrWhiteSpace(Owned?.Volume) ? Owned.Series : $"{Owned.Series} #{Owned.Volume}";
        public string Byline => string.Join(" · ", new[]
        {
            Owned?.EpisodeProgress,
            Progress(Seen) ?? (Owned?.Kind == OwnedTitle.Movie && Work.Status == "finished" ? Work.StatusName : null),
            LoanText,
            SeriesText,
            Owned?.Count > 1 ? $"{Owned.Count} {(ShelfKind.IsDevice(Owned.Kind) ? "of them" : "copies")}" : null, // not "×2", which read as watched twice
            Percent is { } percent ? $"{percent}%" : null,
            By,
            Year > 0 ? $"{Year}" : null,
            Rating > 0 ? $"★ {Rating / 2.0:0.#}" : null,
            Work.Minutes >= 60 ? $"{Work.Minutes / 60:N0} h" : Work.Minutes > 0 ? $"{Work.Minutes} min" : null,
        }.Concat(Owned?.DeviceFacts ?? []).Where(s => s is not null));
        public string Spoken => string.Join(", ", new[]
        {
            Name, By is null ? null : $"by {By}", Year > 0 ? $"{Year}" : null, Format, Rating > 0 ? $"{Rating / 2.0:0.#} of 5 stars" : null, Work.ProgressLabel, Progress(Seen),
            Owned?.EpisodeProgress, LoanText, SeriesText,
            Percent is { } percent ? $"{percent} percent read" : null, Owned?.Count > 1 ? $"{Owned.Count} of them" : null,
            Work.Kind == OwnedTitle.Game && Work.Minutes > 0 ? Work.PlaytimeBreakdown().SummaryText : Work.Minutes > 0 ? $"{PlayTime.Text(Work.Minutes)} played" : null,
        }.Concat(Owned?.DeviceFacts ?? []).Where(s => s is not null));
    }

    // "" is music; kept while Disctop runs, like the other choices
    private static string _kind = "", _from = "", _collection = "", _progressFilter = "all"; // the last: the one shown when the kind is item
    private static bool _lentOnly;
    private string _loading = "";
    private bool _qrMenuAdded;
    private Button? _exportButton;

    /// <summary>The next shelf made shows this kind.</summary>
    internal static void StartAt(string kind, string collection = "") => (_kind, _from, _collection) = (ShelfKind.ShelfOf(kind), "", collection);

    /// <summary>The kind on show, for the sidebar's highlight.</summary>
    internal static string ShownKind => _kind;

    private void Kind_Checked(object sender, RoutedEventArgs e)
    {
        EnsureQrMenuItem();
        var kind = (string)((RadioButton)sender).Tag;
        if (kind != _kind)
            From.Children.OfType<RadioButton>().First().IsChecked = true; // each shelf has a filter of its own
        _kind = kind;
        var titles = _kind.Length > 0;
        foreach (var tool in Tools.Children.OfType<UIElement>().Concat(DisplayPanel.Children.OfType<UIElement>()).Concat(ActionsPanel.Children.OfType<UIElement>()))
            tool.Visibility = tool == Menus || tool == SortBox || tool == LendingButton || tool == FindPart || tool == AddTitle || tool == _exportButton || (tool == _fromPhoto ? PlainFormat is not null : tool == AudioFolder ? _kind == OwnedTitle.Book : tool == RenameButton ? _kind == OwnedTitle.Item && _collection.Length > 0
                : tool == ShelfStats ? _kind is OwnedTitle.Movie or OwnedTitle.Game or OwnedTitle.Book
                : tool == ProgressBox ? ProgressTracker.SupportsProgress(_kind)
                : tool == LentOnly ? titles
                : titles == (tool == FromBox)) ? Visibility.Visible : Visibility.Collapsed;
        // the shelf is picked in the sidebar; only the name of a further one (a collection of your own) is shown here
        var further = _kind == OwnedTitle.Item || Others.Contains(_kind);
        KindBox.Visibility = further ? Visibility.Visible : Visibility.Collapsed;
        if (_findKind != _kind)
            ClearFind(); // a search or a genre of one shelf means nothing on the next
        ThirdSort.Content = titles ? ShelfKind.Of(_kind).FormatLabel : "Genre";
        ThirdSort.Visibility = _kind == OwnedTitle.Item ? Visibility.Collapsed : Visibility.Visible; // all of one collection
        var rated = titles && ShelfKind.HasRating(_kind);
        ColorSort.Visibility = titles ? Visibility.Collapsed : Visibility.Visible; // album covers only
        RatingSort.Visibility = rated ? Visibility.Visible : Visibility.Collapsed;
        PlayedSort.Visibility = _kind == OwnedTitle.Game ? Visibility.Visible : Visibility.Collapsed;
        SeriesSort.Visibility = _kind == OwnedTitle.Book ? Visibility.Visible : Visibility.Collapsed;
        if (_sort == ShelfSort.Rating && !rated || _sort == ShelfSort.Played && _kind != OwnedTitle.Game || _sort == ShelfSort.Genre && _kind == OwnedTitle.Item || _sort == ShelfSort.Color && titles)
            Sorts.Children.OfType<RadioButton>().First().IsChecked = true;
        (FromFirst.Content, FromSecond.Content) = _kind switch { OwnedTitle.Movie => ("Movies", "TV shows"), OwnedTitle.Book => ("Books", "Comics"), OwnedTitle.Tech => ("Consoles", "Other devices"), _ => ("On disc", "Steam") };
        FromThird.Visibility = _kind == OwnedTitle.Book ? Visibility.Visible : Visibility.Collapsed;
        AddTitle.Content = titles ? AddText : "Add a disc...";
        if (titles)
        {
            _main.Titles.Read(); // the phone may have added some
            _main.Notes.Read();
            _main.Watch.Read();
        }
        _perShelf = Fit();
        Fill();
        if (_kind is OwnedTitle.Tech or OwnedTitle.BoardGame)
            _main.FindPictures();
        if (_kind == OwnedTitle.Movie)
            _main.FindPosters();
        if (_kind == OwnedTitle.Book)
        {
            _main.FindAudioBooks();
            _main.FindCovers();
        }
    }

    /// <summary>What is being loaded is only said on the Music shelf: the others do not wait for it.</summary>
    private void Loading(string text)
    {
        _loading = text;
        if (_kind.Length == 0)
            Status.Text = text;
    }

    /// <summary>After something was added or changed: the same place on the shelf, with the change in it.</summary>
    internal void RefreshTitles()
    {
        if (_kind.Length == 0)
            return;
        var scroll = Scroller(Shelves);
        var at = scroll?.VerticalOffset ?? 0;
        Fill();
        Dispatcher.BeginInvoke(() => scroll?.ScrollToVerticalOffset(at), DispatcherPriority.Loaded);

        static ScrollViewer? Scroller(DependencyObject d)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                if (VisualTreeHelper.GetChild(d, i) is var child && (child as ScrollViewer ?? Scroller(child)) is { } found)
                    return found;
            return null;
        }
    }

    /// <summary>After a picture of a disc came in.</summary>
    internal void RefreshDiscs()
    {
        if (_kind.Length == 0 && _loaded)
            Fill();
    }

    /// <summary>Everything of the shelf on show, before the search and the filters.</summary>
    private List<OwnedTitle> OnThisShelf() => _main.Titles.All().Where(t => ShelfKind.ShelfOf(t.Kind) == _kind
        && (_kind != OwnedTitle.Item || _collection.Length == 0 || OwnedTitle.Plain(t.Format) == OwnedTitle.Plain(_collection))).ToList();

    private void FillTitles()
    {
        var steam = _kind == OwnedTitle.Game ? _main.Steam.Games : [];
        var owned = OnThisShelf();
        var shows = _kind == OwnedTitle.Movie ? owned.Count(t => t.Tv == true) : 0;
        var book = _main.TitleBook();
        // an audiobook that is also written down as one is the same thing on the shelf
        var written = owned.Where(t => t.Format == "audiobook").Select(t => OwnedTitle.Plain(t.Title)).ToHashSet();
        var audio = _kind == OwnedTitle.Book ? _main.FoundAudioBooks().Where(b => !written.Contains(OwnedTitle.Plain(b.Title))).ToList() : [];
        static string Group(OwnedTitle t) => t.Kind == OwnedTitle.Book && t.Format == "audiobook" ? "third" : t.Tv == true || t.Comic == true || t.Kind == OwnedTitle.Tech ? "second" : "first";
        var watch = _kind == OwnedTitle.Movie ? _main.WatchBook() : null;
        _main.Belongings.Read();
        var all = owned.Select(t => new TitleItem(t, null, null, book.Of(t), _main.PictureOf(t), Group(t), _main.Belongings.Find(Belonging.Of(t), BelongingNote.Loan)) { Seen = watch?.Of(t) })
            .Concat(steam.Select(g => new TitleItem(null, g, null, book.Of(g), g.Cover, "second")))
            .Concat(audio.Select(b => new TitleItem(null, null, b, book.Of(b), _main.PictureOf(b), "third"))).ToList();
        var filter = steam.Count > 0 || shows > 0 || _kind is OwnedTitle.Book or OwnedTitle.Tech && all.Select(t => t.Group).Distinct().Count() > 1;
        FromBox.Visibility = filter ? Visibility.Visible : Visibility.Collapsed;
        var from = filter ? _from : "";
        var shown = all.Where(t => from.Length == 0 || t.Group == from)
            .Where(t => !ProgressTracker.SupportsProgress(_kind) || ProgressTracker.MatchesFilter(t.Work.Status, _progressFilter))
            .Where(t => !_lentOnly || t.Loan is not null)
            .Where(Found)
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Year).ToList();

        var sections = _sort switch
        {
            ShelfSort.Year => shown.GroupBy(t => t.Year > 0 ? t.Year / 10 * 10 : int.MaxValue).OrderBy(g => g.Key)
                .Select(g => (Heading: g.Key == int.MaxValue ? "Year unknown" : $"{g.Key}s", Items: g.OrderBy(t => t.Year).ToList())).ToList(),
            ShelfSort.Genre => shown.GroupBy(t => t.Format, StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(g => g.First().Steam is not null).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => (Heading: g.Key, Items: g.ToList())).ToList(),
            ShelfSort.Rating => Ranked(shown, t => t.Work.Rating, "Not rated"),
            ShelfSort.Played => Ranked(shown, t => t.Work.Minutes, "No play time"),
            ShelfSort.Place => ByPlace(shown),
            _ when _sort == ShelfSort.Series && _kind == OwnedTitle.Book => shown.GroupBy(t => string.IsNullOrWhiteSpace(t.Owned?.Series) ? "" : t.Owned.Series!.Trim(), StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => (Heading: g.Key.Length == 0 ? "Standalone" : g.Key, Items: g.OrderBy(t => t.Owned?.Volume, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList())).ToList(),
            _ when _kind == OwnedTitle.Item && _collection.Length == 0 => shown.GroupBy(t => OwnedTitle.Plain(t.Format)) // all of them, one after the other
                .Select(g => (Heading: g.First().Format, Items: g.ToList())).OrderBy(g => g.Heading, StringComparer.CurrentCultureIgnoreCase).ToList(),
            _ => [(Heading: "", Items: shown)],
        };
        var template = (DataTemplate)Resources["Title"]!;
        Arrive();
        Unwrap();
        Shelves.ItemsSource = sections.SelectMany(s => s.Items.Chunk(_perShelf)
            .Select((plank, i) => new Row(i == 0 && s.Heading.Length > 0 ? s.Heading : null, plank, template))).ToList();

        PosterCredit.Visibility = _kind == OwnedTitle.Movie && all.Any(t => t.Picture is not null) ? Visibility.Visible : Visibility.Collapsed;

        if (all.Count > 0 && shown.Count == 0)
        {
            Status.Text = "Nothing here matches. Clear the search or choose Show everything.";
            return;
        }
        static string Count(int n, string one) => n == 1 ? $"1 {one}" : $"{n} {one}s";
        if (_kind is not (OwnedTitle.Movie or OwnedTitle.Game))
        {
            Status.Text = ShelfText(all);
            return;
        }
        var count = _kind == OwnedTitle.Game ? Count(owned.Count, "game")
            : shows == 0 ? Count(owned.Count, "movie") : shows == owned.Count ? Count(shows, "show")
            : $"{Count(owned.Count - shows, "movie")}, {Count(shows, "show")}";
        // a game owned twice was still played once
        var minutes = all.Select(t => t.Work).DistinctBy(w => w.Key).Sum(w => (long)w.Minutes);
        var played = minutes > 0 ? $"{PlayTime.Text((int)Math.Min(int.MaxValue, minutes))} played in all." : "";
        Status.Text = (_kind == OwnedTitle.Movie && _main.PosterProblem is { } problem ? $"{count}. No new posters: {problem}"
            : steam.Count > 0
                ? $"{count} on disc or cartridge, {steam.Count} on Steam as of {_main.Steam.ReadAt?.LocalDateTime:d}. {played}"
            : owned.Count > 0 ? played.Length > 0 ? $"{count}. {played}" : count
            : _kind == OwnedTitle.Movie ? "No movies or shows yet. Press \"Add a movie or show...\" for each one you own on disc or tape."
            : "No games yet. Press \"Add a game...\" for each one you own. To show your Steam games too, open Add music, From other apps.").Trim();
    }

    /// <summary>The largest first, and those with none under a heading of their own.</summary>
    private static List<(string Heading, List<TitleItem> Items)> Ranked(List<TitleItem> shown, Func<TitleItem, int> by, string none) =>
        new[]
        {
            (Heading: "", Items: shown.Where(t => by(t) > 0).OrderByDescending(by).ToList()),
            (Heading: none, Items: shown.Where(t => by(t) == 0).ToList()),
        }.Where(s => s.Items.Count > 0).ToList();

    private void From_Checked(object sender, RoutedEventArgs e)
    {
        var from = (string)((RadioButton)sender).Tag;
        if (_main is null || from == _from)
            return;
        _from = from;
        Fill();
    }

    private void ProgressFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || _main is null || tag == _progressFilter)
            return;
        _progressFilter = tag;
        Fill();
    }

    private void LentOnly_Changed(object sender, RoutedEventArgs e)
    {
        if (_main is null)
            return;
        _lentOnly = LentOnly.IsChecked == true;
        Fill();
    }

    private void AddTitle_Click(object sender, RoutedEventArgs e)
    {
        if (_kind.Length == 0)
            _main.ShowAddDisc();
        else
            _main.ShowTitlePage(_kind, second: _kind is OwnedTitle.Movie or OwnedTitle.Book && _from == "second", collection: _kind == OwnedTitle.Item ? _collection : null);
    }

    private static string AddText => _kind == OwnedTitle.Item ? _collection.Length > 0 ? $"Add to {_collection}..." : "Add to a collection..." : TitleWindow.AddWords(_kind);

    internal static readonly string[] Others = [OwnedTitle.BoardGame, OwnedTitle.Card];

    /// <summary>The shelf picked from More stands beside the first ones.</summary>
    private void ShowOther()
    {
        var other = _kind == OwnedTitle.Item || Others.Contains(_kind);
        OtherKind.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
        if (!other)
            return;
        OtherKind.Tag = _kind;
        OtherKind.Content = new TextBlock { Text = OtherName, MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis };
        System.Windows.Automation.AutomationProperties.SetName(OtherKind, OtherName);
    }

    private static string OtherName => _kind == OwnedTitle.Item && _collection.Length > 0 ? _collection : ShelfKind.Of(_kind).Shelf;

    private void MoreKinds_Click(object sender, RoutedEventArgs e) => _main.ShowChoices(MoreKinds,
    [
        .. Others.Select(k => (ShelfKind.Of(k).Shelf, (Action)(() => _main.ShowShelf(k)))),
        .. _main.Collections().Select(c => (c, (Action)(() => _main.ShowShelf(OwnedTitle.Item, c)))),
        ("New collection...", () => { _main.ShowTitlePage(OwnedTitle.Item, collection: ""); }),
    ]);

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (PromptWindow.AskName(_main, "Rename collection", $"A new name for {_collection}. The name of another collection puts the two together.", _collection, "Rename") is not { } name)
            return;
        try
        {
            _main.RenameCollection(_collection, name);
            _main.ShowShelf(OwnedTitle.Item, name);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            RefreshTitles();
            Status.Text = $"Could not rename all of it: {ex.Message}";
        }
    }

    /// <summary>The line under the shelf, for all but movies and games.</summary>
    private string ShelfText(List<TitleItem> all)
    {
        static string? Count(int n, string one, string many) => n == 0 ? null : n == 1 ? $"1 {one}" : $"{n} {many}";
        var kind = ShelfKind.Of(_kind);
        if (_kind != OwnedTitle.Book)
            return Count(all.Sum(t => t.Owned?.Count ?? 1), kind.One.ToLowerInvariant(), kind.Many)
                ?? (_kind == OwnedTitle.Item && _collection.Length == 0 ? $"No collections yet. Press \"{AddText}\" and name one, such as Action figures."
                    : _kind == OwnedTitle.Item ? $"Nothing in {_collection} yet. Press \"{AddText}\"." : $"No {kind.Many} yet. Press \"{AddText}\" for each one you own.");
        var count = string.Join(", ", new[]
        {
            Count(all.Count(t => t.Group == "first"), "book", "books"), Count(all.Count(t => t.Group == "second"), "comic", "comics"),
            Count(all.Count(t => t.Group == "third"), "audiobook", "audiobooks"),
        }.Where(s => s is not null));
        var problem = _main.AudioProblem is { } wrong ? $" Your audiobook folder could not be read: {wrong}" : "";
        return count.Length > 0 ? count + "." + problem
            : $"No books yet. Press \"{TitleWindow.AddWords(_kind)}\", or choose the folder your audiobooks are in.{problem}";
    }

    private void AudioFolder_Click(object sender, RoutedEventArgs e)
    {
        if (App.Settings.AudiobookFolder is null)
            Choose();
        else
            _main.ShowChoices(AudioFolder, [("Look for new ones", _main.FindAudioBooks), ("Choose another folder...", Choose), ("Stop using this folder", () => Use(null))]);

        void Choose()
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the folder your audiobooks are in" };
            if (dialog.ShowDialog() == true)
                Use(dialog.FolderName);
        }

        void Use(string? folder)
        {
            App.Settings.AudiobookFolder = folder;
            App.SaveSettings();
            _main.FindAudioBooks();
        }
    }

    private void ShelfStats_Click(object sender, RoutedEventArgs e) => _main.ShowCollectionStats();

    private void Title_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TitleItem item)
            return;
        var kind = item.Owned?.Kind ?? _kind;
        if (kind is OwnedTitle.Game || (kind == OwnedTitle.Movie && ThemeManager.Profile.Effects) || item.Steam is not null || ShelfKind.IsDevice(kind))
        {
            OpenTitleCase(item, sender as Button);
            return;
        }
        _main.ShowTitlePage(kind, item.Owned, item.Steam, audio: item.Audio);
    }

    // the cropped copy is this title's alone: others that share the picture keep theirs
    private void CropPhoto(OwnedTitle owned, string picture)
    {
        var editor = new PhotoEditWindow(picture, "Use this photo", 1200) { Owner = _main };
        if (editor.ShowDialog() != true || editor.Result is not { } jpeg)
            return;
        try
        {
            _main.Titles.Correct(owned, owned with { Photo = _main.Photos.Keep(jpeg) });
            RefreshTitles();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not keep the photo: {ex.Message}";
        }
    }

    private Button? _fromPhoto;

    private void Thing_Enter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TitleItem { Owned: { } owned } } tile && ShelfKind.IsDevice(owned.Kind))
            Moments.Wake(tile);
    }

    private static readonly HashSet<string> Unwrapped = [];

    // 11: what was added in the last two minutes arrives in its wrap, once
    private void Unwrap()
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeMilliseconds();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
        {
            Walk(Shelves);

            void Walk(DependencyObject at)
            {
                for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
                {
                    var child = System.Windows.Media.VisualTreeHelper.GetChild(at, i);
                    if (child is Button { DataContext: TitleItem { Owned: { } owned } } tile)
                    {
                        if (owned.AddedAt > since && Unwrapped.Add(owned.Key))
                            Moments.Unwrap(tile);
                    }
                    else
                        Walk(child);
                }
            }
        });
    }

    private void EnsureQrMenuItem()
    {
        if (!_qrMenuAdded && Resources["OwnMenu"] is ContextMenu menu)
        {
            _qrMenuAdded = true;
            if (!menu.Items.OfType<MenuItem>().Any(i => i.Header is "Print QR tag..."))
            {
                var item = new MenuItem { Header = "Print QR tag..." };
                item.Click += PrintQrTag_Click;
                menu.Items.Add(item);
            }
            if (!menu.Items.OfType<MenuItem>().Any(i => i.Header is "Export CSV / Discogs..."))
            {
                var exportItem = new MenuItem { Header = "Export CSV / Discogs..." };
                exportItem.Click += ExportCsv_Click;
                menu.Items.Add(exportItem);
            }
        }

        if (_exportButton is null)
        {
            _exportButton = new Button
            {
                Content = "Export CSV / Discogs...",
                Style = (Style)FindResource("Btn"),
                Margin = new Thickness(0, 0, 8, 4),
            };
            _exportButton.Click += ExportCsv_Click;
            _exportButton.Margin = new Thickness(0, 0, 0, 8);
            ActionsPanel.Children.Add(_exportButton);
            var import = new Button { Content = "Import Discogs CSV...", Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 8, 4) };
            import.Click += ImportCsv_Click;
            import.Margin = new Thickness(0, 0, 0, 8);
            ActionsPanel.Children.Add(import);
            _fromPhoto = new Button { Content = "Add from one photo...", Margin = new Thickness(0, 0, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Left };
            _fromPhoto.SetResourceReference(StyleProperty, "Btn");
            _fromPhoto.Click += (_, _) => AddFromPhoto();
            ActionsPanel.Children.Add(_fromPhoto);
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export CSV / Discogs",
            FileName = $"discus-collection-{DateTime.Today:yyyy-MM-dd}.csv",
            Filter = "CSV file (*.csv)|*.csv|All files|*.*",
            DefaultExt = ".csv",
        };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;

        try
        {
            _main.Discs.Read();
            _main.Titles.Read();
            _main.DiscDetails.Read();
            _main.Notes.Read();
            var discs = _main.Discs.All();
            var titles = _main.Titles.All();
            var csv = ShelfExport.ToCsv(discs, titles, _main.DiscDetails, _main.TitleBook());
            File.WriteAllText(dialog.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Status.Text = $"Exported {discs.Count + titles.Count} items to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not export CSV: {ex.Message}";
        }
    }

    private void ImportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Import a Discogs collection", Filter = "CSV file (*.csv)|*.csv|All files|*.*" };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;
        try
        {
            var read = DiscogsImport.Read(File.ReadAllText(dialog.FileName));
            _main.Discs.Read();
            var have = _main.Discs.All().Select(d => (d.Format, d.Key)).ToHashSet();
            var fresh = read.Rows.Where(r => !have.Contains((r.Disc.Format, r.Disc.Key))).ToList();
            var said = $"{fresh.Count} to add, {read.Rows.Count - fresh.Count} already on your shelf"
                + (read.Others > 0 ? $", {read.Others} not a record, CD or tape" : "") + ".";
            if (fresh.Count == 0)
            {
                Status.Text = $"Nothing to import: {said}";
                return;
            }
            var first = string.Join("\n", fresh.Take(8).Select(r => $"{r.Disc.Artist} - {r.Disc.Album} ({r.Disc.Format})"));
            var more = fresh.Count > 8 ? $"\nand {fresh.Count - 8} more" : "";
            if (MessageBox.Show(this, $"{said}\n\n{first}{more}\n\nAdd them to your shelf?", dialog.Title,
                    MessageBoxButton.OKCancel) != MessageBoxResult.OK)
                return;
            var added = _main.Discs.AddNew(fresh.Select(r => r.Disc));
            _main.DiscDetails.AddNew(fresh.Select(r => r.Details));
            RefreshDiscs();
            Status.Text = $"Added {added.Count} discs from {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            Status.Text = $"Could not import: {ex.Message}";
        }
    }

    private void PrintQrTag_Click(object sender, RoutedEventArgs e)
    {
        if (((ContextMenu)((MenuItem)sender).Parent).PlacementTarget is not FrameworkElement { DataContext: Disc disc })
            return;
        var album = disc.Name;
        var artist = disc.Group.Artist ?? "";
        var format = FormatName;
        var spinUrl = $"discus://spin?album={Uri.EscapeDataString(album)}&artist={Uri.EscapeDataString(artist)}&format={Uri.EscapeDataString(format)}";
        bool[,] modules;
        try
        {
            modules = QrCode.Encode(spinUrl);
        }
        catch (ArgumentException ex)
        {
            Status.Text = $"Could not make QR tag: {ex.Message}";
            return;
        }

        var invalid = Path.GetInvalidFileNameChars();
        var safeName = new string(album.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray()).Trim();
        if (safeName.Length == 0)
            safeName = "disc";

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save QR shelf tag",
            FileName = $"{safeName}-qr-tag.html",
            Filter = "HTML file|*.html|All files|*.*",
            DefaultExt = ".html",
        };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;

        try
        {
            var html = RenderQrTagHtml(modules, album, artist, format, spinUrl);
            File.WriteAllText(dialog.FileName, html, Encoding.UTF8);
            var fileName = Path.GetFileName(dialog.FileName);
            Status.Text = $"Saved QR tag to {fileName}.";
            var open = MessageBox.Show(this, $"Saved QR tag to {fileName}.\n\nOpen it in your browser now to print?",
                "Print QR tag", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (open == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Status.Text = $"Could not save QR tag: {ex.Message}";
        }
    }

    private static string RenderQrTagHtml(bool[,] modules, string album, string artist, string format, string spinUrl)
    {
        var size = modules.GetLength(0);
        const int quiet = 4;
        var total = size + quiet * 2;
        var path = new StringBuilder();
        for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
                if (modules[r, c])
                    path.Append($"M{c + quiet},{r + quiet}h1v1h-1z");

        var formatLabel = format switch
        {
            "cd" => "CD",
            "tape" => "Cassette",
            _ => "Vinyl Record",
        };
        var eAlbum = WebUtility.HtmlEncode(album);
        var eArtist = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist);
        var eFormat = WebUtility.HtmlEncode(formatLabel);
        var eUrl = WebUtility.HtmlEncode(spinUrl);

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <title>{{eAlbum}} — QR Shelf Tag</title>
            <style>
              @page { margin: 12mm; }
              * { box-sizing: border-box; }
              body {
                margin: 0;
                padding: 24px;
                font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
                background: #f3f1ec;
                color: #1c1a17;
              }
              .card {
                width: 90mm;
                min-height: 50mm;
                padding: 5mm;
                background: #ffffff;
                border: 1px dashed #9b958a;
                border-radius: 3mm;
                display: flex;
                align-items: center;
                gap: 5mm;
                box-shadow: 0 2px 10px rgba(0, 0, 0, 0.08);
              }
              .qr {
                width: 36mm;
                height: 36mm;
                flex: 0 0 36mm;
                background: #ffffff;
              }
              .meta {
                min-width: 0;
                flex: 1;
                display: flex;
                flex-direction: column;
                gap: 2mm;
              }
              .badge {
                display: inline-block;
                align-self: flex-start;
                font-size: 8.5pt;
                font-weight: 700;
                letter-spacing: 0.06em;
                text-transform: uppercase;
                padding: 1mm 2.2mm;
                border: 1px solid #1c1a17;
                border-radius: 1.5mm;
              }
              .album {
                font-size: 13pt;
                font-weight: 700;
                line-height: 1.2;
                word-wrap: break-word;
              }
              .artist {
                font-size: 10pt;
                color: #4f4a42;
                line-height: 1.25;
                word-wrap: break-word;
              }
              .hint {
                margin-top: 1mm;
                font-size: 7.5pt;
                color: #7c756a;
              }
              @media print {
                body { background: none; padding: 0; }
                .card { box-shadow: none; }
              }
            </style>
            </head>
            <body>
              <div class="card" data-uri="{{eUrl}}">
                <svg class="qr" viewBox="0 0 {{total}} {{total}}" xmlns="http://www.w3.org/2000/svg" shape-rendering="crispEdges" role="img" aria-label="QR code to spin {{eAlbum}}">
                  <rect width="{{total}}" height="{{total}}" fill="#ffffff"/>
                  <path d="{{path}}" fill="#000000"/>
                </svg>
                <div class="meta">
                  <span class="badge">{{eFormat}}</span>
                  <div class="album">{{eAlbum}}</div>
                  <div class="artist">{{eArtist}}</div>
                  <div class="hint">Scan with Discus to spin</div>
                </div>
              </div>
            </body>
            </html>
            """;
    }
}
