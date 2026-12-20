namespace PPTBoard.Core.Models;

/// <summary>水彩笔的一层：以标称笔宽为基准的宽度倍数，以及该层的单层不透明度（0~1）。</summary>
public readonly record struct WatercolorBand(double WidthScale, double Opacity);

/// <summary>
/// 水彩笔笔触剖面：由外向内叠多层半透明圆头笔触，外层淡而宽形成湿边，
/// 内层逐渐叠加到约 69% 不透明度；多条笔触重叠处会自然加深。
/// </summary>
public static class WatercolorProfile
{
    /// <summary>最外层湿边相对标称笔宽的倍数；笔迹边界和橡皮命中范围都按它扩大。</summary>
    public const double OuterScale = 1.60;

    /// <summary>由外到内的笔触层：宽度倍数递减，单层不透明度由淡到浓。</summary>
    public static readonly IReadOnlyList<WatercolorBand> Bands = Array.AsReadOnly(new WatercolorBand[]
    {
        new(1.6000, 0.05000),
        new(1.5353, 0.00676),
        new(1.4706, 0.01931),
        new(1.4059, 0.03074),
        new(1.3412, 0.04136),
        new(1.2765, 0.05138),
        new(1.2118, 0.06091),
        new(1.1471, 0.06999),
        new(1.0824, 0.07857),
        new(1.0176, 0.08647),
        new(0.9529, 0.09334),
        new(0.8882, 0.09862),
        new(0.8235, 0.10138),
        new(0.7588, 0.10031),
        new(0.6941, 0.09363),
        new(0.6294, 0.07921),
        new(0.5647, 0.05511),
        new(0.5000, 0.02056),
    });

    /// <summary>把单层不透明度与笔色 alpha 相乘，得到实际写入颜色的 alpha。</summary>
    public static byte LayerAlpha(byte sourceAlpha, double layerOpacity)
        => (byte)Math.Clamp((int)Math.Round(sourceAlpha * layerOpacity), 0, 255);
}
