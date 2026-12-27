using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PPTBoard.App.Host;
using PPTBoard.Core.Models;
using PPTBoard.Ink;
using PPTBoard.Ink.MathNotes;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Windows.UI.Input.Inking;
using BoardStroke = PPTBoard.Ink.InkStroke;
using WinBitmapDecoder = Windows.Graphics.Imaging.BitmapDecoder;
using WinPoint = Windows.Foundation.Point;
using WpfBitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

namespace PPTBoard.App.Board;

public sealed record MathSolveResult(
    string Expression,
    string FormattedAnswer,
    double Value,
    string EngineName,
    string ExpressionLatex = "",
    string AnswerLatex = "");

public static class MathNoteRecognizer
{
    private static OcrEngine? _ocrEngine;
    private static bool _ocrInitTried;

    public static async Task<MathSolveResult?> SolveAsync(
        TrailingEqualsMatch match,
        IReadOnlyDictionary<string, double>? variables = null,
        CancellationToken ct = default)
    {
        if (match.LhsStrokes.Count == 0)
            return null;

        bool allowLetters = variables is { Count: > 0 };

        // 1) Primary: Dedicated offline Pix2Text MFR INT8 ONNX model (single-encoder, multi-candidate).
        if (OnnxMathFormulaRecognizer.IsAvailable)
        {
            try
            {
                bool hasFrac = MathStrokeAnalyzer.HasFractionBar(match.LhsStrokes);
                bool hasRad = MathStrokeAnalyzer.HasRadicalStroke(match.LhsStrokes);

                bool CanEvaluate(string latex)
                {
                    string ex = MathStrokeAnalyzer.LatexToExpression(latex, allowLetters);
                    return !string.IsNullOrWhiteSpace(ex) && MathEvaluator.TryEvaluate(ex, out _, out _, variables);
                }

                var candidates = await OnnxMathFormulaRecognizer.RecognizeCandidatesAsync(
                    match.LhsStrokes, hasFrac, hasRad, CanEvaluate, ct);

                foreach (var c in candidates)
                {
                    string expr = MathStrokeAnalyzer.LatexToExpression(c.Latex, allowLetters);
                    if (!string.IsNullOrWhiteSpace(expr) &&
                        MathEvaluator.TryEvaluate(expr, out double val, out string formatted, variables))
                    {
                        string exprLatex = MathEvaluator.FormatLatexForDisplay(c.Latex, expr);
                        string ansLatex = MathEvaluator.FormatAnswerLatex(val, expr);
                        AppLog.Info($"math solved: latex='{c.Latex}' disp='{exprLatex}' expr='{expr}' ans='{formatted}' ansLatex='{ansLatex}' lp={c.AvgLogProb:F2} mode={c.Mode} hasFrac={hasFrac} hasRad={hasRad} lhsCount={match.LhsStrokes.Count} ms={c.ElapsedMs} engine=Pix2Text-ONNX");
                        return new MathSolveResult(expr, formatted, val, "Pix2Text-ONNX", exprLatex, ansLatex);
                    }
                    AppLog.Info($"math Pix2Text-ONNX unresolved latex='{c.Latex}' expr='{expr}' lp={c.AvgLogProb:F2} mode={c.Mode} hasFrac={hasFrac} hasRad={hasRad} lhsCount={match.LhsStrokes.Count} ms={c.ElapsedMs}");
                }

                // Recursive fraction split fallback if whole-image decoding failed on a fraction expression.
                if (hasFrac)
                {
                    var nodes = MathStrokeAnalyzer.SegmentIntoNodes(match.LhsStrokes, match.LineHeight);
                    if (nodes.Any(n => n is FractionNode))
                    {
                        var splitRes = await TrySolveByFractionSplitAsync(nodes, allowLetters, variables, ct);
                        if (splitRes is not null)
                            return splitRes;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"math Pix2Text-ONNX error: {ex.GetType().Name}: {ex.Message}");
            }
        }

        ct.ThrowIfCancellationRequested();

        // 2) Fallback: Geometric operator classification + Windows InkRecognizerContainer per symbol cluster.
        try
        {
            var nodes = MathStrokeAnalyzer.SegmentIntoNodes(match.LhsStrokes, match.LineHeight);
            string expr = await AssembleNodesAsync(nodes, allowLetters, ct);
            if (!string.IsNullOrWhiteSpace(expr) &&
                MathEvaluator.TryEvaluate(expr, out double val, out string formatted, variables))
            {
                string exprLatex = MathEvaluator.FormatLatexForDisplay("", expr);
                string ansLatex = MathEvaluator.FormatAnswerLatex(val, expr);
                AppLog.Info($"math solved: expr='{expr}' ans='{formatted}' ansLatex='{ansLatex}' engine=WinInk");
                return new MathSolveResult(expr, formatted, val, "WinInk", exprLatex, ansLatex);
            }
            AppLog.Info($"math WinInk unresolved expr='{expr}'");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"math WinInk error: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }

        ct.ThrowIfCancellationRequested();

        // 3) Fallback: Windows.Media.Ocr (WinOCR) on rendered high-contrast LHS strokes.
        try
        {
            string ocrRaw = await RecognizeWithWinOcrAsync(match.LhsStrokes);
            string normalized = MathStrokeAnalyzer.NormalizeRawOcrExpression(ocrRaw);
            if (!string.IsNullOrWhiteSpace(normalized) &&
                MathEvaluator.TryEvaluate(normalized, out double ocrVal, out string ocrFormatted, variables))
            {
                string exprLatex = MathEvaluator.FormatLatexForDisplay("", normalized);
                string ansLatex = MathEvaluator.FormatAnswerLatex(ocrVal, normalized);
                AppLog.Info($"math solved: expr='{normalized}' ans='{ocrFormatted}' ansLatex='{ansLatex}' engine=WinOCR");
                return new MathSolveResult(normalized, ocrFormatted, ocrVal, "WinOCR", exprLatex, ansLatex);
            }
            if (!string.IsNullOrWhiteSpace(ocrRaw))
                AppLog.Info($"math WinOCR unresolved raw='{ocrRaw}' norm='{normalized}'");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"math WinOCR error: {ex.Message}");
        }

        return null;
    }

    private static async Task<MathSolveResult?> TrySolveByFractionSplitAsync(
        IReadOnlyList<MathSymbolNode> nodes,
        bool allowLetters,
        IReadOnlyDictionary<string, double>? variables,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var node in nodes)
        {
            ct.ThrowIfCancellationRequested();
            if (node is OperatorNode op)
            {
                sb.Append(op.Symbol);
            }
            else if (node is FractionNode frac)
            {
                string num = await RecognizeNodeListWithOnnxAsync(frac.Numerator, allowLetters, ct);
                string den = await RecognizeNodeListWithOnnxAsync(frac.Denominator, allowLetters, ct);
                if (string.IsNullOrWhiteSpace(num) || string.IsNullOrWhiteSpace(den))
                    return null;
                sb.Append("((").Append(num).Append(")/(").Append(den).Append("))");
            }
            else if (node is GlyphNode glyph)
            {
                var sub = await OnnxMathFormulaRecognizer.RecognizeAsync(glyph.Strokes, hasFraction: false, hasRadical: false, ct);
                if (sub is null)
                    return null;
                string piece = MathStrokeAnalyzer.LatexToExpression(sub.Latex, allowLetters);
                if (string.IsNullOrWhiteSpace(piece))
                    return null;
                if (node.IsSuperscript)
                    sb.Append("^(").Append(piece).Append(')');
                else
                    sb.Append(piece);
            }
        }

        string assembled = sb.ToString();
        if (!string.IsNullOrWhiteSpace(assembled) &&
            MathEvaluator.TryEvaluate(assembled, out double val, out string formatted, variables))
        {
            string exprLatex = MathEvaluator.FormatLatexForDisplay("", assembled);
            string ansLatex = MathEvaluator.FormatAnswerLatex(val, assembled);
            AppLog.Info($"math solved: expr='{assembled}' ans='{formatted}' ansLatex='{ansLatex}' engine=Pix2Text-ONNX(split)");
            return new MathSolveResult(assembled, formatted, val, "Pix2Text-ONNX", exprLatex, ansLatex);
        }
        return null;
    }

