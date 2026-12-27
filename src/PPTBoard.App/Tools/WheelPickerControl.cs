using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PPTBoard.App.Tools;

/// <summary>
/// Clean, silky-smooth vertical drum wheel picker with true 1:1 continuous scroll position,
/// inertial flicking, spring-damped snapping, tap-to-step, and mouse wheel support.
/// </summary>
public sealed class WheelPickerControl : Canvas
{
    private const double RowHeight = 38.0;
    private const double TapSlop = 8.0;
    private const double FrictionRate = 7.2;     // exponential decay per second during flick coast
    private const double SnapSpeed = 14.0;       // exponential approach rate to target integer
    private const double MinFlickVelocity = 1.6; // rows/sec threshold to coast after release

    private readonly TextBlock[] _slots = new TextBlock[5]; // pooled visual items (-2..+2 around floor/round pos)
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private int _minimum;
    private int _maximum = 59;
    private int _value;

    // Continuous scroll position in row units (e.g., 5.0 = value 5 centered; 5.4 = 40% toward 6).
    private double _scrollPos;
    private double _velocityRowsPerSec;
    private double? _snapTarget;
    private bool _animating;
    private double _lastFrameSec;

    // Drag tracking (keep initial down Y separate from incremental last Y to prevent phantom taps!)
    private bool _isDragging;
    private bool _mouseDragging;
    private int _touchId = -1;
    private int _stylusId = -1;
    private double _downY;
    private double _lastY;
    private double _lastMoveSec;
    private double _maxDisplacement;

    public event Action<int>? ValueChanged;

