using System.IO.Compression;
using System.Text;
using PPTBoard.Core.Tools;
using Xunit;

namespace PPTBoard.Core.Tests;

public sealed class RosterParserTests
{
    [Fact]
    public void CleanName_StripsParentSuffixesAndDeduplicates()
    {
        string raw = """
            群成员
            A(2人)
            1. 张三爸爸
            2. 张三妈妈
            李四的家长
            李四父亲
            王五（妈妈）
            赵六妈
            陈七
            13800138000
            姓名
            """;

        var names = RosterParser.ParseText(raw);
        Assert.Equal(["张三", "李四", "王五", "赵六", "陈七"], names);
    }

    [Fact]
    public void ParseFile_ReadsCsvAndXlsx()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "pptboard_roster_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string csvPath = Path.Combine(tmpDir, "class.csv");
            File.WriteAllText(csvPath, "序号,姓名\n1,林一爸爸\n2,林一妈妈\n3,周二家长\n", Encoding.UTF8);
            Assert.Equal(["林一", "周二"], RosterParser.ParseFile(csvPath));

            string xlsxPath = Path.Combine(tmpDir, "class.xlsx");
            using (var zip = ZipFile.Open(xlsxPath, ZipArchiveMode.Create))
            {
                var ss = zip.CreateEntry("xl/sharedStrings.xml");
                using (var sw = new StreamWriter(ss.Open(), Encoding.UTF8))
                    sw.Write("""<?xml version="1.0" encoding="UTF-8"?><sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>姓名</t></si><si><t>孙三爸爸</t></si><si><t>孙三妈妈</t></si><si><t>吴四</t></si></sst>""");

                var sh = zip.CreateEntry("xl/worksheets/sheet1.xml");
                using (var sw = new StreamWriter(sh.Open(), Encoding.UTF8))
                    sw.Write("""<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="s"><v>0</v></c></row><row r="2"><c r="A2" t="s"><v>1</v></c></row><row r="3"><c r="A3" t="s"><v>2</v></c></row><row r="4"><c r="A4" t="s"><v>3</v></c></row></sheetData></worksheet>""");
            }
            Assert.Equal(["孙三", "吴四"], RosterParser.ParseFile(xlsxPath));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }
}