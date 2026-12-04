using System.Text.Json.Nodes;
using ScriptureCompare.Core;

static class PassageSnapshotTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("经文捕获后切换译本及原来源变化均不替换正文", CapturesOnlyOnce);
        yield return ("页面快照与编辑副本完整深拷译本正文和合节", CopiesIndependently);
        yield return ("混合译本聚会往返无需当前译本含有原书卷", RoundTripsAcrossTranslations);
        yield return ("旧聚会导入校验后捕获正文且下次导出使用新版格式", CapturesLegacyFiles);
        yield return ("损坏正文快照整份拒绝且不回退到活动译本", RejectsDamagedSnapshots);
        yield return ("旧聚会版本不能偷放正文快照", RejectsSnapshotsInOldVersions);
        yield return ("新版聚会缺少任一正文快照时拒绝且不按活动译本补写", RejectsMissingV5Snapshots);
        yield return ("导出损坏快照不覆盖原文件", InvalidExportIsAtomic);
        yield return ("经文快照总正文量超限时拒绝导出", BoundsTotalText);
    }

    private static void CapturesOnlyOnce()
    {
        var first = new TestBible("版本甲", 43, [new(16, "版本甲正文")]);
        var second = new TestBible("版本乙", 43, [new(16, "版本乙正文")]);
        var block = Block(43, 16);
        Require(block.Resolve(second).Verses[0].Text == "版本乙正文", "旧引用必须仍能使用后备译本");
        block.Capture(first);
        first.Verses[0] = new BibleVerse(16, "来源后来变化");
        block.Capture(second);
        Require(block.Resolve(second).Verses[0].Text == "版本甲正文", "捕获必须深拷正文且只执行一次");
        Require(block.Snapshot!.BibleTitle == "版本甲" && block.Snapshot.BibleAbbreviation == "版本甲简称", "译本信息丢失");
    }

    private static void CopiesIndependently()
    {
        var block = Block(43, 7);
        block.Capture(new TestBible("合节版本", 43, [new(6, "合节正文", 8)]));
        var page = new ProjectionPage { Passages = { block } };
        var live = page.Clone();
        var copied = page.DuplicateForEditing();
        Require(live.Id == page.Id && live.Passages[0].Id == block.Id, "现场克隆应保留标识");
        Require(copied.Id != page.Id && copied.Passages[0].Id != block.Id, "编辑副本应使用独立标识");
        Require(!ReferenceEquals(block.Snapshot, live.Passages[0].Snapshot) &&
            !ReferenceEquals(block.Snapshot!.Selection.Verses, copied.Passages[0].Snapshot!.Selection.Verses), "快照必须深拷");
        ((BibleVerse[])block.Snapshot!.Selection.Verses)[0] = new(6, "改写", 8);
        Require(live.Passages[0].Snapshot!.Selection.Verses[0].Text == "合节正文" &&
            copied.Passages[0].Snapshot!.Selection.Verses[0].EndNumber == 8, "复制后的正文或合节被原页变化影响");
    }

    private static void RoundTripsAcrossTranslations() => WithFile(path =>
    {
        var first = Block(43, 7);
        first.Capture(new TestBible("第一译本", 43, [new(6, "连续合节正文", 8)]));
        var second = Block(40, 1);
        second.Capture(new TestBible("第二译本", 40, [new(1, "另一译本正文")]));
        var plan = new ComparisonPlan { Name = "混合译本", Pages = { new ProjectionPage { Passages = { first, second } } } };
        var files = new SermonFileService();
        files.Export(path, plan);
        Require(JsonNode.Parse(File.ReadAllText(path))!["FormatVersion"]!.GetValue<int>() == 5, "有正文快照必须导出版本5");
        var empty = new UnavailableBible();
        var loaded = files.Import(path, empty).Pages.Single().Passages;
        Require(loaded[0].Resolve(empty).Reference == "Book 43 1:6-8" && loaded[0].StartVerse == 7, "合节及原选中编号应保持");
        Require(loaded[0].Snapshot!.BibleTitle == "第一译本" && loaded[0].Resolve(empty).Verses[0].Text == "连续合节正文", "第一译本被替换");
        Require(loaded[1].Snapshot!.BibleTitle == "第二译本" && loaded[1].Resolve(empty).Verses[0].Text == "另一译本正文", "第二译本被替换");
    });

    private static void CapturesLegacyFiles() => WithFile(path =>
    {
        var plan = new ComparisonPlan { Name = "旧引用", Pages = { new ProjectionPage { Passages = { Block(43, 16) } } } };
        var files = new SermonFileService();
        files.Export(path, plan);
        Require(JsonNode.Parse(File.ReadAllText(path))!["FormatVersion"]!.GetValue<int>() == 3, "无新特性的旧引用仍使用版本3");
        var loaded = files.Import(path, new TestBible("导入时版本", 43, [new(16, "导入时正文")]));
        Require(loaded.Pages[0].Passages[0].Snapshot?.BibleTitle == "导入时版本", "旧文件导入后应捕获当时使用的译本");
        files.Export(path, new ComparisonPlan { Name = loaded.Title, Pages = loaded.Pages.ToList() });
        Require(JsonNode.Parse(File.ReadAllText(path))!["FormatVersion"]!.GetValue<int>() == 5, "已捕获的聚会应升级而不丢失正文");
        Require(files.Import(path, new UnavailableBible()).Pages[0].Passages[0].Snapshot!.Selection.Verses[0].Text == "导入时正文", "升级后不应依赖活动译本");
    });

    private static void RejectsDamagedSnapshots() => WithFile(path =>
    {
        var files = new SermonFileService();
        files.Export(path, PlanWithSnapshot());
        var original = File.ReadAllText(path);
        Action<JsonObject>[] mutations =
        [
            passage => passage["BookId"] = 40,
            passage => passage["StartVerse"] = 17,
            passage => passage["Snapshot"]!["BibleTitle"] = null,
            passage => passage["Snapshot"]!["Selection"] = null,
            passage => passage["Snapshot"]!["Selection"]!["Book"] = null,
            passage => passage["Snapshot"]!["Selection"]!["Book"]!["ChapterCount"] = 0,
            passage => passage["Snapshot"]!["Selection"]!["Chapter"] = 2,
            passage => passage["Snapshot"]!["Selection"]!["Verses"] = null,
            passage => passage["Snapshot"]!["Selection"]!["Verses"]![0] = null,
            passage => passage["Snapshot"]!["Selection"]!["Verses"]![0]!["Text"] = " ",
            passage => passage["Snapshot"]!["Selection"]!["Verses"]![0]!["LastNumber"] = 15,
            passage => passage["Snapshot"]!["Selection"]!["Verses"]!.AsArray().Add(
                passage["Snapshot"]!["Selection"]!["Verses"]![0]!.DeepClone())
        ];
        foreach (var mutate in mutations)
        {
            var document = JsonNode.Parse(original)!;
            mutate(document["Pages"]![0]!["Passages"]![0]!.AsObject());
            File.WriteAllText(path, document.ToJsonString());
            ThrowsInvalid(() => files.Import(path, new TestBible("活动版本", 43, [new(16, "不能当作修复来源")])));
        }
    });

    private static void RejectsSnapshotsInOldVersions() => WithFile(path =>
    {
        var files = new SermonFileService();
        files.Export(path, PlanWithSnapshot());
        var document = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var version in new[] { 3, 4 })
        {
            document["FormatVersion"] = version;
            File.WriteAllText(path, document.ToJsonString());
            ThrowsInvalid(() => files.Import(path, new UnavailableBible()));
        }
    });

    private static void InvalidExportIsAtomic() => WithFile(path =>
    {
        File.WriteAllText(path, "已有文件");
        var plan = PlanWithSnapshot();
        plan.Pages[0].Passages[0].Snapshot = plan.Pages[0].Passages[0].Snapshot! with { BibleTitle = "" };
        ThrowsInvalid(() => new SermonFileService().Export(path, plan));
        Require(File.ReadAllText(path) == "已有文件" && !File.Exists(path + ".tmp"), "失败导出覆盖了原文件或留下临时文件");
    });

    private static void RejectsMissingV5Snapshots() => WithFile(path =>
    {
        var files = new SermonFileService();
        var plan = PlanWithSnapshot();
        files.Export(path, plan);
        var original = File.ReadAllText(path);
        foreach (var removeProperty in new[] { false, true })
        {
            var document = JsonNode.Parse(original)!;
            var passage = document["Pages"]![0]!["Passages"]![0]!.AsObject();
            if (removeProperty) passage.Remove("Snapshot");
            else passage["Snapshot"] = null;
            File.WriteAllText(path, document.ToJsonString());
            ThrowsInvalid(() => files.Import(path, new TestBible("不能补写的活动译本", 43, [new(16, "不同正文")])));
        }
        File.WriteAllText(path, original);
        plan.Pages[0].Passages.Add(Block(43, 16));
        ThrowsInvalid(() => files.Export(path, plan));
        Require(File.ReadAllText(path) == original && !File.Exists(path + ".tmp"), "部分捕获的聚会导出覆盖了原文件");
    });

    private static void BoundsTotalText() => WithFile(path =>
    {
        var plan = new ComparisonPlan { Name = "过大正文", Pages = { new ProjectionPage() } };
        var source = new TestBible("正文来源", 43, [new(16, new string('a', 100000))]);
        var block = Block(43, 16);
        block.Capture(source);
        for (var i = 0; i < 201; i++) plan.Pages[0].Passages.Add(block);
        ThrowsInvalid(() => new SermonFileService().Export(path, plan));
        Require(!File.Exists(path), "正文超限不应写出不可读取文件");
    });

    private static ComparisonPlan PlanWithSnapshot()
    {
        var block = Block(43, 16);
        block.Capture(new TestBible("正文来源", 43, [new(16, "应当保持的正文")]));
        return new ComparisonPlan { Name = "正文快照", Pages = { new ProjectionPage { Passages = { block } } } };
    }

    private static PassageBlock Block(int book, int verse) => new() { BookId = book, Chapter = 1, StartVerse = verse, EndVerse = verse };
    private static void WithFile(Action<string> run)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureComparePassageSnapshotTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { run(Path.Combine(directory, "test.scsermon")); }
        finally { Directory.Delete(directory, true); }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void ThrowsInvalid(Action run)
    {
        try { run(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("损坏的正文快照不应通过校验");
    }

    private sealed class TestBible(string title, int bookId, BibleVerse[] verses) : IBible
    {
        public BibleVerse[] Verses { get; } = verses;
        public string Title => title;
        public string Abbreviation => title + "简称";
        public IReadOnlyList<BookInfo> Books { get; } = [new BookInfo(bookId, "Book " + bookId, 1)];
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => Books.Where(book => book.Testament == testament).ToArray();
        public BookInfo GetBook(int id) => Books.Single(book => book.Id == id);
        public IReadOnlyList<BibleVerse> GetChapter(int id, int chapter) => id == bookId && chapter == 1 ? Verses : throw new ArgumentOutOfRangeException(nameof(chapter));
        public PassageSelection Select(int id, int chapter, int startVerse, int? endVerse = null)
        {
            var end = endVerse ?? startVerse;
            var selected = GetChapter(id, chapter).Where(verse => verse.Number <= end && verse.EndNumber >= startVerse).ToArray();
            if (selected.Length == 0) throw new ArgumentOutOfRangeException(nameof(startVerse));
            return new(GetBook(id), chapter, selected[0].Number, selected[^1].EndNumber, selected);
        }
        public PassageSelection Resolve(PassageBlock block) => Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }

    private sealed class UnavailableBible : IBible
    {
        public string Title => "没有这些书卷的当前译本";
        public string Abbreviation => "空";
        public IReadOnlyList<BookInfo> Books => [];
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => [];
        public BookInfo GetBook(int bookId) => throw new InvalidOperationException("不得用活动译本替换快照");
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => throw new InvalidOperationException("不得用活动译本替换快照");
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) => throw new InvalidOperationException("不得用活动译本替换快照");
        public PassageSelection Resolve(PassageBlock block) => throw new InvalidOperationException("不得用活动译本替换快照");
    }
}
