using PPTBoard.Core.Models;

namespace PPTBoard.Ink.MathNotes;

public sealed class MathAnnotation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Expression { get; init; } = string.Empty;
    public string FormattedAnswer { get; init; } = string.Empty;
    public string ExpressionLatex { get; init; } = string.Empty;
    public string AnswerLatex { get; init; } = string.Empty;
    public RectD EqualsBounds { get; init; }
    public RectD EquationBounds { get; init; }
    public double FontSize { get; init; } = 32.0;
    public HashSet<long> SourceStrokeIds { get; init; } = [];
    public bool IsCommitted { get; set; }
    public bool ReplaceHandwritingWithLatex { get; set; }
    public InkColor Color { get; init; } = InkColor.Red;
}
