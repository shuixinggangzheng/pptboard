namespace PPTBoard.Ink;

/// <summary>
/// Builds a variable-width calligraphic ribbon polygon that simulates the Seewo whiteboard pen feel:
/// velocity-sensitive width, real stylus pressure modulation, midpoint quadratic Bezier smoothing,
/// and tapered entry/exit stroke tips (笔锋).
/// </summary>
public static class SeewoStrokeGeometry
{
    public readonly record struct Vec2(double X, double Y);

    private readonly record struct Sample(double X, double Y, double Radius);

    public static List<Vec2> BuildOutline(InkStroke stroke)
    {
        var pts = stroke.Points;
        int n = pts.Count;
        if (n < 2)
            return [];

        double baseRadius = Math.Max(0.45, stroke.Style.Width * 0.5);

        // 1. Compute per-point instantaneous velocity (DIP/ms) and smooth it.
        var rawVel = new double[n];
        for (int i = 1; i < n; i++)
        {
            double dx = pts[i].X - pts[i - 1].X;
            double dy = pts[i].Y - pts[i - 1].Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double dt = Math.Max(4.0, pts[i].TimeMs - pts[i - 1].TimeMs);
            rawVel[i] = dist / dt;
        }
        rawVel[0] = rawVel[1];

        var vel = new double[n];
        for (int i = 0; i < n; i++)
        {
            double vPrev = rawVel[Math.Max(0, i - 1)];
            double vCurr = rawVel[i];
            double vNext = rawVel[Math.Min(n - 1, i + 1)];
            vel[i] = (vPrev + vCurr * 2.0 + vNext) * 0.25;
        }

        // 2. Map velocity + stylus pressure to target radius.
        var radii = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = Math.Clamp((vel[i] - 0.15) / (1.85 - 0.15), 0.0, 1.0);
            double smooth = t * t * (3.0 - 2.0 * t); // smoothstep
            double velFactor = 1.10 + (0.55 - 1.10) * smooth;

            float p = pts[i].Pressure;
            double pressFactor = Math.Abs(p - 0.5f) > 0.02f
                ? Math.Clamp(0.72 + 0.56 * p, 0.55, 1.25)
                : 1.0;

            radii[i] = Math.Max(0.45, baseRadius * velFactor * pressFactor);
        }

        // Smooth radii once so width changes feel fluid rather than stepped.
        var smoothRadii = new double[n];
        for (int i = 0; i < n; i++)
        {
            double rPrev = radii[Math.Max(0, i - 1)];
            double rCurr = radii[i];
            double rNext = radii[Math.Min(n - 1, i + 1)];
            smoothRadii[i] = (rPrev + rCurr * 2.0 + rNext) * 0.25;
        }

        // 3. Midpoint quadratic Bezier subdivision across the polyline.
        var samples = new List<Sample>(n * 4);
        samples.Add(new Sample(pts[0].X, pts[0].Y, smoothRadii[0]));

        if (n == 2)
        {
            AddLineSamples(samples, pts[0].X, pts[0].Y, smoothRadii[0], pts[1].X, pts[1].Y, smoothRadii[1]);
        }
        else
        {
            double startX = pts[0].X;
            double startY = pts[0].Y;
            double startR = smoothRadii[0];

            for (int i = 1; i < n - 1; i++)
            {
                double ctrlX = pts[i].X;
                double ctrlY = pts[i].Y;
                double ctrlR = smoothRadii[i];

                double endX = (pts[i].X + pts[i + 1].X) * 0.5;
                double endY = (pts[i].Y + pts[i + 1].Y) * 0.5;
                double endR = (smoothRadii[i] + smoothRadii[i + 1]) * 0.5;

                AddQuadSamples(samples, startX, startY, startR, ctrlX, ctrlY, ctrlR, endX, endY, endR);
                startX = endX;
                startY = endY;
                startR = endR;
            }

            AddLineSamples(samples, startX, startY, startR, pts[n - 1].X, pts[n - 1].Y, smoothRadii[n - 1]);
        }

        // Deduplicate nearly identical consecutive samples.
        var clean = new List<Sample>(samples.Count) { samples[0] };
        for (int i = 1; i < samples.Count; i++)
        {
            var prev = clean[^1];
            double dx = samples[i].X - prev.X;
            double dy = samples[i].Y - prev.Y;
            if (dx * dx + dy * dy >= 0.09) // >= 0.3 DIP
                clean.Add(samples[i]);
        }

        int m = clean.Count;
        if (m < 2)
            return [];

        // 4. Compute arc lengths and apply signature entry/exit taper (起笔/收笔笔锋).
        var arc = new double[m];
        for (int i = 1; i < m; i++)
        {
            double dx = clean[i].X - clean[i - 1].X;
            double dy = clean[i].Y - clean[i - 1].Y;
            arc[i] = arc[i - 1] + Math.Sqrt(dx * dx + dy * dy);
        }
        double totalLen = arc[m - 1];
        if (totalLen < 0.5)
            return [];

