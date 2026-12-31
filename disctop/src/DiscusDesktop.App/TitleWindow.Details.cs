using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// What any kind on a shelf can have: its edition, another title, its genres, where it is kept, its condition, a synopsis and notes
// (docs/owned-discs.md, "Details"). Kept apart so that a page of another kind can use the same fields.
public partial class TitleWindow
{
    /// <summary>Kinds with a story to tell, so with a genre, an edition and a synopsis. Every kind is kept somewhere.</summary>
    internal static bool HasStory(string kind) => kind is OwnedTitle.Movie or OwnedTitle.Game or OwnedTitle.Book or OwnedTitle.BoardGame;

    private void ShowDetails(ShelfKind kind)
    {
        var story = HasStory(kind.Word);
        var disc = kind.Word == OwnedTitle.Disc;
        MovieExtraPart.Visibility = If(kind.Word == OwnedTitle.Movie);
        BookSeriesPart.Visibility = If(kind.Word == OwnedTitle.Book);
        SynopsisPart.Visibility = If(story);
        GenrePart.Visibility = If(story || disc);
        AkaPart.Visibility = If(kind.Word is OwnedTitle.Movie or OwnedTitle.Game or OwnedTitle.Book);
        DevicePart.Visibility = ModelPart.Visibility = If(ShelfKind.IsDevice(kind.Word));
        PlayPart.Visibility = If(kind.Word is OwnedTitle.Game or OwnedTitle.BoardGame);
        LengthPart.Visibility = If(kind.Word == OwnedTitle.BoardGame);
        DiscPart.Visibility = If(disc);
        EditionBox.ToolTip = kind.Word switch
        {
            OwnedTitle.Movie => "Such as Full Screen, Director's Cut or copied", OwnedTitle.Card => "Such as 1st edition or holo", OwnedTitle.Disc => "Which pressing, such as 2011 remaster",
            _ when ShelfKind.IsDevice(kind.Word) => "Such as Slim or a limited edition", _ => "Such as a collector's or second edition",
        };
    }

    /// <summary>Where a new one is kept stays as it was typed for the one before: a shelf is typed in box by box.</summary>
    private void FillDetails(OwnedTitle? title)
    {
        (EditionBox.Text, AkaBox.Text, GenreBox.Text, SynopsisBox.Text) = (title?.Edition ?? "", title?.Aka ?? "", title?.Genre ?? "", title?.Synopsis ?? "");
        (ModelBox.Text, ColorBox.Text, PlatformBox.Text) = (title?.Model ?? "", title?.Color ?? "", title?.Platform ?? "");
        (StorageBox.Text, BatteryBox.Text, WarrantyBox.Text, PairedToBox.Text, IconCategoryBox.Text) =
            (title?.Storage ?? "", title?.Battery ?? "", title?.Warranty ?? "", title?.PairedTo ?? "", title?.IconCategory ?? "");
        (EpisodeProgressBox.Text, CastBox.Text, SpecialFeaturesBox.Text, DiscArtBox.Text) =
            (title?.EpisodeProgress ?? "", title?.Cast ?? "", title?.SpecialFeatures ?? "", title?.DiscArt ?? "");
        (SeriesBox.Text, VolumeBox.Text) = (title?.Series ?? "", title?.Volume ?? "");
        RefreshCreditsChips();
        (PlayersBox.Text, LengthBox.Text) = (title?.Players ?? "", title?.Length ?? "");
        (ConditionBox.Text, NoteBox.Text, _photo) = (title?.Condition ?? "", title?.Note ?? "", title?.Photo);
        if (title is not null || _was is not null)
            KeptBox.Text = title?.Place ?? "";
    }

    /// <summary>The fields as typed; one that is hidden keeps what was saved.</summary>
    private OwnedTitle WithDetails(OwnedTitle title)
    {
        string? Typed(FrameworkElement part, TextBox box, string? was) =>
            part.Visibility == Visibility.Visible ? Words(box) : was;
        return title with
        {
            Edition = Typed(EditionPart, EditionBox, _was?.Edition),
            Aka = Typed(AkaPart, AkaBox, _was?.Aka),
            Genre = Typed(GenrePart, GenreBox, _was?.Genre),
            Synopsis = Typed(SynopsisPart, SynopsisBox, _was?.Synopsis),
            Place = Words(KeptBox),
            Model = Typed(ModelPart, ModelBox, _was?.Model),
            Color = Typed(ModelPart, ColorBox, _was?.Color),
            Platform = Typed(ModelPart, PlatformBox, _was?.Platform),
            Storage = Typed(DevicePart, StorageBox, _was?.Storage),
            Battery = Typed(DevicePart, BatteryBox, _was?.Battery),
            Warranty = Typed(DevicePart, WarrantyBox, _was?.Warranty),
            PairedTo = Typed(DevicePart, PairedToBox, _was?.PairedTo),
            IconCategory = Typed(DevicePart, IconCategoryBox, _was?.IconCategory),
            EpisodeProgress = Typed(MovieExtraPart, EpisodeProgressBox, _was?.EpisodeProgress),
            Cast = Typed(MovieExtraPart, CastBox, _was?.Cast),
            SpecialFeatures = Typed(MovieExtraPart, SpecialFeaturesBox, _was?.SpecialFeatures),
            DiscArt = Typed(MovieExtraPart, DiscArtBox, _was?.DiscArt),
            Series = Typed(BookSeriesPart, SeriesBox, _was?.Series),
            Volume = Typed(BookSeriesPart, VolumeBox, _was?.Volume),
            Players = Typed(PlayPart, PlayersBox, _was?.Players),
            Length = Typed(LengthPart, LengthBox, _was?.Length),
            Condition = Words(ConditionBox),
            Note = Words(NoteBox),
            Photo = _photo,
        };
    }

