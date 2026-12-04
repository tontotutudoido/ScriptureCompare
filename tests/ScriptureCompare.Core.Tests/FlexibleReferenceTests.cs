using ScriptureCompare.Core;

static class FlexibleReferenceTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("快速输入支持附加及未知书卷的源名称与代码", ParsesExtendedBooks);
        yield return ("附加书卷快选按源章号和合节，不虚构缺章", KeepsSourceReferences);
        yield return ("重复源书名快选明确拒绝歧义，唯一代码仍可选", RejectsDuplicateNames);
        yield return ("源书名与中文简称或书卷代码冲突时不静默覆盖", RejectsAliasCollisions);
        yield return ("快选面对外部大ID和空译本不越界", HandlesUnknownIdsAndEmptyBible);
    }

    private static void ParsesExtendedBooks() => WithSource(bible =>
    {
        var parser = new PassageReferenceParser(bible);
        Require(parser.TryParseMany("多俾亚传3:7 JDT1:1 1MA1:1 XZZ1:1 创1:1", out var blocks, out var error), error);
        Require(blocks.Select(block => bible.GetBook(block.BookId).Code).SequenceEqual(["TOB", "JDT", "1MA", "XZZ", "GEN"]), "源名或代码快选选择了错误书卷");
        Require(blocks.Take(4).All(block => block.BookId > 66), "附加书卷必须独立于原66卷标识");
    });

    private static void KeepsSourceReferences() => WithSource(bible =>
    {
        var tob = bible.Books.Single(book => book.Code == "TOB");
        var parser = new PassageReferenceParser(bible);
        Require(bible.GetChapterNumbers(tob.Id).SequenceEqual([1, 3]), "源不连续章号被补写");
        Require(parser.TryParseMany("TOB1:2", out var single, out var error), error);
        var bridge = bible.Resolve(single.Single());
        Require(bridge.StartVerse == 2 && bridge.EndVerse == 3 && bridge.Verses.Single().Text == "Tobit bridge.", "合节范围或正文改变");
        Require(!parser.TryParseMany("TOB2:1", out var missing, out _) && missing.Count == 0, "不可选择源中不存在的章");
        Require(parser.TryParseMany("TOB1:1-3", out var range, out error), error);
        Require(bible.Resolve(range.Single()).Verses.Count == 2, "范围选取不应拆分或重复合节");
    });

    private static void RejectsDuplicateNames()
    {
        var bible = new TestBible([
            new BookInfo(1, "相同名称", 1) { Code = "GEN", Testament = Testament.Old },
            new BookInfo(999999, "相同名称", 1) { Code = "XZZ", Testament = Testament.Other }
        ]);
        var parser = new PassageReferenceParser(bible);
        Require(!parser.TryParseMany("相同名称1:1", out var bad, out var error) && bad.Count == 0 && error.Contains("歧义", StringComparison.Ordinal), "重复书名不能静默选取最后一卷");
        Require(parser.TryParseMany("GEN1:1 XZZ1:1", out var explicitBooks, out error), error);
        Require(explicitBooks.Select(block => block.BookId).SequenceEqual([1, 999999]), "唯一代码未保持各自书卷");
    }

    private static void RejectsAliasCollisions()
    {
        foreach (var collision in new[] { "约", "约翰", "JHN" })
        {
            var bible = new TestBible([
                new BookInfo(43, "John", 1) { Code = "JHN", Testament = Testament.New },
                new BookInfo(999999, collision, 1) { Code = "XZZ", Testament = Testament.Other }
            ]);
            var parser = new PassageReferenceParser(bible);
            Require(!parser.TryParseMany($"John1:1 {collision}1:1", out var blocks, out var error) && blocks.Count == 0 &&
                error.Contains("歧义", StringComparison.Ordinal), "名称与既有别名冲突时不能覆盖或部分添加");
            Require(parser.TryParseMany("John1:1 XZZ1:1", out blocks, out error), error);
            Require(blocks.Select(block => block.BookId).SequenceEqual([43, 999999]), "无歧义名称应仍可使用");
        }
    }

    private static void HandlesUnknownIdsAndEmptyBible()
    {
        var bible = new TestBible([new BookInfo(int.MaxValue, "未知外卷", 1) { Code = "XZZ", Testament = Testament.Other }]);
        var parser = new PassageReferenceParser(bible);
        Require(parser.TryParseMany("未知外卷1:1 XZZ1:1", out var blocks, out var error), error);
        Require(blocks.All(block => block.BookId == int.MaxValue), "不能把未知ID映射为原66卷");
        var empty = new PassageReferenceParser(new TestBible([]));
        Require(!empty.TryParseMany("1:1", out blocks, out _) && blocks.Count == 0, "没有书卷时不能识别裸章节目号");
    }

    private static void WithSource(Action<IBible> run)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareExtendedReferenceTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "extended.xml");
            File.WriteAllText(path, """
                <usfx>
                <book id="TOB"><h>多俾亚传</h><c id="1"/><p><v id="1"/>Tobit first.<v id="2-3"/>Tobit bridge.</p><c id="3"/><p><v id="7"/>Tobit third chapter.</p></book>
                <book id="JDT"><h>友弟德传</h><c id="1"/><p><v id="1"/>Judith body.</p></book>
                <book id="1MA"><h>玛加伯上</h><c id="1"/><p><v id="1"/>Maccabees body.</p></book>
                <book id="XZZ"><h>未知外卷</h><c id="1"/><p><v id="1"/>Unknown body.</p></book>
                <book id="GEN"><h>创世记</h><c id="1"/><p><v id="1"/>Genesis body.</p></book>
                </usfx>
                """);
            var result = BibleImportService.Load(path);
            Require(result.CanUse, result.Report.ToText());
            run(result.Bible!);
        }
        finally { Directory.Delete(directory, true); }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private sealed class TestBible(IReadOnlyList<BookInfo> books) : IBible
    {
        public string Title => "Alias tests";
        public string Abbreviation => "Alias";
        public IReadOnlyList<BookInfo> Books => books;
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => books.Where(book => book.Testament == testament).ToArray();
        public BookInfo GetBook(int bookId) => books.Single(book => book.Id == bookId);
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => chapter == 1 ? [new BibleVerse(1, $"Body {bookId}.")] : throw new ArgumentOutOfRangeException(nameof(chapter));
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) =>
            new(GetBook(bookId), chapter, startVerse, endVerse ?? startVerse, GetChapter(bookId, chapter));
        public PassageSelection Resolve(PassageBlock block) => Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }
}
