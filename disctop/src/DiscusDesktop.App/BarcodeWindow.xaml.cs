using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

/// <summary>Adds a disc the user owns by its barcode, or by hand. MusicBrainz is asked only when a barcode is
/// entered.</summary>
public partial class BarcodeWindow : Window
{
    private sealed record Choice(BarcodeMatch Match, OwnedDisc? Mine = null)
    {
        public string Title => Match.Artist.Length > 0 ? $"{Match.Album} \u00b7 {Match.Artist}" : Match.Album;
        public string Detail => Mine is null
            ? string.Join(" \u00b7 ", new[] { Match.Medium ?? "Format not given", Match.Country }.Where(s => s is not null))
            : "In your discs or wish list";
    }

    private readonly MainWindow _main;
    private readonly SongInfoClient _client, _codes; // _codes: every album's barcodes, behind what is being looked up
    private CancellationTokenSource? _asking, _collecting;
    private string? _barcode, _releaseId;      // of the lookup the fields came from
    private (string? Group, string Year) _yearOf; // the last year asked for, so another release of it does not ask again

    internal BarcodeWindow(MainWindow main, HttpClient http)
    {
        InitializeComponent();
        _main = main;
        _client = new SongInfoClient(http);
        _client.Busy = (attempt, of) => Status.Text = _client.Waiting(attempt, of);
        _codes = new SongInfoClient(http) { Background = true };
        Closed += (_, _) =>
        {
            _asking?.Cancel();
            _collecting?.Cancel();
        };
        Loaded += (_, _) => BarcodeBox.Focus();
    }

