using System.Diagnostics;
using PPTBoard.Core.Bridges;
using PPTBoard.Core.Models;

namespace PPTBoard.Wps;

/// <summary>
/// Simulated slideshow bridge for verifying debounce & lifecycle without Office.
/// Timeline: 0-6.0s running, 6.0-6.6s transient drop, 6.6-9.0s running, >9.0s ended.
/// </summary>
public sealed class FakeSlideshowBridge : ISlideshowBridge
{
    private readonly Stopwatch _sw = Stopwatch.StartNew();

    public bool IsAttached => true;
    public bool IsShowRunning { get; private set; } = true;
    public bool NativePenSupported => IsShowRunning;
    public int CurrentPosition { get; private set; } = 1;
    public int SlideCount { get; private set; } = 5;
    public string HostName => "FakeSlideshow";
    public string LastError { get; private set; } = string.Empty;
    public string Diagnostics => $"fake elapsed={_sw.Elapsed.TotalSeconds:F2}s running={IsShowRunning} pos={CurrentPosition}/{SlideCount}";
    public nint SlideshowHwnd => 0;

    public int PointerType { get; private set; } = 1;
    public InkColor PointerColor { get; private set; } = InkColor.Red;
    public int PenShortcutCount { get; private set; }
    public int EraserShortcutCount { get; private set; }

    public void Refresh()
    {
        double s = _sw.Elapsed.TotalSeconds;
        IsShowRunning = s < 6.0 || (s >= 6.6 && s < 9.0);
    }

    public bool Next()
    {
        if (!IsShowRunning) return false;
        CurrentPosition = Math.Min(SlideCount, CurrentPosition + 1);
        return true;
    }

    public bool Previous()
    {
        if (!IsShowRunning) return false;
        CurrentPosition = Math.Max(1, CurrentPosition - 1);
        return true;
    }

    public bool GotoSlide(int index)
    {
        if (!IsShowRunning) return false;
        CurrentPosition = Math.Clamp(index, 1, SlideCount);
        return true;
    }

    public bool ExitShow()
    {
        IsShowRunning = false;
        return true;
    }

    public bool SetPointerType(int pointerType)
    {
        PointerType = pointerType;
        return true;
    }

    public bool SetPointerColor(InkColor color)
    {
        PointerColor = color;
        return true;
    }

    public bool SendPenShortcut()
    {
        PenShortcutCount++;
        PointerType = 2;
        return true;
    }

    public bool SendEraserShortcut()
    {
        EraserShortcutCount++;
        return true;
    }
}
