using System.Diagnostics;
using PPTBoard.Core.Models;

namespace PPTBoard.Ink;

public sealed class InkEngine
{
    private sealed class FineEraseSession(Dictionary<long, int> initialIndices)
    {
        public Dictionary<long, int> InitialIndices { get; } = initialIndices;
        public List<(int Index, InkStroke Stroke)> RemovedOriginals { get; } = [];
        public List<InkStroke> CreatedFragments { get; } = [];
        public HashSet<long> CreatedFragmentIds { get; } = [];
        public List<MathNotes.MathAnnotation> RemovedLatexAnnotations { get; } = [];

        public bool HasChanges => RemovedOriginals.Count > 0 || RemovedLatexAnnotations.Count > 0;
    }

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<int, InkStroke> _activeStrokes = [];
    private readonly Dictionary<int, ActiveShapePreview> _activeShapes = [];
    private readonly Dictionary<int, (double X, double Y)> _activeErasePos = [];
    private readonly Dictionary<int, FineEraseSession> _activeFineErases = [];
    private long _nextStrokeId = 1;

    public InkDocument Document { get; } = new();
    public PenStyle Style { get; private set; } = PenStyle.Default;
    public InkTool Tool { get; private set; } = InkTool.Pen;
    public InkShapeKind ActiveShape { get; private set; } = InkShapeKind.None;
    public double EraserRadius { get; set; } = 16.0;

    public IReadOnlyCollection<InkStroke> ActiveStrokes => _activeStrokes.Values;
    public IReadOnlyCollection<ActiveShapePreview> ActiveShapes => _activeShapes.Values;
    public IReadOnlyCollection<(double X, double Y)> ActiveEraserPositions => _activeErasePos.Values;
    public bool HasActivePointers => _activeStrokes.Count > 0 || _activeShapes.Count > 0 || _activeFineErases.Count > 0;

    public event Action? Changed;

    public void SetTool(InkTool tool)
    {
        if (Tool == tool && (tool != InkTool.Eraser || ActiveShape == InkShapeKind.None))
            return;

        CancelAllActive();
        Tool = tool;
        if (tool == InkTool.Eraser)
            ActiveShape = InkShapeKind.None;
        Changed?.Invoke();
    }

    public void SetShape(InkShapeKind shape)
    {
        if (ActiveShape == shape && (shape == InkShapeKind.None || Tool == InkTool.Pen))
            return;

        CancelAllActive();
        ActiveShape = shape;
        if (shape != InkShapeKind.None)
            Tool = InkTool.Pen;
        Changed?.Invoke();
    }

    public void SetColor(InkColor color)
    {
        Style = Style.WithColor(color);
        Changed?.Invoke();
    }

    public void SetWidth(double width)
    {
        Style = Style.WithWidth(width);
        Changed?.Invoke();
    }

    public void PointerDown(int pointerId, double x, double y, float pressure = 0.5f, double? timeMs = null)
    {
        if (Tool == InkTool.Eraser)
        {
            var initialIndices = new Dictionary<long, int>(Document.CurrentPage.Strokes.Count);
            for (int i = 0; i < Document.CurrentPage.Strokes.Count; i++)
                initialIndices[Document.CurrentPage.Strokes[i].Id] = i;

            var session = new FineEraseSession(initialIndices);
            _activeFineErases[pointerId] = session;
            _activeErasePos[pointerId] = (x, y);
            EraseCapsule(session, x, y, x, y);
            Changed?.Invoke();
            return;
        }

        if (Tool == InkTool.Pen && ActiveShape != InkShapeKind.None)
        {
            _activeShapes[pointerId] = new ActiveShapePreview(ActiveShape, Style, x, y, x, y);
            Changed?.Invoke();
            return;
        }

        double t = timeMs ?? _clock.Elapsed.TotalMilliseconds;
        var stroke = new InkStroke(_nextStrokeId++, Style);
        stroke.AddPoint(x, y, pressure, t);
        _activeStrokes[pointerId] = stroke;
        Changed?.Invoke();
    }

    public void PointerMove(int pointerId, double x, double y, float pressure = 0.5f, double? timeMs = null)
    {
        if (_activeShapes.TryGetValue(pointerId, out var shape))
        {
            _activeShapes[pointerId] = shape with { EndX = x, EndY = y };
            Changed?.Invoke();
            return;
        }

        if (_activeStrokes.TryGetValue(pointerId, out var stroke))
        {
            if (Tool == InkTool.Pen && ActiveShape != InkShapeKind.None)
        {
            _activeShapes[pointerId] = new ActiveShapePreview(ActiveShape, Style, x, y, x, y);
            Changed?.Invoke();
            return;
        }

        double t = timeMs ?? _clock.Elapsed.TotalMilliseconds;
            int before = stroke.Points.Count;
            stroke.AddPoint(x, y, pressure, t);
            if (stroke.Points.Count != before)
                Changed?.Invoke();
            return;
        }

        if (_activeFineErases.TryGetValue(pointerId, out var session))
        {
            (double X, double Y) prev = _activeErasePos.TryGetValue(pointerId, out var p) ? p : (x, y);
            _activeErasePos[pointerId] = (x, y);
            EraseCapsule(session, prev.X, prev.Y, x, y);
            Changed?.Invoke();
        }
    }

