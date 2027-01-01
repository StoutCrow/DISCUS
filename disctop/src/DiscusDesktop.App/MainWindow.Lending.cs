using System.IO;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Loans, prices paid and the insurance list (docs/owned-discs.md, "Lending and prices").
public partial class MainWindow
{
    private Belongings? _belongings;

    internal Belongings Belongings => _belongings ??= new Belongings(App.SettingsDir, App.Settings.HistoryFolder);

    internal void ShowLent()
    {
        Belongings.Read(); // the phone may have noted some
        ShowPage(new LentWindow(Belongings));
    }

    /// <summary>A disc, title or collection was corrected: its loan and price follow. Never fails the correction itself.</summary>
    internal void MoveBelongings(Belonging from, Belonging to)
    {
        try
        {
            Belongings.Read(); // or a loan the phone noted would be left under the old name
            Belongings.Move(from, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PromptWindow.Tell(this, "Lending and price", $"The loan and price of {to.Title} could not be moved to its new name: {ex.Message}");
        }
    }

    /// <summary>Asks where to save the list and writes it. Returns what to say, or null when it was cancelled.</summary>
    internal string? SaveInsuranceList()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save insurance list",
            Filter = "Web page (*.html)|*.html",
            FileName = $"Insurance list {DateTime.Today:yyyy-MM-dd}.html",
        };
        if (dialog.ShowDialog(this.Shown()) != true)
            return null;
        try
        {
            Discs.Read();
            Titles.Read();
            Belongings.Read();
            File.WriteAllText(dialog.FileName, InsuranceList.Html(Discs.All(), Titles.All(), Belongings, DateTime.Now));
            return $"Saved {Path.GetFileName(dialog.FileName)}. Open it to read or print it.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not save the list: {ex.Message}";
        }
    }
}
