using PPTBoard.Core.Models;
using PPTBoard.Ink;
using Xunit;

namespace PPTBoard.Ink.Tests;

public sealed class ShapeDrawingTests
{
    [Theory]
    [InlineData(InkShapeKind.Line, 1)]
    [InlineData(InkShapeKind.Arrow, 2)]
    [InlineData(InkShapeKind.Rectangle, 1)]
    [InlineData(InkShapeKind.Ellipse, 1)]
    [InlineData(InkShapeKind.Triangle, 1)]
    [InlineData(InkShapeKind.Axes, 4)]
    public void ShapeCommit_CreatesExpectedStrokes_AndUndoRemovesAtomically(InkShapeKind kind, int expectedStrokes)
    {
        var engine = new InkEngine();
        engine.SetColor(InkColor.Blue);
        engine.SetWidth(4);
        engine.SetShape(kind);

        engine.PointerDown(1, 50, 50);
        engine.PointerMove(1, 210, 170);
        Assert.Single(engine.ActiveShapes);
        Assert.Empty(engine.Document.CurrentPage.Strokes);

        engine.PointerUp(1);
        Assert.Empty(engine.ActiveShapes);
        Assert.Equal(expectedStrokes, engine.Document.CurrentPage.Strokes.Count);

        Assert.True(engine.Undo());
        Assert.Empty(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void ShapeTinyTap_DoesNotCommitNoiseStroke()
    {
        var engine = new InkEngine();
        engine.SetShape(InkShapeKind.Rectangle);
        engine.PointerDown(1, 100, 100);
        engine.PointerMove(1, 102, 102);
        engine.PointerUp(1);

        Assert.Empty(engine.Document.CurrentPage.Strokes);
    }

    [Fact]
    public void CommittedRectangle_SupportsFinePartialEraseAndUndo()
    {
        var engine = new InkEngine();
        engine.EraserRadius = 14.0;
        engine.SetShape(InkShapeKind.Rectangle);
        engine.PointerDown(1, 50, 50);
        engine.PointerMove(1, 250, 170);
        engine.PointerUp(1);
        Assert.Single(engine.Document.CurrentPage.Strokes);

        engine.SetTool(InkTool.Eraser);
        Assert.Equal(InkShapeKind.None, engine.ActiveShape);
        engine.PointerDown(2, 150, 35);
        engine.PointerMove(2, 150, 65);
        engine.PointerUp(2);

        // Top edge cut in middle splits the polyline rectangle into 2 surviving fragments.
        Assert.Equal(2, engine.Document.CurrentPage.Strokes.Count);
        Assert.All(engine.Document.CurrentPage.Strokes, s => Assert.True(s.Points.Count > 5));

        Assert.True(engine.Undo());
        Assert.Single(engine.Document.CurrentPage.Strokes);
    }
}
