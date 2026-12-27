using System.Windows;
using System.Windows.Media;
using PPTBoard.Core.Layout;
using PPTBoard.Ink;

namespace PPTBoard.App.Board;

public sealed class PageThumbnail : FrameworkElement
{
    public InkPage? Page { get; set; }
    public double SourceWidth { get; set; } = LayoutSpec.BaselineWidth - 2 * LayoutSpec.BaselineBoardMarginX;
    public double SourceHeight { get; set; } = LayoutSpec.BaselineHeight - LayoutSpec.BoardBottomMargin - LayoutSpec.GrayBarHeight;

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (w <= 0 || h <= 0)
            return;

        dc.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0xD0, 0xD4, 0xDC)), 1.0), new Rect(0, 0, w, h));
        if (Page is null || Page.Strokes.Count == 0 || SourceWidth <= 0 || SourceHeight <= 0)
            return;

        double sx = w / SourceWidth;
        double sy = h / SourceHeight;
        double scale = Math.Min(sx, sy);

        dc.PushClip(new RectangleGeometry(new Rect(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2))));
        dc.PushTransform(new ScaleTransform(scale, scale));
        foreach (var stroke in Page.Strokes)
            InkLayer.DrawStroke(dc, stroke);
        dc.Pop();
        dc.Pop();
    }
}
