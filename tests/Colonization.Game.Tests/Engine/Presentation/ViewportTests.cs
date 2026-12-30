using Colonization.Game.Engine.Presentation;

namespace Colonization.Game.Tests.Engine.Presentation;

public class ViewportTests
{
    private static ViewportOptions Opt(AspectMode aspect = AspectMode.Square, ScalingPolicy scaling = ScalingPolicy.Auto) =>
        new() { Aspect = aspect, Scaling = scaling };

    [Fact]
    public void FullHdUsesIntegerScaleCentred()
    {
        var v = Viewport.Compute(1920, 1080, Opt());
        Assert.Equal(ScaleMode.Integer, v.Mode);
        Assert.Equal(new PixelRect(160, 40, 1600, 1000), v.Dest);
        Assert.Equal(5, v.PrescaleX);
    }

    [Fact]
    public void PoorIntegerFillFallsBackToSharpBilinearFit()
    {
        var v = Viewport.Compute(1366, 768, Opt());
        Assert.Equal(ScaleMode.SharpBilinear, v.Mode);
        Assert.Equal(new PixelRect(68, 0, 1229, 768), v.Dest);
        Assert.Equal((4, 4), (v.PrescaleX, v.PrescaleY));
    }

    [Fact]
    public void PortraitWindowLetterboxesVertically()
    {
        var v = Viewport.Compute(800, 1280, Opt());
        Assert.Equal(ScaleMode.SharpBilinear, v.Mode);
        Assert.Equal(new PixelRect(0, 390, 800, 500), v.Dest);
        Assert.Equal(3, v.PrescaleX);
    }

    [Fact]
    public void Display43NeedsSharpBilinearForOddScales()
    {
        var v = Viewport.Compute(1920, 1080, Opt(AspectMode.Display43));
        Assert.Equal(new PixelRect(240, 0, 1440, 1080), v.Dest);
        Assert.Equal(ScaleMode.SharpBilinear, v.Mode);

        // 4× is 4×4.8 per game pixel: whole-number width scale, but still blended vertically.
        var four = Viewport.Compute(1280, 960, Opt(AspectMode.Display43, ScalingPolicy.Integer));
        Assert.Equal(new PixelRect(0, 0, 1280, 960), four.Dest);
        Assert.Equal(ScaleMode.SharpBilinear, four.Mode);
        Assert.Equal((4, 5), (four.PrescaleX, four.PrescaleY));

        var five = Viewport.Compute(1600, 1200, Opt(AspectMode.Display43));
        Assert.Equal(ScaleMode.Integer, five.Mode);
    }

    [Fact]
    public void PoliciesOverrideAuto()
    {
        Assert.Equal(new PixelRect(203, 84, 960, 600), Viewport.Compute(1366, 768, Opt(scaling: ScalingPolicy.Integer)).Dest);
        var fit = Viewport.Compute(1920, 1080, Opt(scaling: ScalingPolicy.Fit));
        Assert.Equal(new PixelRect(96, 0, 1728, 1080), fit.Dest);
        Assert.Equal(ScaleMode.SharpBilinear, fit.Mode);
        Assert.Equal(6, fit.PrescaleX);
    }

    [Fact]
    public void StretchFillsWindowAndTinyWindowsStillFit()
    {
        Assert.Equal(new PixelRect(0, 0, 1000, 300), Viewport.Compute(1000, 300, Opt(AspectMode.Stretch)).Dest);
        var small = Viewport.Compute(200, 200, Opt(scaling: ScalingPolicy.Integer));
        Assert.Equal(new PixelRect(0, 37, 200, 125), small.Dest);
        Assert.Equal(ScaleMode.SharpBilinear, small.Mode);
        Assert.True(Viewport.Compute(0, 500).Dest.IsEmpty);
    }

    [Fact]
    public void CoordinateMappingRoundTripsAndClamps()
    {
        var v = Viewport.Compute(800, 1280, Opt());
        Assert.Equal((0, 0), v.WindowToGamePixel(0, 390));
        Assert.Equal((319, 199), v.WindowToGamePixel(799.9, 889.9));
        Assert.Equal((319, 199), v.WindowToGamePixel(5000, 5000));
        Assert.Equal((0, 0), v.WindowToGamePixel(-5, 0));
        var (wx, wy) = v.GameToWindow(100, 50);
        Assert.Equal((250.0, 515.0), (wx, wy));
        Assert.Equal((100.0, 50.0), v.WindowToGame(wx, wy));
        Assert.False(v.Contains(400, 100));
        Assert.True(v.Contains(400, 500));
    }

    [Fact]
    public void WindowSizeForUsesDisplayHeight()
    {
        Assert.Equal((960, 600), Viewport.WindowSizeFor(3, AspectMode.Square));
        Assert.Equal((960, 720), Viewport.WindowSizeFor(3, AspectMode.Display43));
    }

    [Fact]
    public void WidescreenWidthFillsTheWindowWithoutBars()
    {
        Assert.Equal(400, Viewport.WideGameWidth(1920, 960, AspectMode.Square));
        Assert.Equal(320, Viewport.WideGameWidth(1920, 1200, AspectMode.Square));
        Assert.Equal(320, Viewport.WideGameWidth(800, 1280, AspectMode.Square)); // portrait keeps 320
        Assert.Equal(480, Viewport.WideGameWidth(3440, 1000, AspectMode.Square));
        Assert.Equal(400, Viewport.WideGameWidth(1920, 1152, AspectMode.Display43));

        var v = Viewport.Compute(1920, 960, Opt(scaling: ScalingPolicy.Fit) with { GameWidth = 400 });
        Assert.Equal(new PixelRect(0, 0, 1920, 960), v.Dest);
        Assert.Equal(400, v.GameWidth);
        Assert.Equal((399, 199), v.WindowToGamePixel(1919.9, 959.9));
    }

    [Theory]
    [InlineData(2560, 1300)]
    [InlineData(1366, 650)]
    [InlineData(3840, 2160)]
    public void WidescreenFillLeavesNoBars(int ww, int wh)
    {
        int gw = Viewport.WideGameWidth(ww, wh, AspectMode.Square);
        var fill = Viewport.Compute(ww, wh, Opt() with { GameWidth = gw, FillWindow = true });
        Assert.Equal(new PixelRect(0, 0, ww, wh), fill.Dest);
        // Without FillWindow, Auto may pick an integer scale with bars (e.g. 2560×1300 → 6×).
        var explicitInteger = Viewport.Compute(ww, wh, Opt(scaling: ScalingPolicy.Integer) with { GameWidth = gw, FillWindow = true });
        Assert.Equal(ScaleMode.Integer, explicitInteger.Mode);
    }
}