    private static async Task<string> RecognizeNodeListWithOnnxAsync(
        IReadOnlyList<MathSymbolNode> nodes,
        bool allowLetters,
        CancellationToken ct)
    {
        var strokes = new List<BoardStroke>();
        void Collect(IReadOnlyList<MathSymbolNode> list)
        {
            foreach (var n in list)
            {
                if (n is GlyphNode g) strokes.AddRange(g.Strokes);
                else if (n is FractionNode f) { Collect(f.Numerator); Collect(f.Denominator); }
            }
        }
        Collect(nodes);
        if (strokes.Count == 0)
            return string.Empty;

        var rec = await OnnxMathFormulaRecognizer.RecognizeAsync(strokes, hasFraction: false, hasRadical: false, ct);
        return rec is null ? string.Empty : MathStrokeAnalyzer.LatexToExpression(rec.Latex, allowLetters);
    }

    private static async Task<string> AssembleNodesAsync(
        IReadOnlyList<MathSymbolNode> nodes,
        bool allowLetters,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < nodes.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var node = nodes[i];

            string piece = node switch
            {
                OperatorNode op => op.Symbol,
                FractionNode frac => await AssembleFractionAsync(frac, allowLetters, ct),
                GlyphNode glyph => await RecognizeGlyphAsync(glyph, allowLetters),
                _ => string.Empty
            };

            if (string.IsNullOrEmpty(piece))
                return string.Empty;

            if (node.IsSuperscript)
                sb.Append("^(").Append(piece).Append(')');
            else
                sb.Append(piece);
        }

