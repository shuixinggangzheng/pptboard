using PPTBoard.Core.Models;

namespace PPTBoard.Ink.MathNotes;

public sealed record TrailingEqualsMatch(
    RectD EqualsBounds,
    double LineHeight,
    IReadOnlyList<InkStroke> LhsStrokes,
    IReadOnlyList<InkStroke> EqualsStrokes,
    HashSet<long> SourceStrokeIds);

public abstract record MathSymbolNode(RectD Bounds, bool IsSuperscript = false);

public sealed record OperatorNode(string Symbol, RectD Bounds, bool IsSuperscript = false) : MathSymbolNode(Bounds, IsSuperscript);

public sealed record GlyphNode(IReadOnlyList<InkStroke> Strokes, RectD Bounds, bool IsSuperscript = false) : MathSymbolNode(Bounds, IsSuperscript);

public sealed record FractionNode(
    IReadOnlyList<MathSymbolNode> Numerator,
    IReadOnlyList<MathSymbolNode> Denominator,
    RectD Bounds,
    bool IsSuperscript = false) : MathSymbolNode(Bounds, IsSuperscript);

public static class MathStrokeAnalyzer
{
    public static TrailingEqualsMatch? DetectTrailingEquals(
        IReadOnlyList<InkStroke> strokes,
        IReadOnlySet<long>? excludeStrokeIds = null)
    {
        if (strokes.Count < 3)
            return null;

        var newest = strokes[^1];
        if (excludeStrokeIds is not null && excludeStrokeIds.Contains(newest.Id))
            return null;
        if (!IsEqualsBar(newest))
            return null;

        InkStroke? partner = null;
        int lookbackStart = Math.Max(0, strokes.Count - 7);
        for (int i = strokes.Count - 2; i >= lookbackStart; i--)
        {
            var cand = strokes[i];
            if (excludeStrokeIds is not null && excludeStrokeIds.Contains(cand.Id))
                continue;
            if (!IsEqualsBar(cand))
                continue;

            if (AreEqualsPair(cand, newest))
            {
                partner = cand;
                break;
            }
        }

        if (partner is null)
            return null;

        var eqBounds = RectD.Union(partner.Bounds, newest.Bounds);
        double eqVertPad = Math.Clamp(eqBounds.Height * 1.15, 22.0, 68.0);
        double eqBandTop = eqBounds.Y - eqVertPad;
        double eqBandBottom = eqBounds.Bottom + eqVertPad;

        // Gather non-excluded strokes strictly left of '=', sorted right-to-left.
        var leftSorted = new List<InkStroke>();
        foreach (var s in strokes)
        {
            if (s.Id == newest.Id || s.Id == partner.Id)
                continue;
            if (excludeStrokeIds is not null && excludeStrokeIds.Contains(s.Id))
                continue;
            if (s.Bounds.CenterX >= eqBounds.X - 2.0)
                continue;
            leftSorted.Add(s);
        }

        if (leftSorted.Count == 0)
            return null;

        leftSorted.Sort((a, b) => b.Bounds.Right.CompareTo(a.Bounds.Right));

        // Pre-identify earlier '=' pairs on other rows so they are never pulled into lhs or treated as fraction bars.
        var earlierEqualsIds = new HashSet<long>();
        var eqBarCands = leftSorted.Where(IsEqualsBar).ToList();
        for (int i = 0; i < eqBarCands.Count; i++)
        {
            var a = eqBarCands[i];
            if (earlierEqualsIds.Contains(a.Id)) continue;
            for (int j = i + 1; j < eqBarCands.Count; j++)
            {
                var b = eqBarCands[j];
                if (earlierEqualsIds.Contains(b.Id)) continue;
                if (AreEqualsPair(a, b))
                {
                    earlierEqualsIds.Add(a.Id);
                    earlierEqualsIds.Add(b.Id);
                    break;
                }
            }
        }

        // Find the rightmost anchor stroke overlapping the tight height-based Y window of '='.
        double maxAnchorGap = Math.Max(eqBounds.Height * 4.5, 220.0);
        int anchorIndex = -1;
        for (int i = 0; i < leftSorted.Count; i++)
        {
            var s = leftSorted[i];
            if (earlierEqualsIds.Contains(s.Id))
                continue;
            double gap = eqBounds.X - s.Bounds.Right;
            if (gap > maxAnchorGap)
                break;
            bool overlapsEqBand = s.Bounds.Bottom >= eqBandTop && s.Bounds.Y <= eqBandBottom;
            if (overlapsEqBand)
            {
                anchorIndex = i;
                break;
            }
        }

        if (anchorIndex < 0)
            return null;

        var anchor = leftSorted[anchorIndex];
        var envelope = RectD.Union(eqBounds, anchor.Bounds);
        double lineTop = envelope.Y;
        double lineBottom = envelope.Bottom;
        double lineH = Math.Clamp(lineBottom - lineTop, 28.0, 280.0);

        var lhs = new List<InkStroke> { anchor };
        var lhsIds = new HashSet<long> { anchor.Id };
        double cursorLeft = Math.Min(eqBounds.X, anchor.Bounds.X);

        bool IsExcluded(InkStroke s) =>
            s.Id == newest.Id || s.Id == partner.Id ||
            earlierEqualsIds.Contains(s.Id) ||
            (excludeStrokeIds is not null && excludeStrokeIds.Contains(s.Id));

        void AddToLhs(InkStroke s)
        {
            if (!lhsIds.Add(s.Id))
                return;
            lhs.Add(s);
            if (s.Bounds.X < cursorLeft)
                cursorLeft = s.Bounds.X;
        }

        void WalkLeftFromEnvelope()
        {
            for (int i = 0; i < leftSorted.Count; i++)
            {
                var s = leftSorted[i];
                if (lhsIds.Contains(s.Id) || earlierEqualsIds.Contains(s.Id))
                    continue;

                double gap = cursorLeft - s.Bounds.Right;
                double maxGap = Math.Clamp(lineH * 2.2, 110.0, 240.0);
                if (gap > maxGap)
                    break;

                double vertMargin = Math.Min(lineH * 0.18, 22.0);
                double vOverlap = Math.Min(lineBottom, s.Bounds.Bottom) - Math.Max(lineTop, s.Bounds.Y);
                bool centerInBand = s.Bounds.CenterY >= lineTop - vertMargin &&
                                    s.Bounds.CenterY <= lineBottom + vertMargin;
                bool sameRow = centerInBand && (
                    vOverlap >= Math.Min(s.Bounds.Height, lineH) * 0.30 ||
                    IsSmallDot(s, lineH) ||
                    IsHorizontalBar(s, 1.7, 28.0, 0.72));

                bool fractionBarNearLhs = false;
                if (!sameRow &&
                    IsHorizontalBar(s, 1.7, 28.0, 0.72) &&
                    s.Bounds.Width >= 14.0 &&
                    !earlierEqualsIds.Contains(s.Id))
                {
                    foreach (var existing in lhs)
                    {
                        bool xWithin = existing.Bounds.CenterX >= s.Bounds.X - 18.0 &&
                                       existing.Bounds.CenterX <= s.Bounds.Right + 18.0;
                        double vDist = Math.Min(
                            Math.Abs(existing.Bounds.Bottom - s.Bounds.Y),
                            Math.Abs(existing.Bounds.Y - s.Bounds.Bottom));
                        if (xWithin && vDist <= 38.0)
                        {
                            fractionBarNearLhs = true;
                            break;
                        }
                    }
                }

                if (!sameRow && !fractionBarNearLhs)
                    continue;

                AddToLhs(s);

                if (s.Bounds.Height <= lineH * 1.6 && vOverlap >= s.Bounds.Height * 0.45)
                {
                    double newTop = Math.Min(lineTop, s.Bounds.Y);
                    double newBottom = Math.Max(lineBottom, s.Bounds.Bottom);
                    if (newBottom - newTop <= 280.0)
                    {
                        lineTop = newTop;
                        lineBottom = newBottom;
                        lineH = Math.Clamp(lineBottom - lineTop, 28.0, 280.0);
                    }
                }
            }
        }

        WalkLeftFromEnvelope();

        // Iterative fraction & radical vertical closure (max 3 passes).
        for (int pass = 0; pass < 3; pass++)
        {
            int beforeCount = lhs.Count;
            double maxGap = Math.Clamp(lineH * 2.2, 110.0, 240.0);

            // Only consider bars already in lhs OR strictly inside [lineTop, lineBottom] near cursorLeft.
            var bars = new List<InkStroke>();
            foreach (var s in leftSorted)
            {
                if (IsExcluded(s) || !IsHorizontalBar(s, 1.7, 28.0, 0.72) || s.Bounds.Width < 14.0)
                    continue;
                bool inLhs = lhsIds.Contains(s.Id);
                bool nearLeft = (cursorLeft - s.Bounds.Right) <= maxGap &&
                                s.Bounds.CenterY >= lineTop &&
                                s.Bounds.CenterY <= lineBottom;
                if (inLhs || nearLeft)
                    bars.Add(s);
            }

            foreach (var bar in bars)
            {
                double xLeft = bar.Bounds.X - 18.0;
                double xRight = bar.Bounds.Right + 18.0;
                double maxClearance = Math.Clamp(bar.Bounds.Width * 0.55, 16.0, 42.0);
                double maxOuterSpan = Math.Clamp(bar.Bounds.Width * 1.65, 65.0, 130.0);

                var above = new List<InkStroke>();
                var below = new List<InkStroke>();
                foreach (var s in leftSorted)
                {
                    if (s.Id == bar.Id || IsExcluded(s))
                        continue;
                    if (s.Bounds.CenterX < xLeft || s.Bounds.CenterX > xRight)
                        continue;

                    if (s.Bounds.CenterY < bar.Bounds.CenterY - 2.0)
                    {
                        double clearance = bar.Bounds.Y - s.Bounds.Bottom;
                        double outerSpan = bar.Bounds.CenterY - s.Bounds.Y;
                        if (clearance <= maxClearance && outerSpan <= maxOuterSpan)
                            above.Add(s);
                    }
                    else if (s.Bounds.CenterY > bar.Bounds.CenterY + 2.0)
                    {
                        double clearance = s.Bounds.Y - bar.Bounds.Bottom;
                        double outerSpan = s.Bounds.Bottom - bar.Bounds.CenterY;
                        if (clearance <= maxClearance && outerSpan <= maxOuterSpan)
                            below.Add(s);
                    }
                }

                if (above.Count == 0 || below.Count == 0)
                    continue;

                // Skip '÷' (two tiny dots centered above & below the bar).
                bool aboveIsDot = above.Count == 1 && IsSmallDot(above[0], Math.Max(lineH, 36.0));
                bool belowIsDot = below.Count == 1 && IsSmallDot(below[0], Math.Max(lineH, 36.0));
                if (aboveIsDot && belowIsDot)
                    continue;

                // Expand numerator & denominator with horizontally adjacent sub-row strokes (e.g. '31').
                double subXMin = bar.Bounds.X - bar.Bounds.Width * 0.6;
                double subXMax = bar.Bounds.Right + bar.Bounds.Width * 0.6;
                void ExpandSubRow(List<InkStroke> group)
                {
                    for (int iter = 0; iter < 2; iter++)
                    {
                        bool addedSub = false;
                        foreach (var s in leftSorted)
                        {
                            if (s.Id == bar.Id || IsExcluded(s) || group.Any(g => g.Id == s.Id))
                                continue;
                            if (s.Bounds.CenterX < subXMin || s.Bounds.CenterX > subXMax)
                                continue;
                            bool matchesSide = s.Bounds.CenterY < bar.Bounds.CenterY
                                ? group[0].Bounds.CenterY < bar.Bounds.CenterY
                                : group[0].Bounds.CenterY > bar.Bounds.CenterY;
                            if (!matchesSide)
                                continue;

                            foreach (var g in group.ToArray())
                            {
                                double hGap = Math.Max(s.Bounds.X - g.Bounds.Right, g.Bounds.X - s.Bounds.Right);
                                double vOv = Math.Min(s.Bounds.Bottom, g.Bounds.Bottom) - Math.Max(s.Bounds.Y, g.Bounds.Y);
                                double minH = Math.Max(1.0, Math.Min(s.Bounds.Height, g.Bounds.Height));
                                if (hGap <= 18.0 && vOv >= minH * 0.45)
                                {
                                    group.Add(s);
                                    addedSub = true;
                                    break;
                                }
                            }
                        }
                        if (!addedSub) break;
                    }
                }

                ExpandSubRow(above);
                ExpandSubRow(below);

                AddToLhs(bar);
                foreach (var s in above) AddToLhs(s);
                foreach (var s in below) AddToLhs(s);

                double newTop = Math.Min(lineTop, lhs.Min(s => s.Bounds.Y));
                double newBottom = Math.Max(lineBottom, lhs.Max(s => s.Bounds.Bottom));
                if (newBottom - newTop <= 280.0)
                {
                    lineTop = newTop;
                    lineBottom = newBottom;
                    lineH = Math.Clamp(lineBottom - lineTop, 28.0, 280.0);
                }
            }

            // Radical closure: pull in strokes tucked beneath any radical '√' roof currently in lhs.
            foreach (var rad in lhs.ToArray())
            {
                if (!IsRadicalCandidate(rad))
                    continue;
                foreach (var s in leftSorted)
                {
                    if (s.Id == rad.Id || IsExcluded(s) || lhsIds.Contains(s.Id))
                        continue;
                    if (s.Bounds.CenterX >= rad.Bounds.X &&
                        s.Bounds.CenterX <= rad.Bounds.Right + 16.0 &&
                        s.Bounds.CenterY >= rad.Bounds.Y - 10.0 &&
                        s.Bounds.CenterY <= rad.Bounds.Bottom + 12.0)
                    {
                        AddToLhs(s);
                    }
                }
            }

            if (lhs.Count == beforeCount)
                break;

            // Resume walking left with updated envelope so multi-fraction rows like 4/31 × 31/4 are captured.
            WalkLeftFromEnvelope();
        }

        var eqStrokes = new[] { partner, newest };
        var sourceIds = new HashSet<long>(lhs.Select(s => s.Id)) { partner.Id, newest.Id };
        double finalLineH = Math.Max(
            lhs.Max(s => s.Bounds.Bottom) - lhs.Min(s => s.Bounds.Y),
            eqBounds.Height * 1.6);

        return new TrailingEqualsMatch(eqBounds, Math.Clamp(finalLineH, 28.0, 280.0), lhs, eqStrokes, sourceIds);
    }

