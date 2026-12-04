using System.IO.Compression;
using System.Text;
using ScriptureCompare.Core;

// Synthetic fixtures exercise the public import route; no translation is redistributed.
static class XmlImportTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("USFX 保留嵌套词、正文空格及图注脚注两侧文字", UsfxInline);
        yield return ("USFX 兼容 eBible 合节起点 bcv，不重复拆分正文", UsfxBridge);
        yield return ("USFX 保留诗题与说话人并忽略编辑标题", UsfxHeadings);
        yield return ("USFX 空节占位产生报告而不挪动相邻经文", UsfxEmptyVerses);
        yield return ("USX 3 跨段经文和空白行保留，脚注图像侧栏不混入正文", UsxParagraphs);
        yield return ("USX 2 隐式经节边界、嵌套字词及合节可读取", UsxVersionTwo);
        yield return ("USX 每卷文件的 ZIP 保留源顺序且拒绝重复书卷", UsxArchive);
        yield return ("USX 3 拒绝缺失或错配的章节目号结束标记", UsxBadEnds);
        yield return ("USX 拒绝内部编号与刊印编号不同的经文", UsxPublishedNumbers);
        yield return ("OSIS 容器式章节目号保留词间空格与合节", OsisContainers);
        yield return ("OSIS 里程碑式章节目号保留跨段正文与诗题", OsisMilestones);
        yield return ("OSIS 拒绝未配对结构和不安全的自动引号", OsisBadStructure);
        yield return ("XML 拒绝重复章、重叠节和未知正文元素", RejectsUnsafeStructures);
        yield return ("XML 拒绝含正文的空标记、未知命名空间和 DTD", RejectsUnsafeXml);
    }

    private static void UsfxInline() => WithXml("""
        <usfx><languageCode>en</languageCode><book id="GEN"><h>Genesis</h><c id="1"/>
        <p><v id="1"/>In the <add><pn>beginning</pn></add> God<w> created</w> the earth.<f><ft>NOTE</ft></f><ve/>
        <v id="2"/>A<pn>word</pn><f>NOTE</f>, <fig>CAPTION</fig>then another.<ve/></p><v id="3"/>Direct <w>word</w> text.<ve/></book></usfx>
        """, result =>
    {
        var bible = Usable(result, "USFX");
        Equal("In the beginning God created the earth.", Text(bible, 1));
        Equal("Aword, then another.", Text(bible, 2));
        Equal("Direct word text.", Text(bible, 3));
    });

    private static void UsfxBridge() => WithXml("""
        <usfx><book id="GEN"><c id="1"/><p><v id="6-8" bcv="GEN.1.6"/>Shared text.<ve/><v id="9" bcv="GEN.1.9"/>Next.<ve/></p></book></usfx>
        """, result =>
    {
        var bible = Usable(result, "USFX");
        Equal(2, bible.GetChapter(1, 1).Count);
        var selected = bible.Select(1, 1, 7);
        Equal(6, selected.StartVerse); Equal(8, selected.EndVerse);
        Equal("Shared text.", selected.Verses.Single().Text);
        HasIssue(result, "VERSE_BRIDGES");
    });

    private static void UsfxHeadings() => WithXml("""
        <usfx><book id="PSA"><h>Psalms</h><c id="1"/><d>A psalm.</d><p><v id="1"/>First.<ve/></p>
        <s style="s1">Editorial heading.</s><sp>Speaker:</sp><q><v id="2"/>Second.<ve/></q><qa>ALEPH.</qa><p><v id="3"/>Third.<ve/></p></book></usfx>
        """, result =>
    {
        var bible = Usable(result, "USFX");
        Equal("A psalm. First.", bible.Select(19, 1, 1).Verses.Single().Text);
        Equal("Speaker: Second.", bible.Select(19, 1, 2).Verses.Single().Text);
        Equal("ALEPH. Third.", bible.Select(19, 1, 3).Verses.Single().Text);
    });

    private static void UsfxEmptyVerses() => WithXml("""
        <usfx><book id="GEN"><c id="1"/><p><v id="1"/>One.<ve/><v id="2"/><ve/><v id="3"/><f>Only a note.</f><ve/><v id="4"/>Four.<ve/></p></book></usfx>
        """, result =>
    {
        var bible = Usable(result, "USFX");
        Equal(2, bible.GetChapter(1, 1).Count); Equal("Four.", Text(bible, 4));
        HasIssue(result, "EMPTY_VERSE"); HasIssue(result, "NOTE_ONLY");
    });

    private static void UsxParagraphs() => WithXml(Usx3("""
        <para style="s1">Editorial heading.</para><para style="d">A title.</para>
        <para style="p"><verse number="1" sid="GEN 1:1"/>First <char style="add"><char style="pn">nested</char></char> word.</para>
        <para style="b" vid="GEN 1:1"/><para style="q1" vid="GEN 1:1">Continued<note style="f">NOTE</note>, <figure>CAPTION</figure>then.</para>
        <table vid="GEN 1:1"><row style="tr"><cell style="tc1">Cell one.</cell><cell style="tc2">Cell two.<verse eid="GEN 1:1"/></cell></row></table>
        <sidebar><para style="p">Study sidebar text.</para></sidebar>
        <para style="p"><verse number="2" sid="GEN 1:2"/>Second.<verse eid="GEN 1:2"/></para>
        """), result =>
    {
        var bible = Usable(result, "USX");
        Equal("A title. First nested word. Continued, then. Cell one. Cell two.", Text(bible, 1));
        Equal("Second.", Text(bible, 2));
    });

    private static void UsxVersionTwo() => WithXml("""
        <usx version="2.5"><book code="GEN" style="id">Test</book><chapter number="1" style="c"/>
        <para style="p"><verse number="1" style="v"/>First<note style="x">REF</note>word.
        <verse number="2-3" style="v"/><char style="w">Shared</char> text.</para></usx>
        """, result =>
    {
        var bible = Usable(result, "USX"); Equal("Firstword.", Text(bible, 1));
        Equal("Shared text.", Text(bible, 3)); Equal(2, bible.GetChapter(1, 1).Count);
    });

    private static void UsxArchive()
    {
        WithZip([("nested/GEN.usx", Usx3("<para style=\"p\"><verse number=\"1\" sid=\"GEN 1:1\"/>Genesis.<verse eid=\"GEN 1:1\"/></para>")),
            ("nested/JHN.usx", Usx3("<para style=\"p\"><verse number=\"1\" sid=\"JHN 1:1\"/>John.<verse eid=\"JHN 1:1\"/></para>", "JHN"))], result =>
        {
            var bible = Usable(result, "USX"); Equal(2, bible.Books.Count); Equal(1, bible.Books[0].Id); Equal(43, bible.Books[1].Id);
            Equal("John.", bible.Select(43, 1, 1).Verses.Single().Text);
        });
        WithZip([("a.usx", Usx3("<para style=\"p\"><verse number=\"1\" sid=\"GEN 1:1\"/>A.<verse eid=\"GEN 1:1\"/></para>")),
            ("b.usx", Usx3("<para style=\"p\"><verse number=\"2\" sid=\"GEN 1:2\"/>B.<verse eid=\"GEN 1:2\"/></para>"))], Rejected);
    }

    private static void UsxBadEnds()
    {
        foreach (var body in new[]
        {
            "<para style=\"p\"><verse number=\"1\" sid=\"GEN 1:1\"/>One.</para>",
            "<para style=\"p\"><verse number=\"1\" sid=\"GEN 1:1\"/>One.<verse eid=\"GEN 1:2\"/></para>",
            "<para style=\"p\"><verse number=\"1\" sid=\"GEN 1:1\"/>One.</para><para style=\"q1\" vid=\"GEN 1:2\">Wrong.<verse eid=\"GEN 1:1\"/></para>",
            "<para style=\"p\"><verse number=\"1\"/>One.<verse eid=\"GEN 1:1\"/></para>"
        }) WithXml(Usx3(body), Rejected);
        WithXml(Usx3("<para style=\"p\"><verse number=\"1\" sid=\"GEN 1:1\"/>One.<verse eid=\"GEN 1:1\"/></para>").Replace("<chapter eid=\"GEN 1\"/>", ""), Rejected);
    }

    private static void UsxPublishedNumbers() => WithXml(Usx3("<para style=\"p\"><verse number=\"1\" pubnumber=\"A\" sid=\"GEN 1:1\"/>Text.<verse eid=\"GEN 1:1\"/></para>"), Rejected);

    private static void OsisContainers() => WithXml(Osis("""
        <chapter osisID="Gen.1"><title type="chapter">Chapter heading.</title>
        <verse osisID="Gen.1.1">In <w>the <hi>beginning</hi></w>, <divineName>God</divineName>.<note>NOTE</note></verse>
        <verse osisID="Gen.1.2 Gen.1.3">Shared<figure>CAPTION</figure> text.</verse></chapter>
        """), result =>
    {
        var bible = Usable(result, "OSIS"); Equal("In the beginning, God.", Text(bible, 1));
        Equal("Shared text.", Text(bible, 3)); Equal(2, bible.GetChapter(1, 1).Count);
    });

    private static void OsisMilestones() => WithXml(Osis("""
        <chapter osisID="Gen.1" sID="c1"></chapter><title canonical="true">A title.</title>
        <p><verse osisID="Gen.1.1" sID="v1"></verse>First <q marker=""><w>quoted</w> text</q>.</p>
        <lg><l>Poetry continues.<verse eID="v1"></verse></l></lg>
        <verse osisID="Gen.1.2-Gen.1.3" sID="v2"/><w>Shared</w> text.<verse eID="v2"/>
        <chapter eID="c1"/>
        """), result =>
    {
        var bible = Usable(result, "OSIS"); Equal("A title. First quoted text. Poetry continues.", Text(bible, 1));
        Equal("Shared text.", Text(bible, 3));
    });

    private static void OsisBadStructure()
    {
        foreach (var body in new[]
        {
            "<chapter osisID=\"Gen.1\"><verse osisID=\"Gen.1.1\" sID=\"a\"/>Text.</chapter>",
            "<chapter osisID=\"Gen.1\"><verse osisID=\"Gen.1.1\" sID=\"a\"/>Text.<verse eID=\"b\"/></chapter>",
            "<chapter osisID=\"Gen.1\"><verse osisID=\"Gen.1.1\"><q>Auto quoted text.</q></verse></chapter>",
            "<chapter osisID=\"Gen.1\" sID=\"c\"/><verse osisID=\"Gen.1.1\">Text.</verse>",
            "<chapter osisID=\"Gen.1\"><verse osisID=\"Gen.1.1\"/>Unassigned text.</chapter>"
        }) WithXml(Osis(body), Rejected);
    }

    private static void RejectsUnsafeStructures()
    {
        foreach (var body in new[]
        {
            "<c id=\"1\"/><p><v id=\"1\"/>A.<ve/></p><c id=\"1\"/><p><v id=\"2\"/>B.<ve/></p>",
            "<c id=\"1\"/><p><v id=\"1-3\"/>A.<ve/><v id=\"3\"/>B.<ve/></p>",
            "<c id=\"1\"/><p><v id=\"1\"/>A.<mystery>Lost text.</mystery><ve/></p>",
            "<c id=\"1\"/><p><v id=\"1\" bcv=\"GEN.1.2\"/>A.<ve/></p>"
        }) WithXml("<usfx><book id=\"GEN\">" + body + "</book></usfx>", Rejected);
    }

    private static void RejectsUnsafeXml()
    {
        WithXml("<usfx><book id=\"GEN\"><c id=\"1\"/><p><v id=\"1\">Hidden text.</v><ve/><v id=\"2\"/>Visible.<ve/></p></book></usfx>", Rejected);
        WithXml("<usfx xmlns=\"urn:unrecognized\"><book id=\"GEN\"><c id=\"1\"/><p><v id=\"1\"/>Text.<ve/></p></book></usfx>", Rejected);
        WithXml("<!DOCTYPE usfx [<!ENTITY body 'Injected'>]><usfx><book id=\"GEN\"><c id=\"1\"/><p><v id=\"1\"/>&body;<ve/></p></book></usfx>", Rejected);
    }

    private static string Usx3(string content, string code = "GEN") => $"<usx version=\"3.0\"><book code=\"{code}\" style=\"id\">Test</book><chapter number=\"1\" sid=\"{code} 1\"/>{content}<chapter eid=\"{code} 1\"/></usx>";
    private static string Osis(string content) => "<osis xmlns=\"http://www.bibletechnologies.net/2003/OSIS/namespace\"><osisText osisIDWork=\"Test\"><header/><div type=\"book\" osisID=\"Gen\">" + content + "</div></osisText></osis>";
    private static string Text(IBible bible, int verse) => bible.Select(1, 1, verse).Verses.Single().Text;
    private static IBible Usable(BibleImportResult result, string format)
    {
        if (!result.CanUse || result.Bible is null) throw new InvalidOperationException(result.Report.ToText());
        Equal(format, result.Report.Format); return result.Bible;
    }
    private static void Rejected(BibleImportResult result)
    {
        Equal(false, result.CanUse); Equal<IBible?>(null, result.Bible); HasIssue(result, "IMPORT_FAILED");
    }
    private static void HasIssue(BibleImportResult result, string code)
    {
        if (!result.Report.Issues.Any(i => i.Code == code)) throw new InvalidOperationException($"缺少 {code} 报告：" + result.Report.ToText());
    }
    private static void WithXml(string xml, Action<BibleImportResult> verify) => WithFiles([("bible.xml", xml)], false, verify);
    private static void WithZip((string Name, string Content)[] entries, Action<BibleImportResult> verify) => WithFiles(entries, true, verify);
    private static void WithFiles((string Name, string Content)[] entries, bool zip, Action<BibleImportResult> verify)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareXmlTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, zip ? "bible.zip" : "bible.xml");
            if (zip)
            {
                using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var (name, content) in entries)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false)); writer.Write(content);
                }
            }
            else File.WriteAllText(path, entries.Single().Content, new UTF8Encoding(false));
            verify(BibleImportService.Load(path));
        }
        finally { Directory.Delete(directory, true); }
    }
    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"预期“{expected}”，实际“{actual}”");
    }
}
