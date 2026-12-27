namespace PPTBoard.Core.Models;

public readonly record struct PenStyle(InkColor Color, double Width)
{
    public const double MinWidth = 1.0;
    public const double MaxWidth = 32.0;

    public static readonly double[] WidthPresets = [3.0, 6.0, 10.0, 16.0, 24.0];

    public static readonly PenStyle Default = new(InkColor.Red, 3.0);

    public static double ClampWidth(double width) =>
        Math.Clamp(width, MinWidth, MaxWidth);

    public PenStyle WithColor(InkColor color) => new(color, Width);

    public PenStyle WithWidth(double width) => new(Color, ClampWidth(width));
}
