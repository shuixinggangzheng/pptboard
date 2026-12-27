namespace PPTBoard.Core.Models;

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width * 0.5;
    public double CenterY => Y + Height * 0.5;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(double x, double y) =>
        x >= X && x <= Right && y >= Y && y <= Bottom;

    public RectD Inflate(double margin) =>
        new(X - margin, Y - margin, Width + margin * 2.0, Height + margin * 2.0);

    public bool Intersects(RectD other) =>
        X <= other.Right && Right >= other.X && Y <= other.Bottom && Bottom >= other.Y;

    public static RectD Union(RectD a, RectD b)
    {
        double minX = Math.Min(a.X, b.X);
        double minY = Math.Min(a.Y, b.Y);
        double maxX = Math.Max(a.Right, b.Right);
        double maxY = Math.Max(a.Bottom, b.Bottom);
        return new(minX, minY, maxX - minX, maxY - minY);
    }
}
