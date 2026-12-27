using PPTBoard.Core.Models;

namespace PPTBoard.Ink;

public enum InkShapeKind
{
    None,
    Line,
    Arrow,
    Rectangle,
    Ellipse,
    Triangle,
    Axes
}

public sealed record ActiveShapePreview(
    InkShapeKind Kind,
    PenStyle Style,
    double StartX,
    double StartY,
    double EndX,
    double EndY);

public static class ShapeStrokeBuilder
{
    public static List<List<InkPoint>> BuildPolylines(
        InkShapeKind kind,
        double x0, double y0,
        double x1, double y1)
    {
        var result = new List<List<InkPoint>>();
        double left = Math.Min(x0, x1);
        double right = Math.Max(x0, x1);
        double top = Math.Min(y0, y1);
        double bottom = Math.Max(y0, y1);

        InkPoint P(double x, double y, double t = 0.0) => new(x, y, 0.5f, t);

        switch (kind)
        {
            case InkShapeKind.Line:
                result.Add(SubdivideLine(x0, y0, x1, y1));
                break;

            case InkShapeKind.Arrow:
            {
                result.Add(SubdivideLine(x0, y0, x1, y1));
                double dx = x1 - x0;
                double dy = y1 - y0;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len >= 6.0)
                {
                    double headLen = Math.Clamp(len * 0.22, 12.0, 28.0);
                    double baseAngle = Math.Atan2(dy, dx);
                    double spread = 28.0 * Math.PI / 180.0;
                    double lx = x1 - headLen * Math.Cos(baseAngle - spread);
                    double ly = y1 - headLen * Math.Sin(baseAngle - spread);
                    double rx = x1 - headLen * Math.Cos(baseAngle + spread);
                    double ry = y1 - headLen * Math.Sin(baseAngle + spread);
                    result.Add([P(lx, ly), P(x1, y1, 10), P(rx, ry, 20)]);
                }
                break;
            }

            case InkShapeKind.Rectangle:
            {
                var pts = new List<InkPoint>();
                AppendSegment(pts, left, top, right, top);
                AppendSegment(pts, right, top, right, bottom);
                AppendSegment(pts, right, bottom, left, bottom);
                AppendSegment(pts, left, bottom, left, top);
                result.Add(pts);
                break;
            }

            case InkShapeKind.Ellipse:
            {
                const int segments = 64;
                double cx = (left + right) * 0.5;
                double cy = (top + bottom) * 0.5;
                double rx = Math.Max(0.5, (right - left) * 0.5);
                double ry = Math.Max(0.5, (bottom - top) * 0.5);
                var pts = new List<InkPoint>(segments + 1);
                for (int i = 0; i <= segments; i++)
                {
                    double ang = 2.0 * Math.PI * i / segments;
                    pts.Add(P(cx + rx * Math.Cos(ang), cy + ry * Math.Sin(ang), i * 4.0));
                }
                result.Add(pts);
                break;
            }

            case InkShapeKind.Triangle:
            {
                double apexX = (left + right) * 0.5;
                var pts = new List<InkPoint>();
                AppendSegment(pts, apexX, top, left, bottom);
                AppendSegment(pts, left, bottom, right, bottom);
                AppendSegment(pts, right, bottom, apexX, top);
                result.Add(pts);
                break;
            }

            case InkShapeKind.Axes:
            {
                double w = Math.Max(1.0, right - left);
                double h = Math.Max(1.0, bottom - top);
                double oy = top + h * 0.78;
                double ox = left + w * 0.22;
                double headLen = Math.Clamp(Math.Min(w, h) * 0.12, 10.0, 22.0);
                double spread = 28.0 * Math.PI / 180.0;

                // X-axis + right arrowhead
                result.Add(SubdivideLine(left, oy, right, oy));
                result.Add([
                    P(right - headLen * Math.Cos(spread), oy - headLen * Math.Sin(spread)),
                    P(right, oy, 10),
                    P(right - headLen * Math.Cos(spread), oy + headLen * Math.Sin(spread), 20)
                ]);

                // Y-axis + top arrowhead
                result.Add(SubdivideLine(ox, bottom, ox, top));
                result.Add([
                    P(ox - headLen * Math.Sin(spread), top + headLen * Math.Cos(spread)),
                    P(ox, top, 10),
                    P(ox + headLen * Math.Sin(spread), top + headLen * Math.Cos(spread), 20)
                ]);
                break;
            }
        }

        return result;
    }

    private static List<InkPoint> SubdivideLine(double x0, double y0, double x1, double y1)
    {
        var pts = new List<InkPoint>();
        AppendSegment(pts, x0, y0, x1, y1);
        return pts;
    }

    private static void AppendSegment(List<InkPoint> pts, double x0, double y0, double x1, double y1)
    {
        double dx = x1 - x0;
        double dy = y1 - y0;
        double len = Math.Sqrt(dx * dx + dy * dy);
        int steps = Math.Max(1, (int)Math.Ceiling(len / 8.0));
        int start = pts.Count == 0 ? 0 : 1;
        for (int i = start; i <= steps; i++)
        {
            double t = (double)i / steps;
            pts.Add(new InkPoint(x0 + dx * t, y0 + dy * t, 0.5f, i * 4.0));
        }
    }
}