    public static bool HasFractionBar(IReadOnlyList<InkStroke> strokes)
    {
        if (strokes.Count < 3)
            return false;

        double maxH = strokes.Max(s => s.Bounds.Height);
        double dotRef = Math.Clamp(maxH * 0.5, 32.0, 120.0);

        foreach (var bar in strokes)
        {
            if (!IsHorizontalBar(bar, minAspect: 1.7, maxAngleDeg: 28.0, minStraightness: 0.72))
                continue;
            if (bar.Bounds.Width < 14.0)
                continue;

            double xLeft = bar.Bounds.X - 18.0;
            double xRight = bar.Bounds.Right + 18.0;
            var above = new List<InkStroke>();
            var below = new List<InkStroke>();
            foreach (var s in strokes)
            {
                if (s.Id == bar.Id) continue;
                if (s.Bounds.CenterX < xLeft || s.Bounds.CenterX > xRight) continue;
                if (s.Bounds.CenterY < bar.Bounds.CenterY - 2.0 && s.Bounds.Bottom <= bar.Bounds.Bottom + 4.0)
                    above.Add(s);
                else if (s.Bounds.CenterY > bar.Bounds.CenterY + 2.0 && s.Bounds.Y >= bar.Bounds.Y - 4.0)
                    below.Add(s);
            }

            if (above.Count == 0 || below.Count == 0)
                continue;
            bool aboveIsDot = above.Count == 1 && IsSmallDot(above[0], dotRef);
            bool belowIsDot = below.Count == 1 && IsSmallDot(below[0], dotRef);
            if (!(aboveIsDot && belowIsDot))
                return true;
        }
        return false;
    }