    public void PointerUp(int pointerId)
    {
        if (_activeShapes.Remove(pointerId, out var shape))
        {
            double dx = shape.EndX - shape.StartX;
            double dy = shape.EndY - shape.StartY;
            if (Math.Sqrt(dx * dx + dy * dy) >= 6.0)
            {
                var polylines = ShapeStrokeBuilder.BuildPolylines(
                    shape.Kind, shape.StartX, shape.StartY, shape.EndX, shape.EndY);
                var created = new List<InkStroke>(polylines.Count);
                foreach (var poly in polylines)
                {
                    if (poly.Count >= 2)
                    {
                        var st = InkStroke.CreateFromRawPoints(_nextStrokeId++, shape.Style, poly);
                        Document.CurrentPage.Strokes.Add(st);
                        created.Add(st);
                    }
                }
                if (created.Count > 0)
                    Document.CurrentPage.PushUndo(new AddStrokesAction(created));
            }
            Changed?.Invoke();
            return;
        }

        if (_activeStrokes.Remove(pointerId, out var stroke))
        {
            if (stroke.Points.Count > 0)
                Document.CurrentPage.AddStroke(stroke);
            Changed?.Invoke();
            return;
        }

        if (_activeFineErases.Remove(pointerId, out var session))
        {
            _activeErasePos.Remove(pointerId);
            if (session.HasChanges)
            {
                Document.CurrentPage.PushUndo(new FineEraseAction(
                    session.RemovedOriginals,
                    session.CreatedFragments,
                    session.RemovedLatexAnnotations));
            }
            Changed?.Invoke();
        }
    }

    public void PointerCancel(int pointerId)
    {
        if (_activeShapes.Remove(pointerId))
        {
            Changed?.Invoke();
            return;
        }

        if (_activeStrokes.Remove(pointerId))
        {
            Changed?.Invoke();
            return;
        }

        if (_activeFineErases.Remove(pointerId, out var session))
        {
            _activeErasePos.Remove(pointerId);
            if (session.HasChanges)
            {
                Document.CurrentPage.PushUndo(new FineEraseAction(
                    session.RemovedOriginals,
                    session.CreatedFragments,
                    session.RemovedLatexAnnotations));
            }
            Changed?.Invoke();
        }
    }

    public void CancelAllActive()
    {
        bool hadAny = _activeStrokes.Count > 0 || _activeShapes.Count > 0 || _activeFineErases.Count > 0;
        _activeStrokes.Clear();
        _activeShapes.Clear();
        foreach (var (_, session) in _activeFineErases)
        {
            if (session.HasChanges)
            {
                Document.CurrentPage.PushUndo(new FineEraseAction(
                    session.RemovedOriginals,
                    session.CreatedFragments,
                    session.RemovedLatexAnnotations));
            }
        }
        _activeFineErases.Clear();
        _activeErasePos.Clear();
        if (hadAny)
            Changed?.Invoke();
    }

    public bool Undo()
    {
        CancelAllActive();
        bool ok = Document.CurrentPage.Undo();
        if (ok)
            Changed?.Invoke();
        return ok;
    }

    public void ClearCurrentPage()
    {
        CancelAllActive();
        Document.CurrentPage.Clear();
        Changed?.Invoke();
    }

    public void ResetAll()
    {
        _activeStrokes.Clear();
        _activeShapes.Clear();
        _activeFineErases.Clear();
        _activeErasePos.Clear();
        ActiveShape = InkShapeKind.None;
        Document.ResetAll();
        Changed?.Invoke();
    }

    public InkPage AddPage()
    {
        CancelAllActive();
        var page = Document.AddPage();
        Changed?.Invoke();
        return page;
    }

    public bool SelectPage(int index)
    {
        CancelAllActive();
        bool ok = Document.SelectPage(index);
        if (ok)
            Changed?.Invoke();
        return ok;
    }

    public bool DeletePage(int index)
    {
        CancelAllActive();
        bool ok = Document.DeletePage(index);
        if (ok)
            Changed?.Invoke();
        return ok;
    }

