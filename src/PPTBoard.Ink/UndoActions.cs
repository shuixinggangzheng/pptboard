namespace PPTBoard.Ink;

public interface IUndoAction
{
    void Undo(InkPage page);
}

public sealed class AddStrokeAction(InkStroke stroke) : IUndoAction
{
    public InkStroke Stroke { get; } = stroke;

    public void Undo(InkPage page)
    {
        page.Strokes.Remove(Stroke);
    }
}

public sealed class AddStrokesAction(IReadOnlyList<InkStroke> strokes) : IUndoAction
{
    public IReadOnlyList<InkStroke> Strokes { get; } = strokes;

    public void Undo(InkPage page)
    {
        if (Strokes.Count == 0)
            return;
        var ids = new HashSet<long>(Strokes.Select(static s => s.Id));
        page.Strokes.RemoveAll(s => ids.Contains(s.Id));
    }
}

public sealed class EraseStrokesAction(IReadOnlyList<(int Index, InkStroke Stroke)> removed) : IUndoAction
{
    public IReadOnlyList<(int Index, InkStroke Stroke)> Removed { get; } = removed;

    public void Undo(InkPage page)
    {
        foreach (var item in Removed.OrderBy(static r => r.Index))
        {
            int insertAt = Math.Clamp(item.Index, 0, page.Strokes.Count);
            page.Strokes.Insert(insertAt, item.Stroke);
        }
    }
}

public sealed class FineEraseAction(
    IReadOnlyList<(int Index, InkStroke Stroke)> removedOriginals,
    IReadOnlyList<InkStroke> createdFragments,
    IReadOnlyList<MathNotes.MathAnnotation> removedLatexAnnotations) : IUndoAction
{
    public void Undo(InkPage page)
    {
        if (createdFragments.Count > 0)
        {
            var fragIds = new HashSet<long>(createdFragments.Select(static s => s.Id));
            page.Strokes.RemoveAll(s => fragIds.Contains(s.Id));
        }

        foreach (var item in removedOriginals.OrderBy(static r => r.Index))
        {
            int insertAt = Math.Clamp(item.Index, 0, page.Strokes.Count);
            page.Strokes.Insert(insertAt, item.Stroke);
        }

        foreach (var ann in removedLatexAnnotations)
        {
            if (!page.MathAnnotations.Any(a => a.Id == ann.Id))
                page.MathAnnotations.Add(ann);
        }
    }
}

public sealed class ClearPageAction(IReadOnlyList<InkStroke> snapshot) : IUndoAction
{
    public IReadOnlyList<InkStroke> Snapshot { get; } = snapshot;

    public void Undo(InkPage page)
    {
        page.Strokes.Clear();
        page.Strokes.AddRange(Snapshot);
    }
}

public sealed class ConvertToLatexAction(
    IReadOnlyList<(int Index, InkStroke Stroke)> removedStrokes,
    MathNotes.MathAnnotation annotation,
    HashSet<long> originalSourceIds) : IUndoAction
{
    public void Undo(InkPage page)
    {
        foreach (var item in removedStrokes.OrderBy(static r => r.Index))
        {
            int insertAt = Math.Clamp(item.Index, 0, page.Strokes.Count);
            page.Strokes.Insert(insertAt, item.Stroke);
        }

        annotation.ReplaceHandwritingWithLatex = false;
        annotation.IsCommitted = false;
        annotation.SourceStrokeIds.Clear();
        foreach (long id in originalSourceIds)
            annotation.SourceStrokeIds.Add(id);
    }
}