    public static bool HasRadicalStroke(IReadOnlyList<InkStroke> strokes)
    {
        if (strokes.Count < 2)
            return false;

        foreach (var rad in strokes)
        {
            if (!IsRadicalCandidate(rad))
                continue;
            foreach (var other in strokes)
            {
                if (other.Id == rad.Id)
                    continue;
                if (other.Bounds.CenterX >= rad.Bounds.X &&
                    other.Bounds.CenterX <= rad.Bounds.Right + 16.0 &&
                    other.Bounds.CenterY >= rad.Bounds.Y - 10.0 &&
                    other.Bounds.CenterY <= rad.Bounds.Bottom + 12.0)
                    return true;
            }
        }
        return false;
    }

    private static bool IsRadicalCandidate(InkStroke s)
    {
        if (s.Points.Count < 3)
            return false;

        double w = s.Bounds.Width;
        double h = s.Bounds.Height;
        if (w < 22.0 || h < 18.0)
            return false;

        // Bottom vertex in left 55% and lower 35%.
        int bottomIdx = -1;
        double maxY = double.NegativeInfinity;
        for (int i = 0; i < s.Points.Count; i++)
        {
            if (s.Points[i].Y > maxY)
            {
                maxY = s.Points[i].Y;
                bottomIdx = i;
            }
        }
        if (bottomIdx < 0 || bottomIdx >= s.Points.Count - 1)
            return false;

        var bottomPt = s.Points[bottomIdx];
        bool bottomInLeftLower =
            (bottomPt.X - s.Bounds.X) <= w * 0.55 &&
            (bottomPt.Y - s.Bounds.Y) >= h * 0.65;
        if (!bottomInLeftLower)
            return false;

        // First point after bottom vertex that climbs into the upper 45% (shoulder entering the roof).
        int topIdx = -1;
        for (int i = bottomIdx + 1; i < s.Points.Count; i++)
        {
            if ((s.Points[i].Y - s.Bounds.Y) <= h * 0.45)
            {
                topIdx = i;
                break;
            }
        }
        if (topIdx < 0)
            return false;

        // Ends rightward >= 28% of width past the shoulder and stays in upper 48%.
        var endPt = s.Points[^1];
        var topPt = s.Points[topIdx];
        return (endPt.X - topPt.X) >= w * 0.28 &&
               (endPt.Y - s.Bounds.Y) <= h * 0.48;
    }

