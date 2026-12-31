using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>A row of the results: a heading, or something that opens. More is its second action (Ctrl+Enter), Menu the rest.</summary>
internal sealed record FindRow(string Name, string Detail = "")
{
    public bool IsHeading { get; init; }
    /// <summary>Asks a service outside, so it is never picked until the arrows or the mouse go to it.</summary>
    public bool Outside { get; init; }
    public string Mark { get; init; } = "";
    public Track? Cover { get; init; }
    public bool HasArt { get; init; }
    public Action? Run { get; init; }
    public Action? Queue { get; init; }
    public Func<List<(string Text, Action Run)>>? Menu { get; init; }
    /// <summary>A song has the menu songs have everywhere.</summary>
    public Track? Song { get; init; }
    public bool HasMenu => Menu is not null || Song is not null;
    public string Spoken => IsHeading ? Name : string.Join(", ", new[] { Name, Detail, Mark }.Where(s => s.Length > 0));
}

/// <summary>The search over the whole window. Focus stays in the box; the arrows move through the results.</summary>
public partial class FindView : UserControl
{
    private readonly ObservableCollection<FindRow> _rows = [];

    /// <summary>The rows as shown.</summary>
    internal IReadOnlyList<FindRow> Rows => _rows;

    public FindView()
    {
        InitializeComponent();
        Results.ItemsSource = _rows;
        Box.TextChanged += (_, _) =>
        {
            Hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Typed?.Invoke();
        };
        Box.PreviewKeyDown += Box_PreviewKeyDown;
        Results.PreviewMouseLeftButtonUp += Results_Click;
        Results.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (RowAt(e.OriginalSource) is { } row)
            {
                Results.SelectedItem = row;
                MenuWanted(row);
                e.Handled = true;
            }
        };
        Shade.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource == Shade)
                Dismissed?.Invoke();
        };
        SizeChanged += (_, _) => Panel.MaxHeight = Math.Max(240, ActualHeight - 96);
    }

    internal event Action? Typed;
    internal event Action? Dismissed;
    internal event Action<FindRow, bool>? Chosen; // the bool: the second action
    internal event Action<FindRow, FrameworkElement>? Menu;

    /// <summary>Shows new results. The selected one stays selected when it is still there, else the first.</summary>
    internal void Show(IReadOnlyList<FindRow> rows, string note)
    {
        var was = Results.SelectedItem as FindRow;
        // changed row by row, so the rows on screen are reused: making them anew at every key is what was slow
        for (var i = 0; i < rows.Count; i++)
            if (i == _rows.Count)
                _rows.Add(rows[i]);
            else if (!ReferenceEquals(_rows[i], rows[i]))
                _rows[i] = rows[i];
        while (_rows.Count > rows.Count)
            _rows.RemoveAt(_rows.Count - 1);
        Note.Text = note;
        Note.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var keep = was is null || !_moved ? null : // until the arrows are used, the best row is the picked one
             rows.FirstOrDefault(r => r.Name == was.Name && r.Detail == was.Detail);
        Results.SelectedItem = keep ?? rows.FirstOrDefault(r => !r.IsHeading && !r.Outside);
        if (Results.SelectedItem is { } selected)
            Results.ScrollIntoView(keep is null ? rows[0] : selected);
    }

    private bool _moved;

    /// <summary>What was typed changed, so the best match is selected again.</summary>
    internal void StartOver() => _moved = false;

    private void Move(int by)
    {
        if (Results.ItemsSource is not IReadOnlyList<FindRow> { Count: > 0 } rows)
            return;
        var i = Results.SelectedIndex;
        if (i < 0 && by < 0)
            i = 0; // up from nothing picked goes to the last row
        for (var step = 0; step < rows.Count; step++)
        {
            i = (i + by + rows.Count) % rows.Count;
            if (rows[i].IsHeading)
                continue;
            Results.SelectedIndex = i;
            _moved = true;
            Results.ScrollIntoView(i > 0 && rows[i - 1].IsHeading ? rows[i - 1] : rows[i]);
            Results.ScrollIntoView(rows[i]);
            // the box keeps the focus, so a screen reader is told which row is picked
            Results.UpdateLayout();
            if (Results.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem item)
                System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(item)?
                    .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.SelectionItemPatternOnElementSelected);
            return;
        }
    }

    private void Box_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var row = Results.SelectedItem as FindRow;
        if (key is Key.Down or Key.Up)
            Move(key == Key.Down ? 1 : -1);
        else if (key is Key.PageDown or Key.PageUp)
            for (var i = 0; i < 6; i++)
                Move(key == Key.PageDown ? 1 : -1);
        else if (key == Key.Enter && row is not null)
            Chosen?.Invoke(row, Keyboard.Modifiers == ModifierKeys.Control);
        else if (key == Key.Escape)
            Dismissed?.Invoke();
        else if (row is not null && (key == Key.Apps || (key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)))
            MenuWanted(row);
        else
            return;
        e.Handled = true;
    }

    private void MenuWanted(FindRow row)
    {
        if (row.HasMenu && Results.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item)
            Menu?.Invoke(row, item);
    }

    private FindRow? RowAt(object source) =>
        source is DependencyObject d && ItemsControl.ContainerFromElement(Results, d) is ListBoxItem { DataContext: FindRow { IsHeading: false } row }
            ? row : null;

    private void Results_Click(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is not { } row)
            return;
        e.Handled = true;
        Results.SelectedItem = row;
        for (var d = e.OriginalSource as DependencyObject; d is not null and not ListBoxItem; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is ButtonBase { Tag: "more" })
            {
                MenuWanted(row);
                return;
            }
        Chosen?.Invoke(row, false);
    }
}
