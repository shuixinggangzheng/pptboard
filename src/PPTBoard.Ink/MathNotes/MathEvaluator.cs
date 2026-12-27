using System.Globalization;

namespace PPTBoard.Ink.MathNotes;

public static class MathEvaluator
{
    private static readonly Dictionary<string, double> Constants = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pi"] = Math.PI,
        ["e"] = Math.E
    };

    private static readonly HashSet<string> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        "sqrt", "abs", "sin", "cos", "tan", "log", "ln"
    };

    public static bool TryParseAssignment(
        string expr,
        out string varName,
        out double value,
        IReadOnlyDictionary<string, double>? variables = null)
    {
        varName = string.Empty;
        value = 0;

        string normalized = NormalizeSymbols(expr);
        int eq = normalized.IndexOf('=');
        if (eq <= 0 || eq != normalized.LastIndexOf('='))
            return false;

        string lhs = normalized[..eq].Trim();
        string rhs = normalized[(eq + 1)..].Trim();
        if (lhs.Length == 0 || rhs.Length == 0)
            return false;

        if (!IsValidIdentifier(lhs) || Constants.ContainsKey(lhs) || Functions.Contains(lhs))
            return false;

        if (!TryEvaluate(rhs, out value, out _, variables))
            return false;

        varName = lhs;
        return true;
    }

    public static bool TryEvaluate(
        string expr,
        out double value,
        out string formatted,
        IReadOnlyDictionary<string, double>? variables = null)
    {
        value = 0;
        formatted = string.Empty;

        string normalized = NormalizeSymbols(expr);
        if (string.IsNullOrWhiteSpace(normalized))
            return false;

        // Allow trailing '=' if passed directly.
        if (normalized.EndsWith('='))
            normalized = normalized[..^1].TrimEnd();

        if (string.IsNullOrWhiteSpace(normalized) || normalized.Contains('='))
            return false;

        try
        {
            var tokens = Tokenize(normalized);
            if (tokens.Count == 0)
                return false;

            var parser = new Parser(tokens, variables);
            double result = parser.ParseExpression();
            if (!parser.IsAtEnd)
                return false;

            if (double.IsNaN(result) || double.IsInfinity(result))
                return false;

            value = result;
            formatted = FormatNumber(result);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string FormatNumber(double value)
    {
        if (Math.Abs(value) < 1e-12)
            return "0";

        double roundedInt = Math.Round(value);
        if (Math.Abs(value - roundedInt) < 1e-9 && Math.Abs(roundedInt) < 1e15)
            return roundedInt.ToString("0", CultureInfo.InvariantCulture);

        double rounded = Math.Round(value, 6, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded) < 1e-12)
            return "0";

        return rounded.ToString("0.######", CultureInfo.InvariantCulture);
    }

    public static string FormatAnswerLatex(double value, string expression)
    {
        if (Math.Abs(value) < 1e-12)
            return "0";

        double roundedInt = Math.Round(value);
        if (Math.Abs(value - roundedInt) < 1e-9 && Math.Abs(roundedInt) < 1e15)
            return roundedInt.ToString("0", CultureInfo.InvariantCulture);

        string expr = expression ?? string.Empty;
        if (expr.Contains('/') && TryFindRational(value, maxDen: 100, out int num, out int den) && den >= 2)
            return num < 0 ? $@"-\frac{{{-num}}}{{{den}}}" : $@"\frac{{{num}}}{{{den}}}";

        if (expr.Contains("sqrt", StringComparison.OrdinalIgnoreCase) &&
            TryFormatSimpleRadical(value, out string radLatex))
            return radLatex;

        return FormatNumber(value);
    }

    public static string FormatLatexForDisplay(string rawLatex, string fallbackExpression)
    {
        if (string.IsNullOrWhiteSpace(rawLatex))
            return ExpressionToLatex(fallbackExpression);

        string s = rawLatex.Trim();
        // Clean spaces between digits ("1 4" -> "14"), around braces ("{ 5 }" -> "{5}"), and before '^'.
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<=\d)\s+(?=\d)", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<=\d)\s+(?=\.)", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<=\.)\s+(?=\d)", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\{\s+", "{");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+\}", "}");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*\^\s*", "^");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\\frac\s+", @"\frac");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\\sqrt\s+", @"\sqrt");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\}\s+\{", "}{");
        // Ensure brace-less single-token \frac a b / \sqrt a render cleanly in WpfMath.
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\\frac([0-9a-zA-Z])\s*([0-9a-zA-Z])", @"\frac{$1}{$2}");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\\sqrt([0-9a-zA-Z])", @"\sqrt{$1}");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        // Trim trailing noise dot/equals.
        while (s.EndsWith('=') || s.EndsWith('.'))
            s = s[..^1].TrimEnd();
        return string.IsNullOrWhiteSpace(s) ? ExpressionToLatex(fallbackExpression) : s;
    }

    private static string ExpressionToLatex(string expr)
    {
        if (string.IsNullOrWhiteSpace(expr))
            return string.Empty;

        string s = expr.Trim().Replace(" ", "");
        // Convert sqrt(...) -> \sqrt{...}
        int idx;
        while ((idx = s.IndexOf("sqrt(", StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int start = idx + 5;
            int depth = 1;
            int end = -1;
            for (int i = start; i < s.Length; i++)
            {
                if (s[i] == '(') depth++;
                else if (s[i] == ')')
                {
                    depth--;
                    if (depth == 0) { end = i; break; }
                }
            }
            if (end < 0) break;
            string inner = s[start..end];
            s = s[..idx] + @"\sqrt{" + inner + "}" + s[(end + 1)..];
        }

        s = s.Replace("*", @" \times ")
             .Replace("/", @" \div ")
             .Replace("+", " + ")
             .Replace("-", " - ");
        return System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
    }

    private static bool TryFindRational(double value, int maxDen, out int num, out int den)
    {
        num = 0;
        den = 1;
        if (double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) > 1e6)
            return false;

        int sign = value < 0 ? -1 : 1;
        double absVal = Math.Abs(value);

        for (int d = 2; d <= maxDen; d++)
        {
            double nD = absVal * d;
            int n = (int)Math.Round(nD);
            if (Math.Abs(absVal - (double)n / d) < 1e-9 && n != 0)
            {
                int g = Gcd(n, d);
                num = sign * (n / g);
                den = d / g;
                return den >= 2;
            }
        }
        return false;
    }

    private static bool TryFormatSimpleRadical(double value, out string latex)
    {
        latex = string.Empty;
        if (double.IsNaN(value) || double.IsInfinity(value))
            return false;

        double absVal = Math.Abs(value);
        double sq = absVal * absVal;
        int n = (int)Math.Round(sq);
        if (n < 2 || n > 10000 || Math.Abs(sq - n) > 1e-9)
            return false;

        int k = 1;
        int m = n;
        for (int p = 2; p * p <= m; p++)
        {
            int p2 = p * p;
            while (m % p2 == 0)
            {
                m /= p2;
                k *= p;
            }
        }

        if (m <= 1)
            return false;

        string sign = value < 0 ? "-" : string.Empty;
        latex = k == 1 ? $@"{sign}\sqrt{{{m}}}" : $@"{sign}{k}\sqrt{{{m}}}";
        return true;
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            int t = a % b;
            a = b;
            b = t;
        }
        return Math.Max(1, a);
    }

    private static string NormalizeSymbols(string raw) =>
        raw.Replace(" ", "")
           .Replace("\t", "")
           .Replace("\r", "")
           .Replace("\n", "")
           .Replace('×', '*')
           .Replace('✕', '*')
           .Replace('·', '*')
           .Replace('÷', '/')
           .Replace('−', '-')
           .Replace('–', '-')
           .Replace('—', '-')
           .Replace('（', '(')
           .Replace('）', ')')
           .Replace('［', '(')
           .Replace('］', ')')
           .Replace('[', '(')
           .Replace(']', ')')
           .Replace("π", "pi")
           .Replace("√", "sqrt")
           .Replace('＝', '=')
           .Replace('＋', '+');

    private static bool IsValidIdentifier(string s)
    {
        if (s.Length == 0 || !char.IsLetter(s[0]))
            return false;
        for (int i = 1; i < s.Length; i++)
        {
            if (!char.IsLetterOrDigit(s[i]) && s[i] != '_')
                return false;
        }
        return true;
    }

    private enum TokenKind { Number, Ident, Op, LParen, RParen }

    private readonly record struct Token(TokenKind Kind, string Text, double Number = 0);

    private static List<Token> Tokenize(string s)
    {
        var raw = new List<Token>();
        int i = 0;
        while (i < s.Length)
        {
            char ch = s[i];
            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            if (char.IsDigit(ch) || ch == '.')
            {
                int start = i;
                bool seenDot = false;
                while (i < s.Length && (char.IsDigit(s[i]) || (!seenDot && s[i] == '.')))
                {
                    if (s[i] == '.') seenDot = true;
                    i++;
                }
                string numStr = s[start..i];
                if (!double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                    throw new FormatException($"Invalid number '{numStr}'");
                raw.Add(new Token(TokenKind.Number, numStr, num));
                continue;
            }

            if (char.IsLetter(ch))
            {
                int start = i;
                while (i < s.Length && char.IsLetter(s[i]))
                    i++;
                string word = s[start..i];
                if (Functions.Contains(word) || Constants.ContainsKey(word))
                {
                    raw.Add(new Token(TokenKind.Ident, word));
                }
                else
                {
                    // Split unknown multi-letter strings into single-letter variables for implicit multiplication (e.g. xy -> x * y).
                    foreach (char c in word)
                        raw.Add(new Token(TokenKind.Ident, c.ToString()));
                }
                continue;
            }

            switch (ch)
            {
                case '+':
                case '-':
                case '*':
                case '/':
                case '%':
                case '^':
                    raw.Add(new Token(TokenKind.Op, ch.ToString()));
                    i++;
                    break;
                case '(':
                    raw.Add(new Token(TokenKind.LParen, "("));
                    i++;
                    break;
                case ')':
                    raw.Add(new Token(TokenKind.RParen, ")"));
                    i++;
                    break;
                default:
                    throw new FormatException($"Unexpected char '{ch}'");
            }
        }

        // Insert implicit '*' tokens: 2(3+4), (1+2)(3+4), 2x, 3pi, x(2), (2)x, 2sqrt(9)
        var result = new List<Token>(raw.Count * 2);
        for (int k = 0; k < raw.Count; k++)
        {
            var cur = raw[k];
            if (k > 0)
            {
                var prev = raw[k - 1];
                bool prevEndsValue = prev.Kind is TokenKind.Number or TokenKind.RParen ||
                                     (prev.Kind == TokenKind.Ident && !Functions.Contains(prev.Text));
                bool curStartsValue = cur.Kind is TokenKind.Number or TokenKind.LParen or TokenKind.Ident;
                if (prevEndsValue && curStartsValue)
                    result.Add(new Token(TokenKind.Op, "*"));
            }
            result.Add(cur);
        }
        return result;
    }

    private sealed class Parser(IReadOnlyList<Token> tokens, IReadOnlyDictionary<string, double>? vars)
    {
        private int _pos;

        public bool IsAtEnd => _pos >= tokens.Count;
        private Token Current => tokens[_pos];

        public double ParseExpression()
        {
            double left = ParseTerm();
            while (!IsAtEnd && Current.Kind == TokenKind.Op && (Current.Text == "+" || Current.Text == "-"))
            {
                string op = Current.Text;
                _pos++;
                double right = ParseTerm();
                left = op == "+" ? left + right : left - right;
            }
            return left;
        }

        private double ParseTerm()
        {
            double left = ParseUnary();
            while (!IsAtEnd && Current.Kind == TokenKind.Op && (Current.Text == "*" || Current.Text == "/" || Current.Text == "%"))
            {
                string op = Current.Text;
                _pos++;
                double right = ParseUnary();
                if (op == "*") left *= right;
                else if (op == "/")
                {
                    if (Math.Abs(right) < 1e-15)
                        throw new DivideByZeroException();
                    left /= right;
                }
                else
                {
                    if (Math.Abs(right) < 1e-15)
                        throw new DivideByZeroException();
                    left %= right;
                }
            }
            return left;
        }

        private double ParseUnary()
        {
            if (!IsAtEnd && Current.Kind == TokenKind.Op && (Current.Text == "+" || Current.Text == "-"))
            {
                string op = Current.Text;
                _pos++;
                double val = ParseUnary();
                return op == "-" ? -val : val;
            }
            return ParsePower();
        }

        private double ParsePower()
        {
            double baseVal = ParsePrimary();
            if (!IsAtEnd && Current.Kind == TokenKind.Op && Current.Text == "^")
            {
                _pos++;
                // Right-associative: 2^3^2 == 2^(3^2)
                double exp = ParseUnary();
                return Math.Pow(baseVal, exp);
            }
            return baseVal;
        }

        private double ParsePrimary()
        {
            if (IsAtEnd)
                throw new FormatException("Unexpected end of expression");

            var tok = Current;
            if (tok.Kind == TokenKind.Number)
            {
                _pos++;
                return tok.Number;
            }

            if (tok.Kind == TokenKind.LParen)
            {
                _pos++;
                double inner = ParseExpression();
                if (IsAtEnd || Current.Kind != TokenKind.RParen)
                    throw new FormatException("Missing ')'");
                _pos++;
                return inner;
            }

            if (tok.Kind == TokenKind.Ident)
            {
                _pos++;
                if (Constants.TryGetValue(tok.Text, out double cVal))
                    return cVal;

                if (Functions.Contains(tok.Text))
                {
                    double arg;
                    if (!IsAtEnd && Current.Kind == TokenKind.LParen)
                    {
                        _pos++;
                        arg = ParseExpression();
                        if (IsAtEnd || Current.Kind != TokenKind.RParen)
                            throw new FormatException("Missing ')' after function");
                        _pos++;
                    }
                    else
                    {
                        arg = ParsePower();
                    }

                    return tok.Text.ToLowerInvariant() switch
                    {
                        "sqrt" => arg < 0 ? double.NaN : Math.Sqrt(arg),
                        "abs" => Math.Abs(arg),
                        "sin" => Math.Sin(arg),
                        "cos" => Math.Cos(arg),
                        "tan" => Math.Tan(arg),
                        "log" => arg <= 0 ? double.NaN : Math.Log10(arg),
                        "ln" => arg <= 0 ? double.NaN : Math.Log(arg),
                        _ => throw new FormatException($"Unknown function '{tok.Text}'")
                    };
                }

                if (vars is not null && vars.TryGetValue(tok.Text, out double v))
                    return v;

                throw new FormatException($"Unknown variable '{tok.Text}'");
            }

            throw new FormatException($"Unexpected token '{tok.Text}'");
        }
    }
}