    public static List<MathSymbolNode> SegmentIntoNodes(IReadOnlyList<InkStroke> strokes, double lineH)
    {
        if (strokes.Count == 0)
            return [];

        // Check for horizontal fraction bar first (only if there are strokes strictly above and below within its X-span).
        var ordered = strokes.OrderBy(s => s.Bounds.X).ToList();
        foreach (var bar in ordered.OrderByDescending(s => s.Bounds.Width))
        {
            if (!IsHorizontalBar(bar, minAspect: 1.8, maxAngleDeg: 25.0, minStraightness: 0.74))
                continue;
            if (bar.Bounds.Width < Math.Max(14.0, lineH * 0.16))
                continue;

            var num = new List<InkStroke>();
            var den = new List<InkStroke>();
            foreach (var s in strokes)
            {
                if (s.Id == bar.Id) continue;
                bool withinX = s.Bounds.CenterX >= bar.Bounds.X - 6.0 && s.Bounds.CenterX <= bar.Bounds.Right + 6.0;
                if (!withinX) continue;
                if (s.Bounds.Bottom < bar.Bounds.CenterY - 2.0) num.Add(s);
                else if (s.Bounds.Y > bar.Bounds.CenterY + 2.0) den.Add(s);
            }

            // Distinguish real fraction from '÷' (two small dots) by checking size.
            bool numIsDot = num.Count == 1 && IsSmallDot(num[0], lineH);
            bool denIsDot = den.Count == 1 && IsSmallDot(den[0], lineH);
            if (num.Count > 0 && den.Count > 0 && !(numIsDot && denIsDot))
            {
                var used = new HashSet<long>(num.Select(s => s.Id));
                foreach (var d in den) used.Add(d.Id);
                used.Add(bar.Id);

                var leftPart = strokes.Where(s => !used.Contains(s.Id) && s.Bounds.Right <= bar.Bounds.X + 4.0).ToList();
                var rightPart = strokes.Where(s => !used.Contains(s.Id) && s.Bounds.X >= bar.Bounds.Right - 4.0).ToList();

                var result = new List<MathSymbolNode>();
                result.AddRange(SegmentIntoNodes(leftPart, lineH));
                var fracBounds = bar.Bounds;
                foreach (var s in num) fracBounds = RectD.Union(fracBounds, s.Bounds);
                foreach (var s in den) fracBounds = RectD.Union(fracBounds, s.Bounds);
                result.Add(new FractionNode(
                    SegmentIntoNodes(num, Math.Max(20.0, lineH * 0.6)),
                    SegmentIntoNodes(den, Math.Max(20.0, lineH * 0.6)),
                    fracBounds));
                result.AddRange(SegmentIntoNodes(rightPart, lineH));
                return result;
            }
        }

        // Cluster strokes by X-interval overlap (tiny margin keeps adjacent digits separate).
        var clusters = new List<(List<InkStroke> Strokes, RectD Bounds)>();
        foreach (var s in ordered)
        {
            bool merged = false;
            for (int i = clusters.Count - 1; i >= 0; i--)
            {
                var c = clusters[i];
                double xOverlap = Math.Min(c.Bounds.Right, s.Bounds.Right) - Math.Max(c.Bounds.X, s.Bounds.X);
                bool closeX = xOverlap > 0.5;
                bool verticallyNear =
                    s.Bounds.Bottom >= c.Bounds.Y - lineH * 0.45 &&
                    s.Bounds.Y <= c.Bounds.Bottom + lineH * 0.45;

                // Also merge dots centered directly above/below a horizontal bar to form '÷'.
                bool dotOverBar =
                    xOverlap >= -4.0 &&
                    ((IsSmallDot(s, lineH) && c.Strokes.Any(cs => IsHorizontalBar(cs, 1.7, 28.0, 0.72))) ||
                     (IsHorizontalBar(s, 1.7, 28.0, 0.72) && c.Strokes.Any(cs => IsSmallDot(cs, lineH))));

                if ((closeX && verticallyNear) || dotOverBar)
                {
                    c.Strokes.Add(s);
                    clusters[i] = (c.Strokes, RectD.Union(c.Bounds, s.Bounds));
                    merged = true;
                    break;
                }
            }

            if (!merged)
                clusters.Add(([s], s.Bounds));
        }

        clusters.Sort((a, b) => a.Bounds.CenterX.CompareTo(b.Bounds.CenterX));

        double baselineY = clusters.Max(c => c.Bounds.Bottom);
        double midLineY = clusters.Average(c => c.Bounds.CenterY);

        var nodes = new List<MathSymbolNode>(clusters.Count);
        foreach (var c in clusters)
        {
            string? op = ClassifyOperator(c.Strokes, c.Bounds, lineH, baselineY, midLineY);
            bool isSup = false;

            if (op is null && nodes.Count > 0 && nodes[^1] is GlyphNode prevGlyph && !prevGlyph.IsSuperscript)
            {
                bool small = c.Bounds.Height <= prevGlyph.Bounds.Height * 0.72 && c.Bounds.Height <= lineH * 0.65;
                bool upperRight = c.Bounds.Bottom < prevGlyph.Bounds.CenterY + lineH * 0.14 &&
                                  c.Bounds.Y < prevGlyph.Bounds.Y + prevGlyph.Bounds.Height * 0.35;
                if (small && upperRight)
                    isSup = true;
            }

            if (op is not null)
                nodes.Add(new OperatorNode(op, c.Bounds));
            else
                nodes.Add(new GlyphNode(c.Strokes, c.Bounds, isSup));
        }

        return nodes;
    }

