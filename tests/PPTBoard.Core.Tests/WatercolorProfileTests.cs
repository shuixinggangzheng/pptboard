using PPTBoard.Core.Models;
using Xunit;

namespace PPTBoard.Core.Tests;

public class WatercolorProfileTests
{
    [Fact]
    public void Bands_AreNestedFromOuterToInner()
    {
        var bands = WatercolorProfile.Bands;
        Assert.True(bands.Count >= 12);
        Assert.Equal(WatercolorProfile.OuterScale, bands[0].WidthScale, 3);
        Assert.Equal(0.5, bands[^1].WidthScale, 3);
        for (int i = 0; i < bands.Count; i++)
        {
            Assert.InRange(bands[i].Opacity, 0.001, 0.5);
            if (i > 0) Assert.True(bands[i].WidthScale < bands[i - 1].WidthScale);
        }
    }

    [Fact]
    public void StackedWash_IsTranslucentButReadable()
    {
        double remaining = 1;
        foreach (var band in WatercolorProfile.Bands)
            remaining *= 1 - band.Opacity;
        double center = 1 - remaining;

        // 全不透明度笔色叠到最后约 69%：半透明可叠色，同时黑/红仍足够清楚。
        Assert.InRange(center, 0.65, 0.73);
    }

    [Fact]
    public void LayerAlpha_RespectsSourceAlphaAndRange()
    {
        Assert.Equal(0, WatercolorProfile.LayerAlpha(0, 0.5));
        Assert.Equal(255, WatercolorProfile.LayerAlpha(255, 1.0));
        Assert.InRange(WatercolorProfile.LayerAlpha(255, 0.05), 12, 14);
        Assert.True(WatercolorProfile.LayerAlpha(128, 0.5) < WatercolorProfile.LayerAlpha(255, 0.5));
    }
}
