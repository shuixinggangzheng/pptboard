using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PPTBoard.App.Host;

namespace PPTBoard.App.Board;

public partial class ClearSliderWindow : OverlayWindow
{
    private bool _draggingMouse;
    private TouchDevice? _dragTouch;
    private int _dragStylusId = -1;
    private double _startX;

    public event Action? Cleared;

    public ClearSliderWindow()
    {
        InitializeComponent();

        Thumb.MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null) return;
            _draggingMouse = true;
            _startX = e.GetPosition(Track).X - ThumbTransform.X;
            Thumb.CaptureMouse();
            e.Handled = true;
        };
        Thumb.MouseMove += (_, e) =>
        {
            if (!_draggingMouse || e.StylusDevice is not null) return;
            UpdateThumb(e.GetPosition(Track).X - _startX);
            e.Handled = true;
        };
        Thumb.MouseLeftButtonUp += (_, e) =>
        {
            if (!_draggingMouse || e.StylusDevice is not null) return;
            _draggingMouse = false;
            Thumb.ReleaseMouseCapture();
            FinishDrag();
            e.Handled = true;
        };

        Thumb.TouchDown += (_, e) =>
        {
            _dragTouch = e.TouchDevice;
            _startX = e.GetTouchPoint(Track).Position.X - ThumbTransform.X;
            Thumb.CaptureTouch(e.TouchDevice);
            e.Handled = true;
        };
        Thumb.TouchMove += (_, e) =>
        {
            if (_dragTouch?.Id != e.TouchDevice.Id) return;
            UpdateThumb(e.GetTouchPoint(Track).Position.X - _startX);
            e.Handled = true;
        };
        Thumb.TouchUp += (_, e) =>
        {
            if (_dragTouch?.Id != e.TouchDevice.Id) return;
            Thumb.ReleaseTouchCapture(e.TouchDevice);
            _dragTouch = null;
            FinishDrag();
            e.Handled = true;
        };
        Thumb.LostTouchCapture += (_, e) =>
        {
            if (_dragTouch?.Id != e.TouchDevice.Id) return;
            _dragTouch = null;
            FinishDrag();
        };

        Thumb.StylusDown += (_, e) =>
        {
            if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch) return;
            _dragStylusId = e.StylusDevice.Id;
            _startX = e.GetPosition(Track).X - ThumbTransform.X;
            Thumb.CaptureStylus();
            e.Handled = true;
        };
        Thumb.StylusMove += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            UpdateThumb(e.GetPosition(Track).X - _startX);
            e.Handled = true;
        };
        Thumb.StylusUp += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            _dragStylusId = -1;
            if (Thumb.IsStylusCaptured) Thumb.ReleaseStylusCapture();
            FinishDrag();
            e.Handled = true;
        };
        Thumb.LostStylusCapture += (_, _) =>
        {
            if (_dragStylusId == -1) return;
            _dragStylusId = -1;
            FinishDrag();
        };
    }

    public UIElement VisualRoot => Root;

    private double MaxTravel => Math.Max(1.0, (Track.ActualWidth > 0 ? Track.ActualWidth : 288.0) - Thumb.Width);

    public void Reset()
    {
        ThumbTransform.BeginAnimation(TranslateTransform.XProperty, null);
        ThumbTransform.X = 0;
    }

    private void UpdateThumb(double x)
    {
        ThumbTransform.BeginAnimation(TranslateTransform.XProperty, null);
        ThumbTransform.X = Math.Clamp(x, 0.0, MaxTravel);
    }

    private void FinishDrag()
    {
        if (ThumbTransform.X >= MaxTravel * 0.85)
        {
            Reset();
            Hide();
            Cleared?.Invoke();
            return;
        }

        var anim = new DoubleAnimation(ThumbTransform.X, 0, TimeSpan.FromMilliseconds(160));
        ThumbTransform.BeginAnimation(TranslateTransform.XProperty, anim);
    }
}
