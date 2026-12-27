using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace PPTBoard.App.Host;

public class OverlayWindow : Window
{
    private const double TouchButtonSlipTolerance = 24.0;
    private const double ScrollCancelThreshold = 14.0;

    private sealed record PressedControl(
        ButtonBase Button,
        Point StartPosInWindow,
        double SavedOpacity,
        bool InScrollViewer,
        bool Captured);

    private readonly Dictionary<int, PressedControl> _touchButtons = [];
    private readonly Dictionary<int, PressedControl> _stylusButtons = [];
    private readonly Dictionary<int, Slider> _touchSliders = [];
    private readonly Dictionary<int, Slider> _stylusSliders = [];

    public nint Hwnd { get; private set; }

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        UseLayoutRounding = true;

        // Disable Windows 10 touch gesture delays, right-click hold rings, and flick interference on IR touchscreens.
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        // Directly handle Touch/Stylus on ButtonBase and Slider across all WS_EX_NOACTIVATE overlay windows,
        // bypassing fragile WPF touch-to-mouse promotion on Windows 10 IR touchscreens.
        PreviewTouchDown += OnOverlayPreviewTouchDown;
        PreviewTouchMove += OnOverlayPreviewTouchMove;
        PreviewTouchUp += OnOverlayPreviewTouchUp;
        LostTouchCapture += OnOverlayLostTouchCapture;

        PreviewStylusDown += OnOverlayPreviewStylusDown;
        PreviewStylusMove += OnOverlayPreviewStylusMove;
        PreviewStylusUp += OnOverlayPreviewStylusUp;
        LostStylusCapture += OnOverlayLostStylusCapture;

