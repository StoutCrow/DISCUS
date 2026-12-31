using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Simple mode: active lyric line is highlighted in bold primary text only (no word sweep, no active scale, no distance fade, no blur).
public partial class MainWindow
{
    private TextBlock? _simpleText;
    private SungText? _simpleSung;

    private void SingSimpleLine(Lyrics lyrics, int index) => HushSimpleLine();

    private void LyricsList_ScrollChanged(object sender, ScrollChangedEventArgs e) => ShadeSimpleLines();

    private void ShadeSimpleLines()
    {
        if (ThemeManager.Profile.Effects || FindScrollViewer(LyricsList) is not { ViewportHeight: > 0 } viewer)
            return;
        var synced = _lyrics is { Synced: true };
        var look = LyricSettingsPage.LookIn(LyricsView);
        for (var i = 0; i < _lyricRows.Count; i++)
        {
            if (LyricsList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item || !item.IsDescendantOf(viewer))
                continue;
            item.Opacity = !synced ? 1 : look.Shown(_lyricIndex < 0 ? 0 : i - _lyricIndex);
            if (item.Tag is not null)
            {
                item.Tag = null;
                item.RenderTransform = Transform.Identity;
            }
        }
    }

    private void HushSimpleLine()
    {
        _simpleSung?.Leave();
        _simpleText?.ClearValue(TextBlock.ForegroundProperty);
        (_simpleText, _simpleSung) = (null, null);
    }

    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found || (found = Find<T>(child)!) is not null)
                return found;
        }
        return null;
    }
}
