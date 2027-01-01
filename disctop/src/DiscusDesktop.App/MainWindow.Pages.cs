using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace DiscusDesktop.App;

/// <summary>Settings and the tools show as pages of the main window. Each is still its own Window object, which is never shown:
/// its content moves into PageLayer and the object keeps the code behind it. So a page left for another keeps its unsaved work
/// and its running downloads, and its Close() (which Closing may cancel) takes it away.</summary>
public partial class MainWindow
{
    private sealed record Page(Window Source, FrameworkElement Root, FrameworkElement Body, Button Back)
    {
        public bool FromHome { get; set; }
        /// <summary>What had the focus when the page was opened, to give it back on the way out.</summary>
        public IInputElement? Opener { get; set; }
    }

    private readonly List<Page> _pages = [];
    private Page? _shownPage;

    /// <summary>These hold nothing that could be lost, so leaving them closes them.</summary>
    private static bool Passing(Window w) => w is VideoWindow or LentWindow or TruckWindow or AutoDjWindow or MixtapeWindow or SettingsWindow or StatsWindow or YearWindow or HomeWindow or CollectionStatsWindow or DiaryWindow { Unsaved: false };

    /// <summary>These have a button of their own in the sidebar, so they need no entry under Open.</summary>
    private static bool InSidebar(Window w) => IsGetMusic(w) || w is MetadataWindow or TruckWindow or AutoDjWindow or MixtapeWindow or SettingsWindow or StatsWindow or YearWindow or HomeWindow or TransitionWindow or StudioWindow or CleanupWindow or LyricsPassWindow or AccountsWindow or BarcodeWindow or CollectionStatsWindow or DiaryWindow { Unsaved: false };

