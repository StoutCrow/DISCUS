using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The rules of one smart playlist. <see cref="Result"/> is set when Save is pressed.</summary>
public partial class SmartWindow : Window
{
    private readonly string _id;

    public SmartPlaylist? Result { get; private set; }

    public SmartWindow(Window owner, SmartPlaylist list)
    {
        InitializeComponent();
        Owner = owner;
        _id = list.Id;
        NameBox.Text = list.Name;
        var rating = Math.Clamp(list.MinRating, 0, 5);
        for (var n = 0; n <= 5; n++)
            RatingPanel.Children.Add(Choice("Rating", n == 0 ? "Any" : $"{n}★", n, n == rating));
        var selectedOrder = Enum.IsDefined(list.Order) ? list.Order : SmartOrder.Shuffled;
        foreach (var (order, label) in new[]
                 {
                     (SmartOrder.Shuffled, "Shuffled"), (SmartOrder.MostPlayed, "Most played"),
                     (SmartOrder.LongestUnplayed, "Longest unplayed"), (SmartOrder.HighestRated, "Highest rated"),
                     (SmartOrder.Artist, "Artist"),
                 })
            OrderPanel.Children.Add(Choice("Order", label, order, order == selectedOrder));
        StarredBox.IsChecked = list.StarredOnly;
        NotPlayedBox.Text = Number(list.NotPlayedMonths);
        WithinBox.Text = Number(list.PlayedWithinMonths);
        MinPlaysBox.Text = Number(list.MinPlays);
        MaxPlaysBox.Text = list.MaxPlays?.ToString() ?? "";
        GenreBox.Text = list.Genre;
        ArtistBox.Text = list.Artist;
        YearFromBox.Text = Number(list.YearFrom);
        YearToBox.Text = Number(list.YearTo);
        LimitBox.Text = Number(list.Limit);
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private RadioButton Choice(string group, string text, object value, bool chosen) => new()
    {
        Content = text, GroupName = group, Tag = value, IsChecked = chosen, Style = (Style)FindResource("Segment"),
        Margin = new Thickness(0, 0, 4, 0),
    };

    private static string Number(int n) => n > 0 ? n.ToString() : "";

    private static object Chosen(Panel panel) => panel.Children.OfType<RadioButton>().First(r => r.IsChecked == true).Tag;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var bad = new List<string>();
        int? Read(TextBox box)
        {
            var text = box.Text.Trim();
            if (text.Length == 0)
                return null;
            if (int.TryParse(text, System.Globalization.NumberStyles.None, null, out var n))
                return n;
            bad.Add(System.Windows.Automation.AutomationProperties.GetName(box));
            return null;
        }

        var list = new SmartPlaylist
        {
            Id = _id,
            Name = NameBox.Text.Trim(),
            MinRating = (int)Chosen(RatingPanel),
            StarredOnly = StarredBox.IsChecked == true,
            NotPlayedMonths = Math.Min(Read(NotPlayedBox) ?? 0, 1200),
            PlayedWithinMonths = Math.Min(Read(WithinBox) ?? 0, 1200),
            MinPlays = Read(MinPlaysBox) ?? 0,
            MaxPlays = Read(MaxPlaysBox),
            Genre = GenreBox.Text.Trim(),
            Artist = ArtistBox.Text.Trim(),
            YearFrom = Read(YearFromBox) ?? 0,
            YearTo = Read(YearToBox) ?? 0,
            Order = (SmartOrder)Chosen(OrderPanel),
            Limit = Read(LimitBox) ?? 0,
        };
        Problem.Text = list.Name.Length == 0 ? "Give the playlist a name."
            : bad.Count > 0 ? $"Use a whole number for: {string.Join(", ", bad)}."
            : list.MaxPlays is { } max && list.MinPlays > max ? "Minimum plays cannot be more than maximum plays."
            : list.YearFrom > 0 && list.YearTo > 0 && list.YearFrom > list.YearTo ? "From year cannot be after to year."
            : "";
        if (Problem.Text.Length > 0)
            return;
        Result = list;
        Close();
    }
}
