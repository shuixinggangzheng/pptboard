using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PPTBoard.App.Host;
using PPTBoard.Ink;

namespace PPTBoard.App.Board;

public sealed record OnnxMathDecodeResult(
    string Latex,
    double AvgLogProb,
    string Mode,
    long ElapsedMs);

public static class OnnxMathFormulaRecognizer
{
    private const int CanvasSize = 384;
    private const int OuterMargin = 14;
    private const int DecoderStartTokenId = 2;
    private const int EosTokenId = 2;
    private const int MaxDecodeSteps = 44;

    private static readonly object InitLock = new();
    private static readonly SemaphoreSlim InferenceGate = new(1, 1);

    private static bool _initAttempted;
    private static bool _available;
    private static InferenceSession? _encoder;
    private static InferenceSession? _decoder;
    private static Dictionary<int, string> _vocab = [];

    private static HashSet<int> _startSimpleIds = [];
    private static HashSet<int> _startComplexIds = [];
    private static HashSet<int> _afterValueIds = [];
    private static HashSet<int> _digitOnlyIds = [];
    private static HashSet<int> _afterCaretIds = [];
    private static HashSet<int> _backslashIds = [];
    private static HashSet<int> _binaryCmdIds = [];
    private static HashSet<int> _fracCmdIds = [];
    private static HashSet<int> _sqrtCmdIds = [];
    private static HashSet<int> _allStartCmdIds = [];
    private static HashSet<int> _opTokenIds = [];
    private static HashSet<int> _dotTokenIds = [];
    private static HashSet<int> _caretTokenIds = [];
    private static HashSet<int> _lBraceTokenIds = [];
    private static HashSet<int> _rBraceTokenIds = [];
    private static HashSet<int> _lParenTokenIds = [];
    private static HashSet<int> _rParenTokenIds = [];

    public static bool IsAvailable
    {
        get
        {
            EnsureInitialized();
            return _available;
        }
    }