    public void UpsertMathAnnotation(MathNotes.MathAnnotation annotation)
    {
        var list = Document.CurrentPage.MathAnnotations;
        list.RemoveAll(a => a.Id == annotation.Id || a.EqualsBounds.Intersects(annotation.EqualsBounds));
        list.Add(annotation);
        Changed?.Invoke();
    }

    public bool CommitMathAnnotation(string id)
    {
        var a = Document.CurrentPage.MathAnnotations.FirstOrDefault(x => x.Id == id);
        if (a is null)
            return false;
        a.IsCommitted = true;
        Changed?.Invoke();
        return true;
    }

    public bool DismissMathAnnotation(string id)
    {
        int removed = Document.CurrentPage.MathAnnotations.RemoveAll(x => x.Id == id);
        if (removed > 0)
            Changed?.Invoke();
        return removed > 0;
    }

    public bool ConvertMathAnnotationToLatex(string id)
    {
        var page = Document.CurrentPage;
        var ann = page.MathAnnotations.FirstOrDefault(x => x.Id == id);
        if (ann is null)
            return false;

        var originalIds = new HashSet<long>(ann.SourceStrokeIds);
        var removed = new List<(int Index, InkStroke Stroke)>();
        for (int i = page.Strokes.Count - 1; i >= 0; i--)
        {
            if (originalIds.Contains(page.Strokes[i].Id))
            {
                removed.Add((i, page.Strokes[i]));
                page.Strokes.RemoveAt(i);
            }
        }

        ann.IsCommitted = true;
        ann.ReplaceHandwritingWithLatex = true;
        ann.SourceStrokeIds.Clear();

        page.PushUndo(new ConvertToLatexAction(removed, ann, originalIds));
        Changed?.Invoke();
        return true;
    }

    private void EraseCapsule(FineEraseSession session, double ax, double ay, double bx, double by)
    {
        var page = Document.CurrentPage;
        var strokes = page.Strokes;
        bool changed = false;

        double capMinX = Math.Min(ax, bx);
        double capMaxX = Math.Max(ax, bx);
        double capMinY = Math.Min(ay, by);
        double capMaxY = Math.Max(ay, by);

        for (int i = strokes.Count - 1; i >= 0; i--)
        {
            var s = strokes[i];
            double r = EraserRadius + s.Style.Width * 0.45;
            if (s.Bounds.Right < capMinX - r || s.Bounds.X > capMaxX + r ||
                s.Bounds.Bottom < capMinY - r || s.Bounds.Y > capMaxY + r)
                continue;

            var splitResult = SplitStrokeByCapsule(s, ax, ay, bx, by, r);
            if (splitResult is null)
                continue;

            // Track atomic undo: record original stroke once, replace intermediate fragments cleanly.
            if (session.CreatedFragmentIds.Remove(s.Id))
            {
                session.CreatedFragments.RemoveAll(f => f.Id == s.Id);
            }
            else
            {
                int origIdx = session.InitialIndices.TryGetValue(s.Id, out int idx) ? idx : i;
                session.RemovedOriginals.Add((origIdx, s));
            }

            strokes.RemoveAt(i);
            for (int k = 0; k < splitResult.Count; k++)
            {
                var frag = splitResult[k];
                strokes.Insert(i + k, frag);
                session.CreatedFragments.Add(frag);
                session.CreatedFragmentIds.Add(frag.Id);
            }
            changed = true;
        }

        // Also allow erasing converted LaTeX annotations cleanly with undo support.
        for (int i = page.MathAnnotations.Count - 1; i >= 0; i--)
        {
            var a = page.MathAnnotations[i];
            if (!a.ReplaceHandwritingWithLatex || a.EquationBounds.Width <= 0)
                continue;
            var box = a.EquationBounds.Inflate(EraserRadius);
            if (SegmentIntersectsRect(ax, ay, bx, by, box))
            {
                session.RemovedLatexAnnotations.Add(a);
                page.MathAnnotations.RemoveAt(i);
                changed = true;
            }
        }

        if (changed)
            page.PruneInvalidMathAnnotations();
    }

