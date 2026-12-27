using PPTBoard.Core.Models;

namespace PPTBoard.Ink;

public sealed class InkStroke
{
    private readonly List<InkPoint> _points = [];
    private double _minX, _minY, _maxX, _maxY;
    private double _lastRawX, _lastRawY;
    private bool _hasPoints;

    public long Id { get; }
    public PenStyle Style { get; }
    public IReadOnlyList<InkPoint> Points => _points;
    public RectD Bounds { get; private set; }

    public InkStroke(long id, PenStyle style)
    {
        Id = id;
        Style = style;
    }

    public static InkStroke CreateFromRawPoints(long id, PenStyle style, IReadOnlyList<InkPoint> rawPoints)
    {
        var stroke = new InkStroke(id, style);
        if (rawPoints.Count == 0)
            return stroke;

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        for (int i = 0; i < rawPoints.Count; i++)
        {
            var pt = rawPoints[i];
            stroke._points.Add(pt);
            if (pt.X < minX) minX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y > maxY) maxY = pt.Y;
        }

        stroke._minX = minX;
        stroke._minY = minY;
        stroke._maxX = maxX;
        stroke._maxY = maxY;
        stroke._lastRawX = rawPoints[^1].X;
        stroke._lastRawY = rawPoints[^1].Y;
        stroke._hasPoints = true;

        double pad = Math.Max(1.0, style.Width * 0.65);
        stroke.Bounds = new RectD(minX - pad, minY - pad, (maxX - minX) + pad * 2.0, (maxY - minY) + pad * 2.0);
        return stroke;
    }

    public void AddPoint(double x, double y, float pressure = 0.5f, double timeMs = 0.0)
    {
        double sx = x;
        double sy = y;

        if (_hasPoints)
        {
            double rawDx = x - _lastRawX;
            double rawDy = y - _lastRawY;
            double rawDist = Math.Sqrt(rawDx * rawDx + rawDy * rawDy);
            // Filter sub-pixel IR touch micro-jitter while preserving deliberate writing.
            if (rawDist < 0.75)
                return;

            var prev = _points[^1];
            double dt = Math.Max(1.0, timeMs - prev.TimeMs);
            double speed = rawDist / dt;
            double alpha = Math.Clamp(0.42 + speed * 0.24, 0.42, 0.88);
            sx = prev.X + (x - prev.X) * alpha;
            sy = prev.Y + (y - prev.Y) * alpha;
        }

        _lastRawX = x;
        _lastRawY = y;
        _points.Add(new InkPoint(sx, sy, pressure, timeMs));

        if (!_hasPoints)
        {
            _minX = _maxX = sx;
            _minY = _maxY = sy;
            _hasPoints = true;
        }
        else
        {
            if (sx < _minX) _minX = sx;
            if (sx > _maxX) _maxX = sx;
            if (sy < _minY) _minY = sy;
            if (sy > _maxY) _maxY = sy;
        }

        // Pad bounds to include slow-stroke swell (up to 1.1x width) and pressure modulation.
        double pad = Math.Max(1.0, Style.Width * 0.65);
        Bounds = new RectD(_minX - pad, _minY - pad, (_maxX - _minX) + pad * 2.0, (_maxY - _minY) + pad * 2.0);
    }

    public bool HitTest(double x, double y, double radius)
    {
        if (!_hasPoints)
            return false;

        if (!Bounds.Inflate(radius).Contains(x, y))
            return false;

        double threshold = radius + Style.Width * 0.55;
        double thresholdSq = threshold * threshold;

        if (_points.Count == 1)
        {
            var p = _points[0];
            double dx = x - p.X;
            double dy = y - p.Y;
            return dx * dx + dy * dy <= thresholdSq;
        }

        for (int i = 0; i < _points.Count - 1; i++)
        {
            var a = _points[i];
            var b = _points[i + 1];
            if (PointToSegmentDistanceSq(x, y, a.X, a.Y, b.X, b.Y) <= thresholdSq)
                return true;
        }

        return false;
    }

    private static double PointToSegmentDistanceSq(
        double px, double py,
        double ax, double ay,
        double bx, double by)
    {
        double abx = bx - ax;
        double aby = by - ay;
        double lenSq = abx * abx + aby * aby;
        if (lenSq <= 1e-9)
        {
            double dx = px - ax;
            double dy = py - ay;
            return dx * dx + dy * dy;
        }

        double t = ((px - ax) * abx + (py - ay) * aby) / lenSq;
        t = Math.Clamp(t, 0.0, 1.0);
        double cx = ax + t * abx;
        double cy = ay + t * aby;
        double ex = px - cx;
        double ey = py - cy;
        return ex * ex + ey * ey;
    }
}
