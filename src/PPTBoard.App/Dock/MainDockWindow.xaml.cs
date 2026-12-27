using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PPTBoard.App.Host;
using PPTBoard.Core.Layout;
using PPTBoard.Core.Models;
using PPTBoard.Core.Theme;

namespace PPTBoard.App.Dock;

public partial class MainDockWindow : OverlayWindow
{
    private readonly DispatcherTimer _longPressTimer;
    private readonly Border[] _buttons;
    private int _pressedIndex = -1;
    private int _activeTouchId = -1;
    private int _activeStylusId = -1;
    private bool _longPressFired;
    private bool _longPressEnabled = true;
    private bool _canNavigate = true;
    private bool _canPen = true;
    private bool _boardOpen;

    public event Action? PointerRequested;
    public event Action? PrevRequested;
    public event Action? NextRequested;
    public event Action? PenRequested;
    public event Action? PenLongPressed;
    public event Action? EraserRequested;
    public event Action? BoardRequested;
    public event Action? ToolsRequested;
    public event Action? EndShowRequested;

    public MainDockWindow()
    {
        InitializeComponent();
        _buttons = [BtnPointer, BtnPrev, BtnNext, BtnPen, BtnEraser, BtnBoard, BtnTools, BtnEnd];
        _longPressTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(ThemeTokens.LongPressMs)
        };
        _longPressTimer.Tick += OnLongPressTick;
        SetColor(PenStyle.Default.Color);
        SetActiveToolState(pointerActive: true, penActive: false, eraserActive: false);
    }

    public UIElement VisualRoot => Root;

    public Brush CurrentPenColorBrush => PenColorIndicator.Fill;

    public bool IsPointerActive { get; private set; }
    public bool IsPenActive { get; private set; }
    public bool IsEraserActive { get; private set; }
    public bool IsToolsActive { get; private set; }

    public bool IsButtonEnabled(int index) => index switch
    {
        0 => !_boardOpen, // Pointer (only in slideshow mode)
        1 => !_boardOpen && _canNavigate, // Prev
        2 => !_boardOpen && _canNavigate, // Next
        3 => _boardOpen || _canPen, // Watercolor Pen (2nd click opens color panel)
        4 => true, // Eraser (board fine eraser or Ctrl+E)
        5 => true, // Board
        6 => true, // More Tools (...)
        7 => !_boardOpen && _canNavigate, // EndShow
        _ => false
    };

    public void SetColor(InkColor color)
    {
        PenColorIndicator.Fill = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
    }

    public void SetBoardMode(bool boardOpen, bool canNavigate, bool canPen)
    {
        _boardOpen = boardOpen;
        _canNavigate = canNavigate;
        _canPen = canPen;
        _longPressEnabled = !boardOpen;

        for (int i = 0; i < _buttons.Length; i++)
        {
            bool enabled = IsButtonEnabled(i);
            _buttons[i].Opacity = enabled ? 1.0 : 0.35;
        }

        BtnBoard.Background = boardOpen
            ? new SolidColorBrush(Color.FromArgb(0xCC, 0x1E, 0x88, 0xE5))
            : Brushes.Transparent;
    }

    public void SetActiveToolState(bool pointerActive, bool penActive, bool eraserActive)
    {
        IsPointerActive = pointerActive;
        IsPenActive = penActive;
        IsEraserActive = eraserActive;

        BtnPointer.Background = pointerActive
            ? new SolidColorBrush(Color.FromArgb(0xCC, 0x2B, 0x7F, 0xFF))
            : Brushes.Transparent;
        BtnPen.Background = penActive
            ? new SolidColorBrush(Color.FromArgb(0x66, 0xE5, 0x39, 0x35))
            : Brushes.Transparent;
        BtnEraser.Background = eraserActive
            ? new SolidColorBrush(Color.FromArgb(0x66, 0xE5, 0x39, 0x35))
            : Brushes.Transparent;
    }

    public void SetToolsActive(bool active)
    {
        IsToolsActive = active;
        BtnTools.Background = active
            ? new SolidColorBrush(Color.FromArgb(0xCC, 0x2B, 0x7F, 0xFF))
            : Brushes.Transparent;
    }

    public void ShowDock()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 0.0;
        if (!IsVisible)
            Show();

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(ThemeTokens.DockFadeMs));
        BeginAnimation(OpacityProperty, fadeIn);
        AppLog.Info($"ShowDock rect=({Left:F0},{Top:F0},{Width:F0}x{Height:F0}) topmost={Topmost}");
    }

    public void HideDock()
    {
        _longPressTimer.Stop();
        _pressedIndex = -1;
        _longPressFired = false;

        if (!IsVisible)
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 0.0;
            return;
        }

        var fadeOut = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(ThemeTokens.DockFadeMs));
        fadeOut.Completed += (_, _) =>
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 0.0;
            Hide();
            AppLog.Info("dock hidden");
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    public bool SimulatePress(int index, bool longPress = false)
    {
        if (!IsButtonEnabled(index))
            return false;

        if (index == 3 && longPress)
        {
            if (!_longPressEnabled)
                return false;
            PenLongPressed?.Invoke();
            return true;
        }

        DispatchButton(index);
        return true;
    }

    private void BeginDockPress(double x)
    {
        int idx = LayoutSpec.NearestDockButtonIndex(x, _buttons.Length);
        _pressedIndex = idx;
        _longPressFired = false;

        if (idx == 3 && _longPressEnabled && IsButtonEnabled(3))
        {
            _longPressTimer.Stop();
            _longPressTimer.Start();
        }
    }

    private void EndDockPress(bool cancel = false)
    {
        _longPressTimer.Stop();
        int idx = _pressedIndex;
        bool suppressed = _longPressFired || cancel;
        _pressedIndex = -1;
        _longPressFired = false;

        if (!suppressed && idx >= 0 && IsButtonEnabled(idx))
            DispatchButton(idx);
    }

    private void OnDockTouchDown(object? sender, TouchEventArgs e)
    {
        if (_activeTouchId != -1)
            return;
        _activeTouchId = e.TouchDevice.Id;
        Root.CaptureTouch(e.TouchDevice);
        BeginDockPress(e.GetTouchPoint(Root).Position.X);
        e.Handled = true;
    }

    private void OnDockTouchUp(object? sender, TouchEventArgs e)
    {
        if (e.TouchDevice.Id != _activeTouchId)
            return;
        _activeTouchId = -1;
        Root.ReleaseTouchCapture(e.TouchDevice);
        EndDockPress();
        e.Handled = true;
    }

    private void OnDockLostTouchCapture(object? sender, TouchEventArgs e)
    {
        if (e.TouchDevice.Id != _activeTouchId)
            return;
        _activeTouchId = -1;
        EndDockPress(cancel: true);
    }

    private void OnDockStylusDown(object sender, StylusDownEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch || _activeStylusId != -1 || _activeTouchId != -1)
            return;
        _activeStylusId = e.StylusDevice.Id;
        Root.CaptureStylus();
        BeginDockPress(e.GetPosition(Root).X);
        e.Handled = true;
    }

    private void OnDockStylusUp(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice.Id != _activeStylusId)
            return;
        _activeStylusId = -1;
        if (Root.IsStylusCaptured)
            Root.ReleaseStylusCapture();
        EndDockPress();
        e.Handled = true;
    }

    private void OnDockLostStylusCapture(object sender, StylusEventArgs e)
    {
        if (_activeStylusId == -1)
            return;
        _activeStylusId = -1;
        EndDockPress(cancel: true);
    }

    private void OnDockMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null || _activeTouchId != -1 || _activeStylusId != -1)
            return;
        Root.CaptureMouse();
        BeginDockPress(e.GetPosition(Root).X);
        e.Handled = true;
    }

    private void OnDockMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null || !Root.IsMouseCaptured)
            return;
        Root.ReleaseMouseCapture();
        EndDockPress();
        e.Handled = true;
    }

    private void OnDockMouseLeave(object sender, MouseEventArgs e)
    {
        if (!Root.IsMouseCaptured && _activeTouchId == -1 && _activeStylusId == -1)
        {
            _longPressTimer.Stop();
            _pressedIndex = -1;
        }
    }

    private void OnLongPressTick(object? sender, EventArgs e)
    {
        _longPressTimer.Stop();
        if (_pressedIndex == 3 && _longPressEnabled && IsButtonEnabled(3))
        {
            _longPressFired = true;
            AppLog.Info("dock pen long-press fired");
            PenLongPressed?.Invoke();
        }
    }

    private void DispatchButton(int index)
    {
        switch (index)
        {
            case 0:
                AppLog.Info("dock pointer clicked");
                PointerRequested?.Invoke();
                break;
            case 1:
                AppLog.Info("dock prev clicked");
                PrevRequested?.Invoke();
                break;
            case 2:
                AppLog.Info("dock next clicked");
                NextRequested?.Invoke();
                break;
            case 3:
                AppLog.Info("dock pen clicked");
                PenRequested?.Invoke();
                break;
            case 4:
                AppLog.Info("dock eraser clicked");
                EraserRequested?.Invoke();
                break;
            case 5:
                AppLog.Info("dock board clicked");
                BoardRequested?.Invoke();
                break;
            case 6:
                AppLog.Info("dock tools clicked");
                ToolsRequested?.Invoke();
                break;
            case 7:
                AppLog.Info("dock end clicked");
                EndShowRequested?.Invoke();
                break;
        }
    }
}
