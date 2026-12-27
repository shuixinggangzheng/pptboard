using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PPTBoard.Core.Models;

namespace PPTBoard.App.Board;

public sealed class HueWheel : FrameworkElement
{
    private const int BitmapSize = 220;
    private WriteableBitmap? _bitmap;
    private double _hue;
    private double _sat = 1.0;
    private double _val = 1.0;
    private bool _draggingMouse;
    private TouchDevice? _dragTouch;
    private int _dragStylusId = -1;

    public event Action<double, double>? HueSaturationChanged;

    public HueWheel()
    {
        Width = BitmapSize;
        Height = BitmapSize;
        Focusable = false;
        RebuildBitmap();

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null) return;
            _draggingMouse = true;
            CaptureMouse();
            Pick(e.GetPosition(this));
            e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!_draggingMouse || e.StylusDevice is not null) return;
            Pick(e.GetPosition(this));
            e.Handled = true;
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_draggingMouse || e.StylusDevice is not null) return;
            _draggingMouse = false;
            ReleaseMouseCapture();
            Pick(e.GetPosition(this));
            e.Handled = true;
        };
        LostMouseCapture += (_, _) => _draggingMouse = false;

        TouchDown += (_, e) =>
        {
            _dragTouch = e.TouchDevice;
            CaptureTouch(e.TouchDevice);
            Pick(e.GetTouchPoint(this).Position);
            e.Handled = true;
        };
        TouchMove += (_, e) =>
        {
            if (_dragTouch?.Id != e.TouchDevice.Id) return;
            Pick(e.GetTouchPoint(this).Position);
            e.Handled = true;
        };
        TouchUp += (_, e) =>
        {
            if (_dragTouch?.Id != e.TouchDevice.Id) return;
            Pick(e.GetTouchPoint(this).Position);
            ReleaseTouchCapture(e.TouchDevice);
            _dragTouch = null;
            e.Handled = true;
        };
        LostTouchCapture += (_, e) =>
        {
            if (_dragTouch?.Id == e.TouchDevice.Id)
                _dragTouch = null;
        };

        StylusDown += (_, e) =>
        {
            if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch) return;
            _dragStylusId = e.StylusDevice.Id;
            CaptureStylus();
            Pick(e.GetPosition(this));
            e.Handled = true;
        };
        StylusMove += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            Pick(e.GetPosition(this));
            e.Handled = true;
        };
        StylusUp += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            Pick(e.GetPosition(this));
            _dragStylusId = -1;
            if (IsStylusCaptured) ReleaseStylusCapture();
            e.Handled = true;
        };
        LostStylusCapture += (_, _) => _dragStylusId = -1;
    }

    public void SetHsv(double h, double s, double v)
    {
        bool valChanged = Math.Abs(_val - v) > 0.005;
        _hue = ((h % 360.0) + 360.0) % 360.0;
        _sat = Math.Clamp(s, 0.0, 1.0);
        _val = Math.Clamp(v, 0.0, 1.0);
        if (valChanged)
            RebuildBitmap();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth > 0 ? ActualWidth : BitmapSize;
        double h = ActualHeight > 0 ? ActualHeight : BitmapSize;
        if (_bitmap is not null)
            dc.DrawImage(_bitmap, new Rect(0, 0, w, h));

        double cx = w * 0.5;
        double cy = h * 0.5;
        double r = Math.Min(w, h) * 0.5 - 2.0;

        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), 1.5), new Point(cx, cy), r, r);

        double rad = _hue * Math.PI / 180.0;
        double ix = cx + Math.Cos(rad) * _sat * r;
        double iy = cy + Math.Sin(rad) * _sat * r;

        dc.DrawEllipse(null, new Pen(Brushes.Black, 3.0), new Point(ix, iy), 8, 8);
        dc.DrawEllipse(null, new Pen(Brushes.White, 2.0), new Point(ix, iy), 8, 8);
    }

    private void Pick(Point p)
    {
        double w = ActualWidth > 0 ? ActualWidth : BitmapSize;
        double h = ActualHeight > 0 ? ActualHeight : BitmapSize;
        double cx = w * 0.5;
        double cy = h * 0.5;
        double maxR = Math.Min(w, h) * 0.5 - 2.0;
        if (maxR <= 1.0)
            return;

        double dx = p.X - cx;
        double dy = p.Y - cy;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double sat = Math.Clamp(dist / maxR, 0.0, 1.0);
        double hue = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        if (hue < 0) hue += 360.0;

        _hue = hue;
        _sat = sat;
        InvalidateVisual();
        HueSaturationChanged?.Invoke(_hue, _sat);
    }

    private void RebuildBitmap()
    {
        var bmp = new WriteableBitmap(BitmapSize, BitmapSize, 96, 96, PixelFormats.Bgra32, null);
        int stride = BitmapSize * 4;
        var pixels = new byte[stride * BitmapSize];
        double cx = BitmapSize * 0.5;
        double cy = BitmapSize * 0.5;
        double maxR = BitmapSize * 0.5 - 2.0;
        // Keep wheel recognizable even when brightness is very low.
        double previewV = Math.Max(0.18, _val);

        for (int y = 0; y < BitmapSize; y++)
        {
            for (int x = 0; x < BitmapSize; x++)
            {
                double dx = x - cx;
                double dy = y - cy;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                int idx = y * stride + x * 4;
                if (dist > maxR + 1.0)
                {
                    pixels[idx + 3] = 0;
                    continue;
                }

                double sat = Math.Clamp(dist / maxR, 0.0, 1.0);
                double hue = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                if (hue < 0) hue += 360.0;

                var (r, g, b) = ColorMath.HsvToRgb(hue, sat, previewV);
                byte a = dist <= maxR ? (byte)255 : (byte)Math.Clamp((int)((maxR + 1.0 - dist) * 255.0), 0, 255);
                pixels[idx + 0] = b;
                pixels[idx + 1] = g;
                pixels[idx + 2] = r;
                pixels[idx + 3] = a;
            }
        }

        bmp.WritePixels(new Int32Rect(0, 0, BitmapSize, BitmapSize), pixels, stride, 0);
        bmp.Freeze();
        _bitmap = bmp;
    }
}
