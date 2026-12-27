using PPTBoard.Core.Models;
using PPTBoard.Ink;
using PPTBoard.Ink.MathNotes;
using Xunit;

namespace PPTBoard.Ink.Tests;

public sealed class MathNotesTests
{
    private static InkStroke MakeStroke(long id, params (double X, double Y)[] pts)
    {
        var s = new InkStroke(id, new PenStyle(InkColor.Red, 4));
        for (int i = 0; i < pts.Length; i++)
            s.AddPoint(pts[i].X, pts[i].Y, 0.5f, i * 16.0);
        return s;
    }

    [Theory]
    [InlineData("12+34", "46")]
    [InlineData("15-7", "8")]
    [InlineData("7×8", "56")]
    [InlineData("24÷6", "4")]
    [InlineData("2+3*4", "14")]
    [InlineData("(2+3)*4", "20")]
    [InlineData("2(3+4)", "14")]
    [InlineData("2^3", "8")]
    [InlineData("0.1+0.2", "0.3")]
    [InlineData("sqrt(16)", "4")]
    [InlineData("-5+12", "7")]
    [InlineData("12+34=", "46")]
    public void Evaluator_ComputesExpectedResults(string expr, string expected)
    {
        Assert.True(MathEvaluator.TryEvaluate(expr, out _, out string formatted));
        Assert.Equal(expected, formatted);
    }

    [Fact]
    public void Evaluator_RejectsDivisionByZeroAndGarbage()
    {
        Assert.False(MathEvaluator.TryEvaluate("5/0", out _, out _));
        Assert.False(MathEvaluator.TryEvaluate("hello", out _, out _));
        Assert.False(MathEvaluator.TryEvaluate("2+", out _, out _));
    }

    [Fact]
    public void Evaluator_SupportsVariableAssignmentAndLookup()
    {
        Assert.True(MathEvaluator.TryParseAssignment("x = 5", out string name, out double val));
        Assert.Equal("x", name);
        Assert.Equal(5.0, val);

        var vars = new Dictionary<string, double> { [name] = val };
        Assert.True(MathEvaluator.TryEvaluate("2x + 3", out _, out string formatted, vars));
        Assert.Equal("13", formatted);
    }

    [Fact]
    public void DetectTrailingEquals_FindsEquationAndLhs()
    {
        var strokes = new List<InkStroke>
        {
            MakeStroke(1, (40, 40), (40, 120)),       // 1
            MakeStroke(2, (80, 80), (120, 80)),       // + h
            MakeStroke(3, (100, 60), (100, 100)),     // + v
            MakeStroke(4, (150, 40), (150, 120)),     // 1
            MakeStroke(5, (190, 70), (235, 70)),      // = top
            MakeStroke(6, (190, 95), (235, 95)),      // = bot
        };

        var match = MathStrokeAnalyzer.DetectTrailingEquals(strokes);
        Assert.NotNull(match);
        Assert.Equal(4, match.LhsStrokes.Count);
        Assert.Equal(6, match.SourceStrokeIds.Count);
    }

    [Fact]
    public void DetectTrailingEquals_IgnoresSingleDash()
    {
        var strokes = new List<InkStroke>
        {
            MakeStroke(1, (40, 40), (40, 120)),
            MakeStroke(2, (80, 80), (120, 80)),
            MakeStroke(3, (150, 40), (150, 120)),
        };
        Assert.Null(MathStrokeAnalyzer.DetectTrailingEquals(strokes));
    }

