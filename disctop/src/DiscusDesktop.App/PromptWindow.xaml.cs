using System.Windows;
using System.Windows.Input;

namespace DiscusDesktop.App;

/// <summary>A small themed question: a name to type, or a yes/no (when <c>initial</c> is null).</summary>
public partial class PromptWindow : Window
{
    private readonly bool _asksName;

    private PromptWindow(Window owner, string title, string message, string? initial, string ok)
    {
        InitializeComponent();
        Owner = owner.IsVisible ? owner : Application.Current.MainWindow;
        Title = title;
        Message.Text = message;
        OkButton.Content = ok;
        _asksName = initial is not null;
        Input.Visibility = _asksName ? Visibility.Visible : Visibility.Collapsed;
        Input.Text = initial ?? "";
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) =>
        {
            if (_asksName)
            {
                Input.Focus();
                Input.SelectAll();
            }
            else
                OkButton.Focus();
        };
    }

    public string Value => Input.Text.Trim();

    /// <summary>Asks for a name; null when cancelled or left empty.</summary>
    public static string? AskName(Window owner, string title, string message, string initial, string ok)
    {
        var w = new PromptWindow(owner, title, message, initial, ok);
        return w.ShowDialog() == true && w.Value.Length > 0 ? w.Value : null;
    }

    /// <summary>As <see cref="AskName"/>, but an empty answer is an answer: null only when cancelled.</summary>
    public static string? AskText(Window owner, string title, string message, string initial, string ok)
    {
        var w = new PromptWindow(owner, title, message, initial, ok);
        return w.ShowDialog() == true ? w.Value : null;
    }

    public static bool Confirm(Window owner, string title, string message, string ok) =>
        new PromptWindow(owner, title, message, null, ok).ShowDialog() == true;

    public static void Tell(Window owner, string title, string message)
    {
        var w = new PromptWindow(owner, title, message, null, "OK");
        w.CancelButton.Visibility = Visibility.Collapsed;
        w.CancelButton.IsCancel = false;
        w.OkButton.IsCancel = true; // Esc closes it too
        w.ShowDialog();
    }

    /// <summary>A yes/no before files are removed. Not a MessageBox: that takes a bare "y" as Yes, so a key typed for another
    /// window can answer it. Here No has the focus and Enter, Yes has no key of its own and starts switched off for a moment.</summary>
    public static bool ConfirmRemoval(Window owner, string title, string message, string yes)
    {
        var w = new PromptWindow(owner, title, message, null, yes);
        w.OkButton.IsDefault = false;
        w.OkButton.IsEnabled = false;
        w.CancelButton.Content = "No";
        w.CancelButton.IsDefault = true;
        w.Loaded += async (_, _) =>
        {
            w.CancelButton.Focus(); // after the constructor's handler, which focuses Yes
            await Task.Delay(1000);
            w.OkButton.IsEnabled = true;
        };
        return w.ShowDialog() == true;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            DialogResult = true;
        }
    }
}
