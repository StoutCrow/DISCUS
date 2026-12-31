namespace DiscusDesktop.Core;

/// <summary>What the Complex mode gives up as drawing gets slow, one step at a time: the lyric blur, the glows, the backdrop's motion,
/// and last the visualizer's sharpness and rate. The visualizer itself is never given up: somebody chose it, and on a laptop's graphics
/// every step can be reached within half a minute. The disc's turn and bump are not among them either.</summary>
public sealed class StageEffects
{
    private const int NoBlur = 1, NoGlow = 2, StillBackdrop = 3, SimpleVisualizer = 4;

    public EffectStepper Steps { get; } = new(SimpleVisualizer);

    public bool Blur => Steps.Level < NoBlur;
    public bool Glow => Steps.Level < NoGlow;
    public bool Motion => Steps.Level < StillBackdrop;

    /// <summary>The visualizer is drawn at half the size and 20 times a second.</summary>
    public bool Simple => Steps.Level >= SimpleVisualizer;
}