    [Fact]
    public void SegmentIntoNodes_ClassifiesAllFourOperators()
    {
        var plus = new[] { MakeStroke(1, (10, 50), (50, 50)), MakeStroke(2, (30, 30), (30, 70)) };
        Assert.Contains(MathStrokeAnalyzer.SegmentIntoNodes(plus, 60), n => n is OperatorNode op && op.Symbol == "+");

        var minus = new[] { MakeStroke(3, (10, 50), (50, 50)) };
        Assert.Contains(MathStrokeAnalyzer.SegmentIntoNodes(minus, 60), n => n is OperatorNode op && op.Symbol == "-");

        var times = new[] { MakeStroke(4, (10, 30), (50, 70)), MakeStroke(5, (50, 30), (10, 70)) };
        Assert.Contains(MathStrokeAnalyzer.SegmentIntoNodes(times, 60), n => n is OperatorNode op && op.Symbol == "*");

        var div = new[] { MakeStroke(6, (10, 50), (50, 50)), MakeStroke(7, (29, 32), (31, 34)), MakeStroke(8, (29, 66), (31, 68)) };
        Assert.Contains(MathStrokeAnalyzer.SegmentIntoNodes(div, 60), n => n is OperatorNode op && op.Symbol == "/");
    }

    [Fact]
    public void SegmentIntoNodes_DetectsFractionAndSuperscript()
    {
        var frac = new[]
        {
            MakeStroke(1, (20, 20), (20, 55)),      // numerator '1'
            MakeStroke(2, (0, 68), (50, 68)),       // fraction bar
            MakeStroke(3, (10, 85), (40, 85), (10, 120), (40, 120)) // denominator '2'
        };
        var fracNodes = MathStrokeAnalyzer.SegmentIntoNodes(frac, 100);
        Assert.Single(fracNodes);
        Assert.IsType<FractionNode>(fracNodes[0]);

        var sup = new[]
        {
            MakeStroke(4, (10, 50), (40, 50), (10, 120), (40, 120)), // base '2'
            MakeStroke(5, (55, 25), (75, 25), (55, 55), (75, 55))    // superscript '3'
        };
        var supNodes = MathStrokeAnalyzer.SegmentIntoNodes(sup, 80);
        Assert.Equal(2, supNodes.Count);
        Assert.True(supNodes[1].IsSuperscript);
    }

    [Fact]
    public void PickBestMathToken_NormalizesChineseLookalikes()
    {
        Assert.Equal("0", MathStrokeAnalyzer.PickBestMathToken(["。", "0", "o"]));
        Assert.Equal("1", MathStrokeAnalyzer.PickBestMathToken(["丨", "丿"]));
        Assert.Equal("3", MathStrokeAnalyzer.PickBestMathToken(["了", "弓"]));
        Assert.Equal("5", MathStrokeAnalyzer.PickBestMathToken(["S", "s"]));
        Assert.Equal("2", MathStrokeAnalyzer.PickBestMathToken(["乙"]));
    }

