using System.IO.Compression;
using System.Text;
using ScriptureCompare.Core;

// Synthetic fixtures only. The real eBible translations remain outside the test project.
static class VplImportTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("VPL XML 保留合节范围，空节点不冒充正文", ReadsBridgeAndEmptyNodes);
        yield return ("VPL XML 解码实体，保留外语词间空格与诗题正文", KeepsPlainTextAndWhitespace);
        yield return ("VPL XML 拒绝额外标签或无法归属的正文", RejectsUnknownXmlContent);
        yield return ("VPL XML 拒绝缺少位置与重叠经节", RejectsInvalidReferences);
        yield return ("VPL TXT 只读明确书章节号，保留原文并报告元数据限制", ReadsReferenceBearingText);
        yield return ("VPL TXT 兼容下载包采用的BibleWorks书卷代码", ReadsBibleWorksBookCodes);
        yield return ("VPL TXT 不从无编号文本或SQL猜造经文", RejectsUnnumberedText);
        yield return ("VPL ZIP 优先XML而不执行SQL或取用较弱TXT", PrefersXmlInZip);
    }

    private static void ReadsBridgeAndEmptyNodes()
    {
        var issues = new List<BibleImportIssue>();
        var bible = Xml("""
            <verseFile>
              <v b="PSA" c="1" v="6-8">These verses share one body.</v>
              <v b="PSA" c="1" v="9" />
              <v b="PSA" c="1" v="10">The next passage.</v>
            </verseFile>
            """, issues);
        Equal(2, bible.GetChapter(19, 1).Count);
        var selection = bible.Select(19, 1, 7);
        Equal(6, selection.StartVerse);
        Equal(8, selection.EndVerse);
        Equal("These verses share one body.", selection.Verses.Single().Text);
        Throws<ArgumentOutOfRangeException>(() => bible.Select(19, 1, 9));
        if (issues.Count == 0) throw new InvalidOperationException("Empty source nodes need an import report.");
    }

    private static void KeepsPlainTextAndWhitespace()
    {
        var bible = Xml("""
            <?xml version="1.0" encoding="utf-8"?>
            <verseFile>
              <v b="GEN" c="1" v="1"> A &amp; B &lt; C.  Second&#xA;line.　神 </v>
              <v b="PSA" c="1" v="1">A psalm of a singer. The Lord is my shepherd.</v>
            </verseFile>
            """, []);
        Equal("A & B < C. Second line.　神", bible.Select(1, 1, 1).Verses.Single().Text);
        Equal("A psalm of a singer. The Lord is my shepherd.", bible.Select(19, 1, 1).Verses.Single().Text);
    }

    private static void RejectsUnknownXmlContent()
    {
        foreach (var text in new[]
        {
            "<verseFile>Unassigned title<v b=\"GEN\" c=\"1\" v=\"1\">Text.</v></verseFile>",
            "<verseFile><title>A title</title><v b=\"GEN\" c=\"1\" v=\"1\">Text.</v></verseFile>",
            "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Text.<note>Commentary.</note></v></verseFile>",
            "<bible><v b=\"GEN\" c=\"1\" v=\"1\">Text.</v></bible>"
        }) Throws<InvalidDataException>(() => Xml(text, []));
    }

    private static void RejectsInvalidReferences()
    {
        foreach (var text in new[]
        {
            "<verseFile><v b=\"GEN\" c=\"1\">Text.</v></verseFile>",
            "<verseFile><v b=\"GEN\" c=\"0\" v=\"1\">Text.</v></verseFile>",
            "<verseFile><v b=\"GEN\" c=\"1\" v=\"1-3\">One.</v><v b=\"GEN\" c=\"1\" v=\"3\">Overlap.</v></verseFile>"
        }) Throws<InvalidDataException>(() => Xml(text, []));
    }

    private static void ReadsReferenceBearingText()
    {
        var issues = new List<BibleImportIssue>();
        var bible = Text("\uFEFFGEN 1:1-3 A [word] & literal &amp;.\r\nGEN 1:4\r\nGEN 1:5 Next  words.\r\n1 Samuel 1:1 Another book.\nSong of Songs 1:1 A song.\n", issues);
        Equal("A [word] & literal &amp;.", bible.Select(1, 1, 2).Verses.Single().Text);
        Equal(3, bible.Select(1, 1, 2).EndVerse);
        Equal("Next words.", bible.Select(1, 1, 5).Verses.Single().Text);
        Equal("Another book.", bible.Select(9, 1, 1).Verses.Single().Text);
        Equal("A song.", bible.Select(22, 1, 1).Verses.Single().Text);
        Throws<ArgumentOutOfRangeException>(() => bible.Select(1, 1, 4));
        if (!issues.Any(i => i.Code == "VPL_TEXT_METADATA")) throw new InvalidOperationException("Text-only limits need an import report.");
    }

    private static void RejectsUnnumberedText()
    {
        foreach (var text in new[]
        {
            "The Holy Bible\nGEN 1:1 Body.",
            "GEN 1:1 Body.\nThis line has no reference.",
            "1 Body.\n2 More text.",
            "INSERT INTO bible VALUES ('GEN',1,1,'Text');",
            "GEN 1:1a Unsupported split verse.",
            "GEN 0:1 Invalid chapter."
        }) Throws<InvalidDataException>(() => Text(text, []));
    }

    private static void ReadsBibleWorksBookCodes()
    {
        var codes = "GEN EXO LEV NUM DEU JOS JDG RUT 1SA 2SA 1KI 2KI 1CH 2CH EZR NEH EST JOB PSA PRO ECC SOL ISA JER LAM EZE DAN HOS JOE AMO OBA JON MIC NAH HAB ZEP HAG ZEC MAL MAT MAR LUK JOH ACT ROM 1CO 2CO GAL EPH PHI COL 1TH 2TH 1TI 2TI TIT PHM HEB JAM 1PE 2PE 1JO 2JO 3JO JUD REV".Split(' ');
        var bible = Text(string.Join("\n", codes.Select(code => code + " 1:1 Text in " + code + ".")), []);
        Equal(66, bible.Books.Count);
        Equal("Text in SOL.", bible.Select(22, 1, 1).Verses.Single().Text);
        Equal("Text in EZE.", bible.Select(26, 1, 1).Verses.Single().Text);
        Equal("Text in JOH.", bible.Select(43, 1, 1).Verses.Single().Text);
        Equal("Text in 3JO.", bible.Select(64, 1, 1).Verses.Single().Text);
    }

    private static void PrefersXmlInZip()
    {
        WithTemporaryPath("fixture_vpl.zip", path =>
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var (name, text) in new[]
                {
                    ("fixture_vpl.xml", "<verseFile><v b=\"GEN\" c=\"1\" v=\"1-3\">XML body.</v></verseFile>"),
                    ("fixture_vpl.txt", "GEN 1:1 A different text body."),
                    ("fixture_vpl.sql", "DROP TABLE bible; SELECT 'Do not execute SQL';")
                })
                {
                    using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                    writer.Write(text);
                }
            }
            var result = BibleImportService.Load(path);
            Equal(true, result.CanUse);
            Equal("XML body.", result.Bible!.Select(1, 1, 2).Verses.Single().Text);
            Equal(3, result.Bible.Select(1, 1, 2).EndVerse);
        });
    }

    private static IBible Xml(string text, List<BibleImportIssue> issues) => Read("fixture_vpl.xml", text, issues);
    private static IBible Text(string text, List<BibleImportIssue> issues) => Read("fixture_vpl.txt", text, issues);
    private static IBible Read(string name, string input, List<BibleImportIssue> issues)
    {
        IBible? bible = null;
        WithTemporaryPath(name, path =>
        {
            File.WriteAllText(path, input, new UTF8Encoding(false));
            var result = BibleImportService.Load(path);
            issues.AddRange(result.Report.Issues);
            if (!result.CanUse)
            {
                Equal<IBible?>(null, result.Bible);
                if (!result.Report.Issues.Any(i => i.Severity == BibleImportSeverity.Error))
                    throw new InvalidOperationException("An unusable import needs an error report.");
                throw new InvalidDataException(string.Join(" ", result.Report.Issues.Select(i => i.Message)));
            }
            bible = result.Bible ?? throw new InvalidOperationException("Usable import did not expose a Bible.");
        });
        return bible!;
    }

    private static void WithTemporaryPath(string fileName, Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareVplTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { action(Path.Combine(directory, fileName)); }
        finally { Directory.Delete(directory, true); }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected '{expected}', actual '{actual}'.");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
