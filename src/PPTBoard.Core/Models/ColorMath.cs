namespace PPTBoard.Core.Models;

public static class ColorMath
{
    public static (double H, double S, double V) RgbToHsv(byte r, byte g, byte b)
    {
        double rd = r / 255.0;
        double gd = g / 255.0;
        double bd = b / 255.0;

        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double delta = max - min;

        double h = 0.0;
        if (delta > 1e-9)
        {
            if (max == rd)
                h = 60.0 * (((gd - bd) / delta) % 6.0);
            else if (max == gd)
                h = 60.0 * (((bd - rd) / delta) + 2.0);
            else
                h = 60.0 * (((rd - gd) / delta) + 4.0);

            if (h < 0.0)
                h += 360.0;
        }

        double s = max <= 1e-9 ? 0.0 : delta / max;
        double v = max;
        return (h, s, v);
    }

    public static (byte R, byte G, byte B) HsvToRgb(double h, double s, double v)
    {
        h %= 360.0;
        if (h < 0.0)
            h += 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        v = Math.Clamp(v, 0.0, 1.0);

        double c = v * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = v - c;

        double r1, g1, b1;
        if (h < 60.0) { r1 = c; g1 = x; b1 = 0; }
        else if (h < 120.0) { r1 = x; g1 = c; b1 = 0; }
        else if (h < 180.0) { r1 = 0; g1 = c; b1 = x; }
        else if (h < 240.0) { r1 = 0; g1 = x; b1 = c; }
        else if (h < 300.0) { r1 = x; g1 = 0; b1 = c; }
        else { r1 = c; g1 = 0; b1 = x; }

        byte r = (byte)Math.Clamp((int)Math.Round((r1 + m) * 255.0), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round((g1 + m) * 255.0), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round((b1 + m) * 255.0), 0, 255);
        return (r, g, b);
    }

    public static InkColor FromHsva(double h, double s, double v, double alpha)
    {
        var (r, g, b) = HsvToRgb(h, s, v);
        byte a = (byte)Math.Clamp((int)Math.Round(Math.Clamp(alpha, 0.0, 1.0) * 255.0), 0, 255);
        return new InkColor(a, r, g, b);
    }

    public static (double H, double S, double V, double A) ToHsva(InkColor c)
    {
        var (h, s, v) = RgbToHsv(c.R, c.G, c.B);
        return (h, s, v, c.A / 255.0);
    }
}
