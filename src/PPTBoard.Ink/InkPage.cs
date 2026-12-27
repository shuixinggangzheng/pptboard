using PPTBoard.Core.Theme;
using PPTBoard.Ink.MathNotes;

namespace PPTBoard.Ink;

public sealed class InkPage(int pageNumber)
{
    private readonly LinkedList<IUndoAction> _undoStack = new();

    public int PageNumber { get; internal set; } = pageNumber;
    public List<InkStroke> Strokes { get; } = [];
    public List<MathAnnotation> MathAnnotations { get; } = [];
    public bool CanUndo => _undoStack.Count > 0;
    public int UndoCount => _undoStack.Count;

    public void AddStroke(InkStroke stroke)
    {
        Strokes.Add(stroke);
        PushUndo(new AddStrokeAction(stroke));
    }

    public void PushUndo(IUndoAction action)
    {
        _undoStack.AddLast(action);
        while (_undoStack.Count > ThemeTokens.MaxUndoSteps)
            _undoStack.RemoveFirst();
    }

    public bool Undo()
    {
        if (_undoStack.Last is null)
            return false;

        var action = _undoStack.Last.Value;
        _undoStack.RemoveLast();
        action.Undo(this);
        PruneInvalidMathAnnotations();
        return true;
    }

    public void Clear()
    {
        if (Strokes.Count == 0 && MathAnnotations.Count == 0)
            return;

        var snapshot = Strokes.ToList();
        Strokes.Clear();
        MathAnnotations.Clear();
        PushUndo(new ClearPageAction(snapshot));
    }

    public void PruneInvalidMathAnnotations()
    {
        if (MathAnnotations.Count == 0)
            return;

        var liveIds = new HashSet<long>(Strokes.Select(s => s.Id));
        MathAnnotations.RemoveAll(a => a.SourceStrokeIds.Count > 0 && !a.SourceStrokeIds.IsSubsetOf(liveIds));
    }
}
