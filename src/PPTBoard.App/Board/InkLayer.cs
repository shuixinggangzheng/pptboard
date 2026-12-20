using System.Windows;
using System.Windows.Media;
using PPTBoard.Ink;

namespace PPTBoard.App.Board;

/// <summary>把 InkEngine 的笔迹画出来；完成的笔迹进缓存，进行中的每帧重画。</summary>
public sealed class InkLayer : FrameworkElement
{
    private InkEngine? _engine;
    private DrawingGroup? _cache;

    public void Attach(InkEngine engine)
    {
        if (_engine is not null)
        {
            _engine.Document.Invalidated -= OnInvalidated;
            _engine.Document.ContentChanged -= OnContentChanged;
            _engine.Document.CurrentPageChanged -= OnContentChanged;
        }

        _engine = engine;
        _engine.Document.Invalidated += OnInvalidated;
        _engine.Document.ContentChanged += OnContentChanged;
        _engine.Document.CurrentPageChanged += OnContentChanged;
        RebuildCache();
    }

    private void OnInvalidated(Core.Geometry.RectD _) => InvalidateVisual();

    private void OnContentChanged()
    {
        RebuildCache();
        InvalidateVisual();
    }

    private void RebuildCache()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            if (_engine is not null)
            {
                foreach (var stroke in _engine.Document.Current.Strokes)
                {
                    if (!stroke.IsActive) WatercolorPainter.Draw(dc, stroke);
                }
            }
        }
        group.Freeze();
        _cache = group;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_engine is null) return;

        if (_cache is null) RebuildCache();
        if (_cache is not null) dc.DrawDrawing(_cache);

        foreach (var stroke in _engine.ActiveStrokes)
            WatercolorPainter.Draw(dc, stroke);
    }
}
