using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PPTBoard.Ink;

namespace PPTBoard.App.Board;

/// <summary>把一页白板笔迹渲染成缩略图（与窗口无关，纯 DrawingVisual）。</summary>
public static class PageThumbnail
{
    public static BitmapSource Render(InkPage page, double sourceWidth, double sourceHeight, int pixelWidth = 264, int pixelHeight = 148)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, pixelWidth, pixelHeight));
            if (sourceWidth <= 0 || sourceHeight <= 0) { }

            double scale = Math.Min(pixelWidth / Math.Max(1, sourceWidth), pixelHeight / Math.Max(1, sourceHeight));
            dc.PushTransform(new ScaleTransform(scale, scale));
            foreach (var stroke in page.Strokes)
                WatercolorPainter.Draw(dc, stroke);
            dc.Pop();
        }

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
