using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PPTBoard.Ink;
using PPTBoard.Ink.MathNotes;
using WpfMath.Parsers;
using WpfMath.Rendering;
using XamlMath;

namespace PPTBoard.App.Board;

public sealed class InkLayer : FrameworkElement
{
    private static readonly Typeface MathGhostTypeface = new(
        new FontFamily("Segoe Print, Comic Sans MS, Microsoft YaHei UI"),
        FontStyles.Italic,
        FontWeights.Normal,
        FontStretches.Normal);

    private static readonly Typeface MathCommittedTypeface = new(
        new FontFamily("Segoe Print, Comic Sans MS, Microsoft YaHei UI"),
        FontStyles.Normal,
        FontWeights.SemiBold,
        FontStretches.Normal);

    private InkEngine? _engine;

    public InkLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void Attach(InkEngine engine)
    {
        if (_engine is not null)
            _engine.Changed -= InvalidateVisual;

        _engine = engine;
        _engine.Changed += InvalidateVisual;
        InvalidateVisual();
    }

    public void Detach()
    {
        if (_engine is not null)
        {
            _engine.Changed -= InvalidateVisual;
            _engine = null;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_engine is null)
            return;

        double w = ActualWidth;
        double h = ActualHeight;
        if (w > 0 && h > 0)
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));

        foreach (var stroke in _engine.Document.CurrentPage.Strokes)
            DrawStroke(dc, stroke);

        foreach (var stroke in _engine.ActiveStrokes)
            DrawStroke(dc, stroke);

        foreach (var shape in _engine.ActiveShapes)
            DrawShapePreview(dc, shape);

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var ann in _engine.Document.CurrentPage.MathAnnotations)
            DrawMathAnnotation(dc, ann, dpi);

        if (_engine.Tool == InkTool.Eraser && _engine.ActiveEraserPositions.Count > 0)
        {
            var fill = new SolidColorBrush(Color.FromArgb(0x1F, 0xE5, 0x39, 0x35));
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xBB, 0xE5, 0x39, 0x35)), 1.5);
            fill.Freeze();
            pen.Freeze();
            double r = _engine.EraserRadius;
            foreach (var (ex, ey) in _engine.ActiveEraserPositions)
                dc.DrawEllipse(fill, pen, new Point(ex, ey), r, r);
        }

        if (w > 0 && h > 0)
            dc.Pop();
    }

    public static void DrawStroke(DrawingContext dc, InkStroke stroke)
    {
        var c = stroke.Style.Color;
        if (c.A == 0 || stroke.Points.Count == 0)
            return;

        var brush = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
        brush.Freeze();

        var outline = SeewoStrokeGeometry.BuildOutline(stroke);
        if (outline.Count < 3)
        {
            var pt = stroke.Points[0];
            double r = Math.Max(0.6, stroke.Style.Width * 0.55);
            dc.DrawEllipse(brush, null, new Point(pt.X, pt.Y), r, r);
            return;
        }

        var geo = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(outline[0].X, outline[0].Y), isFilled: true, isClosed: true);
            var rest = new Point[outline.Count - 1];
            for (int i = 1; i < outline.Count; i++)
                rest[i - 1] = new Point(outline[i].X, outline[i].Y);
            ctx.PolyLineTo(rest, isStroked: false, isSmoothJoin: false);
        }
        geo.Freeze();

        dc.DrawGeometry(brush, null, geo);
    }

    public static void DrawShapePreview(DrawingContext dc, ActiveShapePreview shape)
    {
        var c = shape.Style.Color;
        if (c.A == 0)
            return;

        var polylines = ShapeStrokeBuilder.BuildPolylines(
            shape.Kind, shape.StartX, shape.StartY, shape.EndX, shape.EndY);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)), Math.Max(1.0, shape.Style.Width))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();

        foreach (var pts in polylines)
        {
            if (pts.Count < 2)
                continue;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(pts[0].X, pts[0].Y), isFilled: false, isClosed: false);
                var rest = new Point[pts.Count - 1];
                for (int i = 1; i < pts.Count; i++)
                    rest[i - 1] = new Point(pts[i].X, pts[i].Y);
                ctx.PolyLineTo(rest, isStroked: true, isSmoothJoin: true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
    }

    public static void DrawMathAnnotation(DrawingContext dc, MathAnnotation ann, double pixelsPerDip)
    {
        if (string.IsNullOrWhiteSpace(ann.FormattedAnswer))
            return;

        var c = ann.Color;
        // Apple Math Notes feel: warm translucent preview until accepted/converted, crisp ink once committed.
        var color = ann.IsCommitted
            ? Color.FromArgb(c.A, c.R, c.G, c.B)
            : Color.FromArgb(0xB8, 0xE6, 0x7E, 0x22);

        var brush = new SolidColorBrush(color);
        brush.Freeze();

        string ansLatex = !string.IsNullOrWhiteSpace(ann.AnswerLatex)
            ? ann.AnswerLatex
            : ann.FormattedAnswer;

        if (ann.ReplaceHandwritingWithLatex)
        {
            string exprLatex = !string.IsNullOrWhiteSpace(ann.ExpressionLatex)
                ? ann.ExpressionLatex
                : MathEvaluator.FormatLatexForDisplay("", ann.Expression);
            string fullLatex = $"{exprLatex} = {ansLatex}";
            double eqScale = Math.Clamp(ann.FontSize * 0.78, 22.0, 56.0);
            double eqX = ann.EquationBounds.Width > 0 ? ann.EquationBounds.X : ann.EqualsBounds.X;
            double eqCy = ann.EquationBounds.Height > 0 ? ann.EquationBounds.CenterY : ann.EqualsBounds.CenterY;

            if (TryDrawLatex(dc, fullLatex, eqScale, brush, eqX, eqCy))
                return;
        }

        double ansScale = Math.Clamp(ann.FontSize * 0.72, 20.0, 64.0);
        double x = ann.EqualsBounds.Right + Math.Max(10.0, ansScale * 0.35);
        if (TryDrawLatex(dc, ansLatex, ansScale, brush, x, ann.EqualsBounds.CenterY))
            return;

        double fontSize = Math.Clamp(ann.FontSize, 20.0, 96.0);
        var ft = new FormattedText(
            ann.FormattedAnswer,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            ann.IsCommitted ? MathCommittedTypeface : MathGhostTypeface,
            fontSize,
            brush,
            pixelsPerDip);

        double y = ann.EqualsBounds.CenterY - ft.Height * 0.5;
        dc.DrawText(ft, new Point(x, y));
    }

    private static bool TryDrawLatex(DrawingContext dc, string latex, double scale, Brush brush, double x, double centerY)
    {
        if (string.IsNullOrWhiteSpace(latex))
            return false;

        try
        {
            var formula = WpfTeXFormulaParser.Instance.Parse(latex);
            var env = WpfTeXEnvironment.Create(TexStyle.Display, scale, "Arial", brush, Brushes.Transparent);
            var bounds = formula.RenderToGeometry(env, scale, 0, 0).Bounds;
            if (bounds.IsEmpty || bounds.Height <= 0)
                return false;

            double drawX = x - bounds.Left;
            double drawY = centerY - (bounds.Top + bounds.Height * 0.5);
            dc.PushTransform(new TranslateTransform(drawX, drawY));
            try
            {
                formula.RenderTo(dc, env, scale, 0, 0);
            }
            finally
            {
                dc.Pop();
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
