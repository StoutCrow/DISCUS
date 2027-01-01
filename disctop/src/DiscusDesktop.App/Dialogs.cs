using System.Windows;
using System.Windows.Interop;

namespace DiscusDesktop.App;

internal static class Dialogs
{
    /// <summary>The window to hang a dialog on. A page is a window that is never shown itself, and a file dialog refuses
    /// such an owner, so the main window stands in for it.</summary>
    public static Window Shown(this Window window) =>
        new WindowInteropHelper(window).Handle != IntPtr.Zero ? window : Application.Current.MainWindow;
}