    private void Barcode_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) // USB scanners end with Enter
            return;
        e.Handled = true;
        LookUp();
    }

    private void LookUp_Click(object sender, RoutedEventArgs e) => LookUp();

    private async void LookUp()
    {
        _asking?.Cancel();
        if (_main.ScanToShelf(BarcodeBox.Text))
        {
            Clear(); // it was a book, or something on another shelf
            return;
        }
        if (SongInfoClient.BarcodeDigits(BarcodeBox.Text) is not { } barcode)
        {
            Status.Text = "A barcode is 6 to 14 digits.";
            return;
        }
        var asking = _asking = new CancellationTokenSource();
        (_barcode, _releaseId) = (barcode, null);
        Matches.Visibility = Visibility.Collapsed;
        Matches.ItemsSource = null;
        ArtistBox.Text = AlbumBox.Text = YearBox.Text = "";
        BarcodeBox.SelectAll(); // the next scan replaces it
        // what is already owned or wished is answered from this PC, network or not
        _main.Discs.Read();
        if (_main.Discs.ByBarcode(barcode) is { Count: > 0 } mine)
        {
            Status.Text = mine.Count == 1 ? "Found in your discs or wish list. Check the format before adding." : "This barcode is on more than one of your albums. Pick yours.";
            Matches.ItemsSource = mine.Select(d => new Choice(new BarcodeMatch("", d.Artist, d.Album, d.Format, null, null, null), d)).ToList();
            Matches.Visibility = Visibility.Visible;
            Matches.SelectedIndex = 0;
            return;
        }
        Status.Text = "Asking MusicBrainz...";
        try
        {
            var (found, _, note) = await _client.FindBarcodeAsync(barcode, asking.Token);
            if (asking.IsCancellationRequested)
                return;
            if (found.Count == 0)
            {
                Status.Text = "MusicBrainz, Deezer and iTunes have no release with this barcode. Fill in the artist and album yourself.";
                ArtistBox.Focus();
                return;
            }
            Status.Text = (note.Length > 0 ? note + " " : "")
                + (found.Count == 1 ? "Found one release. Check it, then add it." : $"Found {found.Count} releases. Pick yours, check it, then add it.");
            Matches.ItemsSource = found.Select(m => new Choice(m)).ToList();
            Matches.Visibility = Visibility.Visible;
            Matches.SelectedIndex = 0;
        }
        catch (OperationCanceledException) when (asking.IsCancellationRequested)
        {
            // another barcode was entered
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            Status.Text = SongInfoClient.Explain(ex) + " Press Look up again in a moment, or fill in the fields yourself.";
        }
    }

    private async void Match_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Matches.SelectedItem is not Choice { Match: var match, Mine: var mine })
            return;
        _releaseId = mine is not null ? mine.ReleaseId : match.ReleaseId.Length > 0 ? match.ReleaseId : null;
        ArtistBox.Text = match.Artist;
        AlbumBox.Text = match.Album;
        YearBox.Text = mine is not null ? mine.Year?.ToString() ?? "" : match.GroupId == _yearOf.Group ? _yearOf.Year : "";
        if (match.Format is { } format)
            Pick(format);
        var asking = _asking;
        if (match.GroupId is not { } group || asking is null || group == _yearOf.Group)
            return;
        try
        {
            var year = await _client.FirstYearAsync(group, asking.Token);
            if (asking.IsCancellationRequested)
                return;
            _yearOf = (group, year?.ToString() ?? "");
            if ((Matches.SelectedItem as Choice)?.Match.GroupId == group && YearBox.Text.Length == 0)
                YearBox.Text = _yearOf.Year;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            // the year is extra: it can be typed
        }
    }

    private void Pick(string format) => Formats.Children.OfType<RadioButton>().First(b => (string)b.Tag == format).IsChecked = true;

    private string Format => (string)Formats.Children.OfType<RadioButton>().First(b => b.IsChecked == true).Tag;

    private void Field_Changed(object sender, TextChangedEventArgs e) => ShowAlready();

    private void Format_Checked(object sender, RoutedEventArgs e) => ShowAlready();

    private void ShowAlready()
    {
        if (_client is null) // still loading the page
            return;
        var (artist, album) = (ArtistBox.Text.Trim(), AlbumBox.Text.Trim());
        var group = new LibraryGroup(GroupKind.Album, "", album, 0, Artist: artist);
        var owned = album.Length > 0 ? _main.Discs.Of(group) : OwnedFormats.None;
        var wanted = album.Length > 0 ? _main.Discs.WantedLookup()(group) : OwnedFormats.None;
        var format = FlagOf(Format);
        SaveButton.IsEnabled = album.Length > 0;
        WishButton.IsEnabled = album.Length > 0 && !owned.HasFlag(format);
        WishButton.Content = wanted.HasFlag(format) ? "Remove from wish list" : "Add to wish list";
        var lines = new List<string>();
        if (owned != OwnedFormats.None)
            lines.Add($"You own it on {Names(owned)}.");
        if (wanted != OwnedFormats.None)
            lines.Add($"On your wish list: {Names(wanted)}.");
        Already.Text = string.Join(" ", lines);
        Already.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        static string Names(OwnedFormats formats) => string.Join(" and ", new[] { (OwnedFormats.Record, "record"), (OwnedFormats.Cd, "CD"), (OwnedFormats.Tape, "tape") }
            .Where(f => formats.HasFlag(f.Item1)).Select(f => f.Item2));
    }

    private static OwnedFormats FlagOf(string format) =>
        format switch { "record" => OwnedFormats.Record, "tape" => OwnedFormats.Tape, _ => OwnedFormats.Cd };

    /// <summary>The disc as the fields have it, or null with the reason shown.</summary>
    private OwnedDisc? Typed()
    {
        var year = int.TryParse(YearBox.Text.Trim(), out var y) && y is > 1800 and < 3000 ? y : (int?)null;
        var typed = BarcodeBox.Text.Trim();
        var barcode = SongInfoClient.BarcodeDigits(typed);
        if (typed.Length > 0 && barcode is null)
        {
            Status.Text = "A barcode is 6 to 14 digits. Correct it or clear it.";
            return null;
        }
        // another number is another pressing, so the release found for the old one goes
        return new OwnedDisc(Format, ArtistBox.Text.Trim(), AlbumBox.Text.Trim(), year, barcode, barcode == _barcode ? _releaseId : null);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Typed() is not { } disc)
            return;
        Change(() => _main.Discs.Add(disc), $"Added {disc.Album}. It is on your Music discs shelf, where Details has its label, tracks, price and more.");
    }

    private void Wish_Click(object sender, RoutedEventArgs e)
    {
        if (Typed() is not { } disc)
            return;
        var group = new LibraryGroup(GroupKind.Album, "", disc.Album, 0, Artist: disc.Artist);
        var wanted = !_main.Discs.WantedLookup()(group).HasFlag(FlagOf(disc.Format));
        Change(() => _main.Discs.Wish(disc, wanted),
            wanted ? $"{disc.Album} is on your wish list." : $"Took {disc.Album} off your wish list.");
    }

    private async void Barcodes_Click(object sender, RoutedEventArgs e)
    {
        var collecting = _collecting = new CancellationTokenSource();
        BarcodesButton.IsEnabled = false;
        var done = 0;
        try
        {
            _main.Discs.Read();
            var albums = _main.Discs.WithoutBarcodes();
            foreach (var disc in albums)
            {
                BarcodesStatus.Text = $"Getting barcodes, {done + 1} of {albums.Count}: {disc.Album}";
                var codes = await _codes.AlbumCodesAsync(disc.Artist, disc.Album, collecting.Token);
                _main.Discs.KeepBarcodes(disc, codes);
                done++;
            }
            BarcodesStatus.Text = albums.Count == 0 ? "Every album you own or want already has them."
                : $"Looked up {(done == 1 ? "1 album" : $"{done} albums")}.";
        }
        catch (OperationCanceledException) when (collecting.IsCancellationRequested)
        {
            // the page was left: what was found is kept, and the rest is asked next time
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            BarcodesStatus.Text = ex is IOException or UnauthorizedAccessException ? $"Could not save: {ex.Message}"
                : $"{SongInfoClient.Explain(ex)} Looked up {done} so far. Press Get barcodes again to go on.";
        }
        BarcodesButton.IsEnabled = true;
    }

    private void Change(Action change, string done)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not save: {ex.Message}";
            return;
        }
        Clear();
        Status.Text = done;
        _main.DiscsChanged();
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Clear();

    private void Clear()
    {
        _asking?.Cancel();
        (_barcode, _releaseId) = (null, null);
        BarcodeBox.Text = ArtistBox.Text = AlbumBox.Text = YearBox.Text = Status.Text = "";
        Matches.ItemsSource = null;
        Matches.Visibility = Visibility.Collapsed;
        ShowAlready();
        BarcodeBox.Focus();
    }
}