        return sb.ToString();
    }

    private static async Task<string> AssembleFractionAsync(
        FractionNode frac,
        bool allowLetters,
        CancellationToken ct)
    {
        string num = await AssembleNodesAsync(frac.Numerator, allowLetters, ct);
        string den = await AssembleNodesAsync(frac.Denominator, allowLetters, ct);
        if (string.IsNullOrWhiteSpace(num) || string.IsNullOrWhiteSpace(den))
            return string.Empty;

        return $"(({num})/({den}))";
    }

    private static async Task<string> RecognizeGlyphAsync(GlyphNode glyph, bool allowLetters)
    {
        if (glyph.Strokes.Count == 0)
            return string.Empty;

        // Normalize origin & scale slightly so recognizer sees comfortable ~90px tall glyphs.
        double h = Math.Max(1.0, glyph.Bounds.Height);
        double scale = Math.Clamp(90.0 / h, 0.7, 3.0);
        double ox = glyph.Bounds.X - 20.0;
        double oy = glyph.Bounds.Y - 20.0;

        // Run WinRT InkRecognizerContainer on an MTA threadpool thread to avoid STA reentrancy issues.
        var results = await Task.Run(async () =>
        {
            var container = new InkStrokeContainer();
            var builder = new InkStrokeBuilder();
            foreach (var s in glyph.Strokes)
            {
                if (s.Points.Count == 0)
                    continue;

                var winPts = new List<WinPoint>(s.Points.Count);
                if (s.Points.Count == 1)
                {
                    var p = s.Points[0];
                    winPts.Add(new WinPoint((p.X - ox) * scale, (p.Y - oy) * scale));
                    winPts.Add(new WinPoint((p.X - ox) * scale + 1.0, (p.Y - oy) * scale + 1.0));
                }
                else
                {
                    foreach (var p in s.Points)
                        winPts.Add(new WinPoint((p.X - ox) * scale, (p.Y - oy) * scale));
                }

                container.AddStroke(builder.CreateStroke(winPts));
            }
            var recLocal = new InkRecognizerContainer();
            return await recLocal.RecognizeAsync(container, InkRecognitionTarget.All).AsTask();
        }).ConfigureAwait(false);
        if (results is null || results.Count == 0)
            return string.Empty;

        var candidates = new List<string>();
        foreach (var r in results)
        {
            foreach (var c in r.GetTextCandidates())
            {
                if (!string.IsNullOrWhiteSpace(c))
                    candidates.Add(c);
            }
        }

        string? picked = MathStrokeAnalyzer.PickBestMathToken(candidates, allowLetters);
        if (picked is not null)
            return picked;

        // If a single cluster had multiple digits touching, try splitting candidates character-by-character.
        foreach (var cand in candidates)
        {
            string norm = MathStrokeAnalyzer.NormalizeRawOcrExpression(cand);
            if (norm.Length > 0 && norm.All(ch => char.IsDigit(ch) || ch is '.' or '(' or ')'))
                return norm;
        }

        return string.Empty;
    }

    private static async Task<string> RecognizeWithWinOcrAsync(IReadOnlyList<BoardStroke> strokes)
    {
        var engine = EnsureOcrEngine();
        if (engine is null || strokes.Count == 0)
            return string.Empty;

        var bounds = strokes[0].Bounds;
        for (int i = 1; i < strokes.Count; i++)
            bounds = RectD.Union(bounds, strokes[i].Bounds);

        const double pad = 28.0;
        const double scale = 2.0;
        int bmpW = Math.Clamp((int)Math.Ceiling((bounds.Width + pad * 2.0) * scale), 64, 2400);
        int bmpH = Math.Clamp((int)Math.Ceiling((bounds.Height + pad * 2.0) * scale), 64, 1000);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, bmpW, bmpH));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.PushTransform(new TranslateTransform(-bounds.X + pad, -bounds.Y + pad));
            var black = new SolidColorBrush(Colors.Black);
            black.Freeze();
            foreach (var s in strokes)
            {
                var outline = SeewoStrokeGeometry.BuildOutline(s);
                if (outline.Count < 3)
                {
                    var p = s.Points[0];
                    dc.DrawEllipse(black, null, new Point(p.X, p.Y), 3.0, 3.0);
                    continue;
                }
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new Point(outline[0].X, outline[0].Y), true, true);
                    var rest = new Point[outline.Count - 1];
                    for (int k = 1; k < outline.Count; k++)
                        rest[k - 1] = new Point(outline[k].X, outline[k].Y);
                    ctx.PolyLineTo(rest, false, false);
                }
                geo.Freeze();
                dc.DrawGeometry(black, null, geo);
            }
            dc.Pop();
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(bmpW, bmpH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(WpfBitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        enc.Save(ms);
        byte[] bytes = ms.ToArray();

        using var ras = new InMemoryRandomAccessStream();
        using (var dw = new DataWriter(ras))
        {
            dw.WriteBytes(bytes);
            await dw.StoreAsync();
            await dw.FlushAsync();
            dw.DetachStream();
        }
        ras.Seek(0);

        var decoder = await WinBitmapDecoder.CreateAsync(ras);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync();
        var result = await engine.RecognizeAsync(softwareBitmap);
        return result?.Text ?? string.Empty;
    }

    private static OcrEngine? EnsureOcrEngine()
    {
        if (_ocrInitTried)
            return _ocrEngine;
        _ocrInitTried = true;
        try
        {
            _ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"OcrEngine unavailable: {ex.Message}");
        }
        return _ocrEngine;
    }
}