        PreviewMouseLeftButtonDown += OnPreviewMouseButtonForTouchGuard;
        PreviewMouseLeftButtonUp += OnPreviewMouseButtonForTouchGuard;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Hwnd = new WindowInteropHelper(this).Handle;
        if (Hwnd != 0)
        {
            long exStyle = Win32.GetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE);
            exStyle |= Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW;
            Win32.SetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE, exStyle);
        }
    }

    public void ApplyRect(Core.Models.RectD rect)
    {
        Left = rect.X;
        Top = rect.Y;
        Width = rect.Width;
        Height = rect.Height;
    }

    public static bool IsWithinTouchTolerance(double width, double height, Point pt, double tol = TouchButtonSlipTolerance)
    {
        var rect = new Rect(-tol, -tol, Math.Max(0.0, width) + tol * 2.0, Math.Max(0.0, height) + tol * 2.0);
        return rect.Contains(pt);
    }

    public static void InvokeButtonClick(ButtonBase btn)
    {
        btn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, btn));
        if (btn.Command is { } cmd && cmd.CanExecute(btn.CommandParameter))
            cmd.Execute(btn.CommandParameter);
    }

    public static void UpdateSliderFromPoint(Slider slider, Point posInSlider, double? widthOverride = null)
    {
        double w = widthOverride ?? (slider.ActualWidth > 0 ? slider.ActualWidth : slider.Width);
        if (double.IsNaN(w) || w <= 1.0)
            return;

        double ratio = Math.Clamp(posInSlider.X / w, 0.0, 1.0);
        slider.Value = slider.Minimum + ratio * (slider.Maximum - slider.Minimum);
    }

    private void OnOverlayPreviewTouchDown(object? sender, TouchEventArgs e)
    {
        int id = e.TouchDevice.Id;

        var slider = FindInteractiveSlider(e.OriginalSource);
        if (slider is not null && slider.IsEnabled)
        {
            _touchSliders[id] = slider;
            slider.CaptureTouch(e.TouchDevice);
            UpdateSliderFromPoint(slider, e.GetTouchPoint(slider).Position);
            e.Handled = true;
            return;
        }

        var btn = FindInteractiveButton(e.OriginalSource);
        if (btn is null || !btn.IsEnabled)
            return;

        bool inScroll = IsInsideScrollViewer(btn);
        double savedOpacity = btn.Opacity;
        bool captured = false;
        if (!inScroll)
            captured = btn.CaptureTouch(e.TouchDevice);

        btn.Opacity = savedOpacity * 0.75;
        _touchButtons[id] = new PressedControl(btn, e.GetTouchPoint(this).Position, savedOpacity, inScroll, captured);

        if (!inScroll)
            e.Handled = true;
    }

    private void OnOverlayPreviewTouchMove(object? sender, TouchEventArgs e)
    {
        int id = e.TouchDevice.Id;

        if (_touchSliders.TryGetValue(id, out var slider))
        {
            UpdateSliderFromPoint(slider, e.GetTouchPoint(slider).Position);
            e.Handled = true;
            return;
        }

        if (_touchButtons.TryGetValue(id, out var rec) && rec.InScrollViewer)
        {
            var cur = e.GetTouchPoint(this).Position;
            double dx = cur.X - rec.StartPosInWindow.X;
            double dy = cur.Y - rec.StartPosInWindow.Y;
            if (dx * dx + dy * dy > ScrollCancelThreshold * ScrollCancelThreshold)
            {
                _touchButtons.Remove(id);
                rec.Button.Opacity = rec.SavedOpacity;
            }
        }
    }

    private void OnOverlayPreviewTouchUp(object? sender, TouchEventArgs e)
    {
        int id = e.TouchDevice.Id;

        if (_touchSliders.Remove(id, out var slider))
        {
            UpdateSliderFromPoint(slider, e.GetTouchPoint(slider).Position);
            slider.ReleaseTouchCapture(e.TouchDevice);
            e.Handled = true;
            return;
        }

        if (!_touchButtons.Remove(id, out var rec))
            return;

        // Restore opacity BEFORE invoking Click so handlers that update Opacity keep their new value.
        rec.Button.Opacity = rec.SavedOpacity;
        if (rec.Captured)
            rec.Button.ReleaseTouchCapture(e.TouchDevice);

        var posInWindow = e.GetTouchPoint(this).Position;
        var posInBtn = e.GetTouchPoint(rec.Button).Position;
        bool scrollOk = !rec.InScrollViewer ||
                        DistanceSq(posInWindow, rec.StartPosInWindow) <= ScrollCancelThreshold * ScrollCancelThreshold;

        if (scrollOk && rec.Button.IsEnabled &&
            IsWithinTouchTolerance(rec.Button.ActualWidth, rec.Button.ActualHeight, posInBtn))
        {
            AppLog.Info($"touch button click name={rec.Button.Name}");
            InvokeButtonClick(rec.Button);
        }

        e.Handled = true;
    }

    private void OnOverlayLostTouchCapture(object? sender, TouchEventArgs e)
    {
        int id = e.TouchDevice.Id;
        _touchSliders.Remove(id);

        if (_touchButtons.Remove(id, out var rec))
            rec.Button.Opacity = rec.SavedOpacity;
    }

    private void OnOverlayPreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;

        int id = e.StylusDevice.Id;

        var slider = FindInteractiveSlider(e.OriginalSource);
        if (slider is not null && slider.IsEnabled)
        {
            _stylusSliders[id] = slider;
            slider.CaptureStylus();
            UpdateSliderFromPoint(slider, e.GetPosition(slider));
            e.Handled = true;
            return;
        }

        var btn = FindInteractiveButton(e.OriginalSource);
        if (btn is null || !btn.IsEnabled)
            return;

        bool inScroll = IsInsideScrollViewer(btn);
        double savedOpacity = btn.Opacity;
        bool captured = false;
        if (!inScroll)
            captured = btn.CaptureStylus();

        btn.Opacity = savedOpacity * 0.75;
        _stylusButtons[id] = new PressedControl(btn, e.GetPosition(this), savedOpacity, inScroll, captured);

        if (!inScroll)
            e.Handled = true;
    }

    private void OnOverlayPreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;

        int id = e.StylusDevice.Id;
        if (_stylusSliders.TryGetValue(id, out var slider))
        {
            UpdateSliderFromPoint(slider, e.GetPosition(slider));
            e.Handled = true;
            return;
        }

        if (_stylusButtons.TryGetValue(id, out var rec) && rec.InScrollViewer)
        {
            var cur = e.GetPosition(this);
            if (DistanceSq(cur, rec.StartPosInWindow) > ScrollCancelThreshold * ScrollCancelThreshold)
            {
                _stylusButtons.Remove(id);
                rec.Button.Opacity = rec.SavedOpacity;
            }
        }
    }

    private void OnOverlayPreviewStylusUp(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;

        int id = e.StylusDevice.Id;
        if (_stylusSliders.Remove(id, out var slider))
        {
            UpdateSliderFromPoint(slider, e.GetPosition(slider));
            if (slider.IsStylusCaptured)
                slider.ReleaseStylusCapture();
            e.Handled = true;
            return;
        }

        if (!_stylusButtons.Remove(id, out var rec))
            return;

        rec.Button.Opacity = rec.SavedOpacity;
        if (rec.Captured && rec.Button.IsStylusCaptured)
            rec.Button.ReleaseStylusCapture();

        var posInWindow = e.GetPosition(this);
        var posInBtn = e.GetPosition(rec.Button);
        bool scrollOk = !rec.InScrollViewer ||
                        DistanceSq(posInWindow, rec.StartPosInWindow) <= ScrollCancelThreshold * ScrollCancelThreshold;

        if (scrollOk && rec.Button.IsEnabled &&
            IsWithinTouchTolerance(rec.Button.ActualWidth, rec.Button.ActualHeight, posInBtn))
        {
            AppLog.Info($"stylus button click name={rec.Button.Name}");
            InvokeButtonClick(rec.Button);
        }

        e.Handled = true;
    }

    private void OnOverlayLostStylusCapture(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;

        int id = e.StylusDevice.Id;
        _stylusSliders.Remove(id);

        if (_stylusButtons.Remove(id, out var rec))
            rec.Button.Opacity = rec.SavedOpacity;
    }

    private void OnPreviewMouseButtonForTouchGuard(object sender, MouseButtonEventArgs e)
    {
        // Suppress synthetic touch/stylus-promoted mouse events on ButtonBase/Slider so taps never double-fire.
        if (e.StylusDevice is null)
            return;

        if (FindInteractiveButton(e.OriginalSource) is not null ||
            FindInteractiveSlider(e.OriginalSource) is not null)
        {
            e.Handled = true;
        }
    }

    private static ButtonBase? FindInteractiveButton(object? source)
    {
        var cur = source as DependencyObject;
        while (cur is not null)
        {
            if (cur is ButtonBase btn)
                return btn;
            cur = GetParent(cur);
        }
        return null;
    }

    private static Slider? FindInteractiveSlider(object? source)
    {
        var cur = source as DependencyObject;
        while (cur is not null)
        {
            if (cur is Slider slider)
                return slider;
            if (cur is Border border && border.Child is Slider wrappedSlider)
                return wrappedSlider;
            cur = GetParent(cur);
        }
        return null;
    }

    private static bool IsInsideScrollViewer(DependencyObject d)
    {
        var cur = GetParent(d);
        while (cur is not null)
        {
            if (cur is ScrollViewer)
                return true;
            cur = GetParent(cur);
        }
        return false;
    }

    private static DependencyObject? GetParent(DependencyObject cur) =>
        cur is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(cur)
            : LogicalTreeHelper.GetParent(cur);

    private static double DistanceSq(Point a, Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}
