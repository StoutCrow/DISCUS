using System.Windows;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The View menu: every player size and the Analog choice in one place, from either look.</summary>
public partial class MainWindow
{
    private void ViewButton_Click(object sender, RoutedEventArgs e)
    {
        List<(string Text, Action Run)> items = [];
        static string Mark(bool current, string name) => current ? $"\u2713 {name}" : name;
        var complex = App.Settings.Mode == AppMode.Complex;
        items.Add((Mark(!complex, "Simple"), () => SimpleMode.IsChecked = true));
        items.Add((Mark(complex, "Complex"), () => ComplexMode.IsChecked = true));
        var on = complex && App.Settings.AnalogMode;
        if (complex)
        {
            items.Add((on ? "Turn Analog off" : "Turn Analog on", () => SetLook(on ? AnalogLook.Cover : LastLook)));
            foreach (var (look, name) in new[] { (AnalogLook.Vinyl, "Vinyl"), (AnalogLook.Cd, "CD"), (AnalogLook.Cassette, "Cassette") })
                items.Add((Mark(on && LastLook == look, name), () => SetLook(look)));
        }
        if (AirActive)
        {
            items.Add(("Mini player", OpenMini));
            items.Add(("Play a song to open the full player, full screen, visualizer or standby", () => { }));
        }
        else if (_playback.Current is null)
            items.Add(("Play a song to open the full player, full screen, visualizer, mini player or standby", () => { }));
        else
        {
            items.Add((on || ThemeManager.Profile.Effects ? "Full player" : "Full player (switches to Complex)", ShowFullPlayer));
            items.Add(("Full screen", () =>
            {
                if (on)
                    EnterScreen();
                else
                {
                    ShowFullPlayer();
                    if (_full && _beforeFullScreen is null)
                        FullScreenButton_Click(this, new RoutedEventArgs());
                }
            }));
            items.Add(("Visualizer", OpenVisuals));
            items.Add(("Turntable wall", OpenTurntableWall));
            items.Add(("Mini player", () => MiniPlayerButton_Click(this, new RoutedEventArgs())));
            items.Add(("Standby", EnterScreen));
            items.Add((Mark(Practising, "Sing and practice"), Practising ? ClosePractice : OpenPractice));
        }
        ShowMenu(ViewButton, items);
    }

    private void ShowFullPlayer()
    {
        if (!App.Settings.AnalogMode && !ThemeManager.Profile.Effects)
            ComplexMode.IsChecked = true; // the plain full player is part of Complex
        OpenFullPlayer(); // over the page, which is still there when it closes
    }
}