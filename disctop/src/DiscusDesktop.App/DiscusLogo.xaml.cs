using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>The logo beside the app's name. The disc rolls out of the D once when the app opens and turns with the song.
/// Neither happens when Windows has animations off, or with Reduced effects on.</summary>
public partial class DiscusLogo : UserControl
{
    private const double DegreesPerSecond = 360 / 2.4; // one turn every 2.4 s of the song

    private readonly Storyboard _rollOut;
    private bool _rolled;

    public DiscusLogo()
    {
        InitializeComponent();
        var mark = (Viewbox)((Panel)Content).Children[0];
        _rollOut = (Storyboard)mark.Resources["RollOut"];
    }

    private static bool Animate => SystemParameters.ClientAreaAnimation && !App.Settings.ReducedEffects;

    public void RollOut()
    {
        if (!Animate)
            return;
        _rollOut.Begin(this, true);
        _rolled = true;
    }

    /// <summary>Puts the disc back in the D, so it can turn with the song.</summary>
    public void StopRollOut()
    {
        if (_rolled)
            _rollOut.Stop(this);
        _rolled = false;
    }

    /// <summary>Turns the disc to match this point of the song.</summary>
    public void Turn(double seconds) => DiscTurn.Angle = Animate ? SongClock.Angle(seconds, DegreesPerSecond) : 0;
}