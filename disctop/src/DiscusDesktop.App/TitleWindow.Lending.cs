using System.Globalization;
using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Who has the thing on the page, and what was paid for it. Saved with the rest of the page.
public partial class TitleWindow
{
    private string _lendingWas = "";
    private bool _lentOut;

    private string LendingTyped => string.Join("\n", LentToBox.Text, LentOnBox.Text, DueBox.Text, AmountBox.Text, CurrencyBox.Text, BoughtBox.Text);

    private void FillLending(OwnedTitle? title)
    {
        var thing = _disc is { } disc ? Belonging.Of(disc) : title is null ? null : Belonging.Of(title);
        if (thing is not null)
            _main.Belongings.Read(); // the phone may have noted some
        var loan = thing is null ? null : _main.Belongings.Find(thing, BelongingNote.Loan);
        var paid = thing is null ? null : _main.Belongings.Find(thing, BelongingNote.Paid);
        (LentToBox.Text, LentOnBox.Text, DueBox.Text) = (loan?.Who ?? "", ShownDay(loan?.Date), ShownDay(loan?.Due));
        (AmountBox.Text, BoughtBox.Text) = (paid?.Money?.ToString("0.00##", CultureInfo.CurrentCulture) ?? "", ShownDay(paid?.Date));
        CurrencyBox.Text = paid?.Currency ?? RegionInfo.CurrentRegion.ISOCurrencySymbol;
        PaidLabel.Text = title?.Count > 1 ? $"What you paid for all {title.Count}" : "What you paid";
        _lentOut = loan is not null;
        ReturnedButton.Visibility = If(_lentOut);
        _lendingWas = LendingTyped;
    }

    /// <summary>A saved day as the person writes one.</summary>
    internal static string ShownDay(string? day) =>
        DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("d", CultureInfo.CurrentCulture) : day ?? "";

    /// <summary>False when it is no day; empty is fine.</summary>
    private static bool IsDay(string text, out DateOnly? day)
    {
        day = null;
        if (text.Trim().Length == 0)
            return true;
        if (!DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            && !DateOnly.TryParse(text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out d))
            return false;
        day = d;
        return true;
    }

    private decimal? Amount => decimal.TryParse(AmountBox.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var n) && n >= 0 ? n : null;

    /// <summary>What is wrong in this part, in words for the person, or null.</summary>
    private string? LendingProblem() => OwnedPart.Visibility != Visibility.Visible || LendingTyped == _lendingWas ? null
        : !IsDay(LentOnBox.Text, out _) || !IsDay(DueBox.Text, out _) || !IsDay(BoughtBox.Text, out _) ? $"Write a day like {DateTime.Today:d}, or leave it empty."
        : AmountBox.Text.Trim().Length > 0 && Amount is null ? "What you paid is a number, or empty."
        : Amount is null && BoughtBox.Text.Trim().Length > 0 ? "Type what you paid, or clear the day you bought it."
        : Amount is not null && (CurrencyBox.Text.Trim().Length != 3 || !CurrencyBox.Text.Trim().All(char.IsAsciiLetter)) ? "The currency is three letters, such as USD."
        : null;

    private void Returned_Click(object sender, RoutedEventArgs e)
    {
        (LentToBox.Text, LentOnBox.Text, DueBox.Text) = ("", "", "");
        ReturnedButton.Visibility = Visibility.Collapsed;
        Status.Text = "Save changes to note that it is back.";
    }

    /// <summary>Only when something here was typed, so a loan noted on the phone meanwhile stays.</summary>
    private void SaveLending(Belonging thing)
    {
        if (LendingTyped == _lendingWas || !IsDay(LentOnBox.Text, out var lent) || !IsDay(DueBox.Text, out var due) || !IsDay(BoughtBox.Text, out var bought))
            return;
        var lending = LentToBox.Text.Trim().Length > 0;
        // a new loan with no day given was made today
        _main.Belongings.Set(thing, LentToBox.Text, lending ? lent ?? (_lentOut ? null : DateOnly.FromDateTime(DateTime.Today)) : null, lending ? due : null,
            Amount, CurrencyBox.Text, bought);
        _lendingWas = LendingTyped;
    }
}
