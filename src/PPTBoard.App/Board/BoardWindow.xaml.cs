using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PPTBoard.App.Host;
using PPTBoard.Core.Layout;
using PPTBoard.Core.Theme;
using PPTBoard.Ink;
using PPTBoard.Ink.MathNotes;

namespace PPTBoard.App.Board;

public partial class BoardWindow : OverlayWindow
{
    // Pointer ID namespaces (v0.1.2 Plan A) — guarantees stylus, touch, and mouse never collide.
    private const int PenBase = 0x10000;
    private const int TouchBase = 0x20000;
    private const int MousePointerId = 0x7FFF;

    private readonly HashSet<int> _activePointers = [];
    private readonly HashSet<int> _activeStylusIds = [];
    private readonly HashSet<int> _activeTouchIds = [];
    private readonly DispatcherTimer _mathDebounceTimer;
    private CancellationTokenSource? _mathCts;
    private string? _pendingMathId;
    private bool _mouseDown;
    private bool _mathEnabled = true;
    private InkEngine? _engine;

    public Func<bool>? IsPopupOpen { get; set; }
    public Action? DismissPopups { get; set; }

    public event Action? UndoRequested;
    public event Action? EraserRequested;
    public event Action? ClearRequested;
    public event Action? CollapseRequested;
    public event Action? PageMenuRequested;
    public event Action? PagePrevRequested;
    public event Action? PageNextRequested;

    public BoardWindow()
    {
        InitializeComponent();
        _mathDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        _mathDebounceTimer.Tick += OnMathDebounceTick;
        HookPlanAInput();
    }

    public UIElement VisualRoot => Root;

    public bool IsPageNextEnabled => BtnPageNext.IsEnabled;

    public bool MathEnabled => _mathEnabled;

    private double DrawingHeight =>
        Ink.ActualHeight > 0 ? Ink.ActualHeight : Math.Max(100.0, Height - LayoutSpec.GrayBarHeight);

    public void AttachEngine(InkEngine engine)
    {
        if (_engine is not null)
            _engine.Changed -= UpdateStatus;

        _engine = engine;
        _engine.Changed += UpdateStatus;
        Ink.Attach(engine);
        UpdateStatus();
    }

