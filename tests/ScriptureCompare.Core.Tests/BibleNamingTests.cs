using System.IO.Compression;
using System.Text;
using ScriptureCompare.Core;

static class BibleNamingTests
{
    private const string Vpl = "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Original text.</v></verseFile>";

    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("译本名读取DBL本地正式名称和缩写，不取语言或书卷名", DblLocalName);
        yield return ("译本名缺少DBL本地名称时使用正式通用名称", DblFallbackName);
        yield return ("译本名OSIS仅取osisIDWork对应work标题", OsisCurrentWork);
        yield return ("译本名不借用OSIS引用作品标题", OsisOtherWork);
        yield return ("译本名读取已核实eBible版权页h1并解码文字实体", EbibleCopyright);
        yield return ("译本名读取eBible VPL说明h1，不取About文件标题", EbibleVplAbout);
        yield return ("译本名不把USFM或USX书卷标题当作整体译本名", IgnoresBookTitles);
        yield return ("译本名可选metadata损坏或DTD不破坏有效正文读取", IgnoresBadOptionalMetadata);
        yield return ("译本名冲突metadata回退文件名，DBL优先于说明页", HandlesConflict);
        yield return ("译本正式名限制长度和控制字符，换行规范为单空格", NormalizesNames);
        yield return ("译本显示名装饰器原样委托稀疏章和正文选取", DelegatesBibleOperations);
    }

    private static void DblLocalName() => WithZip([
        ("source_vpl.xml", Vpl),
        ("metadata.xml", "<DBLMetadata type=\"text\"><language><nameLocal>Language name</nameLocal></language><identification><name>English Official Name</name><nameLocal>正式本地译本名</nameLocal><abbreviation>ENG</abbreviation><abbreviationLocal>本地缩写</abbreviationLocal></identification><bookNames><book><long>Genesis</long></book></bookNames></DBLMetadata>")
    ], result =>
    {
        Equal("正式本地译本名", Usable(result).Title);
        Equal("本地缩写", result.Bible!.Abbreviation);
        Equal("Original text.", result.Bible.Select(1, 1, 1).Verses.Single().Text);
    });

    private static void DblFallbackName() => WithZip([
        ("source_vpl.xml", Vpl),
        ("editionmetadata.xml", "<DBLMetadata><identification><name>Official English Name</name><nameLocal>  </nameLocal></identification></DBLMetadata>")
    ], result => Equal("Official English Name", Usable(result).Title));

    private static void OsisCurrentWork() => WithFile("book.xml", Osis("""
        <work osisWork="Other"><title>Dictionary title</title></work>
        <work osisWork="Current"><title>Current Bible Official Title</title></work>
        """), result =>
    {
        Equal("Current Bible Official Title", Usable(result).Title);
        Equal("Source body.", result.Bible!.Select(1, 1, 1).Verses.Single().Text);
    });

    private static void OsisOtherWork() => WithFile("fallback.xml", Osis("<work osisWork=\"Other\"><title>Other Work Is Not This Bible</title></work>"),
        result => Equal("fallback", Usable(result).Title));

    private static void EbibleCopyright() => WithZip([
        ("source_vpl.xml", Vpl),
        ("copr.htm", "<!DOCTYPE html><html><head><title>Do not use this title</title></head><body><h1 class='source'>Official &amp; Local&nbsp; Bible</h1><p>HTML generated with Haiola by eBible.org</p></body></html>")
    ], result => Equal("Official & Local Bible", Usable(result).Title));

    private static void EbibleVplAbout() => WithZip([
        ("source_vpl.xml", Vpl),
        ("source_about.htm", "<html><head><title>About source_vpl</title></head><body><p>This archive contains BIBLE TEXT ONLY. Check eBible.org</p><h1 class='gentium'>正式译本名称</h1></body></html>")
    ], result => Equal("正式译本名称", Usable(result).Title));

    private static void IgnoresBookTitles()
    {
        WithFile("archive-code.usfm", "\\id GEN Book id description\n\\h Genesis Book Name\n\\toc1 Long Genesis\n\\c 1\n\\p\n\\v 1 Text.\n", result =>
        {
            var bible = Usable(result);
            if (bible.Title.Contains("Genesis", StringComparison.Ordinal) || bible.Title.Contains("Book id", StringComparison.Ordinal))
                throw new InvalidOperationException("书卷名不能冒充译本名");
        });
        WithFile("collection.usx", "<usx version=\"2.5\"><book code=\"GEN\" style=\"id\">Per-book description</book><para style=\"h\">Genesis</para><chapter number=\"1\" style=\"c\"/><para style=\"p\"><verse number=\"1\" style=\"v\"/>Text.</para></usx>",
            result => Equal("collection", Usable(result).Title));
    }

    private static void IgnoresBadOptionalMetadata()
    {
        foreach (var metadata in new[]
        {
            "<DBLMetadata><identification><name>Broken",
            "<!DOCTYPE DBLMetadata [<!ENTITY name SYSTEM 'file:///nonexistent'>]><DBLMetadata><identification><name>&name;</name></identification></DBLMetadata>"
        }) WithZip([("source_vpl.xml", Vpl), ("metadata.xml", metadata)], result =>
        {
            Equal("bible", Usable(result).Title);
            Equal("Original text.", result.Bible!.Select(1, 1, 1).Verses.Single().Text);
        });
        WithZip([("source_vpl.xml", Vpl), ("GEN.usx", "<usx>broken")], result =>
        {
            if (result.CanUse) throw new InvalidOperationException("真实正文损坏仍必须报错，不能当可选metadata跳过");
        });
    }

    private static void HandlesConflict()
    {
        WithZip([
            ("source_vpl.xml", Vpl), ("firstmetadata.xml", Dbl("First Official")),
            ("secondmetadata.xml", Dbl("Second Official"))
        ], result => Equal("bible", Usable(result).Title));
        WithZip([
            ("source_vpl.xml", Vpl), ("metadata.xml", Dbl("DBL Official")),
            ("copr.htm", "<h1>Different HTML title</h1>HTML generated with Haiola by eBible.org")
        ], result => Equal("DBL Official", Usable(result).Title));
    }

    private static void NormalizesNames()
    {
        WithZip([("source_vpl.xml", Vpl), ("metadata.xml", Dbl("Official\n  Translation\t Name"))],
            result => Equal("Official Translation Name", Usable(result).Title));
        WithZip([("source_vpl.xml", Vpl), ("metadata.xml", Dbl(new string('x', 201)))],
            result => Equal("bible", Usable(result).Title));
        WithZip([("source_vpl.xml", Vpl), ("metadata.xml", Dbl("Invalid&#x7F;Name"))],
            result => Equal("bible", Usable(result).Title));
    }

    private static void DelegatesBibleOperations() => WithFile("sparse.xml", "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">One.</v><v b=\"GEN\" c=\"3\" v=\"6-8\">Shared.</v></verseFile>", result =>
    {
        var original = Usable(result);
        var spy = new TrackingBible(original);
        var named = new NamedBible(spy, "My chosen title");
        Equal("My chosen title", named.Title);
        Equal(original.Abbreviation, named.Abbreviation);
        Require(ReferenceEquals(named.Books, spy.Books), "Books must be forwarded");
        Require(ReferenceEquals(named.GetBooks(Testament.Old), spy.LastBooks), "Testament books must be forwarded");
        Equal(original.GetBook(1), named.GetBook(1));
        Require(named.GetChapterNumbers(1).SequenceEqual(new[] { 1, 3 }), "Actual sparse chapters must be forwarded");
        Require(named.GetChapter(1, 3).SequenceEqual(original.GetChapter(1, 3)), "Chapter differs");
        var selected = named.Select(1, 3, 7);
        Require(ReferenceEquals(selected, spy.LastSelection) && selected.StartVerse == 6 && selected.EndVerse == 8, "Select must forward the same selection");
        var block = new PassageBlock { BookId = 1, Chapter = 3, StartVerse = 7, EndVerse = 7 };
        Require(ReferenceEquals(named.Resolve(block), spy.LastSelection), "Resolve must forward the same selection");
        Equal(1, spy.ResolveCalls);
        Equal("Changed", new NamedBible(original, "Title", "Changed").Abbreviation);
        Equal("sparse", original.Title);
    });

    private static string Dbl(string title) => "<DBLMetadata><identification><name>" + title + "</name></identification></DBLMetadata>";
    private static string Osis(string works) => "<osis xmlns=\"http://www.bibletechnologies.net/2003/OSIS/namespace\"><osisText osisIDWork=\"Current\"><header>" + works + "</header><div type=\"book\" osisID=\"Gen\"><title type=\"main\">Genesis book heading</title><chapter osisID=\"Gen.1\"><verse osisID=\"Gen.1.1\">Source body.</verse></chapter></div></osisText></osis>";
    private static IBible Usable(BibleImportResult result) => result.CanUse ? result.Bible! : throw new InvalidOperationException(result.Report.ToText());
    private static void WithZip((string Name, string Text)[] entries, Action<BibleImportResult> verify) => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "bible.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        foreach (var (name, text) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(text);
        }
        verify(BibleImportService.Load(path));
    });
    private static void WithFile(string name, string text, Action<BibleImportResult> verify) => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, text);
        verify(BibleImportService.Load(path));
    });
    private static void WithDirectory(Action<string> run)
    {
        var cursor = new DirectoryInfo(AppContext.BaseDirectory);
        while (cursor is not null && !Directory.Exists(Path.Combine(cursor.FullName, "src"))) cursor = cursor.Parent;
        var directory = Path.Combine(cursor?.FullName ?? throw new DirectoryNotFoundException(), "obj", "bible-naming-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { run(directory); }
        finally { Directory.Delete(directory, true); }
    }
    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}, actual {actual}");
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private sealed class TrackingBible(IBible inner) : IBible
    {
        public PassageSelection? LastSelection { get; private set; }
        public IReadOnlyList<BookInfo>? LastBooks { get; private set; }
        public int ResolveCalls { get; private set; }
        public string Title => inner.Title;
        public string Abbreviation => inner.Abbreviation;
        public IReadOnlyList<BookInfo> Books => inner.Books;
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => LastBooks = inner.GetBooks(testament);
        public BookInfo GetBook(int bookId) => inner.GetBook(bookId);
        public IReadOnlyList<int> GetChapterNumbers(int bookId) => inner.GetChapterNumbers(bookId);
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => inner.GetChapter(bookId, chapter);
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) => LastSelection = inner.Select(bookId, chapter, startVerse, endVerse);
        public PassageSelection Resolve(PassageBlock block) { ResolveCalls++; return LastSelection = inner.Resolve(block); }
    }
}
