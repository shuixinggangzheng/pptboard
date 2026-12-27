using System.Windows;
using System.Windows.Threading;
using PPTBoard.App.Board;
using PPTBoard.App.Dock;
using PPTBoard.App.Tools;
using PPTBoard.Core.Bridges;
using PPTBoard.Core.Layout;
using PPTBoard.Core.Models;
using PPTBoard.Core.Theme;
using PPTBoard.Ink;
using PPTBoard.Wps;

namespace PPTBoard.App.Host;

public sealed class SlideshowHost : IDisposable
{
    public const string OverlayExitEventName = @"Local\PPTBoardOverlayExitEvent";

    private readonly ISlideshowBridge _bridge;
    private readonly InkEngine _engine = new();
    private readonly DispatcherTimer _pollTimer;
    private readonly EventWaitHandle _exitEvent;
    private readonly bool _useWindowProbe;

    private LayoutMetrics _metrics;
    private bool _showVisible;
    private bool _boardOpen;
    private bool _nativePenActive;
    private bool _nativeEraserActive;
    private int _missTicks;

    public MainDockWindow Dock { get; }
    public BoardWindow Board { get; }
    public PenDockWindow PenDock { get; }
    public ColorPanelWindow ColorPanel { get; }
    public ClearSliderWindow ClearSlider { get; }
    public PageMenuWindow PageMenu { get; }
    public PenMenuWindow PenMenu { get; }
    public ToolsMenuWindow ToolsMenu { get; }
    public TimerGadgetWindow TimerGadget { get; }
    public RandomPickerWindow RandomPicker { get; }
    public PopoverCatcherWindow PopoverCatcher { get; }
    public PopoverCatcherWindow BoardMarginCatcher { get; }

    public InkEngine Engine => _engine;
    public LayoutMetrics Metrics => _metrics;
    public bool IsShowVisible => _showVisible;
    public bool IsBoardOpen => _boardOpen;
    public bool SuppressPopupsForTest { get; set; }
    public event Action? ColorPanelToggled;

    public SlideshowHost(ISlideshowBridge bridge, bool useWindowProbe = true)
    {
        _bridge = bridge;
        _useWindowProbe = useWindowProbe;
        _metrics = LayoutSpec.Compute(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, OverlayExitEventName);

        PopoverCatcher = new PopoverCatcherWindow();
        BoardMarginCatcher = new PopoverCatcherWindow();
        Dock = new MainDockWindow();
        Board = new BoardWindow();
        PenDock = new PenDockWindow();
        ColorPanel = new ColorPanelWindow();
        ClearSlider = new ClearSliderWindow();
        PageMenu = new PageMenuWindow();
        PenMenu = new PenMenuWindow();
        ToolsMenu = new ToolsMenuWindow();
        TimerGadget = new TimerGadgetWindow();
        RandomPicker = new RandomPickerWindow();

        Board.AttachEngine(_engine);
        Board.IsPopupOpen = HasOpenPopover;
        Board.DismissPopups = CloseAllPopovers;

        ApplyLayout();
        WireEvents();

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(ThemeTokens.PollIntervalMs)
        };
        _pollTimer.Tick += (_, _) => PollShow();

