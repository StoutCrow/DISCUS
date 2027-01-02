using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Adds something the user owns besides music, and changes one already there, with what is said about it. Wikidata or Open
/// Library is asked only when Look up is pressed or an ISBN is scanned. What only some kinds have is in TitleWindow.Shelves.cs.</summary>
public partial class TitleWindow : Window
{
    // the last one used, as a shelf is usually typed in format by format; kept while Disctop runs
    private static readonly Dictionary<string, string> LastFormat = [];

    private readonly MainWindow _main;
    private readonly HttpClient _http;
    private CancellationTokenSource? _asking;
    private string _kind = "";
    private OwnedTitle? _was;        // the one being changed
    private SteamGame? _game;        // or the Steam game, of which only what is said about it can be changed
    private object? _match;          // the TitleMatch or BookMatch picked from the list

    internal TitleWindow(MainWindow main, HttpClient http)
    {
        InitializeComponent();
        (_main, _http) = (main, http);
        VideoPart.Playable += VideoPart_Playable;
        Closed += (_, _) => _asking?.Cancel();
        Loaded += (_, _) => FocusFirst();
    }

    /// <summary>Ready to add one of this kind, or, with <paramref name="title"/>, to change or take that one away. What was
    /// typed before for a new one of the same kind is kept.</summary>
    internal void Open(string kind, OwnedTitle? title, SteamGame? game = null, bool second = false, AudioBook? audio = null, string? collection = null)
    {
        if (title is null && game is null && audio is null && _was is null && _game is null && _audio is null && _kind == kind)
        {
            TypedBox.Text = collection ?? TypedBox.Text;
            return;
        }
        _kind = ""; // nothing is checked until every field is filled
        (_was, _game, _audio) = (title, game, audio);
        if (kind != OwnedTitle.Disc)
            (_disc, _detail, _cover) = (null, null, null);
        var owned = game is null && audio is null; // else only what is said about it can be changed
        Title = game?.Title ?? audio?.Title ?? (title is null ? kind == OwnedTitle.Movie ? "Add movie or show" : AddWords(kind).TrimEnd('.')
            : title.Title);
        OwnedPart.Visibility = owned ? Visibility.Visible : Visibility.Collapsed;
        StoreButton.Visibility = game is null ? Visibility.Collapsed : Visibility.Visible;
        About.Visibility = title is null && owned ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.Content = title is null && owned ? "Add" : "Save changes";
        RemoveButton.Visibility = title is null ? Visibility.Collapsed : Visibility.Visible;
        Fields(title);
        ShowKind(ShelfKind.Of(kind), title, second);
        TypedBox.Text = collection ?? TypedBox.Text;
        FillLending(title);
        _kind = kind;
        var shelf = _main.TitleBook();
        ShowNotes(title is not null ? shelf.Of(title) : game is not null ? shelf.Of(game) : audio is not null ? shelf.Of(audio) : null);
        Status.Text = "";
        ShowAlready();
        ShowVideo();
        ShowPicture();
        PlayOwnButton.Visibility = If(_disc is not null);
        GetButton.Visibility = If(_disc is not null && _missing && AddOns.GetMusic is not null);
    }

    private void Fields(OwnedTitle? title)
    {
        _asking?.Cancel();
        _match = null;
        Matches.ItemsSource = null;
        Matches.Visibility = Visibility.Collapsed;
        LookUpStatus.Text = "";
        LibraryCredit.Visibility = Visibility.Collapsed;
        (TitleBox.Text, YearBox.Text) = (title?.Title ?? "", $"{title?.Year}");
        (BarcodeBox.Text, ByBox.Text, PagesBox.Text, CountBox.Text) = (title?.Barcode ?? "", title?.By ?? "", $"{title?.Pages}", $"{title?.Count}");
        FillDetails(title);
    }

