using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>History: what was listened to and when, how the collection grew and what was paid for it, and what happened day by
/// day, with what happened on today's date in other years.</summary>
public partial class StatsWindow : Window
{
    private readonly MainWindow _main;
    private readonly PlayHistory _history;
    private string _view = "Listening";
    private int _days = 30;
    private bool _ready;

    // one thing that came onto the shelves
    private sealed record Added(DateTime At, string Name, string Shelf, Belonging Thing);

    internal StatsWindow(MainWindow owner, PlayHistory history)
    {
        (_main, _history) = (owner, history);
        InitializeComponent();
        Owner = owner;
        _history.Refresh();
        Source.Text = string.IsNullOrWhiteSpace(App.Settings.HistoryFolder)
            ? "Counted on this PC only. Choose a shared folder in Settings to add plays from your phone."
            : "Counted on this PC and on devices that write to your shared folder.";
        var area = SystemParameters.WorkArea;
        Height = Math.Min(Height, area.Height * 0.92);
        MinHeight = Math.Min(MinHeight, Height);
        Month.IsChecked = true;
        ListeningPick.IsChecked = true;
        _ready = true;
        Fill();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
    }

    private void Year_Click(object sender, RoutedEventArgs e) => _main.ShowYear();

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        _view = (string)((RadioButton)sender).Tag;
        Fill();
    }

    private void Period_Checked(object sender, RoutedEventArgs e)
    {
        _days = int.Parse((string)((RadioButton)sender).Tag);
        Fill();
    }

    private void Fill()
    {
        if (!_ready)
            return;
        PeriodBox.Visibility = _view == "Listening" ? Visibility.Visible : Visibility.Collapsed;
        Body.Children.Clear();
        Scroller.ScrollToTop();
        if (_view == "Listening")
            Listening();
        else if (_view == "Collection")
            Collection();
        else
            Days();
    }

    // ---- listening ----

    private void Listening()
    {
        var since = _days == 0 ? DateTime.MinValue : DateTime.Now.AddDays(-_days);
        var s = _history.Summarize(since);
        Body.Children.Add(Big(s.Plays == 0 ? "Nothing played in this time yet." : $"{s.Plays} {Word(s.Plays)}, {Spent(s.Time)}"));

        var all = _history.Since(DateTime.MinValue);
        if (all.Count == 0)
            return;
        Body.Children.Add(Head("Listening calendar"));
        Calendar(all);
        var inPeriod = all.Where(p => p.At >= since).ToList();
        if (inPeriod.Count == 0)
            return;
        Body.Children.Add(Head("Listening clock"));
        Clock(inPeriod);
        Body.Children.Add(Head("Most played songs"));
        foreach (var c in s.Songs)
            Body.Children.Add(Row(string.IsNullOrWhiteSpace(c.Last.Song.Artist) ? c.Last.Song.Title : $"{c.Last.Song.Title} \u00B7 {c.Last.Song.Artist}", $"{c.Plays} {Word(c.Plays)}"));
        Body.Children.Add(Head("Most played artists"));
        foreach (var a in s.Artists)
            Body.Children.Add(Row(a.Name, $"{a.Plays} {Word(a.Plays)}"));
    }

    // a year of days, one square each, darker the more was played; click one to see what it was
    private void Calendar(IReadOnlyList<PlayHistory.Play> plays)
    {
        var days = plays.GroupBy(p => p.At.Date).ToDictionary(g => g.Key, g => g.ToList());
        var today = DateTime.Today;
        var first = today.AddDays(-52 * 7 - (int)today.DayOfWeek);
        var most = Math.Max(1, days.Where(d => d.Key >= first).Select(d => d.Value.Count).DefaultIfEmpty(1).Max());
        var map = new Canvas { Width = 53 * 12, Height = 7 * 12 + 16 };
        var chosen = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var month = 0;
        for (var day = first; day <= today; day = day.AddDays(1))
        {
            var week = (day - first).Days / 7;
            var count = days.TryGetValue(day, out var list) ? list.Count : 0;
            var square = new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2 };
            square.SetResourceReference(Shape.FillProperty, count == 0 ? "DividerBrush" : "AccentBrush");
            square.Opacity = count == 0 ? 0.7 : 0.25 + 0.75 * Math.Sqrt(count / (double)most);
            square.ToolTip = $"{day:d}: {count} {Word(count)}";
            var on = day;
            square.MouseLeftButtonUp += (_, _) =>
            {
                chosen.Children.Clear();
                chosen.Children.Add(Quiet(count == 0 ? $"{on:D}: nothing played." : $"{on:D}: {count} {Word(count)}"));
                foreach (var g in (list ?? []).GroupBy(p => (p.Song.Title, p.Song.Artist)).OrderByDescending(g => g.Count()).Take(8))
                    chosen.Children.Add(Row($"{g.Key.Title} \u00B7 {g.Key.Artist}", $"{g.Count()} {Word(g.Count())}"));
            };
            Canvas.SetLeft(square, week * 12);
            Canvas.SetTop(square, 16 + (int)day.DayOfWeek * 12);
            map.Children.Add(square);
            if (day.Day <= 7 && day.Month != month && week < 51)
            {
                month = day.Month;
                var name = Quiet(day.ToString("MMM", CultureInfo.CurrentCulture));
                name.FontSize = 10.5;
                Canvas.SetLeft(name, week * 12);
                map.Children.Add(name);
            }
        }
        Body.Children.Add(new Viewbox { Child = map, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 700 });
        Body.Children.Add(chosen);
    }

    // twenty-four hours round a dial, midnight at the top: the longer the wedge, the more was played then
    private void Clock(IReadOnlyList<PlayHistory.Play> plays)
    {
        var hours = new int[24];
        foreach (var p in plays)
            hours[p.At.Hour]++;
        var most = hours.Max();
        var dial = new Canvas { Width = 330, Height = 270 };
        Point At(double hour, double out_) => new(165 + Math.Sin(hour / 24 * Math.PI * 2) * out_, 135 - Math.Cos(hour / 24 * Math.PI * 2) * out_);
        foreach (var ring in new[] { 38.0, 105 })
        {
            var circle = new Ellipse { Width = ring * 2, Height = ring * 2, StrokeThickness = 1 };
            circle.SetResourceReference(Shape.StrokeProperty, "DividerBrush");
            Canvas.SetLeft(circle, 165 - ring);
            Canvas.SetTop(circle, 135 - ring);
            dial.Children.Add(circle);
        }
        for (var hour = 0; hour < 24; hour++)
        {
            if (hours[hour] == 0)
                continue;
            var reach = 38 + 67 * Math.Sqrt(hours[hour] / (double)most);
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(At(hour + 0.08, 38), true, true);
                g.LineTo(At(hour + 0.08, reach), true, false);
                g.ArcTo(At(hour + 0.92, reach), new Size(reach, reach), 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(At(hour + 0.92, 38), true, false);
                g.ArcTo(At(hour + 0.08, 38), new Size(38, 38), 0, false, SweepDirection.Counterclockwise, true, false);
            }
            var wedge = new System.Windows.Shapes.Path { Data = shape, ToolTip = $"{Hour(hour)} to {Hour((hour + 1) % 24)}: {hours[hour]} {Word(hours[hour])}" };
            wedge.SetResourceReference(Shape.FillProperty, "AccentBrush");
            dial.Children.Add(wedge);
        }
        foreach (var hour in new[] { 0, 6, 12, 18 })
        {
            var mark = Quiet(Hour(hour));
            mark.Width = 70;
            mark.TextAlignment = TextAlignment.Center;
            var at = At(hour, hour % 12 == 0 ? 120 : 142);
            Canvas.SetLeft(mark, at.X - 35);
            Canvas.SetTop(mark, at.Y - 9);
            dial.Children.Add(mark);
        }
        var peak = Array.IndexOf(hours, most);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dial);
        var said = Quiet($"You listen most between {Hour(peak)} and {Hour((peak + 1) % 24)}.");
        said.VerticalAlignment = VerticalAlignment.Center;
        said.Margin = new Thickness(18, 0, 0, 0);
        said.MaxWidth = 220;
        said.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(said);
        Body.Children.Add(row);
    }

    private static string Hour(int hour) => DateTime.Today.AddHours(hour).ToString("t", CultureInfo.CurrentCulture);

    // ---- the collection ----

    private List<Added> Shelf()
    {
        static DateTime When(long stamp) => (stamp > 100_000_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(stamp) : DateTimeOffset.FromUnixTimeSeconds(stamp)).LocalDateTime;
        return _main.Discs.All()
            .Select(d => new Added(When(d.AddedAt), string.IsNullOrWhiteSpace(d.Artist) ? d.Album : $"{d.Album} \u00B7 {d.Artist}",
                d.Format switch { "cd" => "CDs", "tape" => "Tapes", _ => "Records" }, Belonging.Of(d)))
            .Concat(_main.Titles.All().Select(t => new Added(When(t.AddedAt), t.Title,
                t.Kind == OwnedTitle.Item ? t.Format : ShelfKind.Of(t.Kind).Shelf, Belonging.Of(t))))
            .ToList();
    }

    private void Collection()
    {
        _main.Belongings.Read();
        var shelf = Shelf();
        Body.Children.Add(Big(shelf.Count == 0 ? "Nothing on the shelves yet." : $"{shelf.Count} {(shelf.Count == 1 ? "thing" : "things")} on the shelves"));
        if (shelf.Count == 0)
            return;

        var dated = shelf.Where(a => a.At.Year > 1971).OrderBy(a => a.At).ToList();
        if (dated.Count > 0)
        {
            Body.Children.Add(Head("Shelf growth"));
            Chart(dated.Select((a, i) => (a.At, (double)(i + 1), $"{a.At:d}: {a.Name}")).ToList(), n => $"{n:0}");
        }

        // what was paid, in the currency used most
        var paid = shelf.Select(a => (a.Name, Note: _main.Belongings.Find(a.Thing, BelongingNote.Paid)))
            .Where(x => x.Note?.Money is not null).ToList();
        Body.Children.Add(Head("What you paid, over time"));
        if (paid.Count == 0)
            Body.Children.Add(Quiet("No prices yet. Add one with \"Details...\" on anything you own."));
        else
        {
            var currency = paid.GroupBy(x => x.Note!.Currency).OrderByDescending(g => g.Count()).First().Key;
            var running = 0.0;
            var points = paid.Where(x => x.Note!.Currency == currency)
                .Select(x => (At: DateTime.TryParseExact(x.Note!.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateTime?)null,
                    Money: (double)x.Note!.Money!.Value, x.Name))
                .OrderBy(x => x.At ?? DateTime.MinValue).ToList();
            var line = new List<(DateTime At, double Value, string Tip)>();
            foreach (var x in points)
            {
                running += x.Money;
                if (x.At is { } at)
                    line.Add((at, running, $"{at:d}: {x.Name}, {x.Money:0.00} {currency}"));
            }
            Body.Children.Add(Quiet($"{running:0.00} {currency} on {points.Count} of {shelf.Count} things"
                + (points.Count < paid.Count ? $"; {paid.Count - points.Count} in other currencies are left out" : "")));
            if (line.Count > 0)
                Chart(line, n => $"{n:0}");
        }

        Body.Children.Add(Head("By shelf"));
        var most = shelf.GroupBy(a => a.Shelf, StringComparer.OrdinalIgnoreCase).Max(g => g.Count());
        foreach (var g in shelf.GroupBy(a => a.Shelf, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()))
        {
            var bar = new Rectangle { Height = 8, Width = 300.0 * g.Count() / most, RadiusX = 3, RadiusY = 3, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            bar.SetResourceReference(Shape.FillProperty, "AccentBrush");
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var name = new TextBlock { Text = g.Key, Width = 130, TextTrimming = TextTrimming.CharacterEllipsis };
            row.Children.Add(name);
            var count = Quiet($"{g.Count()}");
            count.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
            row.Children.Add(bar);
            Body.Children.Add(row);
        }
    }

    // a running total as a stepped line, from the first day to today
    private void Chart(IReadOnlyList<(DateTime At, double Value, string Tip)> points, Func<double, string> label)
    {
        const double wide = 640, tall = 150;
        var from = points[0].At;
        var span = Math.Max(1, (DateTime.Now - from).TotalDays);
        var top = Math.Max(1, points[^1].Value);
        Point At(DateTime day, double value) => new((day - from).TotalDays / span * wide, tall - value / top * (tall - 12));
        var canvas = new Canvas { Width = wide + 60, Height = tall + 22 };
        var line = new PointCollection();
        var last = 0.0;
        foreach (var (day, value, _) in points)
        {
            line.Add(At(day, last));
            line.Add(At(day, value));
            last = value;
        }
        line.Add(At(DateTime.Now, last));
        var under = new Polygon { Points = [.. line.Append(new Point(wide, tall)).Append(new Point(line[0].X, tall))], Opacity = 0.18 };
        under.SetResourceReference(Shape.FillProperty, "AccentBrush");
        var path = new Polyline { Points = line, StrokeThickness = 2 };
        path.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        canvas.Children.Add(under);
        canvas.Children.Add(path);
        foreach (var (day, value, tip) in points.Count > 200 ? [] : points)
        {
            var dot = new Ellipse { Width = 7, Height = 7, ToolTip = tip };
            dot.SetResourceReference(Shape.FillProperty, "AccentBrush");
            var at = At(day, value);
            Canvas.SetLeft(dot, at.X - 3.5);
            Canvas.SetTop(dot, at.Y - 3.5);
            canvas.Children.Add(dot);
        }
        void Put(string text, double x, double y)
        {
            var words = Quiet(text);
            words.FontSize = 11;
            Canvas.SetLeft(words, x);
            Canvas.SetTop(words, y);
            canvas.Children.Add(words);
        }
        Put(label(last), wide + 8, At(from, last).Y - 8);
        Put($"{from:d}", 0, tall + 4);
        Put("Today", wide - 30, tall + 4);
        Body.Children.Add(new Viewbox { Child = canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
    }

    // ---- day by day ----

    private void Days()
    {
        _main.Belongings.Read();
        var shelf = Shelf();
        var plays = _history.Since(DateTime.MinValue).GroupBy(p => p.At.Date).ToDictionary(g => g.Key, g => g.ToList());
        var events = _main.Diary.Events()
            .Select(e => (Day: DateTime.TryParseExact(e.Info.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateTime?)null, Event: e))
            .Where(x => x.Day is not null)
            .ToLookup(x => x.Day!.Value, x => x.Event);
        var added = shelf.ToLookup(a => a.At.Date);
        var all = plays.Keys.Concat(added.Select(g => g.Key)).Concat(events.Select(g => g.Key)).Distinct()
            .Where(d => d.Year > 1971 && d <= DateTime.Today).OrderDescending().ToList();

        var today = DateTime.Today;
        var before = all.Where(d => d.Month == today.Month && d.Day == today.Day && d.Year < today.Year).ToList();
        Body.Children.Add(Big("On this day"));
        if (before.Count == 0)
            Body.Children.Add(Quiet($"Nothing on {today.ToString("M", CultureInfo.CurrentCulture)} in earlier years yet."));
        foreach (var day in before)
            Day(day, $"{today.Year - day.Year} {(today.Year - day.Year == 1 ? "year" : "years")} ago, {day.Year}");

        Body.Children.Add(Head("The last weeks"));
        if (all.Count == 0)
            Body.Children.Add(Quiet("Nothing yet."));
        foreach (var day in all.Take(45))
            Day(day, day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday" : day.ToString("D", CultureInfo.CurrentCulture));

        void Day(DateTime day, string heading)
        {
            var title = new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2) };
            Body.Children.Add(title);
            foreach (var e in events[day])
                Body.Children.Add(Row($"\u266A  {e.Name}{(string.IsNullOrWhiteSpace(e.Info.Venue) ? "" : $" at {e.Info.Venue}")}", "Event"));
            var came = added[day].ToList();
            foreach (var a in came.Take(6))
                Body.Children.Add(Row($"+  {a.Name}", a.Shelf));
            if (came.Count > 6)
                Body.Children.Add(Quiet($"and {came.Count - 6} more added"));
            if (plays.TryGetValue(day, out var list))
            {
                var best = list.GroupBy(p => (p.Song.Title, p.Song.Artist)).MaxBy(g => g.Count())!.Key;
                Body.Children.Add(Row($"\u25B6  {best.Title} \u00B7 {best.Artist}", $"{list.Count} {Word(list.Count)} that day"));
            }
        }
    }

    // ---- pieces ----

    private static string Word(int plays) => plays == 1 ? "play" : "plays";

    private static string Spent(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes} min" : "under a minute";

    private static TextBlock Big(string text) => new() { Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 22, 0, 8) };

    private static TextBlock Quiet(string text)
    {
        var words = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        words.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return words;
    }

    private static DockPanel Row(string name, string at)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var count = Quiet(at);
        count.Margin = new Thickness(12, 0, 0, 0);
        System.Windows.Documents.Typography.SetNumeralAlignment(count, FontNumeralAlignment.Tabular);
        DockPanel.SetDock(count, Dock.Right);
        row.Children.Add(count);
        row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        return row;
    }
}
