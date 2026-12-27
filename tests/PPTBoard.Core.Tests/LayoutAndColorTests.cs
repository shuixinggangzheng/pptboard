using PPTBoard.Core.Layout;
using PPTBoard.Core.Models;
using Xunit;

namespace PPTBoard.Core.Tests;

public sealed class LayoutAndColorTests
{
    [Fact]
    public void Baseline1080p_ComputesExpectedRects()
    {
        var m = LayoutSpec.Compute(1920, 1080);

        Assert.Equal(new RectD(772, 1040, 376, 40), m.DockRect);
        Assert.Equal(new RectD(128, 0, 1664, 984), m.BoardRect);
        Assert.Equal(new RectD(0, 0, 1664, 928), m.DrawingArea);
        Assert.Equal(new RectD(627, 984, 666, 56), m.PenDockRect);
        Assert.Equal(340, m.ColorPanelRect.Width);
        Assert.Equal(328, m.ColorPanelRect.Height);
        Assert.Equal(296, m.ToolsMenuRect.Width);
        Assert.Equal(128, m.ToolsMenuRect.Height);
        Assert.Equal(320, m.PageMenuRect.Width);
        Assert.Equal(1600, m.PageMenuRect.X);
    }

    [Fact]
    public void Seewo1280x720_ComputesExpectedRects()
    {
        var m = LayoutSpec.Compute(1280, 720);

        Assert.Equal(new RectD(452, 680, 376, 40), m.DockRect);
        Assert.Equal(new RectD(85, 0, 1110, 624), m.BoardRect);
        Assert.Equal(568, m.DrawingArea.Height);
    }

    [Fact]
    public void NearestDockButton_MapsEdgesAndGaps()
    {
        Assert.Equal(0, LayoutSpec.NearestDockButtonIndex(0));
        Assert.Equal(0, LayoutSpec.NearestDockButtonIndex(34));
        Assert.Equal(1, LayoutSpec.NearestDockButtonIndex(78));
        Assert.Equal(3, LayoutSpec.NearestDockButtonIndex(166));
        Assert.Equal(6, LayoutSpec.NearestDockButtonIndex(298));
        Assert.Equal(7, LayoutSpec.NearestDockButtonIndex(375));
        Assert.Equal(7, LayoutSpec.NearestDockButtonIndex(500));
    }

    [Fact]
    public void DefaultPenStyle_IsRedWidth3_AndPresetsOrdered()
    {
        Assert.Equal(InkColor.Red, PenStyle.Default.Color);
        Assert.Equal(3.0, PenStyle.Default.Width);
        Assert.Equal([InkColor.Red, InkColor.Blue, InkColor.Black], InkColor.Presets);
    }

    [Fact]
    public void InkColor_ToColorRef_IsBgr()
    {
        var c = new InkColor(255, 0x12, 0x34, 0x56);
        Assert.Equal(0x00563412u, c.ToColorRef());
    }

    [Fact]
    public void ColorMath_BlackAndWhiteValue()
    {
        var (_, sB, vB) = ColorMath.RgbToHsv(0, 0, 0);
        Assert.Equal(0.0, vB, 4);
        Assert.Equal(0.0, sB, 4);

        var (_, sW, vW) = ColorMath.RgbToHsv(255, 255, 255);
        Assert.Equal(1.0, vW, 4);
        Assert.Equal(0.0, sW, 4);
    }

    [Fact]
    public void ColorMath_RoundTrip_PreservesRgbAndAlpha()
    {
        var orig = new InkColor(180, 0xE5, 0x39, 0x35);
        var (h, s, v, a) = ColorMath.ToHsva(orig);
        var rt = ColorMath.FromHsva(h, s, v, a);

        Assert.InRange(Math.Abs(rt.R - orig.R), 0, 1);
        Assert.InRange(Math.Abs(rt.G - orig.G), 0, 1);
        Assert.InRange(Math.Abs(rt.B - orig.B), 0, 1);
        Assert.InRange(Math.Abs(rt.A - orig.A), 0, 1);
    }

    [Fact]
    public void ColorMath_HueWrapAndClamp()
    {
        var a = ColorMath.HsvToRgb(0, 1, 1);
        var b = ColorMath.HsvToRgb(360, 1, 1);
        var c = ColorMath.HsvToRgb(-360, 1, 1);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
        Assert.Equal((byte)255, a.R);
        Assert.Equal((byte)0, a.G);
        Assert.Equal((byte)0, a.B);
    }
}
