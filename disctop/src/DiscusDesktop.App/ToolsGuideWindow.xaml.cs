using System.Windows;

namespace DiscusDesktop.App;

public partial class ToolsGuideWindow : Window
{
    public ToolsGuideWindow()
    {
        InitializeComponent();
        ThemeManager.ApplyTitleBar(this);
    }
}