    [Fact]
    public void ErasingOrUndoingEquationStroke_PrunesMathAnnotation()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 20, 50); engine.PointerMove(1, 80, 50); engine.PointerUp(1);
        long id = engine.Document.CurrentPage.Strokes[0].Id;

        engine.UpsertMathAnnotation(new MathAnnotation
        {
            Expression = "1+2",
            FormattedAnswer = "3",
            EqualsBounds = new RectD(90, 40, 30, 20),
            SourceStrokeIds = [id]
        });
        Assert.Single(engine.Document.CurrentPage.MathAnnotations);

        engine.Undo();
        Assert.Empty(engine.Document.CurrentPage.MathAnnotations);

        // Re-add and verify eraser prunes annotation too
        engine.PointerDown(1, 20, 50); engine.PointerMove(1, 80, 50); engine.PointerUp(1);
        long id2 = engine.Document.CurrentPage.Strokes[0].Id;
        engine.UpsertMathAnnotation(new MathAnnotation
        {
            Expression = "1+2",
            FormattedAnswer = "3",
            EqualsBounds = new RectD(90, 40, 30, 20),
            SourceStrokeIds = [id2]
        });
        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 50, 50);
        engine.PointerUp(2);
        Assert.Empty(engine.Document.CurrentPage.MathAnnotations);
    }

    [Fact]
    public void DetectTrailingEquals_IsolatesStackedMultiLineEquations()
    {
        var strokes = new List<InkStroke>();
        long nextId = 1;
        InkStroke Add(params (double X, double Y)[] pts)
        {
            var s = MakeStroke(nextId++, pts);
            strokes.Add(s);
            return s;
        }

        // Row 1 (y: 60..130): 4 × 4 =
        var row1 = new HashSet<long>
        {
            Add((520, 62), (485, 108), (540, 108)).Id,
            Add((520, 65), (520, 128)).Id,
            Add((565, 75), (605, 115)).Id,
            Add((605, 75), (565, 115)).Id,
            Add((655, 62), (625, 108), (675, 108)).Id,
            Add((655, 65), (655, 128)).Id,
            Add((695, 86), (735, 86)).Id,
            Add((695, 104), (735, 104)).Id,
        };

        // Row 2 (y: 185..265): 11 + 21 = (with wide 130px '=')
        var row2 = new HashSet<long>
        {
            Add((220, 188), (225, 260)).Id,
            Add((265, 188), (270, 260)).Id,
            Add((305, 224), (365, 224)).Id,
            Add((335, 195), (335, 255)).Id,
            Add((400, 195), (425, 190), (420, 215), (395, 255), (435, 255)).Id,
            Add((465, 188), (470, 260)).Id,
            Add((500, 212), (630, 212)).Id,
            Add((500, 238), (630, 238)).Id,
        };

        var m2 = MathStrokeAnalyzer.DetectTrailingEquals(strokes);
        Assert.NotNull(m2);
        Assert.Equal(row2, m2.SourceStrokeIds);
        Assert.DoesNotContain(m2.SourceStrokeIds, id => row1.Contains(id));

        // Row 3 (y: 315..395): 14 × 23 =
        var row3 = new HashSet<long>
        {
            Add((290, 318), (290, 390)).Id,
            Add((355, 318), (320, 365), (370, 365)).Id,
            Add((355, 322), (355, 390)).Id,
            Add((400, 332), (440, 372)).Id,
            Add((440, 332), (400, 372)).Id,
            Add((475, 325), (505, 320), (495, 350), (470, 385), (510, 385)).Id,
            Add((530, 320), (555, 320), (540, 350), (560, 370), (535, 390)).Id,
            Add((590, 344), (635, 344)).Id,
            Add((590, 366), (635, 366)).Id,
        };

        var m3 = MathStrokeAnalyzer.DetectTrailingEquals(strokes);
        Assert.NotNull(m3);
        Assert.Equal(row3, m3.SourceStrokeIds);
        Assert.DoesNotContain(m3.SourceStrokeIds, id => row1.Contains(id) || row2.Contains(id));
    }

    [Fact]
    public void DetectTrailingEquals_ExcludesAlreadySolvedAnnotationStrokes()
    {
        var s1 = MakeStroke(1, (40, 40), (40, 120));
        var s2 = MakeStroke(2, (80, 80), (120, 80));
        var s3 = MakeStroke(3, (100, 60), (100, 100));
        var s4 = MakeStroke(4, (150, 40), (150, 120));
        var s5 = MakeStroke(5, (190, 70), (235, 70));
        var s6 = MakeStroke(6, (190, 95), (235, 95));

        var excluded = new HashSet<long> { 1, 2, 3, 4 };
        var match = MathStrokeAnalyzer.DetectTrailingEquals([s1, s2, s3, s4, s5, s6], excluded);
        Assert.Null(match);

        var partialExcluded = new HashSet<long> { 1 };
        var match2 = MathStrokeAnalyzer.DetectTrailingEquals([s1, s2, s3, s4, s5, s6], partialExcluded);
        Assert.NotNull(match2);
        Assert.DoesNotContain(1L, match2.SourceStrokeIds);
    }

    [Theory]
    [InlineData(@"4 \times 4", "4*4", "16")]
    [InlineData(@"1 1 + 2 1", "11+21", "32")]
    [InlineData(@"1 4 \times 2 3", "14*23", "322")]
    [InlineData(@"1 6 \times 2 1 .", "16*21", "336")]
    [InlineData(@"\frac{12}{4} + 5", "((12)/(4))+5", "8")]
    [InlineData(@"\frac{4}{31} \times \frac{31}{4}", "((4)/(31))*((31)/(4))", "1")]
    [InlineData(@"\frac 1 2 + \frac 3 4", "((1)/(2))+((3)/(4))", "1.25")]
    [InlineData(@"\sqrt{3} \times \sqrt{3}", "sqrt(3)*sqrt(3)", "3")]
    [InlineData(@"\sqrt 3 \times \sqrt 3", "sqrt(3)*sqrt(3)", "3")]
    [InlineData(@"\sqrt[3]{8} + 1", "((8)^(1/(3)))+1", "3")]
    [InlineData(@"| -5 | + 2", "abs(-5)+2", "7")]
    [InlineData(@"2^{3} + 3^{2}", "2^(3)+3^(2)", "17")]
    [InlineData(@"2^{3} + \sqrt{16}", "2^(3)+sqrt(16)", "12")]
    [InlineData(@"1 4 x 2 3", "14*23", "322")]
    public void LatexToExpression_ConvertsArithmeticFractionsPowersAndSqrt(
        string latex, string expectedExpr, string expectedValue)
    {
        string expr = MathStrokeAnalyzer.LatexToExpression(latex);
        Assert.Equal(expectedExpr, expr);
        Assert.True(MathEvaluator.TryEvaluate(expr, out _, out string formatted));
        Assert.Equal(expectedValue, formatted);
    }

    [Fact]
    public void SegmentIntoNodes_DetectsCurvedTimesAndKeepsAdjacentDigitsSeparate()
    {
        // Adjacent non-overlapping digits '1' and '4' (visual gap ~2.8px outside stroke width padding) must remain separate GlyphNodes.
        var adjacent = new[]
        {
            MakeStroke(1, (10, 40), (10, 120)),
            MakeStroke(2, (18, 40), (18, 85), (48, 85)),
            MakeStroke(3, (41, 42), (41, 120)),
        };
        var adjNodes = MathStrokeAnalyzer.SegmentIntoNodes(adjacent, 80);
        Assert.True(adjNodes.Count >= 2);

        // Slightly curved '×' (straightness ~0.88, still < 100%)
        var curvedTimes = new[]
        {
            MakeStroke(4, (10, 30), (28, 52), (50, 70)),
            MakeStroke(5, (50, 30), (30, 47), (10, 70)),
        };
        Assert.Contains(MathStrokeAnalyzer.SegmentIntoNodes(curvedTimes, 60), n => n is OperatorNode op && op.Symbol == "*");
    }

    [Fact]
    public void DetectTrailingEquals_CapturesMultiFractionExpression()
    {
        var strokes = new List<InkStroke>();
        long nextId = 1;
        InkStroke Add(params (double X, double Y)[] pts)
        {
            var s = MakeStroke(nextId++, pts);
            strokes.Add(s);
            return s;
        }

        // Row 2 below (1 + 1 =) written FIRST so we ensure it is excluded when solving Row 1 above.
        var lowerEq = new HashSet<long>
        {
            Add((350, 320), (350, 375)).Id,
            Add((370, 348), (400, 348)).Id,
            Add((385, 332), (385, 364)).Id,
            Add((418, 320), (418, 375)).Id,
            Add((435, 340), (470, 340)).Id,
            Add((435, 358), (470, 358)).Id,
        };

        // Row 1: 4/31 × 31/4 =
        var fracEq = new HashSet<long>
        {
            // 4 (numerator)
            Add((92, 65), (72, 100), (108, 100)).Id,
            Add((95, 68), (95, 118)).Id,
            // fraction bar 1
            Add((68, 134), (128, 134)).Id,
            // 31 (denominator)
            Add((75, 150), (95, 150), (88, 170), (98, 185), (75, 195)).Id,
            Add((112, 148), (112, 196)).Id,
            // ×
            Add((152, 118), (186, 152)).Id,
            Add((186, 118), (152, 152)).Id,
            // 31 (numerator)
            Add((215, 68), (235, 68), (228, 90), (238, 106), (215, 116)).Id,
            Add((252, 66), (252, 116)).Id,
            // fraction bar 2
            Add((208, 134), (268, 134)).Id,
            // 4 (denominator)
            Add((242, 150), (218, 182), (256, 182)).Id,
            Add((242, 152), (242, 198)).Id,
            // =
            Add((295, 122), (345, 122)).Id,
            Add((295, 144), (345, 144)).Id,
        };

        var match = MathStrokeAnalyzer.DetectTrailingEquals(strokes);
        Assert.NotNull(match);
        Assert.Equal(fracEq, match.SourceStrokeIds);
        Assert.DoesNotContain(match.SourceStrokeIds, id => lowerEq.Contains(id));
    }

    [Fact]
    public void HasFractionBar_And_HasRadicalStroke_DetectStructures()
    {
        var frac = new[]
        {
            MakeStroke(1, (20, 20), (20, 52)),      // '1'
            MakeStroke(2, (5, 66), (42, 66)),       // narrow fraction bar (37px)
            MakeStroke(3, (12, 82), (36, 82), (12, 118), (36, 118)), // '2'
        };
        Assert.True(MathStrokeAnalyzer.HasFractionBar(frac));
        Assert.False(MathStrokeAnalyzer.HasRadicalStroke(frac));

        var div = new[]
        {
            MakeStroke(4, (10, 50), (50, 50)),
            MakeStroke(5, (29, 32), (31, 34)),
            MakeStroke(6, (29, 66), (31, 68)),
        };
        Assert.False(MathStrokeAnalyzer.HasFractionBar(div));

        var radical = new[]
        {
            MakeStroke(7, (20, 65), (32, 58), (46, 98), (66, 22), (128, 22)),
            MakeStroke(8, (82, 42), (106, 40), (106, 56), (88, 65), (108, 76), (102, 94), (80, 92)),
        };
        Assert.True(MathStrokeAnalyzer.HasRadicalStroke(radical));
        Assert.False(MathStrokeAnalyzer.HasFractionBar(radical));
    }

    [Fact]
    public void DetectTrailingEquals_IsolatesStackedFractionEquations()
    {
        var strokes = new List<InkStroke>();
        long nextId = 1;
        InkStroke Add(params (double X, double Y)[] pts)
        {
            var s = MakeStroke(nextId++, pts);
            strokes.Add(s);
            return s;
        }

        // Row 1 (small 5/4 × 4/5 =, y: 270..390)
        var row1 = new HashSet<long>
        {
            Add((95, 278), (75, 278), (74, 298), (94, 300), (96, 314), (76, 318)).Id,
            Add((68, 326), (106, 326)).Id,
            Add((88, 336), (72, 360), (98, 360)).Id,
            Add((88, 338), (88, 372)).Id,
            Add((116, 318), (138, 338)).Id,
            Add((138, 318), (116, 338)).Id,
            Add((160, 278), (144, 302), (170, 302)).Id,
            Add((160, 280), (160, 316)).Id,
            Add((142, 326), (180, 326)).Id,
            Add((170, 336), (150, 336), (148, 356), (168, 358), (172, 370), (150, 374)).Id,
            Add((192, 320), (218, 320)).Id,
            Add((192, 334), (218, 334)).Id,
        };

        // Row 2 directly below (large 5/4 × 4/5 =, y: 400..555)
        var row2 = new HashSet<long>
        {
            Add((100, 405), (72, 405), (70, 434), (98, 436), (102, 456), (72, 462)).Id,
            Add((60, 476), (122, 476)).Id,
            Add((96, 490), (70, 526), (112, 526)).Id,
            Add((96, 492), (96, 548)).Id,
            Add((142, 462), (172, 492)).Id,
            Add((172, 462), (142, 492)).Id,
            Add((218, 404), (190, 442), (234, 442)).Id,
            Add((218, 406), (218, 462)).Id,
            Add((184, 476), (246, 476)).Id,
            Add((228, 490), (196, 490), (194, 518), (226, 522), (230, 542), (196, 548)).Id,
            Add((274, 464), (324, 464)).Id,
            Add((274, 486), (324, 486)).Id,
        };

        var match = MathStrokeAnalyzer.DetectTrailingEquals(strokes);
        Assert.NotNull(match);
        Assert.Equal(row2, match.SourceStrokeIds);
        Assert.DoesNotContain(match.SourceStrokeIds, id => row1.Contains(id));
    }

    [Theory]
    [InlineData("1/2+1/3", @"\frac{5}{6}")]
    [InlineData("sqrt(2)+sqrt(2)", @"2\sqrt{2}")]
    [InlineData("sqrt(2)*sqrt(3)", @"\sqrt{6}")]
    [InlineData("((4)/(31))*((31)/(4))", "1")]
    [InlineData("sqrt(3)*sqrt(3)", "3")]
    public void FormatAnswerLatex_ProducesFractionsAndSimpleRadicals(string expr, string expectedLatex)
    {
        Assert.True(MathEvaluator.TryEvaluate(expr, out double val, out _));
        Assert.Equal(expectedLatex, MathEvaluator.FormatAnswerLatex(val, expr));
    }

    [Fact]
    public void ConvertMathAnnotationToLatex_ReplacesStrokesAndSupportsUndoAndErase()
    {
        var engine = new InkEngine();
        engine.PointerDown(1, 20, 50); engine.PointerMove(1, 80, 50); engine.PointerUp(1);
        engine.PointerDown(1, 100, 40); engine.PointerMove(1, 140, 40); engine.PointerUp(1);
        engine.PointerDown(1, 100, 60); engine.PointerMove(1, 140, 60); engine.PointerUp(1);

        var ids = new HashSet<long>(engine.Document.CurrentPage.Strokes.Select(s => s.Id));
        var ann = new MathAnnotation
        {
            Expression = "1/2+1/3",
            FormattedAnswer = "0.833333",
            ExpressionLatex = @"\frac{1}{2} + \frac{1}{3}",
            AnswerLatex = @"\frac{5}{6}",
            EqualsBounds = new RectD(100, 40, 40, 20),
            EquationBounds = new RectD(20, 40, 120, 20),
            SourceStrokeIds = ids
        };
        engine.UpsertMathAnnotation(ann);

        Assert.True(engine.ConvertMathAnnotationToLatex(ann.Id));
        Assert.Empty(engine.Document.CurrentPage.Strokes);
        Assert.True(ann.ReplaceHandwritingWithLatex);
        Assert.True(ann.IsCommitted);

        // Undo restores original strokes and reverts annotation back to non-replaced preview.
        Assert.True(engine.Undo());
        Assert.Equal(3, engine.Document.CurrentPage.Strokes.Count);
        Assert.False(ann.ReplaceHandwritingWithLatex);
        Assert.False(ann.IsCommitted);

        // Re-convert, then erase directly by hitting EquationBounds.
        Assert.True(engine.ConvertMathAnnotationToLatex(ann.Id));
        engine.SetTool(InkTool.Eraser);
        engine.PointerDown(2, 60, 50);
        engine.PointerUp(2);
        Assert.Empty(engine.Document.CurrentPage.MathAnnotations);
    }
}