    /// <summary>What Wikidata says about the one picked, in the fields that are still empty.</summary>
    private async void FillFacts(TitleMatch match)
    {
        var asking = _asking;
        try
        {
            var facts = await TitleLookup.FactsAsync(_http, match.Id, _kind, asking?.Token ?? default);
            if (asking?.IsCancellationRequested == true || _match is not TitleMatch now || now.Id != match.Id)
                return;
            void Fill(FrameworkElement part, TextBox box, string? said)
            {
                if (part.Visibility == Visibility.Visible && box.Text.Trim().Length == 0 && said is not null)
                    box.Text = said;
            }
            Fill(ByPart, ByBox, facts.By);
            Fill(YearBox, YearBox, facts.Year?.ToString());
            Fill(GenrePart, GenreBox, facts.Genre);
            Fill(PlayPart, PlayersBox, facts.Players);
            Fill(LengthPart, LengthBox, facts.Length);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
        {
            // these are extra: they can be typed
        }
    }

    private void GenreChoose_Click(object sender, RoutedEventArgs e)
    {
        var typed = OwnedTitle.Split(GenreBox.Text);
        var genres = _main.Titles.All().Where(t => t.Kind == _kind).SelectMany(t => t.Genres)
            .Where(g => !typed.Contains(g, StringComparer.CurrentCultureIgnoreCase))
            .GroupBy(g => g, StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => g.Key).ToList();
        if (genres.Count == 0)
        {
            Status.Text = "No genres on this shelf yet. Type one, several with commas.";
            return;
        }
        _main.ShowChoices(GenreChoose, genres.Select(g => (g, (Action)(() =>
            GenreBox.Text = typed.Count == 0 ? g : $"{string.Join(", ", typed)}, {g}"))).ToList());
    }

    private void KeptChoose_Click(object sender, RoutedEventArgs e)
    {
        var places = Places(_main.Titles.All().Select(t => t.Place).Concat(_main.DiscDetails.All().Select(d => d.Place)));
        if (places.Count == 0)
        {
            Status.Text = "Nothing has a place yet. Type one, such as a box or shelf.";
            return;
        }
        _main.ShowChoices(KeptChoose, places.Select(p => (p, (Action)(() => KeptBox.Text = p))).ToList());
    }

    private void PairedChoose_Click(object sender, RoutedEventArgs e)
    {
        var devices = _main.Titles.All().Where(t => ShelfKind.IsDevice(t.Kind) && t.Title != TitleBox.Text.Trim())
            .Select(t => t.Title).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (devices.Count == 0)
        {
            Status.Text = "No other devices on your shelf yet.";
            return;
        }
        _main.ShowChoices(PairedChoose, devices.Select(d => (d, (Action)(() => PairedToBox.Text = d))).ToList());
    }

    private void IconCategoryChoose_Click(object sender, RoutedEventArgs e) =>
        _main.ShowChoices(IconCategoryChoose, ShelfIcons.DeviceIconCategories
            .Select(c => (c.Label, (Action)(() => IconCategoryBox.Text = c.Key))).ToList());

    private void RefreshCreditsChips()
    {
        CreditsChips.Children.Clear();
        if (MovieExtraPart.Visibility != Visibility.Visible)
            return;
        var names = OwnedTitle.Split(ByBox.Text).Concat(OwnedTitle.Split(CastBox.Text)).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var person in names)
        {
            var chip = new Button { Content = person, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(8, 2, 8, 2), FontSize = 11.5 };
            chip.SetResourceReference(StyleProperty, "Btn");
            chip.ToolTip = $"Show all albums, discs, and music videos credited to {person}";
            chip.Click += (_, _) => _main.ShowCreditsGraph(person);
            CreditsChips.Children.Add(chip);
        }
    }

    /// <summary>The places things are kept, each once, numbers in order of number: "2" before "10".</summary>
    internal static List<string> Places(IEnumerable<string?> places) => places.OfType<string>()
        .SelectMany(p => p.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Distinct(StringComparer.CurrentCultureIgnoreCase)
        .OrderBy(p => int.TryParse(p, out var n) ? n : int.MaxValue).ThenBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToList();
}