    public static string? PickBestMathToken(IReadOnlyList<string> candidates, bool allowLetters = false)
    {
        if (candidates.Count == 0)
            return null;

        // Pass 1: exact clean digits or parens already recognized directly.
        foreach (string raw in candidates)
        {
            string s = raw.Trim();
            if (IsCleanMathGlyph(s, allowLetters))
                return s;
        }

        // Pass 2: normalize common Chinese handwriting recognizer lookalikes.
        foreach (string raw in candidates)
        {
            string norm = NormalizeGlyphLookalike(raw.Trim());
            if (IsCleanMathGlyph(norm, allowLetters))
                return norm;
        }

        return null;
    }

    public static string LatexToExpression(string latex, bool allowLetters = false)
    {
        if (string.IsNullOrWhiteSpace(latex))
            return string.Empty;

        string s = latex
            .Replace("\\left", "")
            .Replace("\\right", "")
            .Replace("\\lvert", "|")
            .Replace("\\rvert", "|")
            .Replace("\\vert", "|")
            .Replace("\\!", "")
            .Replace("\\,", "")
            .Replace("\\;", "")
            .Replace("\\:", "")
            .Replace("\\ ", " ")
            .Replace("\t", " ")
            .Replace("\r", "")
            .Replace("\n", "")
            .Replace("\\times", "*")
            .Replace("\\cdot", "*")
            .Replace("\\div", "/")
            .Replace("\\pi", "pi")
            .Replace("\\sin", "sin")
            .Replace("\\cos", "cos")
            .Replace("\\tan", "tan")
            .Replace("\\log", "log")
            .Replace("\\ln", "ln")
            .Replace('×', '*')
            .Replace('✕', '*')
            .Replace('·', '*')
            .Replace('÷', '/')
            .Replace('−', '-')
            .Replace('–', '-')
            .Replace('—', '-')
            .Replace('＋', '+')
            .Replace('＝', '=');

        s = ConvertLatexFractions(s);
        s = ConvertLatexSqrt(s);
        s = s.Replace(" ", "");
        s = s.Replace("^{", "^(").Replace('{', '(').Replace('}', ')');
        s = ConvertAbsoluteValueBars(s);

        // Trim trailing '=' or stray trailing decimal point produced by model noise.
        while (s.EndsWith('=') || s.EndsWith('.'))
            s = s[..^1];

        // Replace standalone 'x'/'X' with '*', while preserving known function/constant identifiers.
        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch is 'x' or 'X')
            {
                bool prevOperand = i > 0 && (char.IsDigit(s[i - 1]) || s[i - 1] is ')' or '.');
                bool nextOperand = i + 1 < s.Length && (char.IsDigit(s[i + 1]) || s[i + 1] is '(' or '-');
                if (!allowLetters || (prevOperand && nextOperand))
                {
                    sb.Append('*');
                    continue;
                }
            }
            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static string ConvertAbsoluteValueBars(string s)
    {
        if (!s.Contains('|'))
            return s;

        var sb = new System.Text.StringBuilder(s.Length + 8);
        bool open = false;
        foreach (char ch in s)
        {
            if (ch == '|')
            {
                sb.Append(open ? ")" : "abs(");
                open = !open;
            }
            else
            {
                sb.Append(ch);
            }
        }
        return open ? s : sb.ToString();
    }

