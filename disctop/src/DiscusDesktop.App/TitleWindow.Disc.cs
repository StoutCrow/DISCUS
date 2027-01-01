using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.App;

// A record, CD or tape on the same page as everything else. Its line stays in the "discs-" file and what is known about it goes in
// "disc-details-" (docs/owned-discs.md). MusicBrainz is asked only when Look up is pressed.
public partial class TitleWindow
{
    private sealed record DiscChoice(BarcodeMatch Match)
    {
        public string Title => Match.Artist.Length > 0 ? $"{Match.Album} \u00b7 {Match.Artist}" : Match.Album;
        public string? About => Match.About;
    }

    private OwnedDisc? _disc;
    private DiscDetail? _detail;
    private Core.Track? _cover;
    private SongInfoClient? _music;
    private (string? Id, string? Barcode) _release; // the pressing known, and the barcode it was known by

    private bool _missing;

    private void PlayOwn_Click(object sender, RoutedEventArgs e)
    {
        if (_disc is { } d)
            _main.PlayRealDisc(d.Format, new LibraryGroup(GroupKind.Album, d.Key, d.Album, 0, null, d.Artist, Year: d.Year ?? 0), _missing);
    }

    private void Get_Click(object sender, RoutedEventArgs e)
    {
        if (_disc is { } d)
            AddOns.GetMusic?.FindAlbum(d.Artist, d.Album);
    }

    /// <param name="cover">A song of the album in the library, for its cover.</param>
    /// <param name="missing">The album is not in the library.</param>
    internal void OpenDisc(OwnedDisc disc, Core.Track? cover, bool missing)
    {
        _missing = missing;
        _main.DiscDetails.Read();
        var d = _main.DiscDetails.Of(disc);
        (_disc, _detail, _cover, _release) = (disc, d, cover, (disc.ReleaseId, disc.Barcode));
        Open(OwnedTitle.Disc, new OwnedTitle(OwnedTitle.Disc, disc.Format, disc.Album, disc.Year, disc.Barcode, By: disc.Artist.Length > 0 ? disc.Artist : null,
            Count: d?.Count, Condition: d?.Condition, Edition: d?.Edition, Genre: d?.Genre, Place: d?.Place, Note: d?.Note, Photo: d?.Photo));
        (LabelBox.Text, CatalogBox.Text, TracksBox.Text) = (d?.Label ?? "", d?.Catalog ?? "", string.Join(Environment.NewLine, d?.Tracks ?? []));
        (ProducerBox.Text, MasteringEngineerBox.Text, MixingEngineerBox.Text, CoverArtistBox.Text) =
            (d?.Producer ?? "", d?.MasteringEngineer ?? "", d?.MixingEngineer ?? "", d?.CoverArtist ?? "");
        (PhotographerBox.Text, StudioBox.Text, PressingPlantBox.Text, MatrixRunoutBox.Text, ReleaseNotesBox.Text) =
            (d?.Photographer ?? "", d?.Studio ?? "", d?.PressingPlant ?? "", d?.MatrixRunout ?? "", d?.ReleaseNotes ?? "");
        _bookletPages = d?.BookletPages?.Where(ShelfPhotos.IsName).ToList() ?? [];
        _runoutPhoto = d?.RunoutPhoto;
        RefreshDiscCreditsChips();
        RefreshBookletPages();
        ShowRunoutPhoto();
    }

    private static string DiscKey(OwnedTitle t) => DiscDetail.KeyOf(t.Format, t.By, t.Title);

    private void SaveDisc(OwnedTitle t)
    {
        var was = _disc!;
        // another number is another pressing, so the release known for the old one goes
        var now = was with { Format = t.Format, Artist = t.By ?? "", Album = t.Title, Year = t.Year, Barcode = t.Barcode, ReleaseId = t.Barcode == _release.Barcode ? _release.Id : null };
        if (now != was)
        {
            _main.Discs.Correct(was, now);
            _main.MoveBelongings(Belonging.Of(was), Belonging.Of(now));
        }
        var tracks = TracksBox.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _main.DiscDetails.Set(was, now, (_detail ?? new DiscDetail("", "", "")) with
        {
            Label = Words(LabelBox), Catalog = Words(CatalogBox), Edition = t.Edition, Genre = t.Genre, Condition = t.Condition, Place = t.Place, Note = t.Note,
            Count = t.Count, Photo = t.Photo, Tracks = tracks.Length > 0 ? tracks : null,
            Producer = Words(ProducerBox),
            MasteringEngineer = Words(MasteringEngineerBox),
            MixingEngineer = Words(MixingEngineerBox),
            CoverArtist = Words(CoverArtistBox),
            Photographer = Words(PhotographerBox),
            Studio = Words(StudioBox),
            PressingPlant = Words(PressingPlantBox),
            MatrixRunout = Words(MatrixRunoutBox),
            RunoutPhoto = _runoutPhoto,
            ReleaseNotes = Words(ReleaseNotesBox),
            BookletPages = _bookletPages.Count > 0 ? _bookletPages.ToList() : null,
        });
        SaveLending(Belonging.Of(now));
    }