    public void UpdateStatus()
    {
        if (_engine is null)
            return;

        var doc = _engine.Document;
        PageIndicator.Text = $"{doc.CurrentIndex + 1} / {doc.PageCount}";
        BtnUndo.IsEnabled = doc.CurrentPage.CanUndo;
        BtnUndo.Opacity = doc.CurrentPage.CanUndo ? 1.0 : 0.45;
        BtnPagePrev.IsEnabled = doc.CurrentIndex > 0;
        BtnPageNext.IsEnabled = true;
        BtnPageNext.ToolTip = doc.CurrentIndex + 1 < doc.PageCount
            ? "下一页"
            : "下一页（新建空白页）";

        bool eraserActive = _engine.Tool == InkTool.Eraser;
        BtnEraser.Background = eraserActive
            ? new SolidColorBrush(Color.FromRgb(0xFF, 0xE5, 0xE5))
            : Brushes.White;
        BtnEraser.BorderBrush = eraserActive
            ? new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35))
            : new SolidColorBrush(Color.FromRgb(0xD0, 0xD4, 0xDC));

        // Hide floating suggestion if its annotation disappeared (undo/erase/page switch).
        if (_pendingMathId is not null &&
            !doc.CurrentPage.MathAnnotations.Any(a => a.Id == _pendingMathId && !a.IsCommitted))
        {
            HideMathPopup();
        }

        SyncShapeToolbar();
    }

    public void ShowShapeToolbar(InkShapeKind shape = InkShapeKind.Rectangle)
    {
        if (_engine is not null)
            _engine.SetShape(shape);
        ShapeToolbar.Visibility = Visibility.Visible;
        SyncShapeToolbar();
    }

    public void HideShapeToolbar()
    {
        ShapeToolbar.Visibility = Visibility.Collapsed;
        if (_engine is not null && _engine.ActiveShape != InkShapeKind.None)
            _engine.SetShape(InkShapeKind.None);
    }

    private void SyncShapeToolbar()
    {
        if (_engine is null)
            return;

        var active = _engine.ActiveShape;
        var blue = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5));
        var dark = new SolidColorBrush(Color.FromRgb(0x22, 0x26, 0x2E));

        Button[] btns = [BtnShapeLine, BtnShapeArrow, BtnShapeRect, BtnShapeEllipse, BtnShapeTriangle, BtnShapeAxes];
        InkShapeKind[] kinds = [InkShapeKind.Line, InkShapeKind.Arrow, InkShapeKind.Rectangle, InkShapeKind.Ellipse, InkShapeKind.Triangle, InkShapeKind.Axes];
        for (int i = 0; i < btns.Length; i++)
        {
            bool sel = active == kinds[i];
            btns[i].Background = sel ? blue : Brushes.Transparent;
            btns[i].Foreground = sel ? Brushes.White : dark;
        }
    }

    private void OnShapePickClick(object sender, RoutedEventArgs e)
    {
        if (_engine is null || sender is not Button btn || btn.Tag is not string tag)
            return;
        if (Enum.TryParse<InkShapeKind>(tag, out var kind))
        {
            CancelPendingMath();
            HideMathPopup();
            _engine.SetShape(kind);
            SyncShapeToolbar();
        }
    }

    private void OnShapeCloseClick(object sender, RoutedEventArgs e) => HideShapeToolbar();

    public void ShowMathPreviewForRender(MathAnnotation ann)
    {
        _pendingMathId = ann.Id;
        SetMathPopupContent(ann);
        MathPopup.Visibility = Visibility.Visible;
        PositionMathPopup(ann);
    }

    private void SetMathPopupContent(MathAnnotation ann)
    {
        string exprLatex = !string.IsNullOrWhiteSpace(ann.ExpressionLatex)
            ? ann.ExpressionLatex
            : MathEvaluator.FormatLatexForDisplay("", ann.Expression);
        string ansLatex = !string.IsNullOrWhiteSpace(ann.AnswerLatex)
            ? ann.AnswerLatex
            : ann.FormattedAnswer;
        string fullLatex = $"{exprLatex} = {ansLatex}";

        try
        {
            MathPopupFormula.Formula = fullLatex;
            if (!MathPopupFormula.HasError)
            {
                MathPopupFormula.Visibility = Visibility.Visible;
                MathPopupText.Visibility = Visibility.Collapsed;
                return;
            }
        }
        catch
        {
            // Fallback to plain text below.
        }

        MathPopupFormula.Visibility = Visibility.Collapsed;
        MathPopupText.Text = $"{ann.Expression} = {ann.FormattedAnswer}";
        MathPopupText.Visibility = Visibility.Visible;
    }

    public void SlideIn()
    {
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SlideTransform.Y = -Height;
        if (!IsVisible)
            Show();

        var anim = new DoubleAnimation(-Height, 0, TimeSpan.FromMilliseconds(ThemeTokens.BoardSlideInMs))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, anim);
        if (_mathEnabled)
            OnnxMathFormulaRecognizer.WarmUp();
        AppLog.Info($"board SlideIn rect=({Left:F0},{Top:F0},{Width:F0}x{Height:F0}) drawH={DrawingHeight:F0}");
    }

    public void SlideOut(Action? afterHidden = null)
    {
        CancelPendingMath();
        HideMathPopup();
        CancelAllLocalPointers();
        if (!IsVisible)
        {
            afterHidden?.Invoke();
            return;
        }

        var anim = new DoubleAnimation(SlideTransform.Y, -Height, TimeSpan.FromMilliseconds(ThemeTokens.BoardSlideOutMs))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        anim.Completed += (_, _) =>
        {
            SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
            SlideTransform.Y = 0;
            Hide();
            AppLog.Info("board hidden (strokes preserved)");
            afterHidden?.Invoke();
        };
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private void HookPlanAInput()
    {
        StylusDown += OnStylusDown;
        StylusMove += OnStylusMove;
        StylusUp += OnStylusUp;
        LostStylusCapture += OnLostStylusCapture;

        TouchDown += OnTouchDown;
        TouchMove += OnTouchMove;
        TouchUp += OnTouchUp;
        LostTouchCapture += OnLostTouchCapture;
    }

    private bool BeginStroke(int id, Point p, float pressure, string kind)
    {
        if (_engine is null)
            return false;

        if (IsPopupOpen?.Invoke() == true)
        {
            DismissPopups?.Invoke();
            return false;
        }

        if (p.Y < 0 || p.Y >= DrawingHeight)
            return false;

        CancelPendingMath();
        _engine.PointerDown(id, p.X, p.Y, pressure);
        _activePointers.Add(id);
        AppLog.Info($"board {kind} down id=0x{id:X} pos=({p.X:F1},{p.Y:F1})");
        return true;
    }

    private void MoveStroke(int id, Point p, float pressure)
    {
        if (_engine is null || !_activePointers.Contains(id))
            return;

        _engine.PointerMove(id, p.X, p.Y, pressure);
    }

    private void EndStroke(int id, bool cancel, string kind)
    {
        if (_engine is null || !_activePointers.Remove(id))
            return;

        if (cancel)
        {
            _engine.PointerCancel(id);
            AppLog.Info($"board {kind} cancel id=0x{id:X}");
        }
        else
        {
            _engine.PointerUp(id);
            AppLog.Info($"board {kind} up id=0x{id:X}");

            if (_mathEnabled && _engine.Tool == InkTool.Pen && _engine.ActiveShape == InkShapeKind.None && _activePointers.Count == 0)
            {
                _mathDebounceTimer.Stop();
                _mathDebounceTimer.Start();
            }
        }
    }

    private void CancelPendingMath()
    {
        _mathDebounceTimer.Stop();
        if (_mathCts is not null)
        {
            _mathCts.Cancel();
            _mathCts.Dispose();
            _mathCts = null;
        }
    }

    private async void OnMathDebounceTick(object? sender, EventArgs e)
    {
        _mathDebounceTimer.Stop();
        if (!_mathEnabled || _engine is null || _engine.Tool != InkTool.Pen || _engine.ActiveShape != InkShapeKind.None || _activePointers.Count > 0)
            return;

        var page = _engine.Document.CurrentPage;
        if (page.Strokes.Count == 0)
            return;

        long newestId = page.Strokes[^1].Id;
        HashSet<long>? excludeIds = null;
        if (page.MathAnnotations.Count > 0)
        {
            excludeIds = [];
            foreach (var existing in page.MathAnnotations)
            {
                if (existing.SourceStrokeIds.Contains(newestId))
                    continue;
                foreach (long id in existing.SourceStrokeIds)
                    excludeIds.Add(id);
            }
            if (excludeIds.Count == 0)
                excludeIds = null;
        }

        var match = MathStrokeAnalyzer.DetectTrailingEquals(page.Strokes, excludeIds);
        if (match is null)
            return;

        CancelPendingMath();
        var cts = new CancellationTokenSource();
        _mathCts = cts;

        try
        {
            var solved = await MathNoteRecognizer.SolveAsync(match, variables: null, cts.Token);
            if (cts.IsCancellationRequested || solved is null || _engine is null)
                return;

            var eqUnion = match.EqualsBounds;
            foreach (var s in match.LhsStrokes)
                eqUnion = Core.Models.RectD.Union(eqUnion, s.Bounds);

            var ann = new MathAnnotation
            {
                Expression = solved.Expression,
                FormattedAnswer = solved.FormattedAnswer,
                ExpressionLatex = solved.ExpressionLatex,
                AnswerLatex = solved.AnswerLatex,
                EqualsBounds = match.EqualsBounds,
                EquationBounds = eqUnion,
                FontSize = Math.Clamp(match.LineHeight * 0.72, 24.0, 72.0),
                SourceStrokeIds = match.SourceStrokeIds,
                IsCommitted = false,
                Color = _engine.Style.Color
            };

            _engine.UpsertMathAnnotation(ann);
            _pendingMathId = ann.Id;
            SetMathPopupContent(ann);
            MathPopup.Visibility = Visibility.Visible;
            PositionMathPopup(ann);
        }
        catch (OperationCanceledException)
        {
            // Ignored when user resumes writing.
        }
        catch (Exception ex)
        {
            AppLog.Warn($"math solve failed: {ex.Message}");
        }
    }

    private void PositionMathPopup(MathAnnotation ann)
    {
        double areaW = Ink.ActualWidth > 0 ? Ink.ActualWidth : Width;
        double areaH = DrawingHeight;
        double popupW = MathPopup.ActualWidth > 0 ? MathPopup.ActualWidth : 210.0;
        double popupH = MathPopup.ActualHeight > 0 ? MathPopup.ActualHeight : 42.0;

        double left = Math.Clamp(ann.EqualsBounds.Right + 6.0, 8.0, Math.Max(8.0, areaW - popupW - 8.0));
        double top = ann.EqualsBounds.Bottom + 14.0;
        if (top + popupH > areaH - 8.0)
            top = Math.Max(8.0, ann.EqualsBounds.Y - popupH - 14.0);

        Canvas.SetLeft(MathPopup, left);
        Canvas.SetTop(MathPopup, top);
    }

    private void HideMathPopup()
    {
        _pendingMathId = null;
        MathPopup.Visibility = Visibility.Collapsed;
    }

    private void OnMathConvertClick(object sender, RoutedEventArgs e)
    {
        if (_engine is not null && _pendingMathId is not null)
            _engine.ConvertMathAnnotationToLatex(_pendingMathId);
        HideMathPopup();
    }

    private void OnMathAcceptClick(object sender, RoutedEventArgs e)
    {
        if (_engine is not null && _pendingMathId is not null)
            _engine.CommitMathAnnotation(_pendingMathId);
        HideMathPopup();
    }

    private void OnMathDismissClick(object sender, RoutedEventArgs e)
    {
        if (_engine is not null && _pendingMathId is not null)
            _engine.DismissMathAnnotation(_pendingMathId);
        HideMathPopup();
    }

    private void OnMathToggleClick(object sender, RoutedEventArgs e)
    {
        _mathEnabled = !_mathEnabled;
        if (!_mathEnabled)
        {
            CancelPendingMath();
            HideMathPopup();
        }
        BtnMath.Background = _mathEnabled
            ? new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5))
            : Brushes.White;
        BtnMath.BorderBrush = _mathEnabled
            ? new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5))
            : new SolidColorBrush(Color.FromRgb(0xD0, 0xD4, 0xDC));
        BtnMath.Foreground = _mathEnabled
            ? Brushes.White
            : new SolidColorBrush(Color.FromRgb(0x22, 0x24, 0x28));
    }

    private bool IsFromInteractiveOverlay(object? originalSource)
    {
        var cur = originalSource as DependencyObject;
        while (cur is not null)
        {
            if (cur == MathPopup || cur == ShapeToolbar || cur is System.Windows.Controls.Primitives.ButtonBase)
                return true;

            cur = cur is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(cur)
                : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void OnStylusDown(object sender, StylusDownEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;
        if (IsFromInteractiveOverlay(e.OriginalSource))
            return;

        var pts = e.GetStylusPoints(Ink);
        if (pts.Count == 0)
            return;

        int id = PenBase | e.StylusDevice.Id;
        var p0 = pts[0];
        if (!BeginStroke(id, new Point(p0.X, p0.Y), p0.PressureFactor, "pen"))
            return;

        _activeStylusIds.Add(id);
        CaptureStylus();
        for (int i = 1; i < pts.Count; i++)
            MoveStroke(id, new Point(pts[i].X, pts[i].Y), pts[i].PressureFactor);
        e.Handled = true;
    }

    private void OnStylusMove(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;

        int id = PenBase | e.StylusDevice.Id;
        if (!_activeStylusIds.Contains(id))
            return;

        var pts = e.GetStylusPoints(Ink);
        for (int i = 0; i < pts.Count; i++)
            MoveStroke(id, new Point(pts[i].X, pts[i].Y), pts[i].PressureFactor);
        e.Handled = true;
    }

    private void OnStylusUp(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch)
            return;

        int id = PenBase | e.StylusDevice.Id;
        if (!_activeStylusIds.Remove(id))
            return;

        var pts = e.GetStylusPoints(Ink);
        for (int i = 0; i < pts.Count; i++)
            MoveStroke(id, new Point(pts[i].X, pts[i].Y), pts[i].PressureFactor);

        EndStroke(id, cancel: false, "pen");
        if (_activeStylusIds.Count == 0 && IsStylusCaptured)
            ReleaseStylusCapture();
        e.Handled = true;
    }

    private void OnLostStylusCapture(object sender, StylusEventArgs e)
    {
        if (_activeStylusIds.Count == 0)
            return;

        AppLog.Info("board pen capture lost (committing)");
        foreach (int id in _activeStylusIds.ToArray())
            EndStroke(id, cancel: false, "pen");
        _activeStylusIds.Clear();
    }

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        if (IsFromInteractiveOverlay(e.OriginalSource))
            return;

        int id = TouchBase | e.TouchDevice.Id;
        var p = e.GetTouchPoint(Ink).Position;
        if (!BeginStroke(id, p, 0.5f, "touch"))
            return;

        _activeTouchIds.Add(id);
        CaptureTouch(e.TouchDevice);
        e.Handled = true;
    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        int id = TouchBase | e.TouchDevice.Id;
        if (!_activeTouchIds.Contains(id))
            return;

        var p = e.GetTouchPoint(Ink).Position;
        MoveStroke(id, p, 0.5f);
        e.Handled = true;
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        int id = TouchBase | e.TouchDevice.Id;
        if (!_activeTouchIds.Remove(id))
            return;

        var p = e.GetTouchPoint(Ink).Position;
        MoveStroke(id, p, 0.5f);
        EndStroke(id, cancel: false, "touch");
        ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    private void OnLostTouchCapture(object? sender, TouchEventArgs e)
    {
        int id = TouchBase | e.TouchDevice.Id;
        if (!_activeTouchIds.Remove(id))
            return;

        AppLog.Info($"board touch capture lost id=0x{id:X} (committing)");
        EndStroke(id, cancel: false, "touch");
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.StylusDevice is not null || _mouseDown || _activeStylusIds.Count > 0 || _activeTouchIds.Count > 0)
            return;
        if (IsFromInteractiveOverlay(e.OriginalSource))
            return;

        var p = e.GetPosition(Ink);
        if (!BeginStroke(MousePointerId, p, 0.5f, "mouse"))
            return;

        _mouseDown = true;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_mouseDown || e.StylusDevice is not null)
            return;

        MoveStroke(MousePointerId, e.GetPosition(Ink), 0.5f);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_mouseDown || e.StylusDevice is not null)
            return;

        MoveStroke(MousePointerId, e.GetPosition(Ink), 0.5f);
        _mouseDown = false;
        EndStroke(MousePointerId, cancel: false, "mouse");
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!_mouseDown)
            return;

        AppLog.Info("board mouse capture lost (committing)");
        _mouseDown = false;
        EndStroke(MousePointerId, cancel: false, "mouse");
    }

    private void CancelAllLocalPointers()
    {
        foreach (int id in _activePointers.ToArray())
            _engine?.PointerCancel(id);
        _activePointers.Clear();
        _activeStylusIds.Clear();
        _activeTouchIds.Clear();
        _mouseDown = false;

        if (IsStylusCaptured) ReleaseStylusCapture();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    public void SimulatePageNext() => PageNextRequested?.Invoke();

    private void OnUndoClick(object sender, RoutedEventArgs e) => UndoRequested?.Invoke();
    private void OnEraserClick(object sender, RoutedEventArgs e) => EraserRequested?.Invoke();
    private void OnClearClick(object sender, RoutedEventArgs e) => ClearRequested?.Invoke();
    private void OnCollapseClick(object sender, RoutedEventArgs e) => CollapseRequested?.Invoke();
    private void OnPageMenuClick(object sender, RoutedEventArgs e) => PageMenuRequested?.Invoke();
    private void OnPagePrevClick(object sender, RoutedEventArgs e) => PagePrevRequested?.Invoke();
    private void OnPageNextClick(object sender, RoutedEventArgs e) => PageNextRequested?.Invoke();
}