    private static string ConvertLatexFractions(string s)
    {
        const string cmd = "\\frac";
        while (true)
        {
            int idx = s.IndexOf(cmd, StringComparison.Ordinal);
            if (idx < 0)
                return s;

            int pos = idx + cmd.Length;
            if (!TryReadLatexArg(s, ref pos, out string num) ||
                !TryReadLatexArg(s, ref pos, out string den))
            {
                // Avoid infinite loop on malformed LaTeX.
                s = s.Remove(idx, cmd.Length);
                continue;
            }

            string replacement = $"(({ConvertLatexFractions(num)})/({ConvertLatexFractions(den)}))";
            s = string.Concat(s.AsSpan(0, idx), replacement, s.AsSpan(pos));
        }
    }

    private static string ConvertLatexSqrt(string s)
    {
        const string cmd = "\\sqrt";
        while (true)
        {
            int idx = s.IndexOf(cmd, StringComparison.Ordinal);
            if (idx < 0)
                return s;

            int pos = idx + cmd.Length;
            SkipSpaces(s, ref pos);

            // Optional nth-root degree: \sqrt[n]{x} -> ((x)^(1/(n)))
            string? degree = null;
            if (pos < s.Length && s[pos] == '[')
            {
                int close = s.IndexOf(']', pos + 1);
                if (close > pos + 1)
                {
                    degree = s[(pos + 1)..close];
                    pos = close + 1;
                }
            }

            if (!TryReadLatexArg(s, ref pos, out string inner))
            {
                s = s.Remove(idx, cmd.Length);
                continue;
            }

            string innerConv = ConvertLatexSqrt(inner);
            string replacement = degree is not null
                ? $"(({innerConv})^(1/({ConvertLatexSqrt(degree)})))"
                : $"sqrt({innerConv})";
            s = string.Concat(s.AsSpan(0, idx), replacement, s.AsSpan(pos));
        }
    }

    private static void SkipSpaces(string s, ref int pos)
    {
        while (pos < s.Length && s[pos] == ' ')
            pos++;
    }

    private static bool TryReadLatexArg(string s, ref int pos, out string inner)
    {
        inner = string.Empty;
        SkipSpaces(s, ref pos);
        if (pos >= s.Length)
            return false;

        if (s[pos] == '{')
            return TryReadBraceGroup(s, ref pos, out inner);

        // Support brace-less single-token argument (e.g. "\frac 1 2", "\sqrt 3").
        if (char.IsDigit(s[pos]) || char.IsLetter(s[pos]))
        {
            inner = s[pos].ToString();
            pos++;
            return true;
        }

        return false;
    }

    private static bool TryReadBraceGroup(string s, ref int pos, out string inner)
    {
        inner = string.Empty;
        if (pos >= s.Length || s[pos] != '{')
            return false;

        int depth = 0;
        int start = pos + 1;
        for (int i = pos; i < s.Length; i++)
        {
            if (s[i] == '{') depth++;
            else if (s[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    inner = s[start..i];
                    pos = i + 1;
                    return true;
                }
            }
        }
        return false;
    }

