using System.Text.Json;
using System.Text.Json.Nodes;
using ScriptureCompare.Core;

static class SourceBookPersistenceTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("源书卷及未知书卷的聚会v6快照可脱离译本库往返", RoundTrip);
        yield return ("扩展书卷快照编号损坏或伪装旧格式时拒绝", RejectsDamagedIdentity);
        yield return ("持久译本库可保存超过66卷及其完整报告", LibraryScope);
        yield return ("旧66卷聚会快照仍可按v5保存和读取", LegacySnapshot);
    }

    private static void RoundTrip() => WithDirectory(directory =>
    {
        var bible = Read(directory, "extra.xml", "<v b=\"TOB\" c=\"1\" v=\"1\">Tobit body</v><v b=\"QZZ\" c=\"3\" v=\"6-8\">Source extra bridge</v>");
        var plan = Plan(bible);
        var path = Path.Combine(directory, "extended.scsermon");
        var service = new SermonFileService();
        service.Export(path, plan);
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Require(json.RootElement.GetProperty("FormatVersion").GetInt32() == 6, "扩展书卷必须使用v6，避免旧程序误读");
        var reopened = service.Import(path, EmptyBible.Instance);
        var blocks = reopened.Pages.Single().Passages;
        Require(blocks.Select(b => b.Snapshot!.Selection.Book.Code).SequenceEqual(["TOB", "QZZ"]), "来源书卷标识或顺序丢失");
        Require(blocks[0].Snapshot!.Selection.Book.Testament == Testament.Old && blocks[1].Snapshot!.Selection.Book.Testament == Testament.Other, "分组信息丢失");
        Require(blocks[1].Resolve(EmptyBible.Instance).Verses.Single() is { Number: 6, EndNumber: 8, Text: "Source extra bridge" }, "源章号或合节正文被改变");
        var copy = reopened.Pages.Single().DuplicateForEditing();
        Require(copy.Passages[0].Id != blocks[0].Id && copy.Passages[0].Snapshot!.Selection.Book.Code == "TOB", "复制页丢失源书卷信息");
    });

    private static void RejectsDamagedIdentity() => WithDirectory(directory =>
    {
        var bible = Read(directory, "extra.xml", "<v b=\"TOB\" c=\"1\" v=\"1\">Tobit body</v>");
        var path = Path.Combine(directory, "source.scsermon");
        var service = new SermonFileService();
        service.Export(path, Plan(bible));
        var original = File.ReadAllText(path);
        var doc = JsonNode.Parse(original)!;
        doc["Pages"]![0]!["Passages"]![0]!["Snapshot"]!["Selection"]!["Book"]!["Code"] = "JDT";
        File.WriteAllText(path, doc.ToJsonString());
        Throws<InvalidDataException>(() => service.Import(path, bible));
        doc = JsonNode.Parse(original)!;
        doc["FormatVersion"] = 5;
        File.WriteAllText(path, doc.ToJsonString());
        Throws<InvalidDataException>(() => service.Import(path, bible));
        doc = JsonNode.Parse(original)!;
        doc["Pages"]![0]!["Passages"]![0]!["Snapshot"]!["Selection"]!["Book"]!["Code"] = "";
        File.WriteAllText(path, doc.ToJsonString());
        Throws<InvalidDataException>(() => service.Import(path, bible));
    });

    private static void LibraryScope() => WithDirectory(directory =>
    {
        const string digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var verses = string.Concat(Enumerable.Range(0, 70).Select(i => $"<v b=\"X{digits[i / 36]}{digits[i % 36]}\" c=\"1\" v=\"1\">Source book {i}</v>"));
        var source = Path.Combine(directory, "many-books.xml");
        File.WriteAllText(source, "<verseFile>" + verses + "</verseFile>");
        var library = new BibleLibrary(Path.Combine(directory, "isolated-data"));
        using var prepared = library.PrepareImport(source);
        Require(prepared.Result.CanUse, prepared.Result.Report.ToText());
        var entry = library.CommitImport(prepared);
        var restarted = new BibleLibrary(Path.Combine(directory, "isolated-data"));
        var loaded = restarted.Load(entry.Id);
        Require(loaded.CanUse && loaded.Bible!.Books.Count == 70, loaded.Report.ToText());
        Require(restarted.GetReport(entry.Id).BookCount == 70 && restarted.GetActiveEntry()?.Id == entry.Id, "库仍有66卷门槛或报告丢失");
        Require(loaded.Bible!.Books.Select(b => b.Code).SequenceEqual(prepared.Result.Bible!.Books.Select(b => b.Code)), "库重启后书卷标识/顺序改变");
    });

    private static void LegacySnapshot() => WithDirectory(directory =>
    {
        var bible = Read(directory, "legacy.xml", "<v b=\"GEN\" c=\"1\" v=\"1\">Legacy-compatible body</v>");
        var path = Path.Combine(directory, "legacy.scsermon");
        var service = new SermonFileService();
        service.Export(path, Plan(bible));
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Require(json.RootElement.GetProperty("FormatVersion").GetInt32() == 5, "普通66卷快照不应无谓升级版本");
        var imported = service.Import(path, EmptyBible.Instance).Pages.Single().Passages.Single();
        Require(imported.Snapshot!.Selection.Book.Id == 1 && imported.Resolve(EmptyBible.Instance).Verses.Single().Text == "Legacy-compatible body", "旧66卷快照读取退化");
    });

    private static IBible Read(string directory, string name, string verses)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "<verseFile>" + verses + "</verseFile>");
        var result = BibleImportService.Load(path);
        Require(result.CanUse, result.Report.ToText());
        return result.Bible!;
    }
    private static ComparisonPlan Plan(IBible bible)
    {
        var page = new ProjectionPage();
        foreach (var book in bible.Books)
        {
            var chapter = bible.GetChapterNumbers(book.Id)[0];
            var verse = bible.GetChapter(book.Id, chapter)[0];
            var block = new PassageBlock { BookId = book.Id, Chapter = chapter, StartVerse = verse.Number, EndVerse = verse.EndNumber };
            block.Capture(bible);
            page.Passages.Add(block);
        }
        return new ComparisonPlan { Name = "源书卷聚会", Pages = [page] };
    }
    private static void WithDirectory(Action<string> run)
    {
        var basis = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ScriptureCompareSourceBookPersistence"));
        var directory = Path.GetFullPath(Path.Combine(basis, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        try { run(directory); }
        finally
        {
            if (!directory.StartsWith(basis + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected test directory.");
            Directory.Delete(directory, true);
        }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Throws<T>(Action run) where T : Exception
    {
        try { run(); } catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
}