    public int Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            _scrollPos = WrapValue(_value);
            LayoutSlots();
        }
    }

    public int Maximum
    {
        get => _maximum;
        set
        {
            _maximum = Math.Max(_minimum, value);
            _scrollPos = WrapValue(_value);
            LayoutSlots();
        }
    }

    public int Value
    {
        get => _value;
        set
        {
            int wrapped = WrapValue(value);
            StopAnimation();
            _scrollPos = wrapped;
            bool changed = _value != wrapped;
            _value = wrapped;
            LayoutSlots();
            if (changed)
                ValueChanged?.Invoke(_value);
        }
    }

    public void SetValueSilent(int value)
    {
        StopAnimation();
        int wrapped = WrapValue(value);
        _value = wrapped;
        _scrollPos = wrapped;
        LayoutSlots();
    }

    public WheelPickerControl()
    {
        Background = Brushes.Transparent;
        ClipToBounds = true;
        Cursor = Cursors.SizeNS;

        for (int i = 0; i < _slots.Length; i++)
        {
            var tb = new TextBlock
            {
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false
            };
            Children.Add(tb);
            _slots[i] = tb;
        }

        SizeChanged += (_, _) => LayoutSlots();
        Unloaded += (_, _) => StopAnimation();

        HookInput();
        LayoutSlots();
    }

    private int Range => Math.Max(1, _maximum - _minimum + 1);

    private int WrapValue(int v)
    {
        int r = Range;
        if (r <= 1) return _minimum;
        int offset = (v - _minimum) % r;
        if (offset < 0) offset += r;
        return _minimum + offset;
    }

    private void NormalizeScrollPos()
    {
        // Keep _scrollPos bounded near [_minimum, _maximum + 1) to avoid float drift while preserving continuity.
        int r = Range;
        if (r <= 1)
        {
            _scrollPos = _minimum;
            return;
        }
        double rel = (_scrollPos - _minimum) % r;
        if (rel < 0) rel += r;
        double normalized = _minimum + rel;
        if (_snapTarget.HasValue)
            _snapTarget = _snapTarget.Value + (normalized - _scrollPos);
        _scrollPos = normalized;
    }

    private void SyncValueFromScrollPos()
    {
        int nearest = WrapValue((int)Math.Round(_scrollPos));
        if (nearest != _value)
        {
            _value = nearest;
            ValueChanged?.Invoke(_value);
        }
    }

    private void LayoutSlots()
    {
        double w = ActualWidth > 1 ? ActualWidth : 92.0;
        double h = ActualHeight > 1 ? ActualHeight : 114.0;
        double centerY = h * 0.5;

        int baseIndex = (int)Math.Round(_scrollPos);

        for (int i = 0; i < _slots.Length; i++)
        {
            int itemIndex = baseIndex + (i - 2);
            double dist = itemIndex - _scrollPos; // 0 = exact center, -1 = one row above, +1 = one row below
            double absDist = Math.Abs(dist);

            var tb = _slots[i];
            tb.Text = WrapValue(itemIndex).ToString("00");
            tb.Width = w;

            // Smoothly interpolate font size, opacity, and color based on distance from center.
            double t = Math.Clamp(absDist, 0.0, 1.5);
            double fontSize = t <= 1.0
                ? 32.0 - 14.0 * t           // 32 -> 18
                : 18.0 - 4.0 * (t - 1.0);   // 18 -> 16
            tb.FontSize = fontSize;
            tb.FontWeight = absDist < 0.45 ? FontWeights.Bold : FontWeights.Normal;

            double opacity = absDist <= 1.0
                ? 1.0 - 0.52 * absDist      // 1.0 -> 0.48
                : Math.Max(0.0, 0.48 * (1.0 - (absDist - 1.0) / 0.65));
            tb.Opacity = opacity;

            byte cR = (byte)Math.Round(0x1C + (0x8A - 0x1C) * Math.Min(1.0, absDist));
            byte cG = (byte)Math.Round(0x1E + (0x94 - 0x1E) * Math.Min(1.0, absDist));
            byte cB = (byte)Math.Round(0x21 + (0xA6 - 0x21) * Math.Min(1.0, absDist));
            tb.Foreground = new SolidColorBrush(Color.FromRgb(cR, cG, cB));

            // Center text vertically at centerY + dist * RowHeight.
            double textHeight = fontSize * 1.28;
            SetLeft(tb, 0);
            SetTop(tb, centerY + dist * RowHeight - textHeight * 0.5);
        }
    }

    private void AnimateStep(int delta)
    {
        if (delta == 0) return;
        double currentBase = _snapTarget ?? Math.Round(_scrollPos);
        _snapTarget = currentBase + delta;
        _velocityRowsPerSec = 0;
        StartAnimation();
    }

    private void BeginDrag(double y)
    {
        StopAnimation();
        _isDragging = true;
        _downY = y;
        _lastY = y;
        _lastMoveSec = _clock.Elapsed.TotalSeconds;
        _maxDisplacement = 0;
        _velocityRowsPerSec = 0;
        _snapTarget = null;
    }

    private void UpdateDrag(double y)
    {
        if (!_isDragging) return;

        double now = _clock.Elapsed.TotalSeconds;
        double dy = y - _lastY;
        double dt = Math.Max(0.001, now - _lastMoveSec);
        _lastY = y;
        _lastMoveSec = now;

        _maxDisplacement = Math.Max(_maxDisplacement, Math.Abs(y - _downY));

        // 1:1 physical finger tracking: dragging UP (dy < 0) moves numbers UP, increasing _scrollPos.
        double deltaRows = -dy / RowHeight;
        _scrollPos += deltaRows;

        // Smoothed velocity estimate (rows/sec) for natural flick inertia.
        double instantVel = Math.Clamp(deltaRows / dt, -35.0, 35.0);
        _velocityRowsPerSec = _velocityRowsPerSec * 0.55 + instantVel * 0.45;

        SyncValueFromScrollPos();
        LayoutSlots();
    }

    private void EndDrag(double y)
    {
        if (!_isDragging) return;
        _isDragging = false;

        // If user paused finger briefly before lifting, clear stale flick velocity.
        if (_clock.Elapsed.TotalSeconds - _lastMoveSec > 0.09)
            _velocityRowsPerSec = 0;

        if (_maxDisplacement <= TapSlop)
        {
            // Clean tap above or below center row steps smoothly by -1 or +1.
            double h = ActualHeight > 1 ? ActualHeight : 114.0;
            if (y < h * 0.34)
                AnimateStep(-1);
            else if (y > h * 0.66)
                AnimateStep(1);
            else
            {
                _snapTarget = Math.Round(_scrollPos);
                StartAnimation();
            }
            return;
        }

        if (Math.Abs(_velocityRowsPerSec) >= MinFlickVelocity)
        {
            // Coast with friction and then snap cleanly to nearest integer.
            _snapTarget = null;
            StartAnimation();
        }
        else
        {
            _velocityRowsPerSec = 0;
            _snapTarget = Math.Round(_scrollPos);
            StartAnimation();
        }
    }

    private void StartAnimation()
    {
        if (_animating) return;
        _animating = true;
        _lastFrameSec = _clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnRenderFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnRenderFrame;
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastFrameSec, 0.001, 0.05);
        _lastFrameSec = now;

        if (_snapTarget is null)
        {
            // Inertial coasting phase
            _scrollPos += _velocityRowsPerSec * dt;
            _velocityRowsPerSec *= Math.Exp(-FrictionRate * dt);

            if (Math.Abs(_velocityRowsPerSec) < 0.75)
            {
                _velocityRowsPerSec = 0;
                _snapTarget = Math.Round(_scrollPos);
            }
        }
        else
        {
            // Smooth spring-damped settle to target integer
            double target = _snapTarget.Value;
            double diff = target - _scrollPos;
            if (Math.Abs(diff) < 0.004)
            {
                _scrollPos = target;
                _snapTarget = null;
                NormalizeScrollPos();
                SyncValueFromScrollPos();
                LayoutSlots();
                StopAnimation();
                return;
            }
            _scrollPos += diff * (1.0 - Math.Exp(-SnapSpeed * dt));
        }

        SyncValueFromScrollPos();
        LayoutSlots();
    }

    private void HookInput()
    {
        MouseWheel += (_, e) =>
        {
            AnimateStep(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
        };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null) return;
            _mouseDragging = true;
            BeginDrag(e.GetPosition(this).Y);
            CaptureMouse();
            e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!_mouseDragging || e.StylusDevice is not null) return;
            UpdateDrag(e.GetPosition(this).Y);
            e.Handled = true;
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_mouseDragging) return;
            _mouseDragging = false;
            double y = e.GetPosition(this).Y;
            ReleaseMouseCapture();
            EndDrag(y);
            e.Handled = true;
        };
        LostMouseCapture += (_, _) =>
        {
            if (_mouseDragging)
            {
                _mouseDragging = false;
                EndDrag(_lastY);
            }
        };

        TouchDown += (_, e) =>
        {
            if (_touchId != -1) return;
            _touchId = e.TouchDevice.Id;
            BeginDrag(e.GetTouchPoint(this).Position.Y);
            CaptureTouch(e.TouchDevice);
            e.Handled = true;
        };
        TouchMove += (_, e) =>
        {
            if (e.TouchDevice.Id != _touchId) return;
            UpdateDrag(e.GetTouchPoint(this).Position.Y);
            e.Handled = true;
        };
        TouchUp += (_, e) =>
        {
            if (e.TouchDevice.Id != _touchId) return;
            _touchId = -1;
            double y = e.GetTouchPoint(this).Position.Y;
            ReleaseTouchCapture(e.TouchDevice);
            EndDrag(y);
            e.Handled = true;
        };
        LostTouchCapture += (_, e) =>
        {
            if (e.TouchDevice.Id == _touchId)
            {
                _touchId = -1;
                EndDrag(_lastY);
            }
        };

        StylusDown += (_, e) =>
        {
            if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch) return;
            _stylusId = e.StylusDevice.Id;
            BeginDrag(e.GetPosition(this).Y);
            CaptureStylus();
            e.Handled = true;
        };
        StylusMove += (_, e) =>
        {
            if (e.StylusDevice.Id != _stylusId) return;
            UpdateDrag(e.GetPosition(this).Y);
            e.Handled = true;
        };
        StylusUp += (_, e) =>
        {
            if (e.StylusDevice.Id != _stylusId) return;
            _stylusId = -1;
            double y = e.GetPosition(this).Y;
            if (IsStylusCaptured) ReleaseStylusCapture();
            EndDrag(y);
            e.Handled = true;
        };
    }
}