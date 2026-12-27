using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PPTBoard.App.Board;
using PPTBoard.App.Dock;
using PPTBoard.App.Host;
using PPTBoard.App.Tools;
using PPTBoard.Core.Layout;
using PPTBoard.Core.Models;
using PPTBoard.Ink;
using PPTBoard.Ink.MathNotes;
using PPTBoard.Wps;

namespace PPTBoard.Render;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--com", StringComparison.OrdinalIgnoreCase))
        {
            var bridge = new ComSlideshowBridge();
            bridge.Refresh();
            Console.WriteLine($"attached={bridge.IsAttached} running={bridge.IsShowRunning} host={bridge.HostName} slides={bridge.SlideCount} pos={bridge.CurrentPosition}");
            Console.WriteLine($"diag: {bridge.Diagnostics}");
            Console.WriteLine($"probe: {ShowWindowProbe.DescribeMatches()}");
            if (!string.IsNullOrEmpty(bridge.LastError))
                Console.WriteLine($"error: {bridge.LastError}");
            return 0;
        }

        if (args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            return RunSelfTest();

        string outDir = args.Length > 0 ? args[0] : Path.Combine("artifacts", "render");
        return RenderAll(outDir);
    }

    private static void DrawPoly(InkEngine engine, int id, params (double X, double Y)[] pts)
    {
        engine.PointerDown(id, pts[0].X, pts[0].Y, 0.5f, 0);
        for (int i = 1; i < pts.Length; i++)
            engine.PointerMove(id, pts[i].X, pts[i].Y, 0.5f, i * 22.0);
        engine.PointerUp(id);
    }

    private static void AddHandwritten12Plus34Equals(InkEngine engine, double ox, double oy)
    {
        // '1'
        DrawPoly(engine, 1, (ox + 10, oy + 0), (ox + 10, oy + 76));
        // '2'
        DrawPoly(engine, 2, (ox + 36, oy + 14), (ox + 52, oy + 0), (ox + 72, oy + 6), (ox + 70, oy + 26), (ox + 36, oy + 74), (ox + 74, oy + 74));
        // '+'
        DrawPoly(engine, 3, (ox + 104, oy + 38), (ox + 144, oy + 38));
        DrawPoly(engine, 4, (ox + 124, oy + 18), (ox + 124, oy + 58));
        // '3'
        DrawPoly(engine, 5, (ox + 174, oy + 6), (ox + 198, oy + 2), (ox + 208, oy + 18), (ox + 186, oy + 36), (ox + 210, oy + 52), (ox + 200, oy + 74), (ox + 174, oy + 70));
        // '4'
        DrawPoly(engine, 6, (ox + 262, oy + 2), (ox + 232, oy + 48), (ox + 276, oy + 48));
        DrawPoly(engine, 7, (ox + 262, oy + 8), (ox + 262, oy + 76));
        // '='
        DrawPoly(engine, 8, (ox + 306, oy + 28), (ox + 350, oy + 28));
        DrawPoly(engine, 9, (ox + 306, oy + 50), (ox + 350, oy + 50));
    }

    private static int RenderAll(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var m = LayoutSpec.Compute(1920, 1080);

        var engine = new InkEngine();
        // Default stroke: Red (#FFE53935), smallest preset width 3, simulated Seewo velocity curve
        engine.PointerDown(1, 160, 150, 0.5f, 0);
        engine.PointerMove(1, 240, 115, 0.5f, 90);
        engine.PointerMove(1, 340, 110, 0.5f, 160);
        engine.PointerMove(1, 450, 170, 0.5f, 200);
        engine.PointerMove(1, 570, 210, 0.5f, 225);
        engine.PointerMove(1, 720, 165, 0.5f, 245);
        engine.PointerMove(1, 860, 120, 0.5f, 260);
        engine.PointerUp(1);

        // Calligraphic thick stroke in Blue to highlight slow->fast swell & tapered tip (笔锋)
        engine.SetColor(InkColor.Blue);
        engine.SetWidth(10);
        engine.PointerDown(2, 180, 270, 0.5f, 0);
        engine.PointerMove(2, 270, 245, 0.5f, 160);
        engine.PointerMove(2, 390, 275, 0.5f, 300);
        engine.PointerMove(2, 540, 325, 0.5f, 360);
        engine.PointerMove(2, 720, 290, 0.5f, 395);
        engine.PointerMove(2, 900, 235, 0.5f, 418);
        engine.PointerUp(2);

        // Handwritten Math Notes equation "12 + 34 =" solved live with Pix2Text-ONNX + WpfMath LaTeX pill!
        engine.SetColor(InkColor.Black);
        engine.SetWidth(5);
        AddHandwritten12Plus34Equals(engine, 200, 395);
        var match = MathStrokeAnalyzer.DetectTrailingEquals(engine.Document.CurrentPage.Strokes);
        MathAnnotation? mathAnn = null;
        if (match is not null)
        {
            var solved = MathNoteRecognizer.SolveAsync(match).GetAwaiter().GetResult();
            var eqUnion = match.EqualsBounds;
            foreach (var s in match.LhsStrokes) eqUnion = RectD.Union(eqUnion, s.Bounds);
            mathAnn = new MathAnnotation
            {
                Expression = solved?.Expression ?? "12+34",
                FormattedAnswer = solved?.FormattedAnswer ?? "46",
                ExpressionLatex = solved?.ExpressionLatex ?? "12 + 34",
                AnswerLatex = solved?.AnswerLatex ?? "46",
                EqualsBounds = match.EqualsBounds,
                EquationBounds = eqUnion,
                FontSize = Math.Clamp(match.LineHeight * 0.80, 32.0, 72.0),
                SourceStrokeIds = match.SourceStrokeIds,
                IsCommitted = false,
                Color = InkColor.Black
            };
            engine.UpsertMathAnnotation(mathAnn);
        }

        // Also render a converted LaTeX equation directly on the whiteboard to verify WpfMath rendering!
        var latexAnn = new MathAnnotation
        {
            Expression = "1/2+1/3",
            FormattedAnswer = "0.833333",
            ExpressionLatex = @"\frac{1}{2} + \frac{1}{3}",
            AnswerLatex = @"\frac{5}{6}",
            EqualsBounds = new RectD(820, 415, 36, 20),
            EquationBounds = new RectD(720, 385, 220, 90),
            FontSize = 36.0,
            IsCommitted = true,
            ReplaceHandwritingWithLatex = true,
            Color = InkColor.Blue
        };
        engine.UpsertMathAnnotation(latexAnn);

        // Add a crisp geometric rectangle + arrow via ShapeStrokeBuilder to preview shapes
        engine.SetColor(InkColor.Blue);
        engine.SetWidth(4);
        engine.SetShape(InkShapeKind.Rectangle);
        engine.PointerDown(10, 620, 110);
        engine.PointerMove(10, 820, 230);
        engine.PointerUp(10);
        engine.SetColor(InkColor.Red);
        engine.SetShape(InkShapeKind.Arrow);
        engine.PointerDown(11, 840, 170);
        engine.PointerMove(11, 960, 130);
        engine.PointerUp(11);
        engine.SetShape(InkShapeKind.None);

        // Reset back to default Red 3px for UI display
        engine.SetColor(PenStyle.Default.Color);
        engine.SetWidth(PenStyle.Default.Width);
        engine.AddPage();
        engine.PointerDown(3, 300, 220);
        engine.PointerMove(3, 720, 380);
        engine.PointerUp(3);
        engine.SelectPage(0);

        var dock = new MainDockWindow();
        dock.SetBoardMode(false, true, true);
        dock.SetColor(PenStyle.Default.Color);
        SaveVisual(dock.VisualRoot, 376, 40, Path.Combine(outDir, "dock.png"));

        var board = new BoardWindow();
        board.Width = 1280;
        board.Height = 624;
        board.AttachEngine(engine);
        board.ShowShapeToolbar(InkShapeKind.Rectangle);
        if (mathAnn is not null)
            board.ShowMathPreviewForRender(mathAnn);
        SaveVisual(board.VisualRoot, 1280, 624, Path.Combine(outDir, "board.png"));

        var penDock = new PenDockWindow();
        penDock.SyncStyle(engine.Style);
        SaveVisual(penDock.VisualRoot, 666, 56, Path.Combine(outDir, "pen-dock.png"));

        var colorPanel = new ColorPanelWindow();
        colorPanel.SetColor(InkColor.Red);
        colorPanel.SetWidth(6);
        SaveVisual(colorPanel.VisualRoot, 340, 328, Path.Combine(outDir, "color-panel.png"));
        colorPanel.SetExpanded(true);
        SaveVisual(colorPanel.VisualRoot, 340, 588, Path.Combine(outDir, "color-panel-expanded.png"));

        var toolsMenu = new ToolsMenuWindow();
        SaveVisual(toolsMenu.VisualRoot, 296, 128, Path.Combine(outDir, "tools-menu.png"));

        var timer = new TimerGadgetWindow();
        timer.SetCountdownTime(1, 5, 30);
        SaveVisual(timer.VisualRoot, 348, 276, Path.Combine(outDir, "timer.png"));

        var randomPicker = new RandomPickerWindow();
        SaveVisual(randomPicker.VisualRoot, 328, 264, Path.Combine(outDir, "random-picker.png"));

        var clearSlider = new ClearSliderWindow();
        SaveVisual(clearSlider.VisualRoot, 300, 56, Path.Combine(outDir, "clear-slider.png"));

        var pageMenu = new PageMenuWindow();
        pageMenu.Bind(engine.Document, m.DrawingArea.Width, m.DrawingArea.Height);
        SaveVisual(pageMenu.VisualRoot, 320, 640, Path.Combine(outDir, "page-menu.png"));

        var loading = new LoadingWindow();
        SaveVisual(loading.VisualRoot, 120, 120, Path.Combine(outDir, "loading.png"));

        var penMenu = new PenMenuWindow();
        penMenu.SetColor(PenStyle.Default.Color);
        SaveVisual(penMenu.VisualRoot, 148, 176, Path.Combine(outDir, "pen-menu.png"));

        dock.Close();
        board.Close();
        penDock.Close();
        colorPanel.Close();
        toolsMenu.Close();
        timer.Close();
        randomPicker.Close();
        clearSlider.Close();
        pageMenu.Close();
        loading.Close();
        penMenu.Close();

        Console.WriteLine($"rendered 12 PNGs to {Path.GetFullPath(outDir)}");
        return 0;
    }

    private static void SaveVisual(UIElement element, double width, double height, string path)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var rtb = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static bool TestLiveMathEquation(string label, string expected, Action<InkEngine> draw, bool requireOnnx = true)
    {
        var e = new InkEngine();
        e.SetWidth(5);
        draw(e);
        var match = MathStrokeAnalyzer.DetectTrailingEquals(e.Document.CurrentPage.Strokes);
        if (match is null)
        {
            Console.WriteLine($"  [MISS] {label}: trailing '=' not detected");
            return false;
        }
        var res = MathNoteRecognizer.SolveAsync(match).GetAwaiter().GetResult();
        bool engineOk = !requireOnnx || res?.EngineName == "Pix2Text-ONNX";
        bool ok = res is not null && res.FormattedAnswer == expected && engineOk;
        Console.WriteLine($"  [{(ok ? "OK" : "ERR")}] {label} -> expr='{res?.Expression}' ans='{res?.FormattedAnswer}' engine={res?.EngineName} (expected {expected})");
        return ok;
    }

    private static bool TestStackedUserEquations()
    {
        var e = new InkEngine();
        e.SetColor(InkColor.Red);
        e.SetWidth(3);
        int id = 1;
        void Draw(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);

        var solvedIds = new HashSet<long>();
        bool SolveLast(string label, string expected)
        {
            var match = MathStrokeAnalyzer.DetectTrailingEquals(e.Document.CurrentPage.Strokes, solvedIds);
            if (match is null)
            {
                Console.WriteLine($"  [MISS] stacked {label}: trailing '=' not detected");
                return false;
            }
            var res = MathNoteRecognizer.SolveAsync(match).GetAwaiter().GetResult();
            bool ok = res is not null && res.FormattedAnswer == expected && res.EngineName == "Pix2Text-ONNX";
            Console.WriteLine($"  [{(ok ? "OK" : "ERR")}] stacked {label} -> expr='{res?.Expression}' ans='{res?.FormattedAnswer}' engine={res?.EngineName} lhsCount={match.LhsStrokes.Count} (expected {expected})");
            foreach (long sid in match.SourceStrokeIds)
                solvedIds.Add(sid);
            return ok;
        }

        // Row 1: 4 × 4 = (y: 60..132)
        Draw((540, 62), (495, 108), (558, 108));
        Draw((532, 66), (532, 130));
        Draw((586, 76), (628, 118));
        Draw((628, 76), (586, 118));
        Draw((676, 62), (642, 108), (694, 108));
        Draw((676, 66), (676, 130));
        Draw((716, 86), (758, 86));
        Draw((716, 106), (758, 106));
        bool s1 = SolveLast("4×4=", "16");

        // Row 2: 11 + 21 = (y: 190..280, slanted 11, '<'-like 2, wide '=')
        Draw((210, 195), (220, 275));
        Draw((260, 195), (268, 275));
        Draw((305, 232), (378, 232));
        Draw((342, 198), (342, 268));
        Draw((418, 200), (452, 202), (446, 224), (402, 248), (468, 264));
        Draw((505, 192), (514, 278));
        Draw((550, 222), (660, 222));
        Draw((550, 248), (660, 248));
        bool s2 = SolveLast("11+21=", "32");

        // Row 3: 14 × 23 = (y: 330..418)
        Draw((295, 332), (290, 415));
        Draw((368, 332), (332, 385), (392, 385));
        Draw((368, 336), (368, 415));
        Draw((420, 350), (468, 396));
        Draw((468, 350), (420, 396));
        Draw((500, 344), (538, 338), (542, 360), (504, 388), (548, 410));
        Draw((572, 336), (604, 336), (606, 356), (582, 372), (610, 390), (596, 412), (570, 408));
        Draw((640, 364), (692, 364));
        Draw((640, 388), (692, 388));
        bool s3 = SolveLast("14×23=", "322");

        // Row 4: 16 × 21 = (y: 470..548, narrow 6)
        Draw((325, 474), (335, 544));
        Draw((392, 474), (376, 512), (374, 542), (392, 544), (398, 520), (382, 512));
        Draw((428, 488), (470, 526));
        Draw((470, 488), (428, 526));
        Draw((502, 484), (536, 480), (532, 502), (500, 524), (542, 542));
        Draw((566, 476), (570, 546));
        Draw((598, 502), (646, 502));
        Draw((598, 524), (646, 524));
        bool s4 = SolveLast("16×21=", "336");

        return s1 && s2 && s3 && s4;
    }

    private static int RunSelfTest()
    {
        int passed = 0;
        int failed = 0;

        void Check(string name, bool condition)
        {
            if (condition)
            {
                passed++;
                Console.WriteLine($"PASS: {name}");
            }
            else
            {
                failed++;
                Console.WriteLine($"FAIL: {name}");
            }
        }

        var fake = new FakeSlideshowBridge();
        using var host = new SlideshowHost(fake, useWindowProbe: false)
        {
            SuppressPopupsForTest = true
        };
        int colorPanelToggles = 0;
        host.ColorPanelToggled += () => colorPanelToggles++;

        // 1. Default style is Red, width 3 (smallest preset)
        Check("default color is red and width 3 (smallest preset)",
            host.Engine.Style.Color == InkColor.Red && Math.Abs(host.Engine.Style.Width - 3.0) < 0.01);

        // 2. Seewo dock default state: Pointer active, Pen color indicator is Red (#FFE53935)
        var dotFill = ((SolidColorBrush)host.Dock.CurrentPenColorBrush).Color;
        Check("Seewo dock defaults to Pointer active and Pen indicator #FFE53935",
            host.Dock.IsPointerActive && !host.Dock.IsPenActive && !host.Dock.IsEraserActive &&
            dotFill.A == 0xFF && dotFill.R == 0xE5 && dotFill.G == 0x39 && dotFill.B == 0x35);

        // 3. Dock button hit mapping (8 buttons: 6=Tools, 7=EndShow)
        Check("nearest dock button maps edges and gaps",
            LayoutSpec.NearestDockButtonIndex(0) == 0 &&
            LayoutSpec.NearestDockButtonIndex(166) == 3 &&
            LayoutSpec.NearestDockButtonIndex(298) == 6 &&
            LayoutSpec.NearestDockButtonIndex(375) == 7);

        // 4. Seewo ColorPanel default height=328, expands to 588, black=0% white=100%
        host.ColorPanel.SetColor(InkColor.Black);
        double blackV = host.ColorPanel.CurrentBrightnessPercent;
        host.ColorPanel.SetColor(InkColor.White);
        double whiteV = host.ColorPanel.CurrentBrightnessPercent;
        double hCollapsed = host.ColorPanel.Height;
        host.ColorPanel.SetExpanded(true);
        double hExpanded = host.ColorPanel.Height;
        host.ColorPanel.SetExpanded(false);
        Check("Seewo color panel height=328 (expands to 588) and brightness black=0% white=100%",
            Math.Abs(hCollapsed - 328) < 0.5 && Math.Abs(hExpanded - 588) < 0.5 && blackV == 0 && whiteV == 100);

        // 5. Prev/Next invoke bridge when board closed
        host.Dock.SetBoardMode(false, true, true);
        host.Dock.SimulatePress(2); // Next
        Check("dock Next advances fake slide", fake.CurrentPosition == 2);
        host.Dock.SimulatePress(1); // Prev
        Check("dock Prev goes back", fake.CurrentPosition == 1);

        // 6. 1st click on Pen activates watercolor pen (Ctrl+P + color); 2nd click toggles color panel
        int beforePenShortcut = fake.PenShortcutCount;
        host.Dock.SimulatePress(3);
        bool penOn = fake.PenShortcutCount == beforePenShortcut + 1 &&
                     fake.PointerColor == InkColor.Red &&
                     host.Dock.IsPenActive &&
                     !host.Dock.IsPointerActive &&
                     colorPanelToggles == 0;
        host.Dock.SimulatePress(3);
        bool secondClickOpensColor = colorPanelToggles == 1 && host.Dock.IsPenActive;
        Check("dock Pen 1st click enables Ctrl+P watercolor pen, 2nd click toggles color panel",
            penOn && secondClickOpensColor);

        // 7. Pointer button resets back to Arrow (PointerType=1)
        host.Dock.SimulatePress(0);
        Check("dock Pointer button resets to arrow pointer mode",
            fake.PointerType == 1 && host.Dock.IsPointerActive && !host.Dock.IsPenActive && !host.Dock.IsEraserActive);

        // 8. Native eraser uses Ctrl+E shortcut without opening board
        int beforeErase = fake.EraserShortcutCount;
        host.Dock.SimulatePress(4);
        Check("dock Eraser sends Ctrl+E, highlights eraser, and does not open board",
            fake.EraserShortcutCount == beforeErase + 1 && host.Dock.IsEraserActive && !host.IsBoardOpen);

        host.Dock.SimulatePress(0);

        // 9. Board open disables Pointer/Prev/Next/EndShow, keeps Pen/Eraser/Board/Tools enabled
        host.Dock.SetBoardMode(true, true, true);
        Check("board open disables pointer/nav/end and keeps pen/eraser/board/tools",
            !host.Dock.IsButtonEnabled(0) &&
            !host.Dock.IsButtonEnabled(1) &&
            !host.Dock.IsButtonEnabled(2) &&
            host.Dock.IsButtonEnabled(3) &&
            host.Dock.IsButtonEnabled(4) &&
            host.Dock.IsButtonEnabled(5) &&
            host.Dock.IsButtonEnabled(6) &&
            !host.Dock.IsButtonEnabled(7));

        // 10. Long-press pen blocked when board mode enabled
        bool lpFired = false;
        host.Dock.PenLongPressed += () => lpFired = true;
        bool lpAllowed = host.Dock.SimulatePress(3, longPress: true);
        Check("pen long-press disabled when board open", !lpAllowed && !lpFired);

        // 11. Long-press pen fires when board closed
        host.Dock.SetBoardMode(false, true, true);
        lpAllowed = host.Dock.SimulatePress(3, longPress: true);
        Check("pen long-press fires when board closed", lpAllowed && lpFired);

        // 12. Exit show resets whiteboard to 1 blank page
        host.Engine.PointerDown(1, 50, 50);
        host.Engine.PointerUp(1);
        host.Engine.AddPage();
        host.Engine.ResetAll();
        Check("ResetAll restores single blank page",
            host.Engine.Document.PageCount == 1 && host.Engine.Document.CurrentPage.Strokes.Count == 0);

        // 13. Clicking Next page on the last page creates a new blank page and keeps Next enabled
        bool nextEnabledOnLast = host.Board.IsPageNextEnabled;
        host.Board.SimulatePageNext();
        Check("board next on last page creates new page and stays enabled",
            nextEnabledOnLast && host.Engine.Document.PageCount == 2 && host.Engine.Document.CurrentIndex == 1 && host.Board.IsPageNextEnabled);

        // 14. Live WinRT Math Notes end-to-end checks
        bool m1 = TestLiveMathEquation("12+34=", "46", e => AddHandwritten12Plus34Equals(e, 40, 40));
        bool m2 = TestLiveMathEquation("7×8=", "56", e =>
        {
            DrawPoly(e, 1, (40, 42), (82, 42), (55, 120));                                                                  // 7
            DrawPoly(e, 2, (110, 60), (150, 100));                                                                          // ×1
            DrawPoly(e, 3, (150, 60), (110, 100));                                                                          // ×2
            DrawPoly(e, 4, (200, 42), (182, 55), (200, 78), (218, 100), (200, 118), (182, 102), (200, 78), (215, 55), (200, 42)); // 8
            DrawPoly(e, 5, (250, 70), (292, 70));                                                                           // =
            DrawPoly(e, 6, (250, 92), (292, 92));
        });
        bool m3 = TestLiveMathEquation("24÷6=", "4", e =>
        {
            DrawPoly(e, 1, (40, 55), (55, 40), (75, 45), (75, 65), (40, 115), (80, 115));                                   // 2
            DrawPoly(e, 2, (120, 40), (95, 88), (140, 88)); DrawPoly(e, 3, (125, 45), (125, 120));                          // 4
            DrawPoly(e, 4, (170, 80), (215, 80)); DrawPoly(e, 5, (192, 62), (194, 64)); DrawPoly(e, 6, (192, 98), (194, 100)); // ÷
            DrawPoly(e, 7, (265, 42), (242, 68), (240, 105), (258, 118), (274, 102), (266, 82), (242, 88));                 // 6
            DrawPoly(e, 8, (305, 70), (347, 70));                                                                           // =
            DrawPoly(e, 9, (305, 92), (347, 92));
        });
        bool m4 = TestLiveMathEquation("15-7=", "8", e =>
        {
            DrawPoly(e, 1, (40, 40), (40, 120));                                                                            // 1
            DrawPoly(e, 2, (105, 42), (72, 42), (70, 76), (98, 78), (108, 96), (95, 118), (70, 114));                       // 5
            DrawPoly(e, 3, (140, 80), (180, 80));                                                                           // -
            DrawPoly(e, 4, (210, 42), (252, 42), (225, 120));                                                               // 7
            DrawPoly(e, 5, (282, 70), (324, 70));                                                                           // =
            DrawPoly(e, 6, (282, 92), (324, 92));
        });
        Check("live Pix2Text-ONNX MathNotes solves 12+34=, 7×8=, 24÷6=, 15-7=", m1 && m2 && m3 && m4);

        // 15. Stacked user-style equations on the same page (4×4=, 11+21=, 14×23=, 16×21=)
        bool stackedOk = TestStackedUserEquations();
        Check("stacked Pix2Text-ONNX MathNotes isolates & solves 4×4=, 11+21=, 14×23=, 16×21=", stackedOk);

        // 16. Fractions, square roots, and exponents with Pix2Text-ONNX
        bool f1 = TestLiveMathEquation("4/31×31/4=", "1", e =>
        {
            int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            // 4 / 31
            D((90, 40), (68, 78), (108, 78)); D((92, 42), (92, 98));
            D((60, 114), (126, 114));
            D((68, 132), (90, 132), (82, 152), (92, 168), (68, 178));
            D((108, 130), (108, 178));
            // ×
            D((148, 96), (182, 130)); D((182, 96), (148, 130));
            // 31 / 4
            D((210, 44), (232, 44), (224, 64), (234, 80), (210, 90));
            D((250, 42), (250, 90));
            D((202, 114), (268, 114));
            D((238, 132), (214, 166), (254, 166)); D((238, 134), (238, 182));
            // =
            D((294, 102), (344, 102)); D((294, 124), (344, 124));
        });
        bool f2 = TestLiveMathEquation("1/2+3/2=", "2", e =>
        {
            int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            D((72, 40), (72, 92));
            D((48, 108), (98, 108));
            D((56, 134), (72, 122), (90, 128), (88, 146), (56, 178), (92, 178));
            D((124, 108), (166, 108)); D((145, 86), (145, 130));
            D((196, 46), (220, 42), (226, 58), (206, 70), (228, 84), (214, 96), (194, 92));
            D((186, 108), (240, 108));
            D((196, 134), (212, 122), (230, 128), (228, 146), (196, 178), (232, 178));
            D((264, 98), (312, 98)); D((264, 120), (312, 120));
        });
        bool r1 = TestLiveMathEquation("√3×√3=", "3", e =>
        {
            int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            D((40, 90), (52, 82), (66, 124), (88, 42), (148, 42));
            D((102, 64), (126, 62), (126, 78), (108, 88), (128, 100), (122, 118), (100, 116));
            D((172, 74), (204, 108)); D((204, 74), (172, 108));
            D((226, 90), (238, 82), (252, 124), (274, 42), (334, 42));
            D((288, 64), (312, 62), (312, 78), (294, 88), (314, 100), (308, 118), (286, 116));
            D((360, 78), (404, 78)); D((360, 100), (404, 100));
        });
        bool r2 = TestLiveMathEquation("√16+5=", "9", e =>
        {
            int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            D((40, 90), (52, 82), (66, 124), (88, 42), (186, 42));
            D((106, 58), (106, 116));
            D((158, 58), (138, 84), (138, 114), (160, 114), (162, 92), (140, 90));
            D((210, 86), (252, 86)); D((231, 64), (231, 108));
            D((312, 58), (280, 58), (278, 86), (308, 88), (314, 106), (300, 118), (276, 114));
            D((340, 76), (386, 76)); D((340, 98), (386, 98));
        });
        bool p1 = TestLiveMathEquation("2^3+1=", "9", e =>
        {
            int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            // base '2'
            D((42, 74), (60, 58), (82, 66), (80, 86), (42, 128), (86, 128));
            // superscript '3'
            D((98, 38), (114, 34), (118, 46), (104, 54), (120, 64), (112, 76), (96, 72));
            // +
            D((144, 92), (184, 92)); D((164, 72), (164, 112));
            // 1
            D((212, 58), (212, 128));
            // =
            D((244, 82), (290, 82)); D((244, 104), (290, 104));
        });
        Check("live Pix2Text-ONNX solves fractions, square roots, and exponents (4/31×31/4=, 1/2+3/2=, √3×√3=, √16+5=, 2^3+1=)",
            f1 && f2 && r1 && r2 && p1);

        // 17. Stacked fractions, curved √3×√3, and exact symbolic LaTeX answers (\frac{5}{6}, \sqrt{6})
        var stackedFracEngine = new InkEngine();
        stackedFracEngine.SetWidth(4);
        int sfId = 1;
        void SF(params (double X, double Y)[] pts) => DrawPoly(stackedFracEngine, sfId++, pts);
        // Upper small 5/4 × 4/5 =
        SF((95, 278), (75, 278), (74, 298), (94, 300), (96, 314), (76, 318));
        SF((68, 326), (106, 326));
        SF((88, 336), (72, 360), (98, 360)); SF((88, 338), (88, 372));
        SF((116, 318), (138, 338)); SF((138, 318), (116, 338));
        SF((160, 278), (144, 302), (170, 302)); SF((160, 280), (160, 316));
        SF((142, 326), (180, 326));
        SF((170, 336), (150, 336), (148, 356), (168, 358), (172, 370), (150, 374));
        SF((192, 320), (218, 320)); SF((192, 334), (218, 334));
        // Lower large 5/4 × 4/5 =
        SF((100, 405), (72, 405), (70, 434), (98, 436), (102, 456), (72, 462));
        SF((60, 476), (122, 476));
        SF((96, 490), (70, 526), (112, 526)); SF((96, 492), (96, 548));
        SF((142, 462), (172, 492)); SF((172, 462), (142, 492));
        SF((218, 404), (190, 442), (234, 442)); SF((218, 406), (218, 462));
        SF((184, 476), (246, 476));
        SF((228, 490), (196, 490), (194, 518), (226, 522), (230, 542), (196, 548));
        SF((274, 464), (324, 464)); SF((274, 486), (324, 486));
        var sfMatch = MathStrokeAnalyzer.DetectTrailingEquals(stackedFracEngine.Document.CurrentPage.Strokes);
        var sfRes = sfMatch is null ? null : MathNoteRecognizer.SolveAsync(sfMatch).GetAwaiter().GetResult();
        bool sfOk = sfRes is not null && sfRes.FormattedAnswer == "1" && sfRes.EngineName == "Pix2Text-ONNX";
        Console.WriteLine($"  [{(sfOk ? "OK" : "ERR")}] stacked 5/4×4/5= -> expr='{sfRes?.Expression}' ans='{sfRes?.FormattedAnswer}' latex='{sfRes?.ExpressionLatex}={sfRes?.AnswerLatex}' lhs={sfMatch?.LhsStrokes.Count}");

        bool radCurvedOk = TestLiveMathEquation("curved √3×√3=", "3", e =>
        {
            int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            D((40, 88), (58, 92), (72, 120), (88, 52), (118, 40), (154, 48));
            D((102, 68), (126, 62), (128, 78), (110, 88), (130, 100), (122, 118), (100, 116));
            D((172, 76), (204, 108)); D((204, 76), (172, 108));
            D((226, 88), (242, 92), (256, 120), (272, 52), (302, 40), (338, 48));
            D((288, 68), (312, 62), (314, 78), (296, 88), (316, 100), (308, 118), (286, 116));
            D((360, 78), (404, 78)); D((360, 100), (404, 100));
        });

        bool fracLatexOk = false;
        {
            var e = new InkEngine(); e.SetWidth(4); int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            D((72, 40), (72, 92));
            D((48, 108), (98, 108));
            D((56, 134), (72, 122), (90, 128), (88, 146), (56, 178), (92, 178));
            D((124, 108), (166, 108)); D((145, 86), (145, 130));
            D((212, 40), (212, 92));
            D((186, 108), (240, 108));
            D((196, 132), (220, 128), (226, 144), (206, 156), (228, 170), (214, 182), (194, 178));
            D((264, 98), (312, 98)); D((264, 120), (312, 120));
            var fm2 = MathStrokeAnalyzer.DetectTrailingEquals(e.Document.CurrentPage.Strokes);
            var r2x = fm2 is null ? null : MathNoteRecognizer.SolveAsync(fm2).GetAwaiter().GetResult();
            fracLatexOk = r2x is not null && r2x.AnswerLatex == @"\frac{5}{6}" && r2x.EngineName == "Pix2Text-ONNX";
            Console.WriteLine($"  [{(fracLatexOk ? "OK" : "ERR")}] 1/2+1/3= -> expr='{r2x?.Expression}' ansLatex='{r2x?.AnswerLatex}' (expected \\frac{{5}}{{6}})");
        }

        bool radLatexOk = false;
        {
            var e = new InkEngine(); e.SetWidth(4); int id = 1;
            void D(params (double X, double Y)[] pts) => DrawPoly(e, id++, pts);
            D((40, 90), (52, 82), (66, 124), (88, 42), (148, 42));
            D((100, 72), (114, 60), (132, 66), (130, 84), (98, 114), (136, 114));
            D((172, 74), (204, 108)); D((204, 74), (172, 108));
            D((226, 90), (238, 82), (252, 124), (274, 42), (334, 42));
            D((288, 64), (312, 62), (312, 78), (294, 88), (314, 100), (308, 118), (286, 116));
            D((360, 78), (404, 78)); D((360, 100), (404, 100));
            var rm3 = MathStrokeAnalyzer.DetectTrailingEquals(e.Document.CurrentPage.Strokes);
            var r3x = rm3 is null ? null : MathNoteRecognizer.SolveAsync(rm3).GetAwaiter().GetResult();
            radLatexOk = r3x is not null && r3x.AnswerLatex == @"\sqrt{6}" && r3x.EngineName == "Pix2Text-ONNX";
            Console.WriteLine($"  [{(radLatexOk ? "OK" : "ERR")}] √2×√3= -> expr='{r3x?.Expression}' ansLatex='{r3x?.AnswerLatex}' (expected \\sqrt{{6}})");
        }

        Check("stacked fractions, curved √3×√3, and symbolic LaTeX answers (\\frac{5}{6}, \\sqrt{6})",
            sfOk && radCurvedOk && fracLatexOk && radLatexOk);

        // 18. Fine partial-stroke eraser + atomic undo + OverlayWindow touch flags
        var fe = new InkEngine();
        fe.EraserRadius = 16.0;
        fe.PointerDown(1, 0, 60); fe.PointerMove(1, 200, 60); fe.PointerUp(1);
        fe.SetTool(InkTool.Eraser);
        fe.PointerDown(2, 100, 20); fe.PointerMove(2, 100, 100); fe.PointerUp(2);
        bool splitOk = fe.Document.CurrentPage.Strokes.Count == 2;
        bool undoOk = fe.Undo() && fe.Document.CurrentPage.Strokes.Count == 1;
        bool touchFlagsOk =
            !System.Windows.Input.Stylus.GetIsPressAndHoldEnabled(host.Board) &&
            !System.Windows.Input.Stylus.GetIsFlicksEnabled(host.Board) &&
            !System.Windows.Input.Stylus.GetIsPressAndHoldEnabled(host.Dock) &&
            !System.Windows.Input.Stylus.GetIsFlicksEnabled(host.Dock);
        Check("fine partial-stroke eraser splits & undoes cleanly and OverlayWindow disables touch press-hold/flicks",
            splitOk && undoOk && touchFlagsOk);

        // 19. Direct native touch button/slider helpers (bypass fragile WS_EX_NOACTIVATE mouse promotion)
        bool btnTolOk = OverlayWindow.IsWithinTouchTolerance(36, 36, new Point(48, 18)) &&
                        !OverlayWindow.IsWithinTouchTolerance(36, 36, new Point(80, 18));
        var btnMath = (System.Windows.Controls.Button)host.Board.FindName("BtnMath");
        var btnUndo = (System.Windows.Controls.Button)host.Board.FindName("BtnUndo");
        var brightnessSlider = (System.Windows.Controls.Slider)host.ColorPanel.FindName("BrightnessSlider");
        var widthSlider = (System.Windows.Controls.Slider)host.PenDock.FindName("WidthSlider");

        bool mathToggleFired = false;
        btnMath.Click += (_, _) => mathToggleFired = true;
        OverlayWindow.InvokeButtonClick(btnMath);
        // Restore math toggle back to enabled state.
        OverlayWindow.InvokeButtonClick(btnMath);

        double undoBefore = btnUndo.Opacity;
        OverlayWindow.InvokeButtonClick(btnUndo);
        bool opacityPreserved = Math.Abs(btnUndo.Opacity - undoBefore) < 0.01;

        OverlayWindow.UpdateSliderFromPoint(brightnessSlider, new Point(0, 10), widthOverride: 200);
        double b0 = host.ColorPanel.CurrentBrightnessPercent;
        OverlayWindow.UpdateSliderFromPoint(brightnessSlider, new Point(100, 10), widthOverride: 200);
        double b50 = host.ColorPanel.CurrentBrightnessPercent;
        OverlayWindow.UpdateSliderFromPoint(brightnessSlider, new Point(200, 10), widthOverride: 200);
        double b100 = host.ColorPanel.CurrentBrightnessPercent;

        OverlayWindow.UpdateSliderFromPoint(widthSlider, new Point(0, 10), widthOverride: 154);
        double wMin = widthSlider.Value;
        OverlayWindow.UpdateSliderFromPoint(widthSlider, new Point(154, 10), widthOverride: 154);
        double wMax = widthSlider.Value;

        Check("direct native touch button click (24 DIP slip tolerance) and slider drag work accurately",
            btnTolOk && mathToggleFired && opacityPreserved &&
            Math.Abs(b0 - 0) < 0.1 && Math.Abs(b50 - 50) < 0.5 && Math.Abs(b100 - 100) < 0.1 &&
            Math.Abs(wMin - 1) < 0.1 && Math.Abs(wMax - 32) < 0.1);

        // 20. Shape drawing (Arrow 2 strokes atomic undo) + Seewo ColorPanel width sync
        var shEng = new InkEngine();
        shEng.SetShape(InkShapeKind.Arrow);
        shEng.PointerDown(1, 20, 20);
        shEng.PointerMove(1, 160, 80);
        shEng.PointerUp(1);
        bool arrowOk = shEng.Document.CurrentPage.Strokes.Count == 2 && shEng.Undo() && shEng.Document.CurrentPage.Strokes.Count == 0;
        host.ColorPanel.SetWidth(16, emit: true);
        bool widthSyncOk = Math.Abs(host.Engine.Style.Width - 16.0) < 0.1;
        Check("shape drawing commits/undoes atomically and Seewo ColorPanel width syncs to engine",
            arrowOk && widthSyncOk);

        // 21. Synthesized timer WAVs, HH:MM:SS wheel picker, bottom ShapeToolbar, roster import + WinTTS + session reset, and touch flags
        host.RandomPicker.SuppressSpeechForTest = true;
        bool wavOk = TimerSoundSynthesizer.CountdownBeepByteCount > 1000 &&
                     TimerSoundSynthesizer.FinishAlarmByteCount > 10000;
        var shapeBar = (System.Windows.Controls.Border)host.Board.FindName("ShapeToolbar");
        bool shapeBottomOk = shapeBar.VerticalAlignment == VerticalAlignment.Bottom;
        using var ttsProbe = new WinTtsSpeaker();
        bool ttsAvail = ttsProbe.IsAvailable;
        int importedCount = host.RandomPicker.ApplyRoster(
            PPTBoard.Core.Tools.RosterParser.ParseText("张三爸爸\n张三妈妈\n李四家长\n王五的妈妈"), persist: false);
        host.RandomPicker.ResetSessionPool();
        bool rosterOk = ttsAvail && importedCount == 3 && host.RandomPicker.RemainingPoolCount == 3 && host.RandomPicker.IsNameMode;
        bool gadgetTouchOk =
            !System.Windows.Input.Stylus.GetIsPressAndHoldEnabled(host.ToolsMenu) &&
            !System.Windows.Input.Stylus.GetIsPressAndHoldEnabled(host.TimerGadget) &&
            !System.Windows.Input.Stylus.GetIsPressAndHoldEnabled(host.RandomPicker);
        host.TimerGadget.SetCountdownTime(1, 5, 30);
        bool timerWheelOk = host.TimerGadget.RemainingSeconds == 3930;
        Check("synthesized timer WAVs, HH:MM:SS wheel picker, bottom ShapeToolbar, roster import + WinTTS + session reset, and touch flags",
            wavOk && timerWheelOk && shapeBottomOk && rosterOk && gadgetTouchOk);

        // 22. Self-intersecting single stroke must fill solid (FillRule.Nonzero, no white holes at crossings)
        var crossEng = new InkEngine();
        crossEng.SetColor(InkColor.Red);
        crossEng.SetWidth(12);
        // Draw a single continuous figure-8 / X crossing right through (60, 60)
        DrawPoly(crossEng, 1, (20, 20), (100, 100), (100, 20), (20, 100));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 120, 120));
            InkLayer.DrawStroke(dc, crossEng.Document.CurrentPage.Strokes[0]);
        }
        var crossBmp = new RenderTargetBitmap(120, 120, 96, 96, PixelFormats.Pbgra32);
        crossBmp.Render(dv);
        var px = new byte[4];
        crossBmp.CopyPixels(new Int32Rect(60, 60, 1, 1), px, 4, 0); // BGRA at exact crossing center
        bool crossSolidRed = px[2] > 200 && px[1] < 80 && px[0] < 80;
        Check("self-intersecting single stroke fills solid at crossing (no white EvenOdd hole)", crossSolidRed);

        Console.WriteLine($"SELFTEST SUMMARY: {passed} PASS, {failed} FAIL");
        return failed == 0 ? 0 : 1;
    }
}
