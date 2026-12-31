using System.IO;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Everything lent out, with who has it. Small enough to be built here rather than in XAML.</summary>
internal sealed class LentWindow : Window
{
    private readonly Belongings _notes;
    private readonly StackPanel _rows = new();

    public LentWindow(Belongings notes)
    {
        (_notes, Title) = (notes, "Lent out");
        (Width, ShowInTaskbar) = (720, false);
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");
        FontSize = 13;
        Content = new ScrollViewer { Content = _rows, Margin = new Thickness(24, 12, 24, 16), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        Fill();
    }

    private void Fill(string? problem = null)
    {
        _rows.Children.Clear();
        var loans = _notes.Loans();
        if (problem is not null)
            _rows.Children.Add(Text(problem, quiet: true));
        if (loans.Count == 0)
            _rows.Children.Add(Text("Nothing is lent out. Open something on a shelf and type who has it under Lent to.", quiet: true));
        var today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var loan in loans)
        {
            var back = new Button { Content = "It is back", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            back.SetResourceReference(StyleProperty, "Btn");
            System.Windows.Automation.AutomationProperties.SetName(back, $"{loan.Title} is back");
            back.Click += (_, _) => Returned(loan);
            var since = loan.Date is null ? "" : $" since {TitleWindow.ShownDay(loan.Date)}";
            var due = loan.Due is null ? "" : $" · due {TitleWindow.ShownDay(loan.Due)}{(string.CompareOrdinal(loan.Due, today) < 0 ? " (late)" : "")}";
            var words = new StackPanel();
            words.Children.Add(Text(loan.Artist is { Length: > 0 } ? $"{loan.Title} · {loan.Artist}" : loan.Title));
            words.Children.Add(Text($"{loan.Who}{since}{due}", quiet: true));
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(back, Dock.Right);
            row.Children.Add(back);
            row.Children.Add(words);
            _rows.Children.Add(row);
        }
    }

    private static TextBlock Text(string text, bool quiet = false)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (quiet)
            block.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return block;
    }

    private void Returned(BelongingNote loan)
    {
        try
        {
            _notes.Returned(loan.Thing);
            Fill();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fill($"Could not save: {ex.Message}");
        }
    }
}
