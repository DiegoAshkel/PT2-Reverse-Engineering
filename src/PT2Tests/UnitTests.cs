using PT2AssetsViewer;
using PT2AssetsViewerMG;

namespace PT2Tests;

public class TexUtilTests
{
    [Fact]
    public void BleedColor_SpreadsVisibleColorIntoTransparentNeighbours_KeepsAlpha()
    {
        // 3x1: visible red | transparent black | transparent black
        byte[] px = [255, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0, 0];
        TexUtil.BleedColor(px, 3, 1, 128);
        Assert.Equal([255, 0, 0, 255], px[0..4]);                 // visible texel untouched
        Assert.Equal(255, px[4]); Assert.Equal(255, px[8]);       // colour reaches the 1st and (after passes) 2nd transparent texel
        Assert.Equal(0, px[7]); Assert.Equal(0, px[11]);          // alpha never changes
    }

    [Fact]
    public void BleedColor_NoVisibleTexels_IsNoOp()
    {
        byte[] px = [1, 2, 3, 0, 4, 5, 6, 0]; var copy = (byte[])px.Clone();
        TexUtil.BleedColor(px, 2, 1, 128);
        Assert.Equal(copy, px);
    }
}

public class FxEmitterTests
{
    [Fact]
    public void ColorAt_InterpolatesBetweenKeys()
    {
        var e = new FxEmitter { UseColor = true, Colors = [(0f, 0, 0, 0), (1f, 255, 100, 0)] };
        e.ColorAt(0.5f, out var r, out var g, out var b);
        Assert.Equal(0.5f, r, 2); Assert.Equal(100 / 255f / 2, g, 2); Assert.Equal(0f, b, 2);
    }

    [Fact]
    public void ColorAt_WithoutColorScale_IsWhite()
    {
        new FxEmitter().ColorAt(0.3f, out var r, out var g, out var b);
        Assert.Equal((1f, 1f, 1f), (r, g, b));
    }

    [Fact]
    public void AlphaAt_AppliesFadeInAndFadeOut()
    {
        var e = new FxEmitter { Opacity = 0.8f, FadeIn = true, FadeInEnd = 0.2f, FadeOut = true, FadeOutStart = 0.5f };
        Assert.Equal(0.4f, e.AlphaAt(0.1f), 3);    // halfway through the fade-in
        Assert.Equal(0.8f, e.AlphaAt(0.3f), 3);    // plateau
        Assert.Equal(0.4f, e.AlphaAt(0.75f), 3);   // halfway through the fade-out
        Assert.Equal(0f, e.AlphaAt(1f), 3);
    }

    [Fact]
    public void SizeAt_RepeatsWrapRelativeTime()
    {
        var e = new FxEmitter { UseSize = true, Sizes = [(0f, 0f), (1f, 1f)], SizeRepeats = 2 };
        Assert.Equal(0.5f, e.SizeAt(0.25f), 3);    // f*2 = 0.5
        Assert.Equal(0.5f, e.SizeAt(0.75f), 3);    // f*2 = 1.5 -> 0.5
    }

    [Theory]
    [InlineData(0, true)] [InlineData(3, true)] [InlineData(6, true)]      // regular / translucent / brighten
    [InlineData(1, false)] [InlineData(2, false)] [InlineData(5, false)]   // alpha-blend / modulated / darken
    public void Additive_FollowsDrawStyle(int style, bool additive) => Assert.Equal(additive, new FxEmitter { DrawStyle = style }.Additive);
}

public class AgingMappingTests
{
    [Theory]
    [InlineData(3, null)] [InlineData(4, 'A')] [InlineData(6, 'A')] [InlineData(7, 'B')] [InlineData(8, 'B')] [InlineData(9, 'C')] [InlineData(10, 'C')] [InlineData(11, null)] [InlineData(19, null)]
    public void SurfaceLayerLetter_ByLevel(int level, char? letter) => Assert.Equal(letter, AgingSurfaceInfo.LetterFor(level));

    [Theory]
    [InlineData("Claws", "Claw")] [InlineData("GSword", "Gsword")] [InlineData("Bow", "Bow")] [InlineData("Shield", "Shield")] [InlineData("Nope", null)]
    public void EffectClassPrefix_ByWeaponPackage(string pkg, string? prefix) => Assert.Equal(prefix, AgingFx.Prefix(pkg));

    [Fact] public void Levels_Are4To19() { Assert.Equal(4, AgingFx.Levels.First()); Assert.Equal(19, AgingFx.Levels.Last()); Assert.Equal(16, AgingFx.Levels.Length); }

    [Fact]
    public void Weapons_ClawsArePair_And_HandRules()
    {
        Assert.True(CharacterBuilder.IsPair("Claws")); Assert.False(CharacterBuilder.IsPair("Bow"));
        Assert.All(CharacterBuilder.WeaponTypes.Where(w => w.Pkg is "Bow" or "Claws" or "Staff"), w => Assert.Equal(CharacterBuilder.Hands.TwoHand, w.Hand));
        Assert.Equal(CharacterBuilder.Hands.OffHand, CharacterBuilder.WeaponTypes.First(w => w.Pkg == "Shield").Hand);
    }

    [Fact]
    public void Races_AreTheNineRaces() => Assert.Equal(9, CharacterBuilder.Races.Length);
}
