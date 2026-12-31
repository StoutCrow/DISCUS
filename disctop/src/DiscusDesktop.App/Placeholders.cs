using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace DiscusDesktop.App;

/// <summary>The page's shape while it loads: grey rows, or grey squares, in place of the word "Loading...".</summary>
internal static class Placeholders
{
    /// <summary>Shows the shape in <paramref name="host"/> whenever <paramref name="status"/> says it is loading or searching.
    /// The words stay in the status, unseen, so a screen reader still hears them.</summary>
    public static void Watch(TextBlock status, Panel host, Func<bool> tiles)
    {
        FrameworkElement? shape = null;
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(status, (_, _) =>
        {
            var loading = status.Text.StartsWith("Loading", StringComparison.Ordinal) || status.Text.StartsWith("Searching", StringComparison.Ordinal);
            if (shape is not null)
                host.Children.Remove(shape);
            shape = loading ? (tiles() ? Tiles() : Rows()) : null;
            if (shape is not null)
                host.Children.Add(shape);
            status.Opacity = loading ? 0 : 1;
        });
    }

    private static Border Block(double width, double height)
    {
        var block = new Border { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
        block.SetResourceReference(Border.BackgroundProperty, "CoverPlaceholderBg");
        block.SetResourceReference(Border.CornerRadiusProperty, "ControlRadius");
        return block;
    }

    private static FrameworkElement Rows()
    {
        var rows = new StackPanel { Margin = new Thickness(16, 8, 16, 8), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        for (var i = 0; i < 6; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10), Opacity = 1 - i * 0.14 };
            row.Children.Add(Block(40, 40));
            var lines = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(Block(i % 2 == 0 ? 180 : 140, 10));
            var under = Block(i % 2 == 0 ? 110 : 90, 8);
            under.Margin = new Thickness(0, 8, 0, 0);
            lines.Children.Add(under);
            row.Children.Add(lines);
            rows.Children.Add(row);
        }
        return rows;
    }

    private static FrameworkElement Tiles()
    {
        var tiles = new WrapPanel { Margin = new Thickness(16), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        for (var i = 0; i < 8; i++)
        {
            var tile = new StackPanel { Margin = new Thickness(0, 0, 16, 16) };
            tile.Children.Add(Block(132, 132));
            var name = Block(100, 10);
            name.Margin = new Thickness(0, 10, 0, 0);
            tile.Children.Add(name);
            tiles.Children.Add(tile);
        }
        return tiles;
    }
}
