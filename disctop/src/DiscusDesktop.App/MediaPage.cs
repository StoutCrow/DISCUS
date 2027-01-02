using System.Windows;
using System.Windows.Controls;

namespace DiscusDesktop.App;

/// <summary>A page built in code: the app's colours and font, a row of buttons on top, the rest below.</summary>
internal abstract class MediaPage : Window
{
    protected readonly WrapPanel Bar = new() { Margin = new Thickness(0, 0, 0, 10) };
    protected readonly TextBlock Said = Quiet("");
    protected readonly Grid Body = new() { Background = System.Windows.Media.Brushes.Transparent };

    protected MediaPage(string title)
    {
        (Title, Width, ShowInTaskbar) = (title, 900, false);
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");
        FontSize = 13;
        var page = new DockPanel { Margin = new Thickness(24, 12, 24, 16) };
        DockPanel.SetDock(Bar, Dock.Top);
        DockPanel.SetDock(Said, Dock.Bottom);
        page.Children.Add(Bar);
        page.Children.Add(Said);
        page.Children.Add(Body);
        Content = page;
    }

    protected Button Add(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(StyleProperty, "Btn");
        button.Click += (_, _) => click();
        Bar.Children.Add(button);
        return button;
    }

    protected static TextBlock Quiet(string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        block.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        return block;
    }
}