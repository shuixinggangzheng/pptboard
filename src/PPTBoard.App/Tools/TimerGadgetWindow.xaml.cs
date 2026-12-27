using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PPTBoard.App.Host;

namespace PPTBoard.App.Tools;

public partial class TimerGadgetWindow : OverlayWindow
{
    private readonly DispatcherTimer _timer;
    private bool _isCountdown = true;
    private bool _isRunning;
    private bool _alarmActive;
    private int _countdownPresetSeconds = 300;
    private int _remainingSeconds = 300;
    private int _elapsedSeconds;

    private bool _draggingMouse;
    private int _dragTouchId = -1;
    private int _dragStylusId = -1;
    private Point _dragStartScreen;
    private Point _dragStartWindow;

    public TimerGadgetWindow()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;

        HourWheel.ValueChanged += _ => OnWheelChanged();
        MinuteWheel.ValueChanged += _ => OnWheelChanged();
        SecondWheel.ValueChanged += _ => OnWheelChanged();

        SyncWheelsFromSeconds(_remainingSeconds);
        HookDrag();
        UpdateUi();
    }

    public UIElement VisualRoot => Root;
    public int RemainingSeconds => _remainingSeconds;

    public void SetCountdownTime(int hours, int minutes, int seconds)
    {
        _timer.Stop();
        _isRunning = false;
        _alarmActive = false;
        _isCountdown = true;
        int total = Math.Clamp(hours * 3600 + minutes * 60 + seconds, 0, 23 * 3600 + 59 * 60 + 59);
        _remainingSeconds = total;
        _countdownPresetSeconds = total;
        SyncWheelsFromSeconds(total);
        UpdateUi();
    }

    public void StopAndReset()
    {
        _timer.Stop();
        _isRunning = false;
        _alarmActive = false;
        _remainingSeconds = _countdownPresetSeconds;
        _elapsedSeconds = 0;
        SyncWheelsFromSeconds(_remainingSeconds);
        UpdateUi();
    }

    private void SyncWheelsFromSeconds(int totalSeconds)
    {
        totalSeconds = Math.Clamp(totalSeconds, 0, 23 * 3600 + 59 * 60 + 59);
        HourWheel.SetValueSilent(totalSeconds / 3600);
        MinuteWheel.SetValueSilent((totalSeconds % 3600) / 60);
        SecondWheel.SetValueSilent(totalSeconds % 60);
    }

    private void OnWheelChanged()
    {
        if (!_isCountdown || _isRunning)
            return;
        _alarmActive = false;
        int total = HourWheel.Value * 3600 + MinuteWheel.Value * 60 + SecondWheel.Value;
        _remainingSeconds = total;
        _countdownPresetSeconds = total;
        UpdateUi();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_isCountdown)
        {
            if (_remainingSeconds > 0)
            {
                _remainingSeconds--;
                if (_remainingSeconds is >= 1 and <= 3)
                {
                    TimerSoundSynthesizer.PlayCountdownBeep();
                }
                else if (_remainingSeconds == 0)
                {
                    _timer.Stop();
                    _isRunning = false;
                    _alarmActive = true;
                    TimerSoundSynthesizer.PlayFinishAlarm();
                }
            }
        }
        else
        {
            _elapsedSeconds++;
        }
        UpdateUi();
    }

    private void UpdateUi()
    {
        int sec = _isCountdown ? _remainingSeconds : _elapsedSeconds;
        int hrs = sec / 3600;
        int min = (sec % 3600) / 60;
        int rem = sec % 60;
        TimeDisplay.Text = $"{hrs:00} : {min:00} : {rem:00}";

        bool showWheels = _isCountdown && !_isRunning && !_alarmActive;
        WheelPickerArea.Visibility = showWheels ? Visibility.Visible : Visibility.Collapsed;
        ReadoutArea.Visibility = showWheels ? Visibility.Collapsed : Visibility.Visible;
        CountdownPresets.Visibility = showWheels ? Visibility.Visible : Visibility.Collapsed;

        bool warning = _isCountdown && _remainingSeconds <= 10 && _remainingSeconds > 0;
        TimeDisplay.Foreground = (_alarmActive || warning)
            ? new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35))
            : new SolidColorBrush(Color.FromRgb(0x1C, 0x1E, 0x21));

        StatusHint.Text = _alarmActive ? "时间到！" : "";
        StatusHint.Visibility = _alarmActive ? Visibility.Visible : Visibility.Collapsed;

        var blue = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5));
        var slate = new SolidColorBrush(Color.FromRgb(0x47, 0x54, 0x67));
        BtnModeCountdown.Background = _isCountdown ? blue : Brushes.Transparent;
        BtnModeCountdown.Foreground = _isCountdown ? Brushes.White : slate;
        BtnModeStopwatch.Background = !_isCountdown ? blue : Brushes.Transparent;
        BtnModeStopwatch.Foreground = !_isCountdown ? Brushes.White : slate;

        BtnStartPause.Content = _isRunning ? "暂停" : "开始";
        BtnStartPause.IsEnabled = !_isCountdown || _isRunning || _remainingSeconds > 0 || (_alarmActive && _countdownPresetSeconds > 0);
        BtnStartPause.Opacity = BtnStartPause.IsEnabled ? 1.0 : 0.45;
        BtnStartPause.Background = _isRunning
            ? new SolidColorBrush(Color.FromRgb(0xF5, 0x7C, 0x00))
            : blue;
    }

    private void OnCountdownModeClick(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        _isRunning = false;
        _alarmActive = false;
        _isCountdown = true;
        _remainingSeconds = _countdownPresetSeconds;
        SyncWheelsFromSeconds(_remainingSeconds);
        UpdateUi();
    }

    private void OnStopwatchModeClick(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        _isRunning = false;
        _alarmActive = false;
        _isCountdown = false;
        _elapsedSeconds = 0;
        UpdateUi();
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int secs))
        {
            _alarmActive = false;
            _countdownPresetSeconds = secs;
            _remainingSeconds = secs;
            SyncWheelsFromSeconds(secs);
            UpdateUi();
        }
    }

    private void OnStartPauseClick(object sender, RoutedEventArgs e)
    {
        if (_isRunning)
        {
            _timer.Stop();
            _isRunning = false;
            SyncWheelsFromSeconds(_remainingSeconds);
        }
        else
        {
            if (_isCountdown)
            {
                if (_remainingSeconds == 0)
                {
                    if (_countdownPresetSeconds <= 0) return;
                    _remainingSeconds = _countdownPresetSeconds;
                }
                _alarmActive = false;
            }
            _isRunning = true;
            _timer.Start();
        }
        UpdateUi();
    }

    private void OnResetClick(object sender, RoutedEventArgs e) => StopAndReset();

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        _isRunning = false;
        Hide();
    }

    private static bool IsInteractiveChild(object? source)
    {
        var cur = source as DependencyObject;
        while (cur is not null)
        {
            if (cur is ButtonBase or WheelPickerControl) return true;
            cur = cur is Visual ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void HookDrag()
    {
        // Allow dragging from any non-button, non-wheel area on the card for effortless finger dragging.
        Root.MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null || IsInteractiveChild(e.OriginalSource)) return;
            _draggingMouse = true;
            _dragStartScreen = PointToScreen(e.GetPosition(this));
            _dragStartWindow = new Point(Left, Top);
            Root.CaptureMouse();
            e.Handled = true;
        };
        Root.MouseMove += (_, e) =>
        {
            if (!_draggingMouse || e.StylusDevice is not null) return;
            MoveByScreenPoint(PointToScreen(e.GetPosition(this)));
            e.Handled = true;
        };
        Root.MouseLeftButtonUp += (_, e) =>
        {
            if (!_draggingMouse) return;
            _draggingMouse = false;
            Root.ReleaseMouseCapture();
            e.Handled = true;
        };

        Root.TouchDown += (_, e) =>
        {
            if (IsInteractiveChild(e.OriginalSource) || _dragTouchId != -1) return;
            _dragTouchId = e.TouchDevice.Id;
            _dragStartScreen = PointToScreen(e.GetTouchPoint(this).Position);
            _dragStartWindow = new Point(Left, Top);
            Root.CaptureTouch(e.TouchDevice);
            e.Handled = true;
        };
        Root.TouchMove += (_, e) =>
        {
            if (e.TouchDevice.Id != _dragTouchId) return;
            MoveByScreenPoint(PointToScreen(e.GetTouchPoint(this).Position));
            e.Handled = true;
        };
        Root.TouchUp += (_, e) =>
        {
            if (e.TouchDevice.Id != _dragTouchId) return;
            _dragTouchId = -1;
            Root.ReleaseTouchCapture(e.TouchDevice);
            e.Handled = true;
        };
        Root.LostTouchCapture += (_, e) =>
        {
            if (e.TouchDevice.Id == _dragTouchId) _dragTouchId = -1;
        };

        Root.StylusDown += (_, e) =>
        {
            if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch || IsInteractiveChild(e.OriginalSource)) return;
            _dragStylusId = e.StylusDevice.Id;
            _dragStartScreen = PointToScreen(e.GetPosition(this));
            _dragStartWindow = new Point(Left, Top);
            Root.CaptureStylus();
            e.Handled = true;
        };
        Root.StylusMove += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            MoveByScreenPoint(PointToScreen(e.GetPosition(this)));
            e.Handled = true;
        };
        Root.StylusUp += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            _dragStylusId = -1;
            if (Root.IsStylusCaptured) Root.ReleaseStylusCapture();
            e.Handled = true;
        };
    }

    private void MoveByScreenPoint(Point currentScreen)
    {
        double dpiX = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double dpiY = VisualTreeHelper.GetDpi(this).DpiScaleY;
        Left = _dragStartWindow.X + (currentScreen.X - _dragStartScreen.X) / dpiX;
        Top = _dragStartWindow.Y + (currentScreen.Y - _dragStartScreen.Y) / dpiY;
    }
}