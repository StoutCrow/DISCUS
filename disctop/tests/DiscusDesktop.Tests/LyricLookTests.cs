using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class LyricLookTests
{
    private static readonly LyricHost Player = new(0xF4F4F6, 0x9A9AA4, 0x14141A, 0xF0A070, 26, LyricAlign.Left);
    private static readonly LyricHost Display = new(0xB8FF9E, 0x6FC05A, 0x0E1110, 0xF0A070, 34, LyricAlign.Left, Display: true);

    [Fact]
    public void StartValues_FollowThePlaceTheyAreIn()
    {
        var player = LyricLook.From(new(), Player);
        Assert.Equal((0xF4F4F6, 0x9A9AA4, 0xF0A070, 26.0, true), (player.Lit, player.Quiet, player.Halo, player.FontSize, player.Blur));
        var display = LyricLook.From(new(), Display);
        Assert.Equal((0xB8FF9E, 0x6FC05A, 0xB8FF9E, 34.0, false), (display.Lit, display.Quiet, display.Halo, display.FontSize, display.Blur)); // its own glow, no blur
    }

    [Fact]
    public void OwnChoices_WinInBothPlaces()
    {
        var mine = new LyricSettings { Colour = LyricColour.Own, OwnColour = 0x8FF3FF, SizePercent = 150, Align = LyricAlign.Centre, Glow = LyricGlow.Off };
        foreach (var host in new[] { Player, Display })
        {
            var look = LyricLook.From(mine, host);
            Assert.Equal((0x8FF3FF, 0x8FF3FF, LyricAlign.Centre, 0.0), (look.Lit, look.Halo, look.Align, look.GlowStrength));
            Assert.Equal(host.FontSize * 1.5, look.FontSize);
        }
        Assert.Equal(0xF0A070, LyricLook.From(new() { Colour = LyricColour.Cover }, Display).Lit);
        Assert.Equal(Player.Lit, LyricLook.From(new() { Colour = LyricColour.Cover }, Player with { Cover = null }).Lit); // no cover: as the player
    }

    [Fact]
    public void AColourThatCannotBeRead_IsMadeLighter_OrDarkerOnALightPage()
    {
        static double Contrast(int a, int b) => CoverColour.Contrast(((byte)(a >> 16), (byte)(a >> 8), (byte)a), ((byte)(b >> 16), (byte)(b >> 8), (byte)b));
        var navy = new LyricSettings { Colour = LyricColour.Own, OwnColour = 0x101840 };
        Assert.True(Contrast(LyricLook.From(navy, Player).Lit, Player.Background) >= 4.5);
        var yellow = new LyricSettings { Colour = LyricColour.Own, OwnColour = 0xFFF2A0 };
        Assert.True(Contrast(LyricLook.From(yellow, Player with { Background = 0xF6F6F8 }).Lit, 0xF6F6F8) >= 4.5);
    }

    [Fact]
    public void LinesShown_HidesTheRest()
    {
        var three = LyricLook.From(new() { Lines = 3 }, Player);
        Assert.Equal((1.0, 1.0, 0.0, 0.5), (three.Shown(0), three.Shown(-1), three.Shown(2), three.Shown(1.5)));
        Assert.Equal(1, LyricLook.From(new(), Player).Shown(9));
    }

    [Fact]
    public void OddValuesInTheFile_AreBroughtIntoRange()
    {
        var s = new LyricSettings { SizePercent = 900, Lines = 4, OffsetMs = -9000, Font = (LyricFont)77, Colour = (LyricColour)(-1) }.Checked();
        Assert.Equal((160, 0, -2000, LyricFont.Player, LyricColour.Player), (s.SizePercent, s.Lines, s.OffsetMs, s.Font, s.Colour));
        Assert.Equal("On time", LyricSettings.OffsetText(0));
        Assert.Equal("0.3 s later", LyricSettings.OffsetText(300));
        Assert.Equal("1.5 s earlier", LyricSettings.OffsetText(-1500));
    }
}