    internal void ShowPage(Window window)
    {
        var page = _pages.Find(p => p.Source == window);
        var fresh = page is null;
        page ??= AddPage(window);
        CloseFind(restore: false);
        CloseFullPlayer(animate: false);
        var switched = _shownPage != page;
        if (switched)
        {
            page.FromHome = _shownPage?.Source is HomeWindow;
            // from one page to another, the way out still leads to what opened the first
            page.Opener = PageLayer.IsKeyboardFocusWithin && _shownPage is { Source: not HomeWindow } from ? from.Opener : Keyboard.FocusedElement;
            LeavePage();
            _shownPage = page;
        }
        ApplyPages();
        if (switched)
            Motion.Enter(page.Root, fromX: 0, fromY: 10, ms: 190, quintic: true);
        if (fresh)
            window.RaiseEvent(new RoutedEventArgs(LoadedEvent, window)); // a window that is never shown does not load by itself
        Dispatcher.BeginInvoke(() =>
        {
            if (_shownPage == page && window is not HomeWindow && !page.Body.IsKeyboardFocusWithin)
                page.Body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Back to the library; the page left stays as it was, unless it holds nothing.</summary>
    internal void HidePage()
    {
        if (_shownPage is null)
            return;
        var opener = _shownPage.Opener;
        LeavePage();
        ApplyPages();
        Motion.Enter(PageContent, fromX: 0, fromY: 8, ms: 170, quintic: true);
        GiveBackFocus(opener);
    }

    private void GiveBackFocus(IInputElement? opener) => Dispatcher.BeginInvoke(() =>
    {
        // only if it went nowhere: a way out that chose something else keeps it
        if (opener is FrameworkElement { IsVisible: true } to && (Keyboard.FocusedElement is null or MainWindow || Keyboard.FocusedElement is UIElement { IsVisible: false }))
            to.Focus();
    }, System.Windows.Threading.DispatcherPriority.Input);

    private void LeavePage()
    {
        if (_shownPage is not { } left)
            return;
        _shownPage = null;
        _paneOnPage = false; // the next page starts with its full room
        if (Passing(left.Source))
            left.Source.Close();
        else if (left.Source is TransitionWindow transition)
            transition.StopPreview();
        else if (left.Source is StudioWindow studio)
            studio.Rest(); // its Play button is out of sight now
    }

    private Page AddPage(Window window)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var body = new ContentControl
        {
            Content = content, Focusable = false, Resources = window.Resources,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        NameScope.SetNameScope(body, NameScope.GetNameScope(window));
        if (window.DataContext is not null)
            body.DataContext = window.DataContext;
        // as wide as the window was made for, so a form does not stretch across a large screen, and starting where the title does;
        // the studio takes it all, and Home is a grid like the library
        FrameworkElement framed = body;
        if (window.Width < 1000 && window is not HomeWindow)
        {
            var frame = new Grid(); // the first column takes all there is, up to its width; the second only what is over
            frame.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = Math.Max(window.Width, 720) });
            frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.0001, GridUnitType.Star) });
            frame.Children.Add(body);
            framed = frame;
        }

        var back = new Button { Style = (Style)FindResource("Btn"), Margin = new Thickness(0) };
        back.Click += (_, _) => PageBack(window);
        var close = new Button { Content = "Close", Style = (Style)FindResource("Btn"), Margin = new Thickness(0) };
        AutomationProperties.SetName(close, "Close page");
        close.Click += (_, _) => window.Close();
        var title = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 16, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Title)) { Source = window });
        var header = new DockPanel { Margin = new Thickness(24, 12, 24, 4) }; // pages keep 24 px at their edges
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(back);
        header.Children.Add(close);
        if (window is HomeWindow)
            back.Visibility = Visibility.Collapsed; // Home is where you start
        if (Passing(window))
            close.Visibility = Visibility.Collapsed; // nothing to lose there: Library is the way out
        if (window is HomeWindow)
            title.Margin = new Thickness(0, 0, 16, 0); // no back button in front of it
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);

        var root = new DockPanel();
        root.Children.Add(header);
        // a window that sized itself to its content scrolls when the page is lower than that
        root.Children.Add(window.SizeToContent == SizeToContent.Height
            ? new ScrollViewer { Content = framed, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }
            : framed);

        var page = new Page(window, root, body, back);
        if (window is CleanupWindow or LyricsPassWindow) // the header has the one Close
            foreach (var button in Buttons(content).Where(b => b.IsCancel))
                button.Visibility = Visibility.Collapsed;
        // what the window itself used to do for its content: its key handlers, and Cancel buttons that had no code
        body.PreviewKeyDown += (_, e) =>
        {
            var key = new KeyEventArgs(e.KeyboardDevice, e.InputSource, e.Timestamp, e.Key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.RaiseEvent(key);
            e.Handled = key.Handled;
        };
        body.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is Button { IsCancel: true } && _pages.Contains(page))
                window.Close();
        }));
        window.Closed += (_, _) =>
        {
            _pages.Remove(page);
            PageLayer.Children.Remove(page.Root);
            var shown = _shownPage == page;
            if (shown)
                _shownPage = null;
            ApplyPages();
            if (shown)
                GiveBackFocus(page.Opener);
        };
        _pages.Add(page);
        PageLayer.Children.Add(root);
        return page;
    }

    private static IEnumerable<Button> Buttons(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is Button button)
                yield return button;
            foreach (var inner in Buttons(child))
                yield return inner;
        }
    }

    /// <summary>Esc goes back from any page that had no use of its own for it, wherever the focus is.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape && _shownPage is { Source: not HomeWindow } page)
        {
            PageBack(page.Source);
            e.Handled = true;
        }
    }

    private void PageBack(Window window)
    {
        if (window is SettingsWindow { InTopic: true } settings)
            settings.ShowTopic(null);
        else if (window is DiaryWindow { InEvent: true } diary)
            diary.ShowList();
        else if (window is VideoWindow { FromDetails: true } video)
            ShowVideoDetails(video);
        else if (_pages.Find(p => p.Source == window) is { FromHome: true })
            ShowHome();
        else
            HidePage();
    }

    /// <summary>The way back says where it goes.</summary>
    internal void NameBack()
    {
        if (_shownPage is not { } page)
            return;
        var to = page.Source is SettingsWindow { InTopic: true } ? "Settings"
            : page.Source is DiaryWindow { InEvent: true } ? "Concerts and events"
            : page.Source is VideoWindow { FromDetails: true } ? "Details"
            : page.FromHome ? "Home"
            : _section == Section.Playlists ? "Playlists" : _discVisit ? "Disc collection" : "Library";
        page.Back.Content = $"\u2039  {to}";
        AutomationProperties.SetName(page.Back, $"Back to {to}");
    }

    /// <summary>Shows the current page in place of the library (or the library again) and lists the other open pages.</summary>
    private void ApplyPages()
    {
        foreach (var p in _pages)
            p.Root.Visibility = p == _shownPage ? Visibility.Visible : Visibility.Collapsed;
        PageLayer.Visibility = _shownPage is null ? Visibility.Collapsed : _full ? Visibility.Hidden : Visibility.Visible;
        var home = _shownPage?.Source is HomeWindow; // Home keeps the header: search and the modes
        Grid.SetRow(PageLayer, home ? 1 : 0);
        Grid.SetRowSpan(PageLayer, home ? 2 : 3);
        if (!_full)
        {
            PageTabs.Visibility = PageContent.Visibility = _shownPage is null ? Visibility.Visible : Visibility.Hidden;
            PageHeader.Visibility = _shownPage is null || home ? Visibility.Visible : Visibility.Hidden;
        }

        OpenPages.Children.Clear();
        foreach (var page in _pages.Where(p => !InSidebar(p.Source) || ButtonHidden(p.Source)))
        {
            var button = new Button { Style = (Style)FindResource("MenuBtn") };
            button.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Title)) { Source = page.Source });
            AutomationProperties.SetName(button, $"Open page: {page.Source.Title}");
            button.Click += (_, _) => ShowPage(page.Source);
            OpenPages.Children.Add(button);
        }
        OpenPagesHeader.Visibility = OpenPages.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyGroups();
        ApplyHighlight();
        NameBack();
        ApplyNowPane();
    }

    /// <summary>Choosing Library or Playlists leaves the page, also when it was chosen already.</summary>
    private void SideBar_Navigated(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is RadioButton)
            HidePage();
    }

    private void ToolsGuideButton_Click(object sender, RoutedEventArgs e) =>
        new ToolsGuideWindow { Owner = this.Shown() }.ShowDialog();
}