    public static string NormalizeRawOcrExpression(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var sb = new System.Text.StringBuilder(raw.Length);
        foreach (char ch in raw)
        {
            sb.Append(ch switch
            {
                '０' => '0', '１' => '1', '２' => '2', '３' => '3', '４' => '4',
                '５' => '5', '６' => '6', '７' => '7', '８' => '8', '９' => '9',
                '＋' or '十' => '+',
                '－' or '−' or '一' or '—' or '–' => '-',
                '×' or '✕' or 'x' or 'X' or '·' => '*',
                '÷' or ':' => '/',
                '（' or '[' or '［' => '(',
                '）' or ']' or '］' => ')',
                '。' => '0',
                '丨' or '|' or 'l' or 'I' => '1',
                '＝' => '=',
                _ => ch
            });
        }

        string s = sb.ToString().Trim();
        if (s.EndsWith('='))
            s = s[..^1].TrimEnd();
        return s.Replace(" ", "");
    }

    private static bool IsCleanMathGlyph(string s, bool allowLetters)
    {
        if (s.Length == 0) return false;
        foreach (char ch in s)
        {
            // Decimal points '.' are detected geometrically; never let '.' win over digits in recognizer candidates.
            if (char.IsDigit(ch) || ch is '(' or ')')
                continue;
            if (allowLetters && ch is 'x' or 'y' or 'a' or 'b' or 'X' or 'Y')
                continue;
            return false;
        }
        return true;
    }

    private static string NormalizeGlyphLookalike(string s)
    {
        if (s.Length == 0) return s;
        return s switch
        {
            "丨" or "|" or "l" or "I" or "丿" or "!" or "i" => "1",
            "。" or "o" or "O" or "口" or "囗" or "〇" => "0",
            "Z" or "z" or "乙" => "2",
            "了" or "弓" => "3",
            "S" or "s" => "5",
            "b" => "6",
            "〈" or "〔" or "（" or "{" => "(",
            "〉" or "〕" or "）" or "}" => ")",
            "十" => "+",
            "一" or "—" or "–" => "-",
            "×" or "✕" => "*",
            "÷" or ":" => "/",
            "π" => "pi",
            "√" => "sqrt",
            _ => s
        };
    }

    private static string? ClassifyOperator(
        IReadOnlyList<InkStroke> strokes,
        RectD bounds,
        double lineH,
        double baselineY,
        double midLineY)
    {
        if (strokes.Count == 1)
        {
            var s = strokes[0];
            if (IsSmallDot(s, lineH) && bounds.CenterY >= baselineY - lineH * 0.42)
                return ".";

            if (IsHorizontalBar(s, minAspect: 2.2, maxAngleDeg: 22.0, minStraightness: 0.80) &&
                s.Bounds.Width >= lineH * 0.22 &&
                Math.Abs(bounds.CenterY - midLineY) <= lineH * 0.45)
                return "-";

            return null;
        }

        if (strokes.Count == 2)
        {
            var a = strokes[0];
            var b = strokes[1];

            // '+' : one horizontal + one vertical bar crossing near their centers.
            bool aH = IsHorizontalBar(a, 1.7, 26.0, 0.78);
            bool bH = IsHorizontalBar(b, 1.7, 26.0, 0.78);
            bool aV = IsVerticalBar(a, 1.7, 26.0, 0.78);
            bool bV = IsVerticalBar(b, 1.7, 26.0, 0.78);
            if ((aH && bV) || (aV && bH))
            {
                if (CentersClose(a.Bounds, b.Bounds, Math.Max(bounds.Width, bounds.Height) * 0.38))
                    return "+";
            }

            // '×' : two straight diagonal strokes with opposite slopes crossing near their centers.
            if (TryGetDiagonalAngle(a, out double angA) && TryGetDiagonalAngle(b, out double angB))
            {
                bool opposite = (angA > 18 && angB < -18) || (angA < -18 && angB > 18);
                if (opposite && CentersClose(a.Bounds, b.Bounds, Math.Max(bounds.Width, bounds.Height) * 0.40))
                    return "*";
            }

            return null;
        }

        if (strokes.Count == 3)
        {
            // '÷' : one horizontal bar + one small dot above + one small dot below.
            var bars = strokes.Where(s => IsHorizontalBar(s, 1.9, 24.0, 0.78)).ToList();
            if (bars.Count == 1)
            {
                var bar = bars[0];
                var others = strokes.Where(s => s.Id != bar.Id).ToList();
                if (others.All(o => IsSmallDot(o, lineH)))
                {
                    bool hasAbove = others.Any(o => o.Bounds.CenterY < bar.Bounds.CenterY - 2.0);
                    bool hasBelow = others.Any(o => o.Bounds.CenterY > bar.Bounds.CenterY + 2.0);
                    if (hasAbove && hasBelow)
                        return "/";
                }
            }
        }

        return null;
    }

