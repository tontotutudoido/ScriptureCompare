using System.IO.Compression;
using System.Text;
using ScriptureCompare.Core;

static class SourceBooksTests
{
    private static readonly string[] LegacyCodes = "GEN EXO LEV NUM DEU JOS JDG RUT 1SA 2SA 1KI 2KI 1CH 2CH EZR NEH EST JOB PSA PRO ECC SNG ISA JER LAM EZK DAN HOS JOL AMO OBA JON MIC NAM HAB ZEP HAG ZEC MAL MAT MRK LUK JHN ACT ROM 1CO 2CO GAL EPH PHP COL 1TH 2TH 1TI 2TI TIT PHM HEB JAS 1PE 2PE 1JN 2JN 3JN JUD REV".Split(' ');

    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("源书卷USFM读取73卷及源顺序，保留原66卷ID", ReadsSeventyThree);
        yield return ("源书卷额外代码使用稳定可逆ID，不与原书卷相撞", StableExtraIds);
        yield return ("源书卷未知合法代码保留源名、稀疏章、合节和正文", UnknownBookStructure);
        yield return ("源书卷附加旧约归旧约，未知和未能分组书卷归其他", GroupsSourceBooks);
        yield return ("源书卷保留但以理和诗篇的源附加章，不转换编号", KeepsExtendedChapters);
        yield return ("源书卷附加卷只做结构检查，不套原66卷完整性参考", AnalyzesExtraStructure);
        yield return ("源书卷VPL首次出现顺序和USFM源代码身份一致", SharedBuilderIdentity);
        yield return ("源书卷额外卷重复、重叠、非法代码仍拒绝", RejectsBrokenExtraBooks);
        yield return ("源书卷512卷容量限制与译本库保持一致", BoundsSourceBookCapacity);
    }

    private static void ReadsSeventyThree() => WithZip(
        new[] { "TOB", "JDT", "WIS", "SIR", "BAR", "1MA", "2MA" }.Concat(LegacyCodes.Reverse())
            .Select(code => (code + ".usfm", Usfm(code, "Source " + code, "Source body " + code + "."))).ToArray(), result =>
    {
        var bible = Usable(result);
        Equal(73, bible.Books.Count);
        Equal(73, result.Report.BookCount);
        Require(bible.Books.Select(b => b.Code).SequenceEqual(new[] { "TOB", "JDT", "WIS", "SIR", "BAR", "1MA", "2MA" }.Concat(LegacyCodes.Reverse())), "不能按固定66卷表重排来源");
        for (var index = 0; index < LegacyCodes.Length; index++)
        {
            var book = bible.Books.Single(b => b.Code == LegacyCodes[index]);
            Equal(index + 1, book.Id);
            Equal("Source " + LegacyCodes[index], book.Name);
        }
        Require(result.Report.Issues.Single(i => i.Code == "BOOK_SCOPE").Message.Contains("73"), "报告应说明实际读取卷数");
        Require(!result.Report.Issues.Any(i => i.Message.Contains("标准 66 卷范围")), "卷数不能被当作完整认证");
    });

    private static void StableExtraIds() => WithZip(new[] { "ZZZ", "TOB", "AAA", "000", "GEN", "MAT", "REV" }
        .Select(code => (code + ".usfm", Usfm(code, code, code + " text."))).ToArray(), result =>
    {
        var bible = Usable(result);
        var expected = new Dictionary<string, int> { ["ZZZ"] = 47655, ["TOB"] = 39459, ["AAA"] = 14330, ["000"] = 1000, ["GEN"] = 1, ["MAT"] = 40, ["REV"] = 66 };
        foreach (var book in bible.Books) Equal(expected[book.Code], book.Id);
        Equal(bible.Books.Count, bible.Books.Select(b => b.Id).Distinct().Count());
        Require(bible.Books.All(book => bible.GetBook(book.Id).Code == book.Code), "ID找回的来源代码必须一致");
    });

    private static void UnknownBookStructure() => WithZip([("ZZZ.usfm", "\\id ZZZ\n\\h Local source title\n\\c 2\n\\p\n\\v 4-6 Shared \\add original\\add* text.\\f + \\ft Hidden note.\\f*\n\\v 7\n\\c 7\n\\p\n\\v 9 Final source text.\n")], result =>
    {
        var bible = Usable(result);
        var book = bible.Books.Single();
        Equal("ZZZ", book.Code);
        Equal("Local source title", book.Name);
        Equal(Testament.Other, book.Testament);
        Require(bible.GetChapterNumbers(book.Id).SequenceEqual(new[] { 2, 7 }), "必须保留真实章号");
        var bridge = bible.Select(book.Id, 2, 5);
        Equal(4, bridge.StartVerse); Equal(6, bridge.EndVerse);
        Equal("Shared original text.", bridge.Verses.Single().Text);
        Equal("Final source text.", bible.Select(book.Id, 7, 9).Verses.Single().Text);
        Require(result.Report.Issues.Any(i => i.Code == "EMPTY_VERSE" && i.Reference == "ZZZ 2:7"), "空节说明必须保留原位置");
    });

    private static void GroupsSourceBooks() => WithZip(new[] { "TOB", "SIR", "1MA", "DAG", "PS2", "ZZZ", "LAO", "JHN" }
        .Select(code => (code + ".usfm", Usfm(code, code, "Text."))).ToArray(), result =>
    {
        var bible = Usable(result);
        Require(bible.GetBooks(Testament.Old).Select(b => b.Code).SequenceEqual(new[] { "TOB", "SIR", "1MA", "DAG", "PS2" }), "明确额外旧约卷应归旧约且保序");
        Require(bible.GetBooks(Testament.Other).Select(b => b.Code).SequenceEqual(new[] { "ZZZ", "LAO" }), "不明分组不能强行当新约");
        Require(bible.GetBooks(Testament.New).Select(b => b.Code).SequenceEqual(new[] { "JHN" }), "已知新约归新约");
    });

    private static void KeepsExtendedChapters() => WithZip([
        ("DAN.usfm", "\\id DAN\n\\h Source Daniel\n\\c 14\n\\p\n\\v 42 Source Daniel fourteen.\n"),
        ("PSA.usfm", "\\id PSA\n\\h Source Psalms\n\\c 151\n\\p\n\\v 7 Source psalm one hundred fifty-one.\n"),
        ("ESG.usfm", "\\id ESG\n\\h Source Greek Esther\n\\c 16\n\\p\n\\v 24 Source Greek Esther sixteen.\n")
    ], result =>
    {
        var bible = Usable(result);
        Equal("Source Daniel fourteen.", bible.Select(27, 14, 42).Verses.Single().Text);
        Equal("Source psalm one hundred fifty-one.", bible.Select(19, 151, 7).Verses.Single().Text);
        var esther = bible.Books.Single(b => b.Code == "ESG");
        Require(esther.Id != 17, "ESG不等同于EST");
        Equal("Source Greek Esther sixteen.", bible.Select(esther.Id, 16, 24).Verses.Single().Text);
    });

    private static void AnalyzesExtraStructure() => WithZip([("TOB.usfm", "\\id TOB\n\\h Source Tobit\n\\c 1\n\\p\n\\v 1 First.\n\\v 3 Third.\n\\c 3\n\\p\n\\v 1 Third chapter.\n")], result =>
    {
        _ = Usable(result);
        Require(result.Report.Issues.Any(i => i.Code == "CHAPTER_GAP"), "源缺章仍需报告");
        Require(result.Report.Issues.Any(i => i.Code == "VERSE_GAP"), "源缺节仍需说明");
        Require(!result.Report.Issues.Any(i => i.Code is "SUSPECT_MISSING_CHAPTERS" or "SUSPECT_CHAPTER_END" or "CHAPTER_NUMBERING"), "额外卷不得套另一正典的章节参考");
    });

    private static void SharedBuilderIdentity() => WithFile("source_vpl.xml", "<verseFile><v b=\"ZZZ\" c=\"3\" v=\"1\">Unknown first.</v><v b=\"TOB\" c=\"1\" v=\"1\">Tobit next.</v><v b=\"GEN\" c=\"1\" v=\"1\">Genesis last.</v></verseFile>", result =>
    {
        var bible = Usable(result);
        Require(bible.Books.Select(b => b.Code).SequenceEqual(new[] { "ZZZ", "TOB", "GEN" }), "共享builder不能硬排66卷");
        Require(bible.Books.Select(b => b.Id).SequenceEqual(new[] { 47655, 39459, 1 }), "不同格式的同一来源代码应有稳定身份");
        Equal("ZZZ", bible.Books[0].Name);
        Equal("TOB", bible.Books[1].Name);
        Equal("Genesis", bible.Books[2].Name);
    });

    private static void RejectsBrokenExtraBooks()
    {
        WithZip([("a.usfm", Usfm("TOB", "Tobit", "One.")), ("b.usfm", Usfm("TOB", "Other Tobit", "Two."))], Rejected);
        WithZip([("ZZZ.usfm", "\\id ZZZ\n\\c 1\n\\p\n\\v 1-3 First.\n\\v 3 Overlap.\n")], Rejected);
        WithZip([("invalid.usfm", Usfm("ZZZZ", "Bad", "Text."))], Rejected);
    }

    private static void BoundsSourceBookCapacity()
    {
        var entries = Enumerable.Range(0, 513).Select(n =>
        {
            var code = "Z" + "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"[n / 36] + "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"[n % 36];
            return (code + ".usfm", Usfm(code, code, "Text."));
        }).ToArray();
        WithZip(entries, result =>
        {
            Rejected(result);
            Require(result.Report.Issues.Any(i => i.Message.Contains("512")), "应明确容量原因，不冒称正典问题");
        });
    }

    private static string Usfm(string code, string name, string body) => $"\\id {code}\n\\h {name}\n\\c 1\n\\p\n\\v 1 {body}\n";
    private static IBible Usable(BibleImportResult result) => result.CanUse ? result.Bible! : throw new InvalidOperationException(result.Report.ToText());
    private static void Rejected(BibleImportResult result)
    {
        if (result.CanUse || result.Bible is not null || !result.Report.HasErrors) throw new InvalidOperationException("损坏数据必须整份拒绝");
    }
    private static void WithZip((string Name, string Text)[] entries, Action<BibleImportResult> verify) => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "source.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        foreach (var (name, text) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); writer.Write(text);
        }
        verify(BibleImportService.Load(path));
    });
    private static void WithFile(string name, string text, Action<BibleImportResult> verify) => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, name); File.WriteAllText(path, text); verify(BibleImportService.Load(path));
    });
    private static void WithDirectory(Action<string> run)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src"))) root = root.Parent;
        var directory = Path.Combine(root?.FullName ?? throw new DirectoryNotFoundException(), "obj", "source-books-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { run(directory); }
        finally { Directory.Delete(directory, true); }
    }
    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}, actual {actual}");
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