    private void DiscCredit_Changed(object sender, TextChangedEventArgs e)
    {
        RefreshDiscCreditsChips();
        Field_Changed(sender, e);
    }

    private void RefreshDiscCreditsChips()
    {
        DiscCreditsChips.Children.Clear();
        if (DiscPart.Visibility != Visibility.Visible)
            return;

        var fields = new (string Role, string Text)[]
        {
            ("Producer", ProducerBox.Text),
            ("Mastering", MasteringEngineerBox.Text),
            ("Mixing", MixingEngineerBox.Text),
            ("Cover Art", CoverArtistBox.Text),
            ("Photography", PhotographerBox.Text),
            ("Studio", StudioBox.Text),
            ("Pressing", PressingPlantBox.Text),
            ("Label", LabelBox.Text),
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (role, text) in fields)
        {
            foreach (var person in ExtendedCredits.SplitNames(text))
            {
                if (!seen.Add($"{role}|{person}"))
                    continue;
                var chip = new Button
                {
                    Content = $"{role}: {person}",
                    Margin = new Thickness(0, 0, 6, 4),
                    Padding = new Thickness(8, 2, 8, 2),
                    FontSize = 11.5,
                    ToolTip = $"Show all albums, discs, and music videos credited to {person}",
                };
                chip.SetResourceReference(StyleProperty, "Btn");
                chip.Click += (_, _) => _main.ShowCreditsGraph(person);
                DiscCreditsChips.Children.Add(chip);
            }
        }
    }

    /// <param name="barcode">What is in the barcode field, or null to ask by artist and album.</param>
    private async void LookUpDisc(string? barcode)
    {
        _asking?.Cancel();
        var digits = barcode is null ? null : SongInfoClient.BarcodeDigits(barcode);
        var (artist, album) = (ByBox.Text.Trim(), TitleBox.Text.Trim());
        if (barcode is not null && digits is null || barcode is null && album.Length == 0)
        {
            LookUpStatus.Text = barcode is null ? "Type the album first." : "A barcode is 6 to 14 digits.";
            return;
        }
        var asking = _asking = new CancellationTokenSource();
        Matches.ItemsSource = null;
        Matches.Visibility = Visibility.Collapsed;
        LookUpStatus.Text = "Asking MusicBrainz...";
        _music ??= new SongInfoClient(_http);
        _music.Busy = (attempt, of) => LookUpStatus.Text = _music.Waiting(attempt, of);
        try
        {
            var format = Formats.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag as string ?? _disc!.Format;
            var found = digits is not null ? await _music.BarcodeAsync(digits, asking.Token) : await _music.ReleasesAsync(artist, album, format, asking.Token);
            if (asking.IsCancellationRequested)
                return;
            Matches.ItemsSource = found.Select(m => new DiscChoice(m)).ToList();
            Matches.Visibility = If(found.Count > 0);
            LookUpStatus.Text = found.Count > 0 ? "Pick yours to fill in its label, tracks and what else is still empty."
                : digits is not null ? "MusicBrainz has no release with this barcode. Try Look up beside the album." : "MusicBrainz has no release by these names.";
        }
        catch (OperationCanceledException) when (asking.IsCancellationRequested)
        {
            // something else was asked for, or the page closed
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            LookUpStatus.Text = SongInfoClient.Explain(ex) + " Try again in a moment, or type the rest yourself.";
        }
    }

    private async void Fill(DiscChoice choice)
    {
        if (_asking is not { } asking || _music is null)
            return;
        try
        {
            if (await _music.ReleaseAsync(choice.Match.ReleaseId, asking.Token) is not { } release || asking.IsCancellationRequested || Matches.SelectedItem != choice)
                return;
            static void Put(TextBox box, string? said)
            {
                if (box.Text.Trim().Length == 0 && said is not null)
                    box.Text = said;
            }
            Put(LabelBox, release.Label);
            Put(CatalogBox, release.Catalog);
            Put(EditionBox, release.Edition);
            Put(BarcodeBox, release.Barcode);
            Put(TracksBox, release.Tracks.Count > 0 ? string.Join(Environment.NewLine, release.Tracks) : null);
            var typed = new string(BarcodeBox.Text.Where(char.IsAsciiDigit).ToArray());
            _release = (choice.Match.ReleaseId, typed.Length > 0 ? typed : null);
            LookUpStatus.Text = "Filled in what was empty. Check it, then save.";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!asking.IsCancellationRequested)
                LookUpStatus.Text = SongInfoClient.Explain(ex) + " You can type the rest yourself.";
        }
    }
}
