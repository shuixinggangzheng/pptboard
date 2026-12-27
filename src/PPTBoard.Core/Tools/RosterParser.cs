using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PPTBoard.Core.Tools;

public static partial class RosterParser
{
    private static readonly string[] MultiCharParentSuffixes =
    [
        "的爸爸", "的妈妈", "的家长", "的父亲", "的母亲",
        "的爷爷", "的奶奶", "的外公", "的外婆", "的姥爷", "的姥姥",
        "的叔叔", "的阿姨", "的姑姑", "的舅舅", "的哥哥", "的姐姐",
        "爸爸", "妈妈", "家长", "父亲", "母亲",
        "爷爷", "奶奶", "外公", "外婆", "姥爷", "姥姥",
        "叔叔", "阿姨", "姑姑", "舅舅", "家属", "监护人"
    ];

    private static readonly HashSet<string> IgnoredHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "姓名", "名字", "学生", "学生姓名", "学员姓名", "成员", "群成员", "昵称", "备注",
        "序号", "学号", "编号", "班级", "性别", "电话", "手机", "手机号", "联系方式", "家长",
        "name", "student", "id", "no", "number", "phone", "class"
    };

    [GeneratedRegex(@"^\s*\d+[\.\、\)\）\-\s]+")]
    private static partial Regex LeadingNumberRegex();

    [GeneratedRegex(@"[\(\（\[【][^)\）\]】]*[\)\）\]】]\s*$")]
    private static partial Regex TrailingBracketRegex();

    [GeneratedRegex(@"^[A-Za-z]\s*[\(\（]\s*\d+\s*人\s*[\)\）]$")]
    private static partial Regex GroupHeaderRegex();

    [GeneratedRegex(@"^[\d\-\+\s\.]+$")]
    private static partial Regex NumericOnlyRegex();

    [GeneratedRegex(@"[\r\n,，;；\t]+")]
    private static partial Regex TokenSplitRegex();

    public static string? CleanName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim().Trim('"', '\'', '“', '”', '‘', '’', '\uFEFF');
        if (s.Length == 0 || GroupHeaderRegex().IsMatch(s))
            return null;

        s = LeadingNumberRegex().Replace(s, "").Trim();

        // Strip trailing parenthetical annotations such as "张三(爸爸)" or "李四（家长）"
        string prev;
        do
        {
            prev = s;
            s = TrailingBracketRegex().Replace(s, "").Trim();
        } while (s != prev && s.Length > 0);

        // Strip parent/relative suffixes iteratively (e.g. "张三爸爸", "李四的妈妈", "王五家长")
        bool stripped;
        do
        {
            stripped = false;
            foreach (string suffix in MultiCharParentSuffixes)
            {
                if (s.Length > suffix.Length + 1 && s.EndsWith(suffix, StringComparison.Ordinal))
                {
                    s = s[..^suffix.Length].TrimEnd(' ', '-', '_', '·', '的');
                    stripped = true;
                    break;
                }
            }
            if (!stripped && s.Length >= 3 && (s.EndsWith('爸') || s.EndsWith('妈')))
            {
                s = s[..^1].TrimEnd(' ', '-', '_', '·', '的');
                stripped = true;
            }
        } while (stripped);

        s = s.Trim();
        if (s.Length < 2 || s.Length > 16)
            return null;
        if (IgnoredHeaders.Contains(s) || NumericOnlyRegex().IsMatch(s))
            return null;

        return s;
    }

    public static IReadOnlyList<string> ParseLines(IEnumerable<string> lines)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            foreach (string token in TokenSplitRegex().Split(line))
            {
                string? cleaned = CleanName(token);
                if (cleaned is not null && seen.Add(cleaned))
                    result.Add(cleaned);
            }
        }

        return result;
    }

    public static IReadOnlyList<string> ParseText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];
        return ParseLines(text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    public static IReadOnlyList<string> ParseFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return [];

        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase))
            return ParseXlsx(path);

        byte[] bytes = File.ReadAllBytes(path);
        string text = DecodeText(bytes);
        return ParseText(text);
    }

    private static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            try
            {
                return Encoding.GetEncoding(936).GetString(bytes);
            }
            catch
            {
                return Encoding.UTF8.GetString(bytes);
            }
        }
    }

    private static IReadOnlyList<string> ParseXlsx(string path)
    {
        using var zip = ZipFile.OpenRead(path);

        var sharedStrings = new List<string>();
        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry is not null)
        {
            using var s = ssEntry.Open();
            var doc = XDocument.Load(s);
            XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var si in doc.Descendants(ns + "si"))
            {
                var sb = new StringBuilder();
                foreach (var t in si.Descendants(ns + "t"))
                    sb.Append(t.Value);
                sharedStrings.Add(sb.ToString());
            }
        }

        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) &&
                                               e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        if (sheetEntry is null)
            return [];

        var tokens = new List<string>();
        using (var s = sheetEntry.Open())
        {
            var doc = XDocument.Load(s);
            XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var cell in doc.Descendants(ns + "c"))
            {
                string? type = cell.Attribute("t")?.Value;
                if (type == "s")
                {
                    string? idxText = cell.Element(ns + "v")?.Value;
                    if (int.TryParse(idxText, out int idx) && idx >= 0 && idx < sharedStrings.Count)
                        tokens.Add(sharedStrings[idx]);
                }
                else if (type == "inlineStr")
                {
                    var sb = new StringBuilder();
                    foreach (var t in cell.Descendants(ns + "t"))
                        sb.Append(t.Value);
                    tokens.Add(sb.ToString());
                }
                else
                {
                    string? v = cell.Element(ns + "v")?.Value;
                    if (!string.IsNullOrWhiteSpace(v))
                        tokens.Add(v);
                }
            }
        }

        return ParseLines(tokens);
    }
}