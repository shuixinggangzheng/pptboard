using System.Windows;
using System.Windows.Media;
using PPTBoard.Core.Models;
using PPTBoard.Ink;

namespace PPTBoard.App.Board;

/// <summary>
/// 把一条笔迹画成水彩：由外向内叠多层半透明圆头笔触形成柔和湿边，
/// 再沿笔迹撒少量颜色更深的低透明度颜料沉积斑点，稳定可复现（同一笔迹每帧一致）。
/// 不使用 BitmapEffect，实时书写与页面缩略图共用同一套画法。
/// </summary>
internal static class WatercolorPainter
{
    private const int MaxPigmentPools = 24;

    public static void Draw(DrawingContext dc, InkStroke stroke)
    {
        var points = stroke.Points;
        if (points.Count == 0 || stroke.Color.A == 0) return;

        if (points.Count == 1)
        {
            DrawDot(dc, stroke, points[0]);
            return;
        }

        var geometry = BuildGeometry(points);
        foreach (var band in WatercolorProfile.Bands)
        {
            var brush = MakeBrush(stroke.Color, WatercolorProfile.LayerAlpha(stroke.Color.A, band.Opacity));
            if (brush is null) continue;
            var pen = new Pen(brush, stroke.Width * band.WidthScale)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }

        DrawPigmentPools(dc, stroke);
    }

    private static StreamGeometry BuildGeometry(IReadOnlyList<InkPoint> points)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, points[0].Y), false, false);
            int n = points.Count;
            if (n == 2)
            {
                ctx.LineTo(new Point(points[1].X, points[1].Y), true, false);
            }
            else
            {
                // 用相邻点中点做二次贝塞尔平滑：鼠标稀疏采样也能画出圆润的水彩拖笔。
                for (int i = 1; i < n - 1; i++)
                {
                    ctx.QuadraticBezierTo(
                        new Point(points[i].X, points[i].Y),
                        new Point((points[i].X + points[i + 1].X) / 2, (points[i].Y + points[i + 1].Y) / 2),
                        true, false);
                }
                ctx.LineTo(new Point(points[n - 1].X, points[n - 1].Y), true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static void DrawDot(DrawingContext dc, InkStroke stroke, InkPoint p)
    {
        foreach (var band in WatercolorProfile.Bands)
        {
            var brush = MakeBrush(stroke.Color, WatercolorProfile.LayerAlpha(stroke.Color.A, band.Opacity));
            if (brush is null) continue;
            double radius = stroke.Width * band.WidthScale / 2;
            dc.DrawEllipse(brush, null, new Point(p.X, p.Y), radius, radius);
        }

        // 一滴水彩的积水：外圈更淡的润湿，中心一点更深的颜料。
        byte haloAlpha = (byte)Math.Clamp((int)Math.Round(stroke.Color.A * 0.04), 0, 255);
        var halo = MakePigmentBrush(stroke.Color, haloAlpha);
        if (halo is not null)
        {
            double radius = stroke.Width * 0.62;
            dc.DrawEllipse(halo, null, new Point(p.X, p.Y), radius, radius);
        }
        byte centerAlpha = (byte)Math.Clamp((int)Math.Round(stroke.Color.A * 0.08), 0, 255);
        var center = MakePigmentBrush(stroke.Color, centerAlpha);
        if (center is not null)
        {
            double radius = stroke.Width * 0.22;
            dc.DrawEllipse(center, null, new Point(p.X, p.Y), radius, radius);
        }
    }

    private static void DrawPigmentPools(DrawingContext dc, InkStroke stroke)
    {
        var points = stroke.Points;
        if (points.Count < 2) return;

        double w = stroke.Width;
        double total = 0;
        for (int i = 1; i < points.Count; i++)
        {
            double dx = points[i].X - points[i - 1].X;
            double dy = points[i].Y - points[i - 1].Y;
            total += Math.Sqrt(dx * dx + dy * dy);
        }
        if (total < 6) return;

        // 固定间距 + 固定哈希序列：笔迹变长时已有斑点不跳动，实时书写不闪烁。
        double spacing = Math.Max(28, w * 3.0);
        double next = spacing * 0.75;
        double walked = 0;
        int dab = 0;
        uint seed = unchecked((uint)stroke.Id * 2654435761u);
        for (int i = 1; i < points.Count && dab < MaxPigmentPools; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len <= 0.0001) continue;

            while (next <= walked + len && dab < MaxPigmentPools)
            {
                double t = (next - walked) / len;
                uint h = Hash(seed, dab);
                double r1 = (h & 0xFF) / 255.0;
                double r2 = ((h >> 8) & 0xFF) / 255.0;
                double r3 = ((h >> 16) & 0xFF) / 255.0;
                // 颜料沉积留在笔触最浓的主体以内，避免在湿边处出现游离的小圆点。
                double offset = (r1 * 2 - 1) * w * 0.06;
                double px = a.X + dx * t - dy / len * offset;
                double py = a.Y + dy * t + dx / len * offset;
                double radius = w * (0.07 + 0.08 * r2);
                byte alpha = (byte)Math.Clamp((int)Math.Round(stroke.Color.A * (0.025 + 0.04 * r3)), 0, 255);
                var brush = MakePigmentBrush(stroke.Color, alpha);
                if (brush is not null)
                    dc.DrawEllipse(brush, null, new Point(px, py), radius, radius);
                next += spacing;
                dab++;
            }
            walked += len;
        }
    }

    private static uint Hash(uint seed, int index)
    {
        uint h = seed ^ unchecked((uint)index * 2246822519u);
        h ^= h >> 15;
        h *= 0x2C1B3C6D;
        h ^= h >> 12;
        h *= 0x297A2D39;
        h ^= h >> 15;
        return h;
    }

    private static SolidColorBrush? MakeBrush(InkColor color, byte alpha)
    {
        if (alpha == 0) return null;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush? MakePigmentBrush(InkColor color, byte alpha)
    {
        if (alpha == 0) return null;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(color.R * 0.90), (byte)(color.G * 0.90), (byte)(color.B * 0.90)));
        brush.Freeze();
        return brush;
    }
}
