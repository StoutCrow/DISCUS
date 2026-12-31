using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// What the person says about the title on the page: rating, status, day and where it was played for how long.
public partial class TitleWindow
{
    /// <summary>One typed play time. <paramref name="was"/> is what was saved, or null for a new one.</summary>
    private sealed class TimeRow(PlaySource? was)
    {
        public PlaySource? Was => was;
        public required TextBox Place, Hours, Minutes;
        public CheckBox? WithSteam;
        public required FrameworkElement Shown;

        public string Name => Place.Text.Trim();

        /// <summary>The time typed, or null when it is not one.</summary>
        public int? Time => Number(Hours, 1_000_000) is { } h && Number(Minutes, 59) is { } m ? h * 60 + m : null;

        private static int? Number(TextBox box, int most) => box.Text.Trim() is not { Length: > 0 } text ? 0
            : int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out var n) && n <= most ? n : null;
    }

    private readonly List<TimeRow> _times = [];
    private TitleWork? _work; // as it was when the page opened; null for a new title
    private int _rating;

    private void ShowNotes(TitleWork? work)
    {
        (_work, _rating) = (work, work?.Rating ?? 0);
        ShowRating();
        RatingPart.Visibility = If(ShelfKind.HasRating(_kind));
        StatusPart.Visibility = TitleWork.Statuses(_kind).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusChoices.Children.Clear();
        foreach (var (word, name) in TitleWork.Statuses(_kind).Prepend(("", "None")))
        {
            var button = new RadioButton { Content = name, Tag = word, GroupName = "TitleStatus", Style = (Style)FindResource("Segment"),
                IsChecked = word == (work?.Status ?? "") }; // none for a status of a newer version, which then stays as it is
            button.Checked += (_, _) => { ShowDay(); ShowAlready(); };
            StatusChoices.Children.Add(button);
        }
        DayBox.Text = work?.Day?.ToString("d", CultureInfo.CurrentCulture) ?? "";
        ShowDay();
        ShowPlace(work);

        _times.Clear();
        Times.Children.Clear();
        TimePart.Visibility = _kind == OwnedTitle.Game ? Visibility.Visible : Visibility.Collapsed;
        if (_kind != OwnedTitle.Game)
            return;
        foreach (var time in work?.Times ?? [])
            if (time.Read)
                Times.Children.Add(new TextBlock { Text = $"{time.Name}: {PlayTime.Text(time.Minutes)}, read from your account", Margin = new Thickness(0, 4, 0, 4) });
            else
                AddTime(time);
        ShowTotal();
    }

    private void ShowRating()
    {
        RatingButton.Content = $"{(_rating > 0 ? TitleWork.Stars(_rating) : "Not rated")} \u25BE";
        AutomationProperties.SetName(RatingButton, _rating > 0 ? $"My rating: {_rating / 2.0:0.#} of 5 stars" : "My rating: not rated");
    }

    private void Rating_Click(object sender, RoutedEventArgs e) => _main.ShowChoices(RatingButton, Enumerable.Range(0, 11).Reverse()
        .Select(n => (n == 0 ? "Not rated" : TitleWork.Stars(n), (Action)(() =>
        {
            _rating = n;
            ShowRating();
            ShowAlready();
        }))).ToList());

    /// <summary>Null when none is chosen: a status this version does not know.</summary>
    private string? PickedStatus => StatusChoices.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag as string;

    private void ShowDay()
    {
        DayPart.Visibility = PickedStatus is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        var word = PickedStatus switch { "planned" => "Since", "started" => "Started on", "finished" => _kind switch { OwnedTitle.Movie => "Watched on", OwnedTitle.BoardGame => "Played on", _ => "Finished on" }, _ => "Stopped on" };
        DayLabel.Text = word;
        AutomationProperties.SetName(DayBox, word);
    }

    private void Today_Click(object sender, RoutedEventArgs e) => DayBox.Text = DateTime.Today.ToString("d", CultureInfo.CurrentCulture);

    private DateOnly? Day => DateOnly.TryParseExact(DayBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        || DateOnly.TryParse(DayBox.Text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out day) ? day : null;

    private void AddTime_Click(object sender, RoutedEventArgs e)
    {
        var row = AddTime(null);
        (row.Name.Length == 0 ? row.Place : row.Hours).Focus();
        ShowTotal();
    }

    private TimeRow AddTime(PlaySource? time)
    {
        TextBox Box(string name, string text, double width, int most)
        {
            var box = new TextBox { Text = text, Width = width, MaxLength = most, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(box, name);
            box.TextChanged += (_, _) => { ShowTotal(); ShowAlready(); };
            return box;
        }
        static TextBlock Word(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 12, 0) };

        // the machine of the game itself, unless that one is there already
        var place = time?.Name ?? (_game is not null ? "" : TypedBox.Text.Trim());
        if (time is null && _times.Any(t => t.Name.Equals(place, StringComparison.CurrentCultureIgnoreCase)))
            place = "";
        var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        var row = new TimeRow(time)
        {
            Place = Box("Where you played it", place, 160, 60),
            Hours = Box("Hours", time is null ? "" : $"{time.Minutes / 60}", 64, 7),
            Minutes = Box("Minutes", time is null ? "" : $"{time.Minutes % 60}", 40, 2),
            Shown = line,
        };
        line.Children.Add(row.Place);
        var choose = new Button { Content = "\u25BE", Style = (Style)FindResource("Btn"), Margin = new Thickness(4, 0, 0, 0) };
        AutomationProperties.SetName(choose, "Choose where you played it");
        choose.Click += (_, _) => _main.ShowChoices(choose, Platforms.Where(p => !_times.Any(t => t.Name.Equals(p, StringComparison.CurrentCultureIgnoreCase)))
            .Select(p => (p, (Action)(() => row.Place.Text = p))).ToList());
        line.Children.Add(choose);
        row.Hours.Margin = new Thickness(12, 0, 0, 0);
        line.Children.Add(row.Hours);
        line.Children.Add(Word("h"));
        line.Children.Add(row.Minutes);
        line.Children.Add(Word("min"));
        var remove = new Button { Content = "Remove", Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 12, 0) };
        line.Children.Add(remove);
        if (_work?.Times.Any(t => t.Read) == true)
        {
            row.WithSteam = new CheckBox { Content = "Includes my Steam time", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 4),
                IsChecked = time?.Includes.Any(IsSteam) == true };
            row.WithSteam.Checked += (_, _) => { ShowTotal(); ShowAlready(); };
            row.WithSteam.Unchecked += (_, _) => { ShowTotal(); ShowAlready(); };
            line.Children.Add(row.WithSteam);
        }
        AutomationProperties.SetName(remove, "Remove this play time");
        remove.Click += (_, _) =>
        {
            _times.Remove(row);
            Times.Children.Remove(line);
            ShowTotal();
            ShowAlready();
        };
        _times.Add(row);
        Times.Children.Add(line);
        return row;
    }

    /// <summary>Accounts and machines hours are often shown on. Steam's come from Steam; any other name can be typed.</summary>
    private static readonly string[] Platforms = ["Xbox", "Epic Games", "PlayStation", "Switch", "GOG", "Battle.net", "EA app", "Ubisoft Connect", "PC"];

    private static bool IsSteam(string name) => name.Trim().Equals("Steam", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> Includes(TimeRow row)
    {
        var before = row.Was?.Includes ?? [];
        return row.WithSteam is null || row.WithSteam.IsChecked == before.Any(IsSteam) ? before
            : row.WithSteam.IsChecked == true ? [.. before, "Steam"] : before.Where(n => !IsSteam(n)).ToList();
    }

    private void ShowTotal()
    {
        var typed = _times.Where(t => t.Name.Length > 0 && t.Time > 0).Select(t => new PlaySource(t.Name, t.Time!.Value, Includes(t))).ToList();
        var all = (_work?.Times.Where(t => t.Read) ?? []).Concat(typed).ToList();
        if (all.Count == 0)
        {
            Total.Text = "No play time yet.";
            return;
        }
        int steam = 0, xbox = 0, epic = 0, manual = 0;
        foreach (var t in all)
        {
            var plain = OwnedTitle.Plain(t.Name);
            if (plain == "steam") steam += t.Minutes;
            else if (plain.Contains("xbox", StringComparison.Ordinal)) xbox += t.Minutes;
            else if (plain.Contains("epic", StringComparison.Ordinal)) epic += t.Minutes;
            else manual += t.Minutes;
        }
        var breakdown = new PlaytimeBreakdown(steam, xbox, epic, manual, PlayTime.Total(all));
        Total.Text = breakdown.SummaryText;
    }

    /// <summary>What is wrong in this part of the page, in words for the person, or null.</summary>
    private string? NotesProblem() =>
        DayPart.Visibility == Visibility.Visible && DayBox.Text.Trim().Length > 0 && Day is null ? $"Write the day like {DateTime.Today:d}, or leave it empty."
        : _times.Any(t => t.Time is null) ? "Hours and minutes are whole numbers, with 59 minutes at most."
        : _times.Any(t => t.Time > 0 && t.Name.Length == 0) ? "Type where you played it, such as Switch or PC."
        : _work?.Times.Any(t => t.Read) == true && _times.Any(t => t.Time > 0 && IsSteam(t.Name)) ? "Your Steam time is read from Steam already. Give this one another name."
        : _times.Where(t => t.Time > 0).GroupBy(t => UnifiedLibrary.Normalize(t.Name)).Any(g => g.Key.Length > 0 && g.Count() > 1) ? "The same place is there twice. Put its time together in one."
        : PlaceProblem();

    /// <summary>Only what was changed on this page, so what another device changed meanwhile stays.</summary>
    private List<TitleNote> ChangedNotes()
    {
        var changed = new List<TitleNote>();
        if (_rating != (_work?.Rating ?? 0))
            changed.Add(TitleNote.Rating(_rating));
        if (ChangedPlace() is { } place)
        {
            changed.Add(place);
            if (place.Removed != true && PickedStatus is "" or "planned" && PickedStatus == (_work?.Status ?? ""))
                changed.Add(TitleNote.Status("started", DateOnly.FromDateTime(DateTime.Today)));
        }
        if (PickedStatus is { } status && !changed.Any(n => n.What == TitleNote.StatusFact))
        {
            var day = status.Length > 0 ? Day : null;
            if (status != (_work?.Status ?? "") || day != _work?.Day)
                changed.Add(TitleNote.Status(status.Length > 0 ? status : null, day));
        }
        var kept = _times.Where(t => t.Time > 0).ToList();
        foreach (var gone in (_work?.Times ?? []).Where(t => !t.Read && !kept.Any(k => TitleNote.Time(k.Name, 0).Fact == TitleNote.Time(t.Name, 0).Fact)))
            changed.Add(TitleNote.Time(gone.Name, 0));
        foreach (var row in kept)
            if (row.Was is not { } was || was.Name != row.Name || was.Minutes != row.Time || !was.Includes.SequenceEqual(Includes(row)))
                changed.Add(TitleNote.Time(row.Name, row.Time!.Value, Includes(row)));
        return changed;
    }
}
