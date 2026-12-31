using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// What differs from one shelf to the next: which fields there are, the ISBN, the place in a book and its audiobook.
public partial class TitleWindow
{
    private AudioBook? _audio; // one from the audiobook folder that is on no shelf: only what is said about it can be changed

    /// <summary>"Add a game..."</summary>
    internal static string AddWords(string kind) => kind == OwnedTitle.Movie ? "Add a movie or show..." : $"Add {AWord(ShelfKind.Of(kind).One)}...";

    /// <summary>"a book", "an item".</summary>
    private static string AWord(string word) => $"{("AEIOU".Contains(word[0]) ? "an" : "a")} {word.ToLowerInvariant()}".Replace("tv show", "show");

    private static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowKind(ShelfKind kind, OwnedTitle? title, bool second)
    {
        var book = kind.Word == OwnedTitle.Book;
        SecondBox.Visibility = If(book || kind.Word == OwnedTitle.Movie);
        (IsFirst.Content, IsSecond.Content) = book ? ("Book", "Comic") : ("Movie", "TV show");
        ((title is null ? second : (book ? title.Comic : title.Tv) == true) ? IsSecond : IsFirst).IsChecked = true;

        var formats = ShelfKind.IsDevice(kind.Word) ? ShelfKind.DeviceFormats : kind.Formats;
        FormatPart.Visibility = If(formats.Count > 0);
        TypedPart.Visibility = If(kind.Formats.Count == 0);
        FormatLabel.Text = kind.FormatLabel;
        TypedLabel.Text = kind.Word == OwnedTitle.Game ? "Machine it is for" : kind.FormatLabel;
        AutomationProperties.SetName(TypedBox, TypedLabel.Text);
        AutomationProperties.SetName(OfferedButton, $"Choose: {TypedLabel.Text}");
        var format = title?.Format ?? LastFormat.GetValueOrDefault(ShelfKind.ShelfOf(kind.Word)) ?? formats.FirstOrDefault().Word ?? "";
        Formats.Children.Clear();
        foreach (var (word, name) in formats)
        {
            var button = new RadioButton { Content = name, Tag = word, GroupName = "TitleFormat", Style = (Style)FindResource("Segment"),
                IsChecked = word == format }; // none for a format of a newer version, which then stays as it is
            button.Checked += (_, _) => ShowAlready();
            Formats.Children.Add(button);
        }
        TypedBox.Text = kind.Formats.Count == 0 ? format : "";
        OfferedButton.Visibility = If(Offered(kind).Count > 0);

        BarcodePart.Visibility = If(kind.Word != OwnedTitle.Card);
        BarcodeLabel.Text = book ? "ISBN, the barcode on the back" : "Barcode";
        AutomationProperties.SetName(BarcodeBox, BarcodeLabel.Text);
        BarcodeLookUp.Visibility = If(book || kind.Word == OwnedTitle.Disc);
        TitleLookUp.Visibility = If(kind.Word is not (OwnedTitle.Card or OwnedTitle.Item));
        TitleLabel.Text = ShelfKind.IsDevice(kind.Word) ? "Name or model" : kind.Word == OwnedTitle.Disc ? "Album" : "Title";
        AutomationProperties.SetName(TitleBox, TitleLabel.Text);
        ByPart.Visibility = If(kind.By is not null);
        ByLabel.Text = kind.By ?? "";
        AutomationProperties.SetName(ByBox, ByLabel.Text);
        PagesPart.Visibility = PlacePart.Visibility = If(book);
        // the page reached is what a book on the shelf is opened for, so there it comes first
        Fieldset.Children.Remove(PlacePart);
        Fieldset.Children.Insert(Fieldset.Children.IndexOf(title is null ? TimePart : OwnedPart), PlacePart);
        PlacePart.Margin = title is null ? new Thickness(0, 16, 0, 0) : new Thickness(0, 0, 0, 16);
        ShowDetails(kind);
        if (_audio is not null)
            PlacePart.Visibility = Visibility.Collapsed; // its place is where it was stopped
        About.Text = book ? "Scan or type the ISBN, or type the title, and press Look up. Only that is sent, to Open Library, which finds the author, year and cover."
            : TitleLookUp.Visibility == Visibility.Visible ? "Type its title and press Add. Look up finds the year, the maker and more on Wikidata and sends only the title. Everything else can stay empty."
            : kind.Word == OwnedTitle.Card ? "Type the card with its set and number, such as Charizard, Base Set 4/102, and press Add."
            : "Name the collection, such as Action figures, then type what is in it, one after the other.";
    }

    /// <summary>For a named collection, those there are.</summary>
    private IReadOnlyList<string> Offered(ShelfKind kind) => kind.Word != OwnedTitle.Item ? kind.Offered
        : _main.Collections();

    private void Offered_Click(object sender, RoutedEventArgs e) => _main.ShowChoices(OfferedButton,
        Offered(ShelfKind.Of(_kind)).Select(m => (m, (Action)(() => TypedBox.Text = m))).ToList());

    private void FocusFirst() => (_kind == OwnedTitle.Item && TypedBox.Text.Length == 0 ? TypedBox : _kind != OwnedTitle.Book ? TitleBox : _was is null ? BarcodeBox : PlaceBox).Focus();

    // ---- the ISBN ----

    /// <summary>As if it was scanned here.</summary>
    internal void LookUpIsbn(string isbn)
    {
        Fields(null);
        FillLending(null);
        ShowNotes(null); // a rating meant for the one before
        ShowPicture();
        BarcodeBox.Text = isbn;
        LookUp(isbn);
    }

