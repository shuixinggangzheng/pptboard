using PPTBoard.Core.Models;
using PPTBoard.Ink;
using PPTBoard.Ink.MathNotes;
using Xunit;

namespace PPTBoard.Ink.Tests;

public sealed class FineEraserTests
{
    [Fact]
    public void FineErase_SplitsHorizontalStrokeInMiddle_AndUndoRestoresOriginal()
    {
        var engine = new InkEngine();
        engine.EraserRadius = 16.0;
        engine.PointerDown(1, 0, 50);
        engine.PointerMove(1, 200, 50);
        engine.PointerUp(1);
        Assert.Single(engine.Document.CurrentPage.Strokes);
        long origId = engine.Document.CurrentPage.Strokes[0].Id;

        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 100, 20);
        engine.PointerMove(2, 100, 80);
        engine.PointerUp(2);

        var strokes = engine.Document.CurrentPage.Strokes;
        Assert.Equal(2, strokes.Count);
        var ordered = strokes.OrderBy(s => s.Bounds.X).ToList();
        double leftEnd = ordered[0].Points.Max(p => p.X);
        double rightStart = ordered[1].Points.Min(p => p.X);
        Assert.InRange(leftEnd, 79.0, 86.0);
        Assert.InRange(rightStart, 114.0, 121.0);

        Assert.True(engine.Undo());
        Assert.Single(engine.Document.CurrentPage.Strokes);
        Assert.Equal(origId, engine.Document.CurrentPage.Strokes[0].Id);
    }

    [Fact]
    public void FineErase_FastDiagonalJump_CutsContinuouslyViaCapsule()
    {
        var engine = new InkEngine();
        engine.EraserRadius = 16.0;
        engine.PointerDown(1, 0, 50);
        engine.PointerMove(1, 200, 50);
        engine.PointerUp(1);

        // Single huge eraser move jumping straight across (100, 50) without intermediate events.
        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 40, 20);
        engine.PointerMove(2, 160, 80);
        engine.PointerUp(2);

        Assert.Equal(2, engine.Document.CurrentPage.Strokes.Count);
    }

    [Fact]
    public void FineErase_ErasingEntireShortStroke_LeavesZeroSpecks_AndUndoRestores()
    {
        var engine = new InkEngine();
        engine.EraserRadius = 16.0;
        engine.PointerDown(1, 80, 50);
        engine.PointerMove(1, 105, 50);
        engine.PointerUp(1);

        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 75, 50);
        engine.PointerMove(2, 110, 50);
        engine.PointerUp(2);

        Assert.Empty(engine.Document.CurrentPage.Strokes);
        Assert.True(engine.Undo());
        Assert.Single(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void FineErase_MultiFingerDrawAndErase_IsIsolatedAndAtomic()
    {
        var engine = new InkEngine();
        engine.EraserRadius = 14.0;

        // 4 fingers drawing 4 parallel horizontal lines simultaneously.
        for (int f = 0; f < 4; f++)
            engine.PointerDown(0x20000 | f, 10, 40 + f * 60);
        for (int f = 0; f < 4; f++)
            engine.PointerMove(0x20000 | f, 190, 40 + f * 60);
        for (int f = 0; f < 4; f++)
            engine.PointerUp(0x20000 | f);

        Assert.Equal(4, engine.Document.CurrentPage.Strokes.Count);

        // Two fingers simultaneously erasing across top 2 and bottom 2 lines.
        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(0x20010, 100, 10);
        engine.PointerDown(0x20011, 100, 130);
        engine.PointerMove(0x20010, 100, 115);
        engine.PointerMove(0x20011, 100, 240);
        engine.PointerUp(0x20010);
        engine.PointerUp(0x20011);

        // Each of the 4 strokes should be split into 2 halves = 8 fragments.
        Assert.Equal(8, engine.Document.CurrentPage.Strokes.Count);

        // Undoing both eraser strokes restores all 4 original lines.
        Assert.True(engine.Undo());
        Assert.True(engine.Undo());
        Assert.Equal(4, engine.Document.CurrentPage.Strokes.Count);
    }

    [Fact]
    public void FineErase_ConvertedLatexFormula_RestoredByUndo()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 20, 50); engine.PointerMove(1, 120, 50); engine.PointerUp(1);
        var ids = new HashSet<long>(engine.Document.CurrentPage.Strokes.Select(s => s.Id));
        var ann = new MathAnnotation
        {
            Expression = "1/2+1/3",
            FormattedAnswer = "0.833333",
            ExpressionLatex = @"\frac{1}{2}+\frac{1}{3}",
            AnswerLatex = @"\frac{5}{6}",
            EqualsBounds = new RectD(100, 40, 20, 20),
            EquationBounds = new RectD(20, 35, 110, 30),
            SourceStrokeIds = ids
        };
        engine.UpsertMathAnnotation(ann);
        Assert.True(engine.ConvertMathAnnotationToLatex(ann.Id));

        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 60, 50);
        engine.PointerUp(2);
        Assert.Empty(engine.Document.CurrentPage.MathAnnotations);

        Assert.True(engine.Undo());
        Assert.Single(engine.Document.CurrentPage.MathAnnotations);
    }
}
