using System.Windows;
using System.Windows.Input;

namespace DiscusDesktop.App;

/// <summary>The small always-on-top player. It holds no state of its own: MainWindow.Mini.cs fills and drives it.</summary>
public partial class MiniPlayerWindow : Window
{
    public MiniPlayerWindow()
    {
        InitializeComponent();
        // anywhere that is not a button or slider moves the window
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        };
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }
}
