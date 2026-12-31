using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DiscusDesktop.App;

// The now-playing column (the song, the queue and the lyrics) sits in the window's own third column, so it can be next to
// Home, a shelf or a tool page as well as the library. It used to live inside the library's grid, where any page covered
// it and the bar's Queue button only switched a tab nobody could see.
public partial class MainWindow
{
    /// <summary>Opened over a page with the bar's Queue or Lyrics button; a page starts without it, so it keeps its room.</summary>
    private bool _paneOnPage;

    /// <summary>Beside the library, as last chosen; beside a page or a shelf only when asked for there.</summary>
    private bool InLibrary => _shownPage is null && !OnShelf;

    private bool NowPaneWanted => InLibrary ? App.Settings.QueuePaneOpen : _paneOnPage;

    private void ApplyNowPane()
    {
        if (NowPane is null || BarQueueButton is null || BarLyricsButton is null)
            return; // the window is still being built
        var wasVisible = NowPane.Visibility == Visibility.Visible;
        NowPane.Visibility = _full ? Visibility.Hidden : NowPaneWanted ? Visibility.Visible : Visibility.Collapsed;
        var open = NowPane.Visibility == Visibility.Visible;
        if (!wasVisible && open && Motion.ShouldAnimate(this, requireActive: true))
            Motion.Enter(NowPane, fromX: 18, fromY: 0, ms: 200, quintic: true);
        else if (!open)
            Motion.ClearEnter(NowPane);
        ShowMode(BarQueueButton, open && QueueTab.IsChecked == true, open && QueueTab.IsChecked == true ? "Hide queue" : "Show queue");
        ShowMode(BarLyricsButton, open && LyricsTab.IsChecked == true, open && LyricsTab.IsChecked == true ? "Hide lyrics" : "Show lyrics");
    }

    /// <summary>Beside the library the choice is kept; beside a page it lasts until the page is left.</summary>
    private void SetNowPane(bool open)
    {
        if (InLibrary)
        {
            App.Settings.QueuePaneOpen = open;
            SavePlayModes();
        }
        else
            _paneOnPage = open;
        ApplyNowPane();
    }

    /// <summary>Ctrl+L: the lyrics, in the full player when it is open, else in the column, which it opens if needed.</summary>
    private void ShowLyricsKey()
    {
        LyricsTab.IsChecked = true;
        if (!_full && !NowPaneWanted)
            SetNowPane(true);
    }

    /// <summary>The Queue and Lyrics buttons: open the column on that view, or close it when that view is already showing.</summary>
    private void ToggleNowPane(System.Windows.Controls.RadioButton tab)
    {
        CloseFullPlayer(animate: false);
        if (NowPane.Visibility == Visibility.Visible && tab.IsChecked == true)
        {
            SetNowPane(false);
            return;
        }
        tab.IsChecked = true;
        SetNowPane(true);
        if (tab == QueueTab && _playback.Index >= 0 && _playback.Index < _playback.Queue.Count)
            QueueList.ScrollIntoView(_playback.Queue[_playback.Index]);
    }
}
