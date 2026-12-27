using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PPTBoard.Core.Models;

namespace PPTBoard.App.Host;

public sealed class PopoverCatcherWindow : OverlayWindow
{
    public event Action? ClickedOutside;

    public PopoverCatcherWindow()
    {
        Title = "PPTBoard Catcher";
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        PreviewMouseDown += OnPointerDown;
        PreviewTouchDown += OnTouchDown;
        PreviewStylusDown += OnStylusDown;
    }

    public void Cover(RectD screenRect)
    {
        ApplyRect(screenRect);
    }

    public void ApplyExcludeRect(nint targetHwnd)
    {
        if (Hwnd == 0)
            return;

        if (targetHwnd == 0 ||
            !Win32.GetWindowRect(Hwnd, out var selfRect) ||
            !Win32.GetWindowRect(targetHwnd, out var holeRect))
        {
            ClearRegion();
            return;
        }

        int relL = holeRect.Left - selfRect.Left;
        int relT = holeRect.Top - selfRect.Top;
        int relR = holeRect.Right - selfRect.Left;
        int relB = holeRect.Bottom - selfRect.Top;

        nint full = Win32.CreateRectRgn(0, 0, selfRect.Width, selfRect.Height);
        nint hole = Win32.CreateRectRgn(relL, relT, relR, relB);
        nint result = Win32.CreateRectRgn(0, 0, 0, 0);

        if (full != 0 && hole != 0 && result != 0)
        {
            Win32.CombineRgn(result, full, hole, Win32.RGN_DIFF);
            // SetWindowRgn takes ownership of result on success.
            if (Win32.SetWindowRgn(Hwnd, result, true) == 0)
                Win32.DeleteObject(result);
        }
        else
        {
            if (result != 0) Win32.DeleteObject(result);
        }

        if (full != 0) Win32.DeleteObject(full);
        if (hole != 0) Win32.DeleteObject(hole);
    }

    public void ClearRegion()
    {
        if (Hwnd != 0)
            Win32.SetWindowRgn(Hwnd, 0, true);
    }

    private void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null)
            return;
        e.Handled = true;
        ClickedOutside?.Invoke();
    }

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        ClickedOutside?.Invoke();
    }

    private void OnStylusDown(object sender, StylusDownEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;
        e.Handled = true;
        ClickedOutside?.Invoke();
    }
}
