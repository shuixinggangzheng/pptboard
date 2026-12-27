using PPTBoard.Core.Models;
using PPTBoard.Core.Theme;
using PPTBoard.Ink;
using Xunit;

namespace PPTBoard.Ink.Tests;

public sealed class InkEngineTests
{
    [Fact]
    public void DefaultStyle_IsRedWidth3()
    {
        var engine = new InkEngine();
        Assert.Equal(InkColor.Red, engine.Style.Color);
        Assert.Equal(3.0, engine.Style.Width);
        Assert.Equal(InkTool.Pen, engine.Tool);
    }

    [Fact]
    public void SingleStroke_CommittedOnPointerUp()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 10, 20);
        engine.PointerMove(1, 50, 60);
        Assert.Single(engine.ActiveStrokes);
        Assert.Empty(engine.Document.CurrentPage.Strokes);

        engine.PointerUp(1);
        Assert.Empty(engine.ActiveStrokes);
        Assert.Single(engine.Document.CurrentPage.Strokes);
        Assert.Equal(2, engine.Document.CurrentPage.Strokes[0].Points.Count);
    }

    [Fact]
    public void FourFingers_IndependentConcurrentStrokes()
    {
        var engine = new InkEngine();
        for (int id = 1; id <= 4; id++)
            engine.PointerDown(id, id * 20, 10);

        for (int id = 1; id <= 4; id++)
            engine.PointerMove(id, id * 20, 80);

        Assert.Equal(4, engine.ActiveStrokes.Count);

        for (int id = 1; id <= 4; id++)
            engine.PointerUp(id);

        Assert.Equal(4, engine.Document.CurrentPage.Strokes.Count);
    }

    [Fact]
    public void StrokeStyle_FrozenAtPointerDown()
    {
        var engine = new InkEngine();
        engine.SetColor(InkColor.Red);
        engine.SetWidth(4);
        engine.PointerDown(1, 0, 0);
        engine.SetColor(InkColor.Blue);
        engine.SetWidth(16);
        engine.PointerMove(1, 100, 0);
        engine.PointerUp(1);

        var s = engine.Document.CurrentPage.Strokes[0];
        Assert.Equal(InkColor.Red, s.Style.Color);
        Assert.Equal(4.0, s.Style.Width);
    }

    [Fact]
    public void FineEraser_SplitsIntersectingStroke()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 10, 50);
        engine.PointerMove(1, 200, 50);
        engine.PointerUp(1);

        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 100, 55);
        engine.PointerUp(2);

        Assert.Equal(2, engine.Document.CurrentPage.Strokes.Count);
    }

    [Fact]
    public void EraserUndo_RestoresOriginalStrokes()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 10, 10); engine.PointerMove(1, 100, 10); engine.PointerUp(1);
        engine.PointerDown(1, 10, 30); engine.PointerMove(1, 100, 30); engine.PointerUp(1);

        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 50, 10);
        engine.PointerMove(2, 50, 30);
        engine.PointerUp(2);
        Assert.Equal(4, engine.Document.CurrentPage.Strokes.Count);

        Assert.True(engine.Undo());
        Assert.Equal(2, engine.Document.CurrentPage.Strokes.Count);
    }

    [Fact]
    public void Undo_RevertsLastStrokeAndStopsWhenEmpty()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 0, 0); engine.PointerMove(1, 20, 20); engine.PointerUp(1);
        Assert.True(engine.Undo());
        Assert.Empty(engine.Document.CurrentPage.Strokes);
        Assert.False(engine.Undo());
    }

    [Fact]
    public void UndoStack_CappedAt100Steps()
    {
        var engine = new InkEngine();
        for (int i = 0; i < ThemeTokens.MaxUndoSteps + 15; i++)
        {
            engine.PointerDown(1, i, 10);
            engine.PointerUp(1);
        }

        Assert.Equal(ThemeTokens.MaxUndoSteps, engine.Document.CurrentPage.UndoCount);
        int undone = 0;
        while (engine.Undo()) undone++;
        Assert.Equal(ThemeTokens.MaxUndoSteps, undone);
    }

    [Fact]
    public void ClearCurrentPage_IsUndoable()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 0, 0); engine.PointerMove(1, 50, 50); engine.PointerUp(1);
        engine.ClearCurrentPage();
        Assert.Empty(engine.Document.CurrentPage.Strokes);

        Assert.True(engine.Undo());
        Assert.Single(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void PointerCancel_DiscardsActiveStroke_AndIsIdempotent()
    {
        var engine = new InkEngine();
        engine.PointerDown(9, 10, 10);
        engine.PointerMove(9, 50, 50);
        engine.PointerCancel(9);
        engine.PointerCancel(9);

        Assert.Empty(engine.ActiveStrokes);
        Assert.Empty(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void SinglePointStroke_HitTestWorks()
    {
        var s = new InkStroke(1, new PenStyle(InkColor.Red, 8));
        s.AddPoint(50, 50);
        Assert.True(s.HitTest(52, 52, 5));
        Assert.False(s.HitTest(100, 100, 5));
    }

    [Fact]
    public void Pages_AreIsolated()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 10, 10); engine.PointerUp(1);
        engine.AddPage();
        Assert.Empty(engine.Document.CurrentPage.Strokes);

        engine.PointerDown(1, 20, 20); engine.PointerUp(1);
        engine.PointerDown(1, 30, 30); engine.PointerUp(1);
        Assert.Equal(2, engine.Document.CurrentPage.Strokes.Count);

        engine.SelectPage(0);
        Assert.Single(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void DeletePage_BeforeCurrent_DecrementsCurrentIndex()
    {
        var doc = new InkDocument();
        doc.AddPage(); // index 1
        doc.AddPage(); // index 2
        Assert.Equal(2, doc.CurrentIndex);

        Assert.True(doc.DeletePage(0));
        Assert.Equal(2, doc.PageCount);
        Assert.Equal(1, doc.CurrentIndex);
        Assert.Equal(1, doc.Pages[0].PageNumber);
        Assert.Equal(2, doc.Pages[1].PageNumber);
    }

    [Fact]
    public void DeletePage_CurrentLast_ClampsToLast()
    {
        var doc = new InkDocument();
        doc.AddPage();
        doc.AddPage();
        Assert.True(doc.DeletePage(2));
        Assert.Equal(2, doc.PageCount);
        Assert.Equal(1, doc.CurrentIndex);
    }

    [Fact]
    public void DeletePage_OutOfBounds_ReturnsFalse()
    {
        var doc = new InkDocument();
        Assert.False(doc.DeletePage(-1));
        Assert.False(doc.DeletePage(1));
        Assert.Equal(1, doc.PageCount);
    }

    [Fact]
    public void DeletePage_OnlyPage_LeavesOneBlankPage()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 10, 10); engine.PointerUp(1);
        Assert.True(engine.DeletePage(0));
        Assert.Equal(1, engine.Document.PageCount);
        Assert.Equal(0, engine.Document.CurrentIndex);
        Assert.Empty(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void ResetAll_LeavesOneBlankPage()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 10, 10); engine.PointerUp(1);
        engine.AddPage();
        engine.PointerDown(1, 20, 20); engine.PointerUp(1);
        engine.AddPage();

        engine.ResetAll();
        Assert.Equal(1, engine.Document.PageCount);
        Assert.Equal(0, engine.Document.CurrentIndex);
        Assert.Equal(1, engine.Document.CurrentPage.PageNumber);
        Assert.Empty(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void SeewoStrokeGeometry_SinglePointReturnsEmpty()
    {
        var s = new InkStroke(1, PenStyle.Default);
        s.AddPoint(50, 50, 0.5f, 0);
        Assert.Empty(SeewoStrokeGeometry.BuildOutline(s));
    }

    [Fact]
    public void SeewoStrokeGeometry_SlowWiderThanFastStroke()
    {
        var slow = new InkStroke(1, new PenStyle(InkColor.Red, 10));
        var fast = new InkStroke(2, new PenStyle(InkColor.Red, 10));
        for (int i = 0; i <= 10; i++)
        {
            slow.AddPoint(i * 10, 100, 0.5f, i * 120.0); // ~0.08 DIP/ms
            fast.AddPoint(i * 10, 100, 0.5f, i * 4.0);   // ~2.5 DIP/ms
        }

        var slowPoly = SeewoStrokeGeometry.BuildOutline(slow);
        var fastPoly = SeewoStrokeGeometry.BuildOutline(fast);
        Assert.True(slowPoly.Count > 10);
        Assert.True(fastPoly.Count > 10);

        double slowSpanY = slowPoly.Max(p => p.Y) - slowPoly.Min(p => p.Y);
        double fastSpanY = fastPoly.Max(p => p.Y) - fastPoly.Min(p => p.Y);
        Assert.True(slowSpanY > fastSpanY, $"Expected slow ({slowSpanY:F2}) > fast ({fastSpanY:F2})");
    }

    [Fact]
    public void SeewoStrokeGeometry_ExitTipTapersBelowMiddleWidth()
    {
        var s = new InkStroke(1, new PenStyle(InkColor.Red, 12));
        for (int i = 0; i <= 12; i++)
            s.AddPoint(i * 15, 100, 0.5f, i * 15.0);

        var poly = SeewoStrokeGeometry.BuildOutline(s);
        Assert.True(poly.Count > 16);

        var mid = poly.Where(p => p.X >= 80 && p.X <= 100).ToList();
        var tip = poly.Where(p => p.X >= 170).ToList();
        double midSpan = mid.Max(p => p.Y) - mid.Min(p => p.Y);
        double tipSpan = tip.Max(p => p.Y) - tip.Min(p => p.Y);
        Assert.True(tipSpan < midSpan, $"Expected tapered tip ({tipSpan:F2}) < mid ({midSpan:F2})");
    }
}
