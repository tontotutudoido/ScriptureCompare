using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ScriptureCompare.Core;

static class BibleQueryIndexTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("读经查询索引保留源卷序、稀疏实际章号和合节正文", PreservesSourceQueries);
        yield return ("读经查询缓存的章号与书卷列表不允许外部修改污染", RejectsExternalMutation);
        yield return ("不同译本的查询索引相互独立且保留原不存在查询行为", IsolatesImportsAndMissingQueries);
        yield return ("查询索引仍可读写聚会v3/v4/v5/v6而不替换原正文", KeepsMeetingFormatCompatibility);
    }

    private static void PreservesSourceQueries() => WithReaders(bible =>
    {
        Require(bible.Books.Select(book => book.Code).SequenceEqual(new[] { "ZZZ", "TOB", "GEN" }), "不得按缓存字典重排源书卷");
        var local = bible.Books[0];
        Require(local.Id == 47655 && local.ChapterCount == 7 && bible.GetBook(local.Id) == local, "书卷ID或末章信息改变");
        Require(bible.GetChapterNumbers(local.Id).SequenceEqual(new[] { 2, 7 }), "稀疏章号必须有序且不能补出空章");
        Require(bible.GetBooks(Testament.Old).Select(book => book.Code).SequenceEqual(new[] { "TOB", "GEN" }), "分组必须保留源卷序");
        var bridge = bible.Select(local.Id, 2, 5);
        Require(bridge.StartVerse == 4 && bridge.EndVerse == 6 && bridge.Verses.Single().Text == "Local bridge source.", "索引改变了合节范围或正文");
        Require(bible.Select(local.Id, 7, 9).Verses.Single().Text == "Local final source.", "实际末章正文改变");
        Require(bible.GetChapterNumbers(bible.Books[1].Id).SequenceEqual(new[] { 14 }), "额外卷原章号改变");
    });

    private static void RejectsExternalMutation() => WithReaders(bible =>
    {
        var originalOrder = bible.Books.Select(book => book.Code).ToArray();
        var local = bible.Books[0];
        var chapters = bible.GetChapterNumbers(local.Id);
        RejectMutation(chapters, 999);
        RejectMutation(bible.Books, local with { Name = "Poisoned cached name" });
        RejectMutation(bible.GetBooks(Testament.Old), local with { Name = "Poisoned cached group" });
        Require(chapters.SequenceEqual(new[] { 2, 7 }) && bible.GetChapterNumbers(local.Id).SequenceEqual(new[] { 2, 7 }), "外部写入污染了章号缓存");
        Require(bible.Books.Select(book => book.Code).SequenceEqual(originalOrder) && bible.GetBook(local.Id).Name == local.Name &&
            bible.GetBooks(Testament.Old).Select(book => book.Code).SequenceEqual(new[] { "TOB", "GEN" }), "外部写入污染了书卷索引");
    });

    private static void IsolatesImportsAndMissingQueries()
    {
        var directory = NewDirectory();
        var first = LoadXml(directory, "first.xml", "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">First original text.</v><v b=\"TOB\" c=\"2\" v=\"1\">First Tobit.</v></verseFile>");
        var cachedFirst = first.GetChapterNumbers(1);
        var second = LoadXml(directory, "second.xml", "<verseFile><v b=\"TOB\" c=\"14\" v=\"1\">Second Tobit.</v><v b=\"GEN\" c=\"3\" v=\"1\">Second original text.</v><v b=\"MAT\" c=\"8\" v=\"1\">Second Matthew.</v></verseFile>");
        Require(cachedFirst.SequenceEqual(new[] { 1 }) && first.GetChapterNumbers(1).SequenceEqual(new[] { 1 }) &&
            second.GetChapterNumbers(1).SequenceEqual(new[] { 3 }), "后来导入覆盖了前一译本的查询缓存");
        Require(first.Books.Select(book => book.Code).SequenceEqual(new[] { "GEN", "TOB" }) &&
            second.Books.Select(book => book.Code).SequenceEqual(new[] { "TOB", "GEN", "MAT" }), "不同译本的源卷序互相污染");
        Require(first.Select(1, 1, 1).Verses.Single().Text == "First original text." &&
            second.Select(1, 3, 1).Verses.Single().Text == "Second original text.", "不同译本的正文改变");
        foreach (var bible in new[] { first, second, new UsfmBible() })
        {
            Require(bible.GetChapterNumbers(int.MaxValue).Count == 0 && bible.GetBooks((Testament)999).Count == 0,
                "不存在的章号清单或分组应仍为空");
            Throws<ArgumentOutOfRangeException>(() => bible.GetBook(int.MaxValue));
        }
        Throws<ArgumentOutOfRangeException>(() => first.GetChapter(1, 3));
    }

    private static void WithReaders(Action<IBible> verify)
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "source.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(archive, "ZZZ.usfm", "\\id ZZZ\n\\h Local source name\n\\c 2\n\\p\n\\v 4-6 Local bridge source.\n\\c 7\n\\p\n\\v 9 Local final source.\n");
            Write(archive, "TOB.usfm", "\\id TOB\n\\h Source Tobit\n\\c 14\n\\p\n\\v 1 Source Tobit body.\n");
            Write(archive, "GEN.usfm", "\\id GEN\n\\h Source Genesis\n\\c 1\n\\p\n\\v 1 Source Genesis body.\n");
        }
        verify(UsfmBible.Load(path));
        verify(LoadXml(directory, "source.xml", "<verseFile><v b=\"ZZZ\" c=\"7\" v=\"9\">Local final source.</v><v b=\"TOB\" c=\"14\" v=\"1\">Source Tobit body.</v><v b=\"GEN\" c=\"1\" v=\"1\">Source Genesis body.</v><v b=\"ZZZ\" c=\"2\" v=\"4-6\">Local bridge source.</v><v b=\"ZZZ\" c=\"3\" v=\"1\"/></verseFile>"));
    }

    private static void KeepsMeetingFormatCompatibility()
    {
        var directory = NewDirectory();
        var bible = LoadXml(directory, "existing-source.xml", "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Original canonical source.</v><v b=\"TOB\" c=\"14\" v=\"1\">Original additional source.</v></verseFile>");
        var files = new SermonFileService();
        foreach (var version in new[] { 3, 4, 5, 6 })
        {
            var sourceBook = version == 6 ? bible.Books.Single(book => book.Code == "TOB") : bible.GetBook(1);
            var block = new PassageBlock { BookId = sourceBook.Id, Chapter = version == 6 ? 14 : 1, StartVerse = 1, EndVerse = 1 };
            if (version >= 5) block.Capture(bible);
            var originalText = bible.Resolve(block).Verses.Single().Text;
            var plan = new ComparisonPlan { Name = "Existing meeting", Pages = [new ProjectionPage { Passages = [block], FontAdjustment = 8 }] };
            if (version == 4)
                plan.Pages.Add(new ProjectionPage
                {
                    ContentType = PageContentType.Lyrics,
                    Title = "Existing lyrics",
                    Lyrics = ["First original line", "", "Third original line"],
                    LyricsSelectionEnabled = true,
                    LyricsSelectedIndices = [0, 2],
                    LyricsPageSize = 2,
                    LyricsIncludeBlankLines = true,
                    LyricsPresentation = LyricsPresentation.Subtitle
                });
            var path = Path.Combine(directory, $"version-{version}.scsermon");
            files.Export(path, plan);
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            Require(json.RootElement.GetProperty("FormatVersion").GetInt32() == version, "查询索引不能改变聚会格式版本选择");
            var imported = files.Import(path, version >= 5 ? EmptyBible.Instance : bible);
            var restored = imported.Pages[0].Passages.Single();
            Require(restored.BookId == sourceBook.Id && restored.Chapter == block.Chapter && restored.Resolve(EmptyBible.Instance).Verses.Single().Text == originalText &&
                imported.Pages[0].FontAdjustment == 8, "旧或新聚会经文/编号/逐页字号被改变");
            if (version == 4)
                Require(imported.Pages[1].Lyrics.SequenceEqual(plan.Pages[1].Lyrics) && imported.Pages[1].LyricsSelectedIndices.SequenceEqual([0, 2]) &&
                    imported.Pages[1].LyricsPageSize == 2 && imported.Pages[1].LyricsIncludeBlankLines && imported.Pages[1].LyricsPresentation == LyricsPresentation.Subtitle,
                    "旧v4歌词原文、选行或字幕设置被改变");
        }
    }

    private static IBible LoadXml(string directory, string filename, string xml)
    {
        var path = Path.Combine(directory, filename); File.WriteAllText(path, xml);
        var result = BibleImportService.Load(path);
        return result.CanUse ? result.Bible! : throw new InvalidOperationException(result.Report.ToText());
    }
    private static void Write(ZipArchive zip, string filename, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(filename).Open(), new UTF8Encoding(false)); writer.Write(text);
    }
    private static void RejectMutation<T>(IReadOnlyList<T> list, T poison)
    {
        if (list is not IList<T> mutable) return;
        Require(mutable.IsReadOnly, "缓存列表不能暴露可变数组或List");
        Throws<NotSupportedException>(() => mutable[0] = poison);
        Throws<NotSupportedException>(() => mutable.Add(poison));
    }
    private static string NewDirectory([CallerFilePath] string source = "")
    {
        var directory = Path.Combine(Path.GetDirectoryName(source)!, "obj", "bible-query-index", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory); return directory;
    }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