        AppLog.Info($"host init screen dip={_metrics.ScreenWidth:F0}x{_metrics.ScreenHeight:F0} defaultColor={_engine.Style.Color.ToHex()} width={_engine.Style.Width:F0}");
    }

    public void Start(bool initialShowVisible = false)
    {
        if (initialShowVisible)
            EnterShowMode();
        _pollTimer.Start();
    }

    public void PollShow()
    {
        if (_exitEvent.WaitOne(0))
        {
            AppLog.Info("overlay exit event signaled");
            Application.Current?.Shutdown();
            return;
        }

        _bridge.Refresh();
        bool probeRunning = _useWindowProbe && ShowWindowProbe.IsRunning();
        bool running = AppLog.DebugShow || _bridge.IsShowRunning || probeRunning;

        if (running)
        {
            _missTicks = 0;
            if (!_showVisible)
                EnterShowMode();
            else
                SyncDockState();
        }
        else if (_showVisible)
        {
            _missTicks++;
            if (_missTicks >= ThemeTokens.ShowExitDebounceTicks)
            {
                _missTicks = 0;
                ExitShowMode();
            }
        }
    }

    private void EnterShowMode()
    {
        _showVisible = true;
        _nativePenActive = false;
        _nativeEraserActive = false;
        RandomPicker.ResetSessionPool();
        AppLog.Info($"show started host={_bridge.HostName} diag={_bridge.Diagnostics}");
        ApplyLayout();
        SyncDockState();
        Dock.ShowDock();
    }

    private void ExitShowMode()
    {
        _showVisible = false;
        _nativePenActive = false;
        _nativeEraserActive = false;
        CloseAllPopovers();
        if (_boardOpen)
            CloseBoard();

        Board.HideShapeToolbar();
        TimerGadget.StopAndReset();
        TimerGadget.Hide();
        RandomPicker.ResetSessionPool();
        RandomPicker.Hide();

        _engine.ResetAll();
        Dock.HideDock();
        AppLog.Info("show ended (confirmed), whiteboard cleared");
    }

    public void OpenBoard()
    {
        if (_boardOpen)
            return;

        CloseAllPopovers();
        // v0.1.0 round 4: reset native pointer to arrow before opening whiteboard.
        _bridge.SetPointerType(1);
        _nativePenActive = false;
        _nativeEraserActive = false;

        _boardOpen = true;
        BoardMarginCatcher.Cover(new RectD(0, 0, _metrics.ScreenWidth, _metrics.ScreenHeight));
        BoardMarginCatcher.Show();
        Board.ApplyRect(_metrics.BoardRect);
        Board.SlideIn();
        PenDock.ApplyRect(_metrics.PenDockRect);
        PenDock.SyncStyle(_engine.Style);
        PenDock.Show();
        RaiseTopmostNoActivate(Dock.Hwnd);
        SyncDockState();
    }

    private static void RaiseTopmostNoActivate(nint hwnd)
    {
        if (hwnd != 0)
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    public void CloseBoard()
    {
        if (!_boardOpen)
            return;

        CloseAllPopovers();
        _boardOpen = false;
        Board.HideShapeToolbar();
        PenDock.Hide();
        BoardMarginCatcher.Hide();
        Board.SlideOut();
        SyncDockState();
    }

    public void ToggleBoard()
    {
        if (_boardOpen) CloseBoard();
        else OpenBoard();
    }

    public void ToggleColorPanel()
    {
        ColorPanelToggled?.Invoke();
        if (SuppressPopupsForTest)
            return;

        if (ColorPanel.IsVisible)
        {
            CloseAllPopovers();
            return;
        }

        CloseAllPopovers();
        ColorPanel.SetExpanded(false);
        ColorPanel.ApplyRect(_metrics.ColorPanelRect);
        ColorPanel.SetColor(_engine.Style.Color, emit: false);
        ColorPanel.SetWidth(_engine.Style.Width, emit: false);

        PopoverCatcher.Cover(new RectD(0, 0, _metrics.ScreenWidth, _metrics.ScreenHeight));
        PopoverCatcher.Show();
        PopoverCatcher.ApplyExcludeRect(Dock.Hwnd);
        ColorPanel.Show();
        RaiseTopmostNoActivate(ColorPanel.Hwnd);
    }

    public void ToggleToolsMenu()
    {
        if (ToolsMenu.IsVisible)
        {
            CloseAllPopovers();
            return;
        }

        CloseAllPopovers();
        ToolsMenu.ApplyRect(_metrics.ToolsMenuRect);
        PopoverCatcher.Cover(new RectD(0, 0, _metrics.ScreenWidth, _metrics.ScreenHeight));
        PopoverCatcher.Show();
        PopoverCatcher.ApplyExcludeRect(Dock.Hwnd);
        ToolsMenu.Show();
        Dock.SetToolsActive(true);
        RaiseTopmostNoActivate(ToolsMenu.Hwnd);
    }

    public void TogglePenMenu()
    {
        if (_boardOpen || PenMenu.IsVisible)
        {
            CloseAllPopovers();
            return;
        }

        CloseAllPopovers();
        PenMenu.ApplyRect(_metrics.PenMenuRect);
        PenMenu.SetColor(_engine.Style.Color);
        PopoverCatcher.Cover(new RectD(0, 0, _metrics.ScreenWidth, _metrics.ScreenHeight));
        PopoverCatcher.Show();
        PopoverCatcher.ApplyExcludeRect(Dock.Hwnd);
        PenMenu.Show();
        RaiseTopmostNoActivate(PenMenu.Hwnd);
    }

    public void ShowClearSlider()
    {
        CloseAllPopovers();
        ClearSlider.ApplyRect(_metrics.ClearSliderRect);
        ClearSlider.Reset();
        PopoverCatcher.Cover(new RectD(0, 0, _metrics.ScreenWidth, _metrics.ScreenHeight));
        PopoverCatcher.Show();
        PopoverCatcher.ApplyExcludeRect(Dock.Hwnd);
        ClearSlider.Show();
        RaiseTopmostNoActivate(ClearSlider.Hwnd);
    }

    public void TogglePageMenu()
    {
        if (PageMenu.IsVisible)
        {
            CloseAllPopovers();
            return;
        }

        CloseAllPopovers();
        PageMenu.ApplyRect(_metrics.PageMenuRect);
        PageMenu.Bind(_engine.Document, _metrics.DrawingArea.Width, _metrics.DrawingArea.Height);
        PopoverCatcher.Cover(new RectD(0, 0, _metrics.ScreenWidth, _metrics.ScreenHeight));
        PopoverCatcher.Show();
        PopoverCatcher.ApplyExcludeRect(Dock.Hwnd);
        PageMenu.Show();
        RaiseTopmostNoActivate(PageMenu.Hwnd);
    }

    public bool HasOpenPopover() =>
        ColorPanel.IsVisible || PenMenu.IsVisible || ClearSlider.IsVisible || PageMenu.IsVisible || ToolsMenu.IsVisible;

    public void CloseAllPopovers()
    {
        ColorPanel.Hide();
        PenMenu.Hide();
        ClearSlider.Hide();
        PageMenu.Hide();
        ToolsMenu.Hide();
        Dock.SetToolsActive(false);
        PopoverCatcher.ClearRegion();
        PopoverCatcher.Hide();
    }

    private void ApplyLayout()
    {
        _metrics = LayoutSpec.Compute(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        Dock.ApplyRect(_metrics.DockRect);
        Board.ApplyRect(_metrics.BoardRect);
        PenDock.ApplyRect(_metrics.PenDockRect);
        ColorPanel.ApplyRect(_metrics.ColorPanelRect);
        PageMenu.ApplyRect(_metrics.PageMenuRect);
        ClearSlider.ApplyRect(_metrics.ClearSliderRect);
        PenMenu.ApplyRect(_metrics.PenMenuRect);
        ToolsMenu.ApplyRect(_metrics.ToolsMenuRect);
    }

    private void SyncDockState()
    {
        bool canNav = _bridge.IsShowRunning;
        bool canPen = _bridge.NativePenSupported || _boardOpen;
        Dock.SetBoardMode(_boardOpen, canNav, canPen);
        Dock.SetColor(_engine.Style.Color);

        if (_boardOpen)
            Dock.SetActiveToolState(pointerActive: false, penActive: _engine.Tool == InkTool.Pen, eraserActive: _engine.Tool == InkTool.Eraser);
        else
            Dock.SetActiveToolState(pointerActive: !_nativePenActive && !_nativeEraserActive, penActive: _nativePenActive, eraserActive: _nativeEraserActive);
    }

    private void SetColor(InkColor color)
    {
        _engine.SetColor(color);
        if (_boardOpen)
            _engine.SetTool(InkTool.Pen);
        else if (_nativePenActive)
            _bridge.SetPointerColor(color);

        Dock.SetColor(color);
        PenMenu.SetColor(color);
        PenDock.SyncStyle(_engine.Style);
        SyncDockState();
    }

    private void WireEvents()
    {
        PopoverCatcher.ClickedOutside += CloseAllPopovers;
        BoardMarginCatcher.ClickedOutside += () =>
        {
            if (HasOpenPopover())
                CloseAllPopovers();
            else
                CloseBoard();
        };

        Dock.PointerRequested += () =>
        {
            CloseAllPopovers();
            if (!_boardOpen)
            {
                _bridge.SetPointerType(1);
                _nativePenActive = false;
                _nativeEraserActive = false;
                SyncDockState();
            }
        };
        Dock.PrevRequested += () => { if (!_boardOpen) _bridge.Previous(); };
        Dock.NextRequested += () => { if (!_boardOpen) _bridge.Next(); };
        Dock.BoardRequested += ToggleBoard;
        Dock.ToolsRequested += ToggleToolsMenu;
        Dock.EndShowRequested += () => { if (!_boardOpen) _bridge.ExitShow(); };

        ToolsMenu.ShapesRequested += () =>
        {
            CloseAllPopovers();
            if (!_boardOpen)
                OpenBoard();
            Board.ShowShapeToolbar(InkShapeKind.Rectangle);
            SyncDockState();
        };
        ToolsMenu.TimerRequested += () =>
        {
            CloseAllPopovers();
            if (!TimerGadget.IsVisible)
            {
                TimerGadget.Left = Math.Max(16, (_metrics.ScreenWidth - TimerGadget.Width) * 0.5);
                TimerGadget.Top = Math.Max(16, (_metrics.ScreenHeight - TimerGadget.Height) * 0.36);
                TimerGadget.Show();
            }
            RaiseTopmostNoActivate(TimerGadget.Hwnd);
        };
        ToolsMenu.RandomPickerRequested += () =>
        {
            CloseAllPopovers();
            if (!RandomPicker.IsVisible)
            {
                RandomPicker.Left = Math.Max(16, (_metrics.ScreenWidth - RandomPicker.Width) * 0.5);
                RandomPicker.Top = Math.Max(16, (_metrics.ScreenHeight - RandomPicker.Height) * 0.36);
                RandomPicker.Show();
            }
            RaiseTopmostNoActivate(RandomPicker.Hwnd);
        };

        Dock.PenRequested += () =>
        {
            if (_boardOpen)
            {
                if (_engine.Tool != InkTool.Pen)
                {
                    CloseAllPopovers();
                    _engine.SetTool(InkTool.Pen);
                    SyncDockState();
                }
                else
                {
                    // Second click on active Pen toggles color panel.
                    ToggleColorPanel();
                }
            }
            else
            {
                if (!_nativePenActive)
                {
                    CloseAllPopovers();
                    _bridge.SendPenShortcut();
                    _bridge.SetPointerColor(_engine.Style.Color);
                    _nativePenActive = true;
                    _nativeEraserActive = false;
                    SyncDockState();
                }
                else
                {
                    // Second click on active watercolor Pen toggles color panel.
                    ToggleColorPanel();
                }
            }
        };

        Dock.PenLongPressed += TogglePenMenu;

        Dock.EraserRequested += () =>
        {
            CloseAllPopovers();
            if (_boardOpen)
            {
                _engine.SetTool(_engine.Tool == InkTool.Eraser ? InkTool.Pen : InkTool.Eraser);
            }
            else
            {
                if (_nativeEraserActive)
                {
                    _bridge.SetPointerType(1);
                    _nativeEraserActive = false;
                }
                else
                {
                    _bridge.SendEraserShortcut();
                    _nativeEraserActive = true;
                    _nativePenActive = false;
                }
            }
            SyncDockState();
        };

        PenMenu.PenSelected += () =>
        {
            CloseAllPopovers();
            _bridge.SendPenShortcut();
            _bridge.SetPointerColor(_engine.Style.Color);
            _nativePenActive = true;
            _nativeEraserActive = false;
            SyncDockState();
        };
        PenMenu.EraserSelected += () =>
        {
            CloseAllPopovers();
            _bridge.SendEraserShortcut();
            _nativeEraserActive = true;
            _nativePenActive = false;
            SyncDockState();
        };
        PenMenu.ArrowSelected += () =>
        {
            CloseAllPopovers();
            _bridge.SetPointerType(1);
            _nativePenActive = false;
            _nativeEraserActive = false;
            SyncDockState();
        };
        PenMenu.ColorSelected += () =>
        {
            CloseAllPopovers();
            ToggleColorPanel();
        };

        Board.UndoRequested += () => _engine.Undo();
        Board.EraserRequested += () =>
        {
            if (_engine.Tool == InkTool.Eraser)
                ShowClearSlider();
            else
                _engine.SetTool(InkTool.Eraser);
            SyncDockState();
        };
        Board.ClearRequested += ShowClearSlider;
        Board.CollapseRequested += CloseBoard;
        Board.PageMenuRequested += TogglePageMenu;
        Board.PagePrevRequested += () =>
        {
            if (_engine.Document.CurrentIndex > 0)
                _engine.SelectPage(_engine.Document.CurrentIndex - 1);
        };
        Board.PageNextRequested += () =>
        {
            if (_engine.Document.CurrentIndex + 1 < _engine.Document.PageCount)
                _engine.SelectPage(_engine.Document.CurrentIndex + 1);
            else
                _engine.AddPage();

            if (PageMenu.IsVisible)
                PageMenu.Refresh();
        };

        PenDock.ColorSelected += SetColor;
        PenDock.WidthSelected += w =>
        {
            _engine.SetWidth(w);
            _engine.SetTool(InkTool.Pen);
            PenDock.SyncStyle(_engine.Style);
            ColorPanel.SetWidth(w, emit: false);
            SyncDockState();
        };
        PenDock.CustomColorRequested += ToggleColorPanel;

        ColorPanel.ColorChanged += SetColor;
        ColorPanel.WidthChanged += w =>
        {
            _engine.SetWidth(w);
            _engine.SetTool(InkTool.Pen);
            PenDock.SyncStyle(_engine.Style);
            SyncDockState();
        };

        ClearSlider.Cleared += () =>
        {
            _engine.ClearCurrentPage();
            CloseAllPopovers();
        };

        PageMenu.PageSelected += idx =>
        {
            _engine.SelectPage(idx);
            PageMenu.Refresh();
        };
        PageMenu.AddPageRequested += () =>
        {
            _engine.AddPage();
            PageMenu.Refresh();
        };
        PageMenu.DeletePageRequested += idx =>
        {
            _engine.DeletePage(idx);
            PageMenu.Refresh();
        };
        PageMenu.CloseRequested += CloseAllPopovers;
    }

    public void Dispose()
    {
        _pollTimer.Stop();
        CloseAllPopovers();
        Board.Hide();
        PenDock.Hide();
        Dock.Hide();
        BoardMarginCatcher.Hide();

        Dock.Close();
        Board.Close();
        PenDock.Close();
        ColorPanel.Close();
        ClearSlider.Close();
        PageMenu.Close();
        PenMenu.Close();
        ToolsMenu.Close();
        TimerGadget.Close();
        RandomPicker.Close();
        PopoverCatcher.Close();
        BoardMarginCatcher.Close();
        _exitEvent.Dispose();
    }
}