    private static bool AreEqualsPair(InkStroke a, InkStroke b)
    {
        double avgW = (a.Bounds.Width + b.Bounds.Width) * 0.5;
        double ratio = a.Bounds.Width / Math.Max(1.0, b.Bounds.Width);
        if (ratio < 0.32 || ratio > 3.1)
            return false;

        double overlap = Math.Min(a.Bounds.Right, b.Bounds.Right) - Math.Max(a.Bounds.X, b.Bounds.X);
        double minW = Math.Min(a.Bounds.Width, b.Bounds.Width);
        if (overlap < minW * 0.30)
            return false;

        double dy = Math.Abs(a.Bounds.CenterY - b.Bounds.CenterY);
        double maxGap = Math.Max(avgW * 1.25, 72.0);
        return dy >= 2.0 && dy <= maxGap;
    }

    private static bool IsEqualsBar(InkStroke s)
    {
        if (s.Points.Count == 0) return false;
        double w = s.Bounds.Width;
        double h = Math.Max(1.0, s.Bounds.Height);
        if (w < 6.0 || w / h < 1.5) return false;

        if (!TryGetEndpoints(s, out var p0, out var p1)) return false;
        double dx = p1.X - p0.X;
        double dy = p1.Y - p0.Y;
        double angle = Math.Abs(Math.Atan2(Math.Abs(dy), Math.Abs(dx)) * 180.0 / Math.PI);
        return angle <= 30.0 && Straightness(s) >= 0.62;
    }

    private static bool CentersClose(RectD a, RectD b, double tol)
    {
        double dx = a.CenterX - b.CenterX;
        double dy = a.CenterY - b.CenterY;
        return dx * dx + dy * dy <= tol * tol;
    }

    private static bool IsSmallDot(InkStroke s, double lineH)
    {
        double maxDim = Math.Max(s.Bounds.Width, s.Bounds.Height);
        double pathLen = PathLength(s);
        return maxDim <= Math.Max(lineH * 0.24, 15.0) && pathLen <= Math.Max(lineH * 0.45, 28.0);
    }

    private static bool IsHorizontalBar(InkStroke s, double minAspect, double maxAngleDeg, double minStraightness)
    {
        if (s.Points.Count == 0) return false;
        double w = s.Bounds.Width;
        double h = Math.Max(1.0, s.Bounds.Height);
        if (w < 8.0 || w / h < minAspect) return false;

        if (!TryGetEndpoints(s, out var p0, out var p1)) return false;
        double dx = p1.X - p0.X;
        double dy = p1.Y - p0.Y;
        double angle = Math.Abs(Math.Atan2(Math.Abs(dy), Math.Abs(dx)) * 180.0 / Math.PI);
        return angle <= maxAngleDeg && Straightness(s) >= minStraightness;
    }

    private static bool IsVerticalBar(InkStroke s, double minAspect, double maxAngleDeg, double minStraightness)
    {
        if (s.Points.Count == 0) return false;
        double w = Math.Max(1.0, s.Bounds.Width);
        double h = s.Bounds.Height;
        if (h < 8.0 || h / w < minAspect) return false;

        if (!TryGetEndpoints(s, out var p0, out var p1)) return false;
        double dx = p1.X - p0.X;
        double dy = p1.Y - p0.Y;
        double angleFromVert = Math.Abs(Math.Atan2(Math.Abs(dx), Math.Abs(dy)) * 180.0 / Math.PI);
        return angleFromVert <= maxAngleDeg && Straightness(s) >= minStraightness;
    }

    private static bool TryGetDiagonalAngle(InkStroke s, out double angleDeg)
    {
        angleDeg = 0;
        if (!TryGetEndpoints(s, out var p0, out var p1)) return false;
        if (Straightness(s) < 0.65) return false;

        double dx = p1.X - p0.X;
        double dy = p1.Y - p0.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 10.0) return false;

        // Normalize direction left-to-right so slope sign is consistent.
        if (dx < 0) { dx = -dx; dy = -dy; }
        angleDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        return Math.Abs(angleDeg) >= 15.0 && Math.Abs(angleDeg) <= 78.0;
    }

    private static bool TryGetEndpoints(InkStroke s, out InkPoint p0, out InkPoint p1)
    {
        if (s.Points.Count < 2)
        {
            p0 = default;
            p1 = default;
            return false;
        }
        p0 = s.Points[0];
        p1 = s.Points[^1];
        return true;
    }

    private static double Straightness(InkStroke s)
    {
        if (s.Points.Count < 2) return 1.0;
        double path = PathLength(s);
        if (path < 1e-6) return 1.0;
        var p0 = s.Points[0];
        var p1 = s.Points[^1];
        double chord = Math.Sqrt((p1.X - p0.X) * (p1.X - p0.X) + (p1.Y - p0.Y) * (p1.Y - p0.Y));
        return Math.Clamp(chord / path, 0.0, 1.0);
    }

    private static double PathLength(InkStroke s)
    {
        double len = 0.0;
        for (int i = 1; i < s.Points.Count; i++)
        {
            double dx = s.Points[i].X - s.Points[i - 1].X;
            double dy = s.Points[i].Y - s.Points[i - 1].Y;
            len += Math.Sqrt(dx * dx + dy * dy);
        }
        return len;
    }
}
