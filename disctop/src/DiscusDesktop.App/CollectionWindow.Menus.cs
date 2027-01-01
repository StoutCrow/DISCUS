using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DiscusDesktop.App;

// "Display" and "Actions": what is not used all the time, so the shelf has the room.
public partial class CollectionWindow
{
    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        var (popup, panel) = sender == DisplayButton ? (DisplayPopup, DisplayPanel) : (ActionsPopup, ActionsPanel);
        popup.IsOpen = true;
        Dispatcher.BeginInvoke(() => panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Menu_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        var popup = (System.Windows.Controls.Primitives.Popup)sender;
        popup.IsOpen = false;
        (popup == DisplayPopup ? DisplayButton : ActionsButton).Focus();
        e.Handled = true;
    }

    // the button's own work is done by now
    private void Action_Click(object sender, RoutedEventArgs e) => CloseMenus();

    /// <summary>An action was picked: the menu is in the way of what it opens.</summary>
    private void CloseMenus() => DisplayPopup.IsOpen = ActionsPopup.IsOpen = false;
}