    private void Barcode_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) // a scanner sends it after the digits
            return;
        e.Handled = true;
        if (_kind is OwnedTitle.Book or OwnedTitle.Disc)
            LookUpTyped();
    }

    private void BarcodeLookUp_Click(object sender, RoutedEventArgs e) => LookUpTyped();

    private void LookUpTyped()
    {
        if (_kind == OwnedTitle.Disc)
            LookUpDisc(BarcodeBox.Text);
        else if (BookLookup.Isbn(BarcodeBox.Text) is { } isbn)
            LookUp(isbn);
        else
        {
            _asking?.Cancel();
            LookUpStatus.Text = "That is not an ISBN. A single comic issue has none: type its title.";
        }
    }

    private void OpenLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (!MainWindow.OpenInBrowser(BookLookup.Api))
            Status.Text = "Your browser did not open.";
    }

    private void Fill(BookMatch book)
    {
        _match = book;
        (TitleBox.Text, ByBox.Text, YearBox.Text) = (book.Title, book.By, $"{book.Year}");
        PagesBox.Text = $"{book.Pages}";
    }

    // ---- the fields only some have ----

    private static int? Number(TextBox box) => int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    private static bool Wrong(TextBox box) => box.Text.Trim().Length > 0 && Number(box) is null;

    /// <summary>What is wrong in those fields, in words for the person, or null.</summary>
    private string? ExtraProblem() => OwnedPart.Visibility != Visibility.Visible ? null
        : PagesPart.Visibility == Visibility.Visible && Wrong(PagesBox) ? "Pages is a whole number, or empty."
        : Wrong(CountBox) ? "How many you have is a whole number, or empty for one."
        : null;

    private OwnedTitle WithExtras(OwnedTitle title)
    {
        var by = ByBox.Text.Trim();
        title = WithDetails(title) with { By = ByPart.Visibility == Visibility.Visible ? by.Length > 0 ? by : null : _was?.By };
        if (BarcodePart.Visibility == Visibility.Visible)
        {
            var digits = BookLookup.Isbn(BarcodeBox.Text) ?? new string(BarcodeBox.Text.Where(char.IsAsciiDigit).ToArray());
            title = title with { Barcode = digits.Length > 0 ? digits : null };
        }
        title = title with { Count = Number(CountBox) is > 1 and var n ? n : null };
        if (title.Kind != OwnedTitle.Book)
            return title;
        // the cover is of the book picked, or the one it was saved with, while that is still its title
        bool Same(string name) => OwnedTitle.Plain(name) == OwnedTitle.Plain(title.Title);
        return title with
        {
            Comic = IsSecond.IsChecked == true ? true : null,
            Pages = Number(PagesBox),
            Cover = _match is BookMatch book ? Same(book.Title) ? book.Cover : null : _was is { } was && Same(was.Title) ? was.Cover : null,
        };
    }

    private static string? Words(TextBox box) => box.Text.Trim() is { Length: > 0 } words ? words : null;

    // ---- the place in it ----

    private void ShowPlace(TitleWork? work)
    {
        var read = work?.Read;
        (read?.InPercent == true ? InPercent : InPages).IsChecked = true;
        PlaceBox.Text = $"{read?.Value}";
        BookProgressBar.Visibility = If(read?.Percent is > 0);
        BookProgressBar.Value = read?.Percent ?? 0;
        var audio = _audio ?? (work?.Kind == OwnedTitle.Book ? _main.AudioOf(work) : null);
        ListenPart.Visibility = If(audio is not null);
        if (audio is null)
            return;
        var at = (int)_main.PlaceIn(audio);
        ListenButton.Content = at >= 60 ? "Continue listening" : "Listen";
        ListenText.Text = string.Join(" \u00B7 ", new[]
        {
            audio.By, at >= 60 ? $"{PlayTime.Text(at / 60)} of {PlayTime.Text((int)audio.Seconds / 60)}" : PlayTime.Text((int)audio.Seconds / 60),
            audio.Chapters.Count > 1 ? $"{audio.Chapters.Count} chapters" : null,
        }.Where(s => !string.IsNullOrEmpty(s)));
    }

    private void Listen_Click(object sender, RoutedEventArgs e)
    {
        if ((_audio ?? (_work is { } work ? _main.AudioOf(work) : null)) is { } audio)
            _main.PlayBook(audio);
    }

    private string? PlaceProblem() => PlacePart.Visibility != Visibility.Visible ? null
        : Wrong(PlaceBox) ? "How far you are is a whole number, or empty."
        : InPercent.IsChecked == true ? Number(PlaceBox) > 100 ? "A book ends at 100 percent." : null
        : Number(PlaceBox) > Number(PagesBox) ? "That is past the last page." : null;

    /// <summary>The new place in the book, or null while it is as it was.</summary>
    private TitleNote? ChangedPlace()
    {
        if (PlacePart.Visibility != Visibility.Visible)
            return null;
        var (was, at, percent) = (_work?.Read, Number(PlaceBox) ?? 0, InPercent.IsChecked == true);
        if (at == (was?.Value ?? 0) && (at == 0 || percent == was!.InPercent && (percent || was.Of == Number(PagesBox))))
            return null;
        return percent ? TitleNote.Percent(at) : TitleNote.Page(at, Number(PagesBox));
    }
}