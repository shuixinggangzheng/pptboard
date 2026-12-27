using PPTBoard.Core.Models;

namespace PPTBoard.Core.Bridges;

public interface ISlideshowBridge
{
    bool IsAttached { get; }
    bool IsShowRunning { get; }
    bool NativePenSupported { get; }
    int CurrentPosition { get; }
    int SlideCount { get; }
    string HostName { get; }
    string LastError { get; }
    string Diagnostics { get; }
    nint SlideshowHwnd { get; }

    void Refresh();
    bool Next();
    bool Previous();
    bool GotoSlide(int index);
    bool ExitShow();
    bool SetPointerType(int pointerType);
    bool SetPointerColor(InkColor color);
    bool SendPenShortcut();
    bool SendEraserShortcut();
}
