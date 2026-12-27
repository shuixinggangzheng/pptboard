using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using PPTBoard.Core.Bridges;
using PPTBoard.Core.Models;

namespace PPTBoard.Wps;

public sealed class ComSlideshowBridge : ISlideshowBridge
{
    private static readonly string[] ProgIds = ["PowerPoint.Application", "KWPP.Application"];
    private static readonly string[] PresentationExtensions = [".pptx", ".ppt", ".ppsx", ".pps", ".dps", ".dpt"];

    private object? _app;
    private string _hostName = string.Empty;
    private string _lastError = string.Empty;
    private string _diagnostics = string.Empty;

    public bool IsAttached => _app is not null;
    public bool IsShowRunning { get; private set; }
    public bool NativePenSupported { get; private set; }
    public int CurrentPosition { get; private set; }
    public int SlideCount { get; private set; }
    public string HostName => _hostName;
    public string LastError => _lastError;
    public string Diagnostics => _diagnostics;
    public nint SlideshowHwnd { get; private set; }

    public void Refresh()
    {
        var diag = new List<string>();
        var errors = new List<string>();
        var candidates = new List<(object App, string Source)>();
        int rotDocs = 0;

        foreach (string progId in ProgIds)
        {
            try
            {
                int hrClsid = ComInterop.CLSIDFromProgID(progId, out Guid clsid);
                if (hrClsid != 0)
                {
                    diag.Add($"{progId}:no-clsid(0x{hrClsid:X8})");
                    continue;
                }

                int hrActive = ComInterop.GetActiveObject(ref clsid, 0, out object? obj);
                if (hrActive == 0 && obj is not null)
                {
                    candidates.Add((obj, progId));
                    diag.Add($"{progId}:attached");
                }
                else
                {
                    diag.Add($"{progId}:inactive(0x{hrActive:X8})");
                }
            }
            catch (Exception ex)
            {
                diag.Add($"{progId}:err");
                errors.Add($"{progId}:{ex.Message}");
            }
        }

        // ROT moniker fallback for presentations when GetActiveObject fails or misses secondary instances.
        try
        {
            int hrRot = ComInterop.GetRunningObjectTable(0, out var rot);
            if (hrRot == 0)
            {
                rot.EnumRunning(out var enumMoniker);
                ComInterop.CreateBindCtx(0, out var bindCtx);
                var monikers = new IMoniker[1];
                while (enumMoniker.Next(1, monikers, 0) == 0 && monikers[0] is not null)
                {
                    var m = monikers[0];
                    try
                    {
                        m.GetDisplayName(bindCtx, null, out string displayName);
                        bool looksLikeDeck = PresentationExtensions.Any(ext =>
                            displayName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
                        if (!looksLikeDeck)
                            continue;

                        rotDocs++;
                        if (rot.GetObject(m, out object doc) == 0 && doc is not null)
                        {
                            try
                            {
                                dynamic dDoc = doc;
                                object? docApp = dDoc.Application;
                                if (docApp is not null)
                                    candidates.Add((docApp, $"ROT:{Path.GetFileName(displayName)}"));
                            }
                            catch (Exception ex)
                            {
                                errors.Add($"ROT-app:{ex.Message}");
                            }
                        }
                    }
                    catch
                    {
                        // Ignore unreadable monikers.
                    }
                }
            }
        }
        catch (Exception ex)
        {
            errors.Add($"ROT:{ex.Message}");
        }

        diag.Add($"rotDocs:{rotDocs}");

        object? chosen = null;
        string chosenSource = string.Empty;
        bool chosenRunning = false;
        int chosenPos = 0;
        int chosenSlides = 0;
        nint chosenHwnd = 0;

        foreach (var (app, source) in candidates)
        {
            try
            {
                dynamic dApp = app;
                int showCount = 0;
                try
                {
                    dynamic windows = dApp.SlideShowWindows;
                    showCount = Convert.ToInt32(windows.Count);
                }
                catch
                {
                    showCount = 0;
                }

                if (showCount > 0)
                {
                    dynamic showWin = dApp.SlideShowWindows.Item(1);
                    dynamic view = showWin.View;
                    int pos = SafeGetInt(() => Convert.ToInt32(view.CurrentShowPosition), 0);
                    int slides = SafeGetInt(() => Convert.ToInt32(showWin.Presentation.Slides.Count), 0);
                    nint hwnd = SafeGetHwnd(() => (nint)Convert.ToInt64(showWin.HWND));

                    chosen = app;
                    chosenSource = source;
                    chosenRunning = true;
                    chosenPos = pos;
                    chosenSlides = slides;
                    chosenHwnd = hwnd;
                    diag.Add($"pick:{source}(show=true,pos={pos}/{slides})");
                    break;
                }

                if (chosen is null)
                {
                    int slides = SafeGetInt(() => Convert.ToInt32(dApp.ActivePresentation.Slides.Count), 0);
                    chosen = app;
                    chosenSource = source;
                    chosenRunning = false;
                    chosenPos = 0;
                    chosenSlides = slides;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{source}:{ex.Message}");
            }
        }

        _app = chosen;
        _hostName = chosenSource;
        IsShowRunning = chosenRunning;
        NativePenSupported = chosenRunning;
        CurrentPosition = chosenPos;
        SlideCount = chosenSlides;
        SlideshowHwnd = chosenHwnd;
        _lastError = string.Join(" | ", errors);
        _diagnostics = string.Join(" ", diag) + $" running:{chosenRunning}";
    }

    public bool Next() => TryWithShowView(view => view.Next(), "Next");

    public bool Previous() => TryWithShowView(view => view.Previous(), "Previous");

    public bool GotoSlide(int index) => TryWithShowView(view => view.GotoSlide(index), "GotoSlide");

    public bool ExitShow() => TryWithShowView(view => view.Exit(), "ExitShow");

    public bool SetPointerType(int pointerType) =>
        TryWithShowView(view => view.PointerType = pointerType, $"SetPointerType({pointerType})");

    public bool SetPointerColor(InkColor color) =>
        TryWithShowView(view => view.PointerColor.RGB = unchecked((int)color.ToColorRef()), $"SetPointerColor({color.ToHex()})");

    public bool SendPenShortcut()
    {
        try
        {
            nint target = SlideshowHwnd != 0 ? SlideshowHwnd : ShowWindowProbe.FindSlideshowWindow();
            if (target != 0 && ComInterop.GetForegroundWindow() != target)
            {
                ComInterop.SetForegroundWindow(target);
                Thread.Sleep(25);
            }
            if (ComInterop.SendCtrlP())
                return true;
        }
        catch (Exception ex)
        {
            _lastError = $"SendPenShortcut:{ex.Message}";
        }

        // Fallback to COM PointerType=2 if Ctrl+P could not be injected.
        return SetPointerType(2);
    }

    public bool SendEraserShortcut()
    {
        try
        {
            nint target = SlideshowHwnd != 0 ? SlideshowHwnd : ShowWindowProbe.FindSlideshowWindow();
            if (target != 0 && ComInterop.GetForegroundWindow() != target)
            {
                ComInterop.SetForegroundWindow(target);
                Thread.Sleep(25);
            }
            return ComInterop.SendCtrlE();
        }
        catch (Exception ex)
        {
            _lastError = $"SendEraserShortcut:{ex.Message}";
            return false;
        }
    }

    private bool TryWithShowView(Action<dynamic> action, string opName)
    {
        if (_app is null)
        {
            Refresh();
            if (_app is null)
                return false;
        }

        try
        {
            dynamic dApp = _app;
            dynamic windows = dApp.SlideShowWindows;
            if (Convert.ToInt32(windows.Count) <= 0)
            {
                IsShowRunning = false;
                return false;
            }

            dynamic showWin = windows.Item(1);
            dynamic view = showWin.View;
            action(view);
            return true;
        }
        catch (COMException ex)
        {
            _lastError = $"{opName}:COM(0x{ex.HResult:X8}) {ex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            _lastError = $"{opName}:{ex.Message}";
            return false;
        }
    }

    private static int SafeGetInt(Func<int> getter, int fallback)
    {
        try { return getter(); }
        catch { return fallback; }
    }

    private static nint SafeGetHwnd(Func<nint> getter)
    {
        try { return getter(); }
        catch { return 0; }
    }
}
