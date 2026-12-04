using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using ScriptureCompare.Core;

static class AdditionalBookImportTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("USFX 按源顺序读取额外卷与未知合法卷码，保留源卷名章号", UsfxSourceBooks);
        yield return ("USX 跨书卷 ZIP 使用发布者 DBL 卷序与卷名，不按固定正典重排", UsxPublisherOrder);
        yield return ("不完整的可选卷表不丢失或擅自重排源书卷", IncompleteMetadata);
        yield return ("VPL XML 与逐节文本保留额外卷、源顺序及现有编号", VplAdditionalBooks);
        yield return ("OSIS 附加卷别名与含数字卷码保持源编号与合节", OsisAdditionalBooks);
        yield return ("SWORD 模块只有额外卷时仍可读取并保留模块卷名", SwordOnlyAdditionalBooks);
    }

    private static void UsfxSourceBooks() => WithFiles([("bible.xml", """
        <usfx><book id="TOB"><h>多俾亚传</h><c id="14"/><p><v id="1" bcv="TOB.14.1"/>Tobit source.<ve/></p></book>
        <book id="GEN"><h>创世记</h><c id="1"/><p><v id="1"/>Genesis source.<ve/></p></book>
        <book id="XAA"><h>Local Book</h><c id="3"/><p><v id="6-8"/>Local shared text.<ve/></p></book></usfx>
        """)], false, result =>
    {
        var bible = Usable(result); Sequence(["TOB", "GEN", "XAA"], bible.Books.Select(b => b.Code));
        var tob = bible.Books[0]; Equal("多俾亚传", tob.Name); Equal(Testament.Old, tob.Testament);
        Equal("Tobit source.", bible.Select(tob.Id, 14, 1).Verses.Single().Text);
        Equal(Testament.Other, bible.Books[2].Testament);
        Equal("Local shared text.", bible.Select(bible.Books[2].Id, 3, 7).Verses.Single().Text);
        Equal(6, bible.Select(bible.Books[2].Id, 3, 7).StartVerse);
        Equal(8, bible.Select(bible.Books[2].Id, 3, 7).EndVerse);
    });

    private static void UsxPublisherOrder() => WithFiles([
        ("a-GEN.usx", Usx("GEN", "Source Genesis", "Genesis source.")),
        ("b-TOB.usx", Usx("TOB", "Source Tobit", "Tobit source.")),
        ("c-XAA.usx", Usx("XAA", "Source Local", "Local source.")),
        ("metadata.xml", """
            <DBLMetadata type="text"><bookNames><book code="TOB"><short>多俾亚传</short></book><book code="XAA"><short>Local source name</short></book><book code="GEN"><short>创世记</short></book></bookNames>
            <contents><bookList default="true"><books><book code="TOB"/><book code="XAA"/><book code="GEN"/></books></bookList></contents></DBLMetadata>
            """)], true, result =>
    {
        var bible = Usable(result); Sequence(["TOB", "XAA", "GEN"], bible.Books.Select(b => b.Code));
        Equal("多俾亚传", bible.Books[0].Name); Equal("Local source name", bible.Books[1].Name);
        var selected = bible.Select(bible.Books[0].Id, 1, 1); Equal("多俾亚传", selected.Book.Name); Equal("Tobit source.", selected.Verses.Single().Text);
    });

    private static void IncompleteMetadata() => WithFiles([
        ("a-TOB.usx", Usx("TOB", "Source Tobit", "Tobit source.")),
        ("b-GEN.usx", Usx("GEN", "Source Genesis", "Genesis source.")),
        ("BookNames.xml", "<BookNames><book code=\"GEN\" short=\"Publisher Genesis\"/></BookNames>")], true, result =>
    {
        var bible = Usable(result); Sequence(["TOB", "GEN"], bible.Books.Select(b => b.Code));
        Equal(2, bible.Books.Count); Equal("Source Tobit", bible.Books[0].Name); Equal("Publisher Genesis", bible.Books[1].Name);
    });

    private static void VplAdditionalBooks()
    {
        WithFiles([("bible.xml", "<verseFile><v b=\"TOB\" c=\"14\" v=\"1\">Tobit.</v><v b=\"GEN\" c=\"1\" v=\"1\">Genesis.</v><v b=\"XAA\" c=\"2\" v=\"6-8\">Local.</v></verseFile>")], false, result =>
        {
            var bible = Usable(result); Sequence(["TOB", "GEN", "XAA"], bible.Books.Select(b => b.Code));
            Equal("Local.", bible.Select(bible.Books[2].Id, 2, 7).Verses.Single().Text);
        });
        WithFiles([("bible.vpl", "WIS 19:1 Wisdom.\nGEN 1:1 Genesis.\nXAA 2:1 Local.\n")], false, result =>
        {
            var bible = Usable(result); Sequence(["WIS", "GEN", "XAA"], bible.Books.Select(b => b.Code));
            Equal("Wisdom.", bible.Select(bible.Books[0].Id, 19, 1).Verses.Single().Text);
        });
    }

    private static void OsisAdditionalBooks() => WithFiles([("bible.osis", """
        <osis><osisText><div type="book" osisID="4Macc"><title type="main" short="4 Maccabees">Source 4 Maccabees</title>
        <chapter osisID="4Macc.18"><verse osisID="4Macc.18.1 4Macc.18.2">Additional source.</verse></chapter></div>
        <div type="book" osisID="AddPs"><title type="main">Psalm 151</title><chapter osisID="AddPs.1"><verse osisID="AddPs.1.1">Source psalm.</verse></chapter></div></osisText></osis>
        """)], false, result =>
    {
        var bible = Usable(result); Equal(2, bible.Books.Count); Equal("4 Maccabees", bible.Books[0].Name);
        Equal("Additional source.", bible.Select(bible.Books[0].Id, 18, 2).Verses.Single().Text);
        Equal("Source psalm.", bible.Select(bible.Books[1].Id, 1, 1).Verses.Single().Text);
    });

    private static void SwordOnlyAdditionalBooks()
    {
        var result = BibleImportService.Load(Fixture("AdditionalVulgate.zip"));
        var bible = Usable(result); Sequence(["TOB", "WIS"], bible.Books.Select(b => b.Code));
        Equal("Tobit fixture.", bible.Select(bible.Books[0].Id, 1, 1).Verses.Single().Text);
        Equal("Wisdom fixture.", bible.Select(bible.Books[1].Id, 1, 1).Verses.Single().Text);
        Equal(true, bible.Books.All(b => b.Testament == Testament.Old));
        Sequence(["Tobit", "Wisdom"], bible.Books.Select(b => b.Name));
        Equal(true, result.Report.Issues.Any(i => i.Code == "SWORD_VERSIFICATION" && i.Message.Contains("Vulg", StringComparison.Ordinal)));
    }

    private static string Usx(string code, string name, string body) => $"<usx version=\"3.0\"><book code=\"{code}\" style=\"id\">Test</book><para style=\"h\">{name}</para><chapter number=\"1\" sid=\"{code} 1\"/><para style=\"p\"><verse number=\"1\" sid=\"{code} 1:1\"/>{body}<verse eid=\"{code} 1:1\"/></para><chapter eid=\"{code} 1\"/></usx>";
    private static string Fixture(string file, [CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "Fixtures", "Sword", file);
    private static IBible Usable(BibleImportResult result) => result.CanUse && result.Bible is not null ? result.Bible : throw new InvalidOperationException(result.Report.ToText());
    private static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        if (!expected.SequenceEqual(actual)) throw new InvalidOperationException($"预期 {string.Join(",", expected)}，实际 {string.Join(",", actual)}");
    }
    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"预期“{expected}”，实际“{actual}”");
    }
    private static void WithFiles((string Name, string Text)[] entries, bool zip, Action<BibleImportResult> verify)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareAdditionalBookTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, zip ? "bible.zip" : entries.Single().Name);
            if (zip)
            {
                using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var (name, content) in entries)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false)); writer.Write(content);
                }
            }
            else File.WriteAllText(path, entries.Single().Text, new UTF8Encoding(false));
            verify(BibleImportService.Load(path));
        }
        finally { Directory.Delete(directory, true); }
    }
}