        double entryLen = Math.Min(8.0, totalLen * 0.16);
        double exitLen = Math.Min(18.0, totalLen * 0.28);
        double tailSpeed = vel[n - 1];
        double tailT = Math.Clamp((tailSpeed - 0.15) / (1.4 - 0.15), 0.0, 1.0);
        double endRatio = 0.55 + (0.28 - 0.55) * tailT;

        var finalRadii = new double[m];
        for (int i = 0; i < m; i++)
        {
            double r = clean[i].Radius;
            double s = arc[i];

            if (entryLen > 0.5 && s < entryLen)
            {
                double u = s / entryLen;
                double e = 0.70 + 0.30 * (u * (2.0 - u));
                r *= e;
            }

            double rem = totalLen - s;
            if (exitLen > 0.5 && rem < exitLen)
            {
                double u = rem / exitLen;
                double e = endRatio + (1.0 - endRatio) * (u * u * (3.0 - 2.0 * u));
                r *= e;
            }

            finalRadii[i] = Math.Max(0.35, r);
        }

        // 5. Build left/right ribbon offset edges + rounded start/end caps.
        var left = new Vec2[m];
        var right = new Vec2[m];
        double lastNx = 0.0, lastNy = 1.0;

        for (int i = 0; i < m; i++)
        {
            double tx, ty;
            if (i == 0)
            {
                tx = clean[1].X - clean[0].X;
                ty = clean[1].Y - clean[0].Y;
            }
            else if (i == m - 1)
            {
                tx = clean[m - 1].X - clean[m - 2].X;
                ty = clean[m - 1].Y - clean[m - 2].Y;
            }
            else
            {
                tx = clean[i + 1].X - clean[i - 1].X;
                ty = clean[i + 1].Y - clean[i - 1].Y;
            }

            double len = Math.Sqrt(tx * tx + ty * ty);
            double nx, ny;
            if (len > 1e-6)
            {
                nx = -ty / len;
                ny = tx / len;
                lastNx = nx;
                lastNy = ny;
            }
            else
            {
                nx = lastNx;
                ny = lastNy;
            }

            double r = finalRadii[i];
            left[i] = new Vec2(clean[i].X + nx * r, clean[i].Y + ny * r);
            right[i] = new Vec2(clean[i].X - nx * r, clean[i].Y - ny * r);
        }

        var outline = new List<Vec2>(m * 2 + 12);

        // Start cap semicircle (from right[0] around backward to left[0]).
        double sAngle = Math.Atan2(right[0].Y - clean[0].Y, right[0].X - clean[0].X);
        double sRad = finalRadii[0];
        for (int k = 1; k < 5; k++)
        {
            double a = sAngle - Math.PI * (k / 5.0);
            outline.Add(new Vec2(clean[0].X + Math.Cos(a) * sRad, clean[0].Y + Math.Sin(a) * sRad));
        }

        for (int i = 0; i < m; i++)
            outline.Add(left[i]);

        // End cap semicircle (from left[m-1] around forward to right[m-1]).
        double eAngle = Math.Atan2(left[m - 1].Y - clean[m - 1].Y, left[m - 1].X - clean[m - 1].X);
        double eRad = finalRadii[m - 1];
        for (int k = 1; k < 5; k++)
        {
            double a = eAngle - Math.PI * (k / 5.0);
            outline.Add(new Vec2(clean[m - 1].X + Math.Cos(a) * eRad, clean[m - 1].Y + Math.Sin(a) * eRad));
        }

        for (int i = m - 1; i >= 0; i--)
            outline.Add(right[i]);

        return outline;
    }

    private static void AddLineSamples(
        List<Sample> dst,
        double x0, double y0, double r0,
        double x1, double y1, double r1)
    {
        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int steps = Math.Clamp((int)Math.Ceiling(len / 2.5), 1, 10);
        for (int s = 1; s <= steps; s++)
        {
            double t = (double)s / steps;
            dst.Add(new Sample(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, r0 + (r1 - r0) * t));
        }
    }

    private static void AddQuadSamples(
        List<Sample> dst,
        double x0, double y0, double r0,
        double cx, double cy, double cr,
        double x1, double y1, double r1)
    {
        double approxLen =
            Math.Sqrt((cx - x0) * (cx - x0) + (cy - y0) * (cy - y0)) +
            Math.Sqrt((x1 - cx) * (x1 - cx) + (y1 - cy) * (y1 - cy));
        int steps = Math.Clamp((int)Math.Ceiling(approxLen / 2.5), 1, 10);
        for (int s = 1; s <= steps; s++)
        {
            double t = (double)s / steps;
            double mt = 1.0 - t;
            double x = mt * mt * x0 + 2.0 * mt * t * cx + t * t * x1;
            double y = mt * mt * y0 + 2.0 * mt * t * cy + t * t * y1;
            double r = mt * mt * r0 + 2.0 * mt * t * cr + t * t * r1;
            dst.Add(new Sample(x, y, r));
        }
    }
}
