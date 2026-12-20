using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PPTBoard.App.Board;
using PPTBoard.App.Interop;
using PPTBoard.Core.Geometry;
using PPTBoard.Ink;

namespace PPTBoard.App.Host;

/// <summary>
/// 放映水彩笔覆盖层：透明全屏窗口，只负责墨迹输入/绘制；
/// 拿起笔时接收指针，放下笔时 WS_EX_TRANSPARENT 点击穿透，笔迹仍留在幻灯片上。
/// 位于主 dock / 弹层之下，由 SlideshowHost 的 WindowStack 排 Z 序。
/// </summary>
public partial class SlideshowInkWindow : OverlayWindow
{
    private const int MousePointerId = 0x7FFF;
    private const int PenBase = 0x10000;
    private const int TouchBase = 0x20000;

    private readonly InkEngine _engine;
    private readonly HashSet<int> _active = new();
    private bool _mouseDown;
    private bool _annotating;

    public SlideshowInkWindow(LayoutSpec layout, InkEngine engine)
    {
        InitializeComponent();
        Left = 0;
        Top = 0;
        Width = layout.ScreenWidth;
        Height = layout.ScreenHeight;
        _engine = engine;
        HookInput();
        Ink.Attach(engine);
    }

    /// <summary>true=拿起水彩笔，覆盖层接收指针；false=放下，点击穿透给放映窗口。</summary>
    public bool Annotating => _annotating;

    public void SetAnnotating(bool on)
    {
        if (_annotating == on)
        {
            ApplyMode();
            if (on) RaiseTopmost();
            return;
        }

        _annotating = on;
        if (!on)
        {
            _engine.CancelActivePointers();
            _active.Clear();
            _mouseDown = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (IsStylusCaptured) ReleaseStylusCapture();
            ReleaseAllTouchCaptures();
        }
        ApplyMode();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyMode();
    }

    private void ApplyMode()
    {
        if (Handle == IntPtr.Zero) return;
        SetClickThrough(!_annotating);
        Cursor = _annotating ? Cursors.Pen : Cursors.Arrow;
        if (_annotating) RaiseTopmost();
    }

    private void HookInput()
    {
        StylusDown += OnStylusDown;
        StylusMove += OnStylusMove;
        StylusUp += OnStylusUp;
        LostStylusCapture += OnLostStylusCapture;

        TouchDown += OnTouchDown;
        TouchMove += OnTouchMove;
        TouchUp += OnTouchUp;
        LostTouchCapture += OnLostTouchCapture;

        LostMouseCapture += OnLostMouseCapture;
    }

    private static bool TryLastStylusPoint(StylusEventArgs e, IInputElement relativeTo, out Point point)
    {
        var points = e.GetStylusPoints(relativeTo);
        if (points.Count == 0)
        {
            point = default;
            return false;
        }
        point = new Point(points[points.Count - 1].X, points[points.Count - 1].Y);
        return true;
    }

    private void OnStylusDown(object sender, StylusEventArgs e)
    {
        if (!_annotating) return;
        var device = e.StylusDevice;
        if (device is null) return;
        if (device.TabletDevice?.Type == TabletDeviceType.Touch) return;
        if (!TryLastStylusPoint(e, this, out var p)) return;

        int id = PenBase | (int)device.Id;
        if (!_engine.PointerDown(id, p.X, p.Y)) return;

        _active.Add(id);
        CaptureStylus();
        Log.Info($"slide pen down id={id} at {p.X:0.0},{p.Y:0.0}");
        e.Handled = true;
    }

    private void OnStylusMove(object sender, StylusEventArgs e)
    {
        if (!_annotating) return;
        var device = e.StylusDevice;
        if (device is null) return;
        if (device.TabletDevice?.Type == TabletDeviceType.Touch) return;

        int id = PenBase | (int)device.Id;
        if (!_active.Contains(id)) return;

        foreach (var point in e.GetStylusPoints(this))
            _engine.PointerMove(id, point.X, point.Y);
        e.Handled = true;
    }

    private void OnStylusUp(object sender, StylusEventArgs e)
    {
        var device = e.StylusDevice;
        if (device is null) return;
        int id = PenBase | (int)device.Id;
        if (_active.Contains(id))
        {
            if (TryLastStylusPoint(e, this, out var p))
                _engine.PointerMove(id, p.X, p.Y);
            _active.Remove(id);
            _engine.PointerUp(id);
            Log.Info($"slide pen up id={id}");
        }
        ReleaseStylusCapture();
        e.Handled = true;
    }

    private void OnLostStylusCapture(object sender, StylusEventArgs e)
    {
        var device = e.StylusDevice;
        if (device is null) return;
        int id = PenBase | (int)device.Id;
        if (_active.Remove(id))
        {
            _engine.PointerCancel(id);
            Log.Info($"slide pen capture lost id={id}");
        }
    }

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        if (!_annotating) return;
        var p = e.GetTouchPoint(this).Position;
        int id = TouchBase | (int)e.TouchDevice.Id;
        if (!_engine.PointerDown(id, p.X, p.Y)) return;

        _active.Add(id);
        CaptureTouch(e.TouchDevice);
        Log.Info($"slide touch down id={id} at {p.X:0.0},{p.Y:0.0}");
        e.Handled = true;
    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        if (!_annotating) return;
        int id = TouchBase | (int)e.TouchDevice.Id;
        if (!_active.Contains(id)) return;

        var p = e.GetTouchPoint(this).Position;
        _engine.PointerMove(id, p.X, p.Y);
        e.Handled = true;
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        int id = TouchBase | (int)e.TouchDevice.Id;
        if (_active.Contains(id))
        {
            var p = e.GetTouchPoint(this).Position;
            _engine.PointerMove(id, p.X, p.Y);
            _active.Remove(id);
            _engine.PointerUp(id);
            Log.Info($"slide touch up id={id}");
        }
        ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    private void OnLostTouchCapture(object? sender, TouchEventArgs e)
    {
        int id = TouchBase | (int)e.TouchDevice.Id;
        if (_active.Remove(id))
        {
            _engine.PointerCancel(id);
            Log.Info($"slide touch capture lost id={id}");
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!_annotating || e.StylusDevice is not null || _active.Count > 0 || _mouseDown) return;

        var p = e.GetPosition(this);
        if (!_engine.PointerDown(MousePointerId, p.X, p.Y)) return;

        _mouseDown = true;
        _active.Add(MousePointerId);
        CaptureMouse();
        Log.Info($"slide mouse down at {p.X:0.0},{p.Y:0.0}");
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_mouseDown || e.StylusDevice is not null) return;
        var p = e.GetPosition(this);
        _engine.PointerMove(MousePointerId, p.X, p.Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_mouseDown) return;

        var p = e.GetPosition(this);
        _engine.PointerMove(MousePointerId, p.X, p.Y);
        _mouseDown = false;
        _active.Remove(MousePointerId);
        ReleaseMouseCapture();
        _engine.PointerUp(MousePointerId);
        Log.Info($"slide mouse up at {p.X:0.0},{p.Y:0.0}");
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_mouseDown) return;
        _mouseDown = false;
        _active.Remove(MousePointerId);
        _engine.PointerCancel(MousePointerId);
        Log.Info("slide mouse capture lost");
    }
}