    private List<InkStroke>? SplitStrokeByCapsule(
        InkStroke stroke,
        double ax, double ay,
        double bx, double by,
        double r)
    {
        var pts = stroke.Points;
        if (pts.Count == 0)
            return null;

        double rSq = r * r;
        if (pts.Count == 1)
        {
            if (PointToSegmentDistSq(pts[0].X, pts[0].Y, ax, ay, bx, by) <= rSq)
                return [];
            return null;
        }

        // Subdivide long segments into dense samples (<= 2.5 DIP) so fast strokes cut cleanly.
        var samples = new List<InkPoint>(pts.Count * 2) { pts[0] };
        for (int i = 1; i < pts.Count; i++)
        {
            var p0 = pts[i - 1];
            var p1 = pts[i];
            double dx = p1.X - p0.X;
            double dy = p1.Y - p0.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len > 3.0)
            {
                int steps = (int)Math.Ceiling(len / 2.5);
                for (int s = 1; s < steps; s++)
                {
                    double t = (double)s / steps;
                    samples.Add(new InkPoint(
                        p0.X + dx * t,
                        p0.Y + dy * t,
                        (float)(p0.Pressure + (p1.Pressure - p0.Pressure) * t),
                        p0.TimeMs + (p1.TimeMs - p0.TimeMs) * t));
                }
            }
            samples.Add(p1);
        }

        bool anyHit = false;
        var inside = new bool[samples.Count];
        for (int i = 0; i < samples.Count; i++)
        {
            bool hit = PointToSegmentDistSq(samples[i].X, samples[i].Y, ax, ay, bx, by) <= rSq;
            inside[i] = hit;
            if (hit) anyHit = true;
        }

        // Fast check: if no sample hit, verify no segment passed strictly through the capsule (e.g. very short jump).
        if (!anyHit)
            return null;

        var runs = new List<List<InkPoint>>();
        List<InkPoint>? current = null;

        InkPoint RefineBoundary(InkPoint outPt, InkPoint inPt)
        {
            double lo = 0.0, hi = 1.0;
            for (int iter = 0; iter < 5; iter++)
            {
                double mid = (lo + hi) * 0.5;
                double mx = outPt.X + (inPt.X - outPt.X) * mid;
                double my = outPt.Y + (inPt.Y - outPt.Y) * mid;
                if (PointToSegmentDistSq(mx, my, ax, ay, bx, by) <= rSq)
                    hi = mid;
                else
                    lo = mid;
            }
            return new InkPoint(
                outPt.X + (inPt.X - outPt.X) * lo,
                outPt.Y + (inPt.Y - outPt.Y) * lo,
                (float)(outPt.Pressure + (inPt.Pressure - outPt.Pressure) * lo),
                outPt.TimeMs + (inPt.TimeMs - outPt.TimeMs) * lo);
        }

        for (int i = 0; i < samples.Count; i++)
        {
            if (!inside[i])
            {
                if (current is null)
                {
                    current = [];
                    if (i > 0 && inside[i - 1])
                        current.Add(RefineBoundary(samples[i], samples[i - 1]));
                }
                current.Add(samples[i]);
            }
            else if (current is not null)
            {
                current.Add(RefineBoundary(samples[i - 1], samples[i]));
                runs.Add(current);
                current = null;
            }
        }
        if (current is not null)
            runs.Add(current);

        var fragments = new List<InkStroke>(runs.Count);
        foreach (var run in runs)
        {
            if (run.Count < 2)
                continue;
            double len = 0.0;
            for (int i = 1; i < run.Count; i++)
            {
                double dx = run[i].X - run[i - 1].X;
                double dy = run[i].Y - run[i - 1].Y;
                len += Math.Sqrt(dx * dx + dy * dy);
            }
            if (len < 2.5)
                continue;

            fragments.Add(InkStroke.CreateFromRawPoints(_nextStrokeId++, stroke.Style, run));
        }

        return fragments;
    }

    private static double PointToSegmentDistSq(double px, double py, double ax, double ay, double bx, double by)
    {
        double abx = bx - ax;
        double aby = by - ay;
        double lenSq = abx * abx + aby * aby;
        if (lenSq <= 1e-9)
        {
            double dx = px - ax;
            double dy = py - ay;
            return dx * dx + dy * dy;
        }
        double t = Math.Clamp(((px - ax) * abx + (py - ay) * aby) / lenSq, 0.0, 1.0);
        double ex = px - (ax + abx * t);
        double ey = py - (ay + aby * t);
        return ex * ex + ey * ey;
    }

    private static bool SegmentIntersectsRect(double ax, double ay, double bx, double by, Core.Models.RectD rect)
    {
        if (rect.Contains(ax, ay) || rect.Contains(bx, by))
            return true;

        // Sample quick bounding overlap + 4-step midpoint check for fast eraser jumps.
        if (Math.Max(ax, bx) < rect.X || Math.Min(ax, bx) > rect.Right ||
            Math.Max(ay, by) < rect.Y || Math.Min(ay, by) > rect.Bottom)
            return false;

        for (int i = 1; i <= 4; i++)
        {
            double t = i / 5.0;
            if (rect.Contains(ax + (bx - ax) * t, ay + (by - ay) * t))
                return true;
        }
        return false;
    }
}