    private void Title_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        if (TitleLookUp.Visibility == Visibility.Visible)
            LookUp();
    }

    private void LookUp_Click(object sender, RoutedEventArgs e) => LookUp();

    private void LookUp()
    {
        if (_kind == OwnedTitle.Disc)
            LookUpDisc(null);
        else
            LookUp(TitleBox.Text.Trim());
    }

    private async void LookUp(string name)
    {
        _asking?.Cancel();
        if (name.Length == 0)
        {
            LookUpStatus.Text = "Type a title first.";
            return;
        }
        var asking = _asking = new CancellationTokenSource();
        Matches.ItemsSource = null;
        Matches.Visibility = Visibility.Collapsed;
        var books = _kind == OwnedTitle.Book;
        var who = books ? "Open Library" : "Wikidata";
        LookUpStatus.Text = $"Asking {who}...";
        try
        {
            IReadOnlyList<object> found = books ? await BookLookup.FindAsync(_http, name, asking.Token) : await TitleLookup.FindAsync(_http, ShelfKind.ShelfOf(_kind), name, asking.Token);
            if (asking.IsCancellationRequested)
                return;
            LibraryCredit.Visibility = books && found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Matches.ItemsSource = found;
            if (books && BookLookup.Isbn(name) is not null)
            {
                LookUpStatus.Text = found.Count == 0 ? "Open Library does not know this ISBN. Type the title yourself." : "";
                if (found.Count == 1)
                {
                    Matches.SelectedIndex = 0;
                    return;
                }
            }
            else
                LookUpStatus.Text = found.Count == 0 ? $"{who} has nothing by that name. You can add it as you typed it." : "Pick yours to fill in the rest.";
            Matches.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (asking.IsCancellationRequested)
        {
            // another title was asked for, or the page closed
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            LookUpStatus.Text = $"{who} could not be reached. You can type the rest yourself.";
        }
    }

    private void Match_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Matches.SelectedItem is BookMatch book)
            Fill(book);
        if (Matches.SelectedItem is DiscChoice disc)
            Fill(disc);
        if (Matches.SelectedItem is not TitleMatch match)
            return;
        _match = match;
        TitleBox.Text = match.Title;
        YearBox.Text = match.Year?.ToString() ?? "";
        if (_kind == OwnedTitle.Movie)
            (match.Tv ? IsSecond : IsFirst).IsChecked = true;
        FillFacts(match);
    }

    private void Second_Changed(object sender, RoutedEventArgs e) => ShowAlready();

    private void Store_Click(object sender, RoutedEventArgs e)
    {
        if (_game is not null && !MainWindow.OpenInBrowser(_game.Store))
            Status.Text = "Your browser did not open.";
    }

    private void Field_Changed(object sender, TextChangedEventArgs e) => ShowAlready();

    /// <summary>The title as the fields have it, or null while something needed is missing or wrong.</summary>
    private OwnedTitle? Typed()
    {
        var title = TitleBox.Text.Trim();
        var format = TypedPart.Visibility == Visibility.Visible ? TypedBox.Text.Trim()
            : Formats.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag as string ?? _was?.Format ?? "";
        if (title.Length == 0 || format.Length == 0 || YearBox.Text.Trim().Length > 0 && Year is null || ExtraProblem() is not null)
            return null;
        // its Wikidata number holds only while title and year are those picked, or those it was saved with: a remake has another
        bool Same(string name, int? year) => name == title && (year is null || year == Year);
        var item = _match is TitleMatch match ? Same(match.Title, match.Year) ? match.Id : null
            : _was is not null && Same(_was.Title, _was.Year) ? _was.Wikidata : null;
        return WithExtras(new OwnedTitle(ShelfKind.KindFor(_kind, format, _was), format, title, Year, _was?.Barcode, item, Tv: _kind == OwnedTitle.Movie && IsSecond.IsChecked == true ? true : null));
    }

    private int? Year => int.TryParse(YearBox.Text.Trim(), out var year) && year is > 1800 and < 3000 ? year : null;

    private void ShowAlready()
    {
        if (_main is null || _kind.Length == 0)
            return; // still being made ready
        LoanDays.Visibility = If(LentToBox.Text.Trim().Length > 0);
        var problem = NotesProblem() ?? ExtraProblem() ?? LendingProblem();
        if (_game is not null || _audio is not null)
        {
            SaveButton.IsEnabled = problem is null;
            Status.Text = problem ?? "";
            return;
        }
        var typed = Typed();
        SaveButton.IsEnabled = typed is not null && problem is null;
        if (problem is not null)
            Status.Text = problem;
        else if (typed is not null && Taken(typed))
            Status.Text = _was is null ? "You already have this one." : "You already have this one. Saving keeps one.";
        else if (YearBox.Text.Trim().Length > 0 && Year is null)
            Status.Text = "The year is four digits, or empty.";
        else if (TitleBox.Text.Length > 0)
            Status.Text = ""; // but what was just added stays said while the next one is not started
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var notes = ChangedNotes();
        if (_game is not null || _audio is not null)
        {
            var shelf = _main.TitleBook();
            if (Changed(() => _main.Notes.Set(_audio is { } audio ? shelf.Of(audio) : shelf.Of(_game!), notes)))
                Close();
            return;
        }
        if (Typed() is not { } title || !Changed(() => Save(title, notes)))
            return;
        LastFormat[ShelfKind.ShelfOf(title.Kind)] = title.Format;
        if (_was is not null)
        {
            Close();
            return;
        }
        Fields(null);
        FillLending(null);
        ShowNotes(null);
        ShowPicture();
        Status.Text = $"Added {title.Title}. It is {(title.Kind == OwnedTitle.Item ? $"in {title.Format}" : $"on your {ShelfKind.Of(title.Kind).Shelf} shelf")}.";
        FocusFirst();
    }

    /// <summary>Another one on the shelf has these names already.</summary>
    private bool Taken(OwnedTitle typed) => _disc is { } disc
        ? DiscKey(typed) != DiscDetail.KeyOf(disc.Format, disc.Artist, disc.Album) && _main.Discs.Find(typed.Format, typed.By, typed.Title) is not null
        : typed.Key != _was?.Key && _main.Titles.Has(typed);

    private void Save(OwnedTitle title, List<TitleNote> notes)
    {
        if (_disc is not null)
        {
            SaveDisc(title);
            return;
        }
        var video = _was is { Kind: OwnedTitle.Movie } ? _main.VideoOf(_was) : null; // while the shelf still has the old title
        if (_was is { } was)
        {
            _main.Titles.Correct(was, title);
            _main.MoveBelongings(Belonging.Of(was), Belonging.Of(title));
        }
        else
            _main.Titles.Add(title);
        SaveLending(Belonging.Of(title));
        var shelf = _main.TitleBook();
        if (_work is { } work && work.Key != shelf.Of(title).Key)
        {
            _main.Notes.Move(work, shelf.Of(title), shelf);
            shelf = _main.TitleBook();
        }
        _main.Notes.Set(shelf.Of(title), notes);
        if (video is not null)
            _main.MoveVideo(video, title);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_was is { } was && Changed(() =>
        {
            if (_disc is { } disc)
                _main.Discs.Remove(disc);
            else
                _main.Titles.Remove(was);
        }))
        {
            Shatter(was);
            Close();
        }
    }

    // a disc, record or tape taken off the shelf breaks in front of you; books, devices and downloads just go
    private void Shatter(OwnedTitle was)
    {
        var format = (_disc?.Format ?? was.Format).ToLowerInvariant();
        if (_disc is null && was.Kind is not (OwnedTitle.Movie or OwnedTitle.Game))
            return;
        var kind = format.Contains("cassette") || format.Contains("tape") || format == "vhs" ? "tape"
            : format.Contains("vinyl") ? "record"
            : format.Contains("digital") || format.Contains("cartridge") ? null
            : "disc";
        if (kind is not null && _main.Content is FrameworkElement over)
            Moments.Break(over, _main.MiniArtSource(_main.Photos.PathOf(was.Photo)), kind);
    }

    private bool Changed(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not save: {ex.Message}";
            return false;
        }
        if (_disc is not null)
            _main.DiscsChanged();
        else
            _main.TitlesChanged();
        return true;
    }
}