    public static void WarmUp()
    {
        if (_initAttempted)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                EnsureInitialized();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Pix2Text-ONNX warmup failed: {ex.Message}");
            }
        });
    }

    public static async Task<OnnxMathDecodeResult?> RecognizeAsync(
        IReadOnlyList<InkStroke> strokes,
        bool hasFraction = false,
        bool hasRadical = false,
        CancellationToken ct = default)
    {
        if (strokes.Count == 0)
            return null;

        var list = await RecognizeCandidatesAsync(
            strokes, hasFraction, hasRadical,
            candidateValidator: null,
            ct).ConfigureAwait(false);
        return list.Count > 0 ? list[0] : null;
    }

    public static async Task<IReadOnlyList<OnnxMathDecodeResult>> RecognizeCandidatesAsync(
        IReadOnlyList<InkStroke> strokes,
        bool hasFraction,
        bool hasRadical,
        Func<string, bool>? candidateValidator,
        CancellationToken ct = default)
    {
        if (strokes.Count == 0)
            return [];

        return await Task.Run(async () =>
        {
            if (!EnsureInitialized() || _encoder is null || _decoder is null)
                return (IReadOnlyList<OnnxMathDecodeResult>)[];

            bool isComplexHint = hasFraction || hasRadical;
            var tensor = RenderStrokesToTensor(strokes, isComplexHint);
            if (tensor is null)
                return [];

            await InferenceGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                return RunMultiDecodeLocked(tensor, hasFraction, hasRadical, candidateValidator, ct);
            }
            finally
            {
                InferenceGate.Release();
            }
        }, ct).ConfigureAwait(false);
    }

    public static DenseTensor<float>? RenderStrokesToTensor(IReadOnlyList<InkStroke> strokes, bool hasFractionOrRadical = false)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        int totalPts = 0;

        for (int i = 0; i < strokes.Count; i++)
        {
            var pts = strokes[i].Points;
            for (int j = 0; j < pts.Count; j++)
            {
                var p = pts[j];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
                totalPts++;
            }
        }

        if (totalPts == 0)
            return null;

        double boxW = Math.Max(1.0, maxX - minX);
        double boxH = Math.Max(1.0, maxY - minY);
        double pad = Math.Max(20.0, Math.Max(boxW, boxH) * 0.14);

        double srcX0 = minX - pad;
        double srcY0 = minY - pad;
        double srcW = boxW + pad * 2.0;
        double srcH = boxH + pad * 2.0;

        double inner = CanvasSize - OuterMargin * 2.0;
        double scale = Math.Min(inner / srcW, inner / srcH);
        double drawW = srcW * scale;
        double drawH = srcH * scale;
        double offsetX = (CanvasSize - drawW) * 0.5;
        double offsetY = (CanvasSize - drawH) * 0.5;

        double scaledBoxH = boxH * scale;
        double radius = hasFractionOrRadical
            ? Math.Clamp(scaledBoxH * 0.016, 1.6, 3.0)
            : Math.Clamp(scaledBoxH * 0.024, 1.8, 3.6);

        byte[] buf = new byte[CanvasSize * CanvasSize];
        Array.Fill(buf, (byte)255);

        for (int i = 0; i < strokes.Count; i++)
        {
            var pts = strokes[i].Points;
            if (pts.Count == 0)
                continue;

            if (pts.Count == 1)
            {
                double cx = (pts[0].X - srcX0) * scale + offsetX;
                double cy = (pts[0].Y - srcY0) * scale + offsetY;
                RasterizeCapsule(buf, cx, cy, cx, cy, radius);
                continue;
            }

            for (int j = 1; j < pts.Count; j++)
            {
                double x0 = (pts[j - 1].X - srcX0) * scale + offsetX;
                double y0 = (pts[j - 1].Y - srcY0) * scale + offsetY;
                double x1 = (pts[j].X - srcX0) * scale + offsetX;
                double y1 = (pts[j].Y - srcY0) * scale + offsetY;
                RasterizeCapsule(buf, x0, y0, x1, y1, radius);
            }
        }

        var tensor = new DenseTensor<float>([1, 3, CanvasSize, CanvasSize]);
        for (int y = 0; y < CanvasSize; y++)
        {
            int rowOff = y * CanvasSize;
            for (int x = 0; x < CanvasSize; x++)
            {
                float v = (buf[rowOff + x] / 255f - 0.5f) / 0.5f;
                tensor[0, 0, y, x] = v;
                tensor[0, 1, y, x] = v;
                tensor[0, 2, y, x] = v;
            }
        }

        return tensor;
    }

    private static IReadOnlyList<OnnxMathDecodeResult> RunMultiDecodeLocked(
        DenseTensor<float> img,
        bool hasFraction,
        bool hasRadical,
        Func<string, bool>? isValid,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        using var encOut = _encoder!.Run([NamedOnnxValue.CreateFromTensor("pixel_values", img)]);
        var hidden = encOut.First().AsTensor<float>();
        var hiddenDense = new DenseTensor<float>(hidden.ToArray(), hidden.Dimensions.ToArray());

        bool Valid(string latex) => isValid is null || (!string.IsNullOrWhiteSpace(latex) && isValid(latex));

        OnnxMathDecodeResult Wrap(string latex, double lp, string mode) =>
            new(latex, lp, mode, sw.ElapsedMilliseconds);

        if (hasFraction || hasRadical)
        {
            // Strictly separate allowFrac and allowSqrt so e.g. √3×√3 cannot hallucinate \frac inside \sqrt{}.
            string hintMode = (hasFraction && hasRadical) ? "frac+sqrt" : hasFraction ? "frac" : "sqrt";
            string hintLatex = DecodeWithGrammar(hiddenDense, allowFrac: hasFraction, allowSqrt: hasRadical, out double hintLp, ct);
            var hintRes = Wrap(hintLatex, hintLp, hintMode);
            bool hintOk = Valid(hintLatex);

            if (hintOk && hintLp > -0.80)
                return [hintRes];

            var candidates = new List<OnnxMathDecodeResult> { hintRes };

            OnnxMathDecodeResult? bestValid = hintOk ? hintRes : null;
            void Consider(OnnxMathDecodeResult cand)
            {
                candidates.Add(cand);
                if (!Valid(cand.Latex))
                    return;
                if (bestValid is null || cand.AvgLogProb > bestValid.AvgLogProb + 0.15)
                    bestValid = cand;
            }

            if (!(hasFraction && hasRadical))
            {
                string bothLatex = DecodeWithGrammar(hiddenDense, allowFrac: true, allowSqrt: true, out double bothLp, ct);
                Consider(Wrap(bothLatex, bothLp, "complex"));
            }

            string rawLatex = DecodeUnconstrained(hiddenDense, out double rawLp, ct);
            Consider(Wrap(rawLatex, rawLp, "raw"));

            string plainLatex = DecodeWithGrammar(hiddenDense, allowFrac: false, allowSqrt: false, out double plainLp, ct);
            Consider(Wrap(plainLatex, plainLp, "plain"));

            if (bestValid is not null)
            {
                candidates.Remove(bestValid);
                candidates.Insert(0, bestValid);
            }
            return candidates;
        }
        else
        {
            string plainLatex = DecodeWithGrammar(hiddenDense, allowFrac: false, allowSqrt: false, out double plainLp, ct);
            var plainRes = Wrap(plainLatex, plainLp, "plain");
            bool plainOk = Valid(plainLatex);

            if (plainOk && plainLp > -0.45)
                return [plainRes];

            string complexLatex = DecodeWithGrammar(hiddenDense, allowFrac: true, allowSqrt: true, out double complexLp, ct);
            var complexRes = Wrap(complexLatex, complexLp, "complex");
            bool complexOk = Valid(complexLatex);

            string rawLatex = DecodeUnconstrained(hiddenDense, out double rawLp, ct);
            var rawRes = Wrap(rawLatex, rawLp, "raw");
            bool rawOk = Valid(rawLatex);

            if (complexOk && complexLp > -0.65 && (!plainOk || complexLp > plainLp + 0.35))
                return [complexRes, plainRes, rawRes];

            if (rawOk && rawLp > -0.25 && (!plainOk || rawLp > plainLp + 0.35))
                return [rawRes, plainRes, complexRes];

            if (plainOk)
                return [plainRes, complexRes, rawRes];
            if (complexOk)
                return [complexRes, plainRes, rawRes];
            if (rawOk)
                return [rawRes, plainRes, complexRes];
            return [plainRes, complexRes, rawRes];
        }
    }

    private static string DecodeWithGrammar(
        DenseTensor<float> hiddenDense,
        bool allowFrac,
        bool allowSqrt,
        out double avgLogProb,
        CancellationToken ct)
    {
        var startCmds = new HashSet<int>();
        if (allowFrac) foreach (int id in _fracCmdIds) startCmds.Add(id);
        if (allowSqrt) foreach (int id in _sqrtCmdIds) startCmds.Add(id);
        bool allowStartBackslash = startCmds.Count > 0;

        var ids = new List<long> { DecoderStartTokenId };
        // Stack of open brace kinds: 0=exp/sqrt/normal, 1=frac_num (expects '{' after '}'), 2=frac_den
        var braceStack = new Stack<int>();
        int openParens = 0;
        int pendingBraceKind = -1;
        int fracSqrtDepth = 0;
        bool expectingStartCmd = false;
        double sumLogProb = 0.0;
        int count = 0;

        for (int step = 0; step < MaxDecodeSteps; step++)
        {
            ct.ThrowIfCancellationRequested();

            var inputIds = new DenseTensor<long>(ids.ToArray(), [1, ids.Count]);
            using var decOut = _decoder!.Run([
                NamedOnnxValue.CreateFromTensor("input_ids", inputIds),
                NamedOnnxValue.CreateFromTensor("encoder_hidden_states", hiddenDense)
            ]);
            var logits = decOut.First().AsTensor<float>();
            int lastPos = logits.Dimensions[1] - 1;
            int vocabSize = logits.Dimensions[2];

            int prevId = (int)ids[^1];
            HashSet<int> allowed;
            if (pendingBraceKind >= 0)
            {
                allowed = _lBraceTokenIds;
            }
            else if (step == 0 ||
                     _lBraceTokenIds.Contains(prevId) ||
                     _lParenTokenIds.Contains(prevId) ||
                     _opTokenIds.Contains(prevId) ||
                     _binaryCmdIds.Contains(prevId))
            {
                allowed = (allowStartBackslash && fracSqrtDepth < 2) ? _startComplexIds : _startSimpleIds;
                expectingStartCmd = true;
            }
            else if (_backslashIds.Contains(prevId))
            {
                allowed = expectingStartCmd ? startCmds : _binaryCmdIds;
            }
            else if (_dotTokenIds.Contains(prevId))
            {
                allowed = _digitOnlyIds;
            }
            else if (_caretTokenIds.Contains(prevId))
            {
                allowed = _afterCaretIds;
            }
            else
            {
                allowed = _afterValueIds;
                expectingStartCmd = false;
            }

            // Full-vocab log-softmax denominator so avgLogProb reflects true model confidence.
            float maxAll = float.NegativeInfinity;
            for (int v = 0; v < vocabSize; v++)
            {
                float lv = logits[0, lastPos, v];
                if (lv > maxAll) maxAll = lv;
            }
            double sumExp = 0.0;
            for (int v = 0; v < vocabSize; v++)
                sumExp += Math.Exp(logits[0, lastPos, v] - maxAll);
            double logZ = maxAll + Math.Log(sumExp);

            int best = EosTokenId;
            float bestVal = float.NegativeInfinity;
            foreach (int v in allowed)
            {
                if (v == EosTokenId && (braceStack.Count > 0 || openParens > 0 || pendingBraceKind >= 0))
                    continue;
                if (_rBraceTokenIds.Contains(v) && braceStack.Count == 0)
                    continue;
                if (_rParenTokenIds.Contains(v) && openParens == 0)
                    continue;
                if (_caretTokenIds.Contains(v) && braceStack.Count >= 2)
                    continue;
                if (expectingStartCmd && _backslashIds.Contains(v) && (!allowStartBackslash || fracSqrtDepth >= 2))
                    continue;

                float val = logits[0, lastPos, v];
                if (val > bestVal)
                {
                    bestVal = val;
                    best = v;
                }
            }

            if (best == EosTokenId || bestVal == float.NegativeInfinity)
                break;

            sumLogProb += (bestVal - logZ);
            count++;
            ids.Add(best);

            if (_fracCmdIds.Contains(best))
            {
                pendingBraceKind = 1;
                fracSqrtDepth++;
            }
            else if (_sqrtCmdIds.Contains(best))
            {
                pendingBraceKind = 0;
                fracSqrtDepth++;
            }
            else if (_lBraceTokenIds.Contains(best))
            {
                int kind = pendingBraceKind >= 0 ? pendingBraceKind : 0;
                pendingBraceKind = -1;
                braceStack.Push(kind);
            }
            else if (_rBraceTokenIds.Contains(best) && braceStack.Count > 0)
            {
                int kind = braceStack.Pop();
                if (kind == 1)
                    pendingBraceKind = 2; // After \frac{num}, MUST emit '{' for denominator.
                else if (kind == 2)
                    fracSqrtDepth = Math.Max(0, fracSqrtDepth - 1);
                else if (kind == 0 && fracSqrtDepth > 0 && !braceStack.Contains(1))
                    fracSqrtDepth = Math.Max(0, fracSqrtDepth - 1);
            }
            else if (_lParenTokenIds.Contains(best))
            {
                openParens++;
            }
            else if (_rParenTokenIds.Contains(best))
            {
                openParens = Math.Max(0, openParens - 1);
            }
        }

        avgLogProb = count > 0 ? sumLogProb / count : -99.0;
        return TokensToString(ids);
    }

    private static string DecodeUnconstrained(
        DenseTensor<float> hiddenDense,
        out double avgLogProb,
        CancellationToken ct)
    {
        var ids = new List<long> { DecoderStartTokenId };
        double sumLogProb = 0.0;
        int count = 0;

        for (int step = 0; step < MaxDecodeSteps; step++)
        {
            ct.ThrowIfCancellationRequested();

            var inputIds = new DenseTensor<long>(ids.ToArray(), [1, ids.Count]);
            using var decOut = _decoder!.Run([
                NamedOnnxValue.CreateFromTensor("input_ids", inputIds),
                NamedOnnxValue.CreateFromTensor("encoder_hidden_states", hiddenDense)
            ]);
            var logits = decOut.First().AsTensor<float>();
            int lastPos = logits.Dimensions[1] - 1;
            int vocabSize = logits.Dimensions[2];

            int best = EosTokenId;
            float bestVal = float.NegativeInfinity;
            for (int v = 0; v < vocabSize; v++)
            {
                if (step == 0 && v == EosTokenId) continue;
                float lv = logits[0, lastPos, v];
                if (lv > bestVal)
                {
                    bestVal = lv;
                    best = v;
                }
            }

            if (best == EosTokenId || bestVal == float.NegativeInfinity)
                break;

            double sumExp = 0.0;
            for (int v = 0; v < vocabSize; v++)
                sumExp += Math.Exp(logits[0, lastPos, v] - bestVal);
            double logZ = bestVal + Math.Log(sumExp);

            sumLogProb += (bestVal - logZ);
            count++;
            ids.Add(best);
        }

        avgLogProb = count > 0 ? sumLogProb / count : -99.0;
        return TokensToString(ids);
    }

    private static string TokensToString(List<long> ids)
    {
        var sb = new StringBuilder();
        for (int i = 1; i < ids.Count; i++)
        {
            if (_vocab.TryGetValue((int)ids[i], out string? tok))
                sb.Append(tok.Replace("\u0120", " "));
        }
        return sb.ToString().Trim();
    }

    private static void RasterizeCapsule(byte[] buf, double x0, double y0, double x1, double y1, double radius)
    {
        double reach = radius + 0.75;
        int minPx = Math.Max(0, (int)Math.Floor(Math.Min(x0, x1) - reach));
        int maxPx = Math.Min(CanvasSize - 1, (int)Math.Ceiling(Math.Max(x0, x1) + reach));
        int minPy = Math.Max(0, (int)Math.Floor(Math.Min(y0, y1) - reach));
        int maxPy = Math.Min(CanvasSize - 1, (int)Math.Ceiling(Math.Max(y0, y1) + reach));

        double dx = x1 - x0;
        double dy = y1 - y0;
        double lenSq = dx * dx + dy * dy;
        double innerEdge = radius - 0.5;
        double outerEdge = radius + 0.5;

        for (int py = minPy; py <= maxPy; py++)
        {
            int rowOff = py * CanvasSize;
            double cy = py + 0.5;
            for (int px = minPx; px <= maxPx; px++)
            {
                double cx = px + 0.5;
                double dist;
                if (lenSq < 1e-6)
                {
                    double ex = cx - x0;
                    double ey = cy - y0;
                    dist = Math.Sqrt(ex * ex + ey * ey);
                }
                else
                {
                    double t = ((cx - x0) * dx + (cy - y0) * dy) / lenSq;
                    t = Math.Clamp(t, 0.0, 1.0);
                    double projX = x0 + t * dx;
                    double projY = y0 + t * dy;
                    double ex = cx - projX;
                    double ey = cy - projY;
                    dist = Math.Sqrt(ex * ex + ey * ey);
                }

                if (dist > outerEdge)
                    continue;

                byte gray = dist <= innerEdge
                    ? (byte)0
                    : (byte)Math.Clamp((int)Math.Round((dist - innerEdge) * 255.0), 0, 255);

                int idx = rowOff + px;
                if (gray < buf[idx])
                    buf[idx] = gray;
            }
        }
    }

    private static bool EnsureInitialized()
    {
        if (_initAttempted)
            return _available;

        lock (InitLock)
        {
            if (_initAttempted)
                return _available;
            _initAttempted = true;

            try
            {
                string modelDir = Path.Combine(AppContext.BaseDirectory, "Assets", "MathOcr");
                string encPath = Path.Combine(modelDir, "encoder_model_quantized.onnx");
                string decPath = Path.Combine(modelDir, "decoder_model_quantized.onnx");
                string tokPath = Path.Combine(modelDir, "tokenizer.json");

                if (!File.Exists(encPath) || !File.Exists(decPath) || !File.Exists(tokPath))
                {
                    AppLog.Warn($"Pix2Text-ONNX assets missing under {modelDir}");
                    return false;
                }

                var sw = Stopwatch.StartNew();
                using var doc = JsonDocument.Parse(File.ReadAllText(tokPath, Encoding.UTF8));
                var vocab = new Dictionary<int, string>();
                foreach (var prop in doc.RootElement.GetProperty("model").GetProperty("vocab").EnumerateObject())
                    vocab[prop.Value.GetInt32()] = prop.Name;
                _vocab = vocab;

                BuildGrammarTokenSets(vocab);

                var opts = new SessionOptions
                {
                    GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                    IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
                    InterOpNumThreads = 1
                };
                _encoder = new InferenceSession(encPath, opts);
                _decoder = new InferenceSession(decPath, opts);
                sw.Stop();

                _available = true;
                AppLog.Info($"Pix2Text-ONNX initialized in {sw.ElapsedMilliseconds}ms from {modelDir}");
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Pix2Text-ONNX init failed: {ex.GetType().Name}: {ex.Message}");
                _encoder?.Dispose();
                _decoder?.Dispose();
                _encoder = null;
                _decoder = null;
                _available = false;
                return false;
            }
        }
    }

    private static void BuildGrammarTokenSets(Dictionary<int, string> vocab)
    {
        HashSet<int> PickIds(HashSet<string> names, bool noSpacePrefix = false)
        {
            var set = new HashSet<int>();
            foreach (var kv in vocab)
            {
                if (noSpacePrefix && kv.Value.StartsWith('\u0120'))
                    continue;
                string clean = kv.Value.Replace("\u0120", "").Trim();
                if (names.Contains(clean))
                    set.Add(kv.Key);
            }
            return set;
        }

        _startSimpleIds = PickIds(["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "(", "-"]);
        _startComplexIds = PickIds(["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "(", "-", "\\"]);

        _afterValueIds = PickIds(["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "+", "-", "*", "/", ")", "}", "%", "\\", "x", "X", "^"]);
        _afterValueIds.Add(EosTokenId);

        _digitOnlyIds = PickIds(["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"]);
        _afterCaretIds = PickIds(["{", "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "-"]);

        _backslashIds = PickIds(["\\"]);
        _binaryCmdIds = PickIds(["times", "div", "cdot"], noSpacePrefix: true);
        _fracCmdIds = PickIds(["frac"], noSpacePrefix: true);
        _sqrtCmdIds = PickIds(["sqrt"], noSpacePrefix: true);
        _allStartCmdIds = PickIds(["frac", "sqrt"], noSpacePrefix: true);

        _opTokenIds = PickIds(["+", "-", "*", "/", "x", "X"]);
        _dotTokenIds = PickIds(["."]);
        _caretTokenIds = PickIds(["^"]);
        _lBraceTokenIds = PickIds(["{"]);
        _rBraceTokenIds = PickIds(["}"]);
        _lParenTokenIds = PickIds(["("]);
        _rParenTokenIds = PickIds([")"]);
    }
